using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Tests;

/// <summary>
/// The admissions workflow end to end, through the HTTP API, with one person per role (see <see cref="Wf.TeamAsync"/>).
/// The class has one officer, so every submission here is assigned to them.
/// </summary>
public sealed class WorkflowTests(TestApp app) : IClassFixture<TestApp>
{
    /* ---------- submission ---------- */

    [Fact]
    public async Task Submission_locks_routes_assigns_and_notifies()
    {
        var t = await app.TeamAsync();
        var (a, id, reference) = await app.SubmittedAsync();

        var status = await a.Client.GetJsonAsync($"/api/applications/{id}/status");
        Assert.Equal("Submitted", (string?)status["status"]);
        Assert.Equal(reference, (string?)status["reference"]);
        Assert.Matches(@"^AASU-PG-2027-\d{4}$", reference);

        var wf = await t.Officer.Client.GetJsonAsync($"/api/applications/{id}/workflow");
        Assert.Equal(t.Officer.Id, (int)wf["officer"]!["staffUserId"]!);
        Assert.Equal("cse", (string?)wf["department"]);
        Assert.NotNull(wf["workflowVersionId"]);
        Assert.All(wf["documents"]!.AsArray(), d => Assert.Equal("PendingReview", (string?)d!["status"]));

        // The officer and the applicant are told (in-app now, by email once the dispatcher runs).
        var inbox = await t.Officer.Client.GetJsonAsync("/api/admin/inbox");
        Assert.Contains(inbox["items"]!.AsArray(), n => (string?)n!["event"] == "assigned" && (int?)n["applicationId"] == id);
        var mine = await a.Client.GetJsonAsync("/api/notifications");
        Assert.Contains(mine["items"]!.AsArray(), n => (string?)n!["event"] == "submitted");
        var before = app.Email.CountFor(a.Email);
        await app.DispatchAsync();
        Assert.True(app.Email.CountFor(a.Email) > before);

        // Locked: the form and its files can no longer change.
        await Http.ExpectAsync(await a.Client.PutAsJsonAsync("/api/application", TestApp.Draft()), HttpStatusCode.Conflict);
        await Http.ExpectAsync(await TestApp.Upload(a.Client, "recommendation"), HttpStatusCode.Conflict);

        // The portal's track page keeps working, now with the workflow status.
        var state = await a.Client.GetJsonAsync("/api/application");
        Assert.Equal("Submitted", (string?)state["submitted"]!["status"]);
        Assert.Equal(0, (int)state["submitted"]!["stage"]!);

        var timeline = (await a.Client.GetJsonAsync($"/api/applications/{id}/timeline")).AsArray();
        Assert.Equal("submitted", (string?)timeline[0]!["action"]);
        Assert.Equal("Submitted", (string?)timeline[0]!["toStatus"]);
    }

    [Fact]
    public async Task Duplicate_submissions_are_refused_and_retries_are_safe()
    {
        await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        var again = await a.Client.PostAsync($"/api/applications/{id}/submit", null, HttpStatusCode.Conflict);
        Assert.Equal("submitted", (string?)again!["error"]);
        await Http.ExpectAsync(await a.Client.PostAsync("/api/application/submit", null), HttpStatusCode.Conflict);

        // A retried request with the same Idempotency-Key gets the first answer instead of running twice.
        var b = await app.NewApplicantAsync();
        foreach (var key in new[] { "transcript", "gradCert", "passport", "langReport" }) await TestApp.Upload(b.Client, key);
        await Http.ExpectAsync(await b.Client.PutAsJsonAsync("/api/application", TestApp.Draft()), HttpStatusCode.OK);
        var draftId = await app.DbAsync(db => db.Applications.Where(x => x.Applicant.Email == b.Email).Select(x => x.Id).SingleAsync());
        var first = await SendAsync(b.Client, HttpMethod.Post, $"/api/applications/{draftId}/submit", null, idempotencyKey: "submit-retry-0001");
        var second = await SendAsync(b.Client, HttpMethod.Post, $"/api/applications/{draftId}/submit", null, idempotencyKey: "submit-retry-0001");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(1, await app.DbAsync(db => db.Events.CountAsync(e => e.ApplicationId == draftId && e.Action == "submitted")));

        // Two submissions racing: exactly one wins, and the application gets one number.
        var c = await app.NewApplicantAsync();
        foreach (var key in new[] { "transcript", "gradCert", "passport", "langReport" }) await TestApp.Upload(c.Client, key);
        await Http.ExpectAsync(await c.Client.PutAsJsonAsync("/api/application", TestApp.Draft()), HttpStatusCode.OK);
        var cId = await app.DbAsync(db => db.Applications.Where(x => x.Applicant.Email == c.Email).Select(x => x.Id).SingleAsync());
        var results = await Task.WhenAll(
            c.Client.PostAsync($"/api/applications/{cId}/submit", null),
            c.Client.PostAsync($"/api/applications/{cId}/submit", null));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await app.DbAsync(db => db.Events.CountAsync(e => e.ApplicationId == cId && e.Action == "submitted")));
    }

    /* ---------- verification, documents, corrections ---------- */

    [Fact]
    public async Task Documents_are_approved_or_rejected_and_verification_waits_for_them()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        var officer = t.Officer.Client;

        // Verification must be started first, and only the assigned officer (or a supervisor) works on it.
        Assert.Equal("invalidStatus", (string?)(await officer.PostAsync($"/api/applications/{id}/verify", null, HttpStatusCode.Conflict))!["error"]);
        await officer.PostOkAsync($"/api/applications/{id}/start-verification");
        Assert.Equal("UnderVerification", await officer.StatusAsync(id));

        var docs = (await officer.GetJsonAsync($"/api/applications/{id}/workflow"))["documents"]!.AsArray();
        var transcript = (int)docs.First(d => (string?)d!["key"] == "transcript")!["id"]!;
        var noReason = await officer.PostAsync($"/api/documents/{transcript}/reject", new { }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noReason!["errors"]!["reason"]);
        await officer.PostOkAsync($"/api/documents/{transcript}/reject", new { reason = "The scan is unreadable.", note = "INTERNAL-DOC-NOTE" });
        foreach (var d in docs.Where(d => (int)d!["id"]! != transcript)) await officer.PostOkAsync($"/api/documents/{(int)d!["id"]!}/approve");

        var blocked = await officer.PostAsync($"/api/applications/{id}/verify", null, HttpStatusCode.Conflict);
        Assert.Equal("documentsNotApproved", (string?)blocked!["error"]);

        // The applicant sees the reason, never the internal note.
        var mine = await a.Client.GetAsync($"/api/applications/{id}/documents");
        var body = await mine.Content.ReadAsStringAsync();
        Assert.Contains("The scan is unreadable.", body);
        Assert.DoesNotContain("INTERNAL-DOC-NOTE", body);

        // Reviewers cannot review documents.
        await t.Reviewer1.Client.PostAsync($"/api/documents/{transcript}/approve", null, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Corrections_unlock_only_the_requested_items_and_keep_every_version()
    {
        var t = await app.TeamAsync();
        var (a, id, reference) = await app.SubmittedAsync();
        var officer = t.Officer.Client;
        await officer.PostOkAsync($"/api/applications/{id}/start-verification");

        var request = await officer.PostOkAsync($"/api/applications/{id}/request-corrections", new
        {
            instructions = "Please correct your GPA and upload a clearer transcript.",
            internalNote = "INTERNAL-CORRECTION-NOTE",
            items = new object[]
            {
                new { kind = "Field", key = "gpa", instructions = "Use the GPA on your transcript." },
                new { kind = "Document", key = "transcript", instructions = "A clear, complete scan." },
            },
        });
        Assert.Equal("ActionRequired", (string?)request["status"]);

        var corrections = await a.Client.GetAsync($"/api/applications/{id}/corrections");
        var text = await corrections.Content.ReadAsStringAsync();
        Assert.Contains("Use the GPA on your transcript.", text);
        Assert.DoesNotContain("INTERNAL-CORRECTION-NOTE", text);

        // Only the listed field opens; everything else stays locked.
        var locked = await Http.ExpectAsync(await a.Client.PutAsJsonAsync($"/api/applications/{id}/corrections", new { data = new { university = "Elsewhere" } }), HttpStatusCode.Conflict);
        Assert.Equal("fieldsLocked", (string?)locked!["error"]);
        await Http.ExpectAsync(await a.Client.PutAsJsonAsync($"/api/applications/{id}/corrections", new { data = new { gpa = "3.70" } }), HttpStatusCode.NoContent);
        await Http.ExpectAsync(await UploadCorrection(a.Client, id, "passport"), HttpStatusCode.Conflict);   // not requested

        // The requested document must be replaced before resubmitting.
        var early = await a.Client.PostAsync($"/api/applications/{id}/resubmit", null, HttpStatusCode.BadRequest);
        Assert.Equal("correctionIncomplete", (string?)early!["error"]);
        await Http.ExpectAsync(await UploadCorrection(a.Client, id, "transcript"), HttpStatusCode.OK);
        var resubmitted = await a.Client.PostOkAsync($"/api/applications/{id}/resubmit");
        Assert.Equal("Resubmitted", (string?)resubmitted["status"]);
        Assert.Equal(reference, (string?)resubmitted["reference"]);   // the same application, not a new one

        var versions = (await a.Client.GetJsonAsync($"/api/applications/{id}/documents")).AsArray().Where(d => (string?)d!["key"] == "transcript").ToList();
        Assert.Equal([1, 2], versions.Select(v => (int)v!["version"]!));
        Assert.Equal([false, true], versions.Select(v => (bool)v!["isCurrent"]!));
        Assert.Equal(3.7, await app.DbAsync(db => db.Applications.Where(x => x.Id == id).Select(x => x.Gpa).SingleAsync()));

        // Back to the officer, who verifies the new version.
        await t.Officer.VerifyAsync(id);
        Assert.Equal("Verified", await officer.StatusAsync(id));
    }

    [Fact]
    public async Task A_correction_asked_later_returns_the_application_to_its_stage()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } });
        Assert.Equal("AcademicReview", await t.Officer.Client.StatusAsync(id));

        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/request-corrections", new
        {
            instructions = "Please confirm your graduation year.", items = new[] { new { kind = "Field", key = "gradYear" } },
        });
        await Http.ExpectAsync(await a.Client.PutAsJsonAsync($"/api/applications/{id}/corrections", new { data = new { gradYear = "2022" } }), HttpStatusCode.NoContent);
        await a.Client.PostOkAsync($"/api/applications/{id}/resubmit");
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/start-verification");
        var verified = await t.Officer.Client.PostOkAsync($"/api/applications/{id}/verify");
        Assert.Equal("AcademicReview", (string?)verified["status"]);
    }

    /* ---------- academic review ---------- */

    [Fact]
    public async Task Reviewers_evaluate_independently_and_scores_never_decide()
    {
        var t = await app.TeamAsync();
        var (_, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);

        // Only the department head assigns reviewers, and only eligible ones.
        await t.Officer.Client.PostAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } }, HttpStatusCode.Forbidden);
        var bad = await t.DeptHead.Client.PostAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Officer.Id } }, HttpStatusCode.BadRequest);
        Assert.Equal("notEligible", (string?)bad!["errors"]!["reviewerIds"]);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id, t.Reviewer2.Id } });

        var invalid = await t.Reviewer2.Client.PostAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(11, 5, 5, "RecommendAcceptance"), HttpStatusCode.BadRequest);
        Assert.Equal("range", (string?)invalid!["errors"]!["scores.academic"]);
        await t.Reviewer2.Client.PostOkAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(6, 6, 6, "RecommendRejection", "REVIEWER2-SECRET"));

        // Reviewer 1 cannot see reviewer 2's evaluation before submitting their own.
        var before = await t.Reviewer1.Client.GetJsonAsync($"/api/applications/{id}/evaluations");
        Assert.Empty(before["evaluations"]!.AsArray());
        Assert.Equal(1, (int)before["summary"]!["hidden"]!);
        Assert.DoesNotContain("REVIEWER2-SECRET", before.ToJsonString());
        await t.Reviewer2.Client.PostAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(6, 6, 6, "RecommendRejection"), HttpStatusCode.Conflict);   // once only

        Assert.Equal("AcademicReview", await t.DeptHead.Client.StatusAsync(id));
        await t.Reviewer1.Client.PostOkAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(9, 8, 10, "RecommendAcceptance"));
        // Every reviewer has submitted: the department reviews next. Nothing was accepted or rejected automatically.
        Assert.Equal("DepartmentReview", await t.DeptHead.Client.StatusAsync(id));

        var all = await t.DeptHead.Client.GetJsonAsync($"/api/applications/{id}/evaluations");
        Assert.Equal(2, all["evaluations"]!.AsArray().Count);
        Assert.Equal(2, (int)all["summary"]!["submitted"]!);
        // Weighted 0–100: reviewer 1 = (0.9·40 + 0.8·35 + 1.0·25) = 89; reviewer 2 = 60; average 74.5.
        Assert.Equal(74.5, (double)all["summary"]!["averageScore"]!);

        // The department head's recommendation is required before the committee.
        var noRec = await t.DeptHead.Client.PostAsync($"/api/applications/{id}/forward-to-committee", null, HttpStatusCode.Conflict);
        Assert.Equal("recommendationRequired", (string?)noRec!["error"]);
        var further = await t.DeptHead.Client.PostAsync($"/api/applications/{id}/department-recommendation", new { recommendation = "RequestFurtherReview" }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)further!["errors"]!["comments"]);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/department-recommendation", new { recommendation = "RecommendAcceptance", comments = "DEPT-SECRET" });
        var forwarded = await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/forward-to-committee");
        Assert.Equal("CommitteeReview", (string?)forwarded["status"]);
    }

    [Fact]
    public async Task Interviews_are_optional_scheduled_confirmed_rescheduled_and_evaluated()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await ToInterviewRequiredAsync(t, id);

        var start = app.Clock.Now.AddHours(2);
        var input = new { startsAt = start, durationMinutes = 45, timeZone = "Asia/Kuwait", mode = "Online", meetingUrl = "https://meet.example.com/aasu", interviewerIds = new[] { t.Interviewer.Id } };
        var http = await t.DeptHead.Client.PostAsync($"/api/applications/{id}/interviews", input, HttpStatusCode.OK);
        var interviewId = (int)http!["id"]!;
        Assert.Equal("InterviewScheduled", (string?)http["status"]);

        // The same interviewer cannot be booked twice at overlapping times.
        var (_, other, _) = await app.SubmittedAsync();
        await ToInterviewRequiredAsync(t, other);
        var clash = await t.DeptHead.Client.PostAsync($"/api/applications/{other}/interviews",
            new { startsAt = start.AddMinutes(30), durationMinutes = 30, mode = "InPerson", location = "Room 101", interviewerIds = new[] { t.Interviewer.Id } }, HttpStatusCode.Conflict);
        Assert.Equal("interviewerConflict", (string?)clash!["error"]);

        // The applicant sees the interview and confirms it.
        var seen = (await a.Client.GetJsonAsync($"/api/applications/{id}/interviews")).AsArray();
        Assert.Equal("https://meet.example.com/aasu", (string?)seen.Single()!["meetingUrl"]);
        await a.Client.PostOkAsync($"/api/interviews/{interviewId}/confirm");

        // Cancelled: back to Interview Required; rescheduled: on again, without breaking the workflow.
        await t.DeptHead.Client.PostAsync($"/api/interviews/{interviewId}/cancel", new { }, HttpStatusCode.BadRequest);   // a reason is required
        await t.DeptHead.Client.PostOkAsync($"/api/interviews/{interviewId}/cancel", new { reason = "Interviewer unwell." });
        Assert.Equal("InterviewRequired", await t.DeptHead.Client.StatusAsync(id));
        await t.DeptHead.Client.PostOkAsync($"/api/interviews/{interviewId}/reschedule", new { startsAt = start.AddHours(1), reason = "New time agreed." });
        Assert.Equal("InterviewScheduled", await t.DeptHead.Client.StatusAsync(id));

        // Not before it has started; then the interviewer's evaluation completes it and the department reviews again.
        var early = await t.Interviewer.Client.PostAsync($"/api/interviews/{interviewId}/evaluation", new { score = 8, recommendation = "RecommendAcceptance" }, HttpStatusCode.Conflict);
        Assert.Equal("interviewNotStarted", (string?)early!["error"]);
        app.Clock.Advance(TimeSpan.FromHours(4));
        await t.Interviewer.Client.PostOkAsync($"/api/interviews/{interviewId}/evaluation", new { score = 8, recommendation = "RecommendAcceptance", comments = "INTERVIEW-SECRET" });
        Assert.Equal("DepartmentReview", await t.DeptHead.Client.StatusAsync(id));

        var mine = await a.Client.GetAsync($"/api/applications/{id}/interviews");
        var body = await mine.Content.ReadAsStringAsync();
        Assert.Contains("Completed", body);
        Assert.DoesNotContain("INTERVIEW-SECRET", body);
        Assert.DoesNotContain("\"score\"", body);
        var history = (await t.DeptHead.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["timeline"]!.AsArray().Select(e => (string?)e!["to"]).Where(x => x is not null).ToList();
        Assert.Equal(["Submitted", "UnderVerification", "Verified", "AcademicReview", "DepartmentReview", "InterviewRequired", "InterviewScheduled",
            "InterviewRequired", "InterviewScheduled", "InterviewCompleted", "DepartmentReview"], history);
    }

    /* ---------- decisions, offers, conditions, enrollment ---------- */

    [Fact]
    public async Task Accepted_applicant_accepts_the_offer_and_is_enrolled_once()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.ToCommitteeAsync(id);

        // Only the committee decides; a system administrator cannot even see the application.
        await t.Officer.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "x" }, HttpStatusCode.Forbidden);
        await t.SysAdmin.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "x" }, HttpStatusCode.NotFound);
        var noWhy = await t.Committee.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "Accepted" }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noWhy!["errors"]!["internalJustification"]);

        var decided = await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new
        {
            outcome = "Accepted", internalJustification = "COMMITTEE-SECRET strong scores", applicantMessage = "Congratulations on your admission.",
        });
        Assert.Equal("Accepted", (string?)decided["status"]);

        var offer = await a.Client.GetJsonAsync($"/api/applications/{id}/offer");
        Assert.Equal("Congratulations on your admission.", (string?)offer["decision"]!["message"]);
        Assert.Equal("Pending", (string?)offer["offer"]!["status"]);
        Assert.DoesNotContain("COMMITTEE-SECRET", offer.ToJsonString());
        Assert.Equal("accepted", (string?)(await a.Client.GetJsonAsync("/api/application"))["submitted"]!["decision"]);

        // Enrollment waits for the applicant's answer.
        Assert.Equal("invalidStatus", (string?)(await t.Registrar.Client.PostAsync($"/api/applications/{id}/enroll", new { studentId = "S2027-1001" }, HttpStatusCode.Conflict))!["error"]);
        var accepted = await a.Client.PostOkAsync($"/api/applications/{id}/offer/accept");
        Assert.Equal("OfferAccepted", (string?)accepted["status"]);
        await a.Client.PostAsync($"/api/applications/{id}/offer/decline", null, HttpStatusCode.Conflict);

        var badId = await t.Registrar.Client.PostAsync($"/api/applications/{id}/enroll", new { studentId = "no spaces!" }, HttpStatusCode.BadRequest);
        Assert.Equal("format", (string?)badId!["errors"]!["studentId"]);
        var enrolled = await t.Registrar.Client.PostOkAsync($"/api/applications/{id}/enroll", new { studentId = "s2027-1001" });
        Assert.Equal("Enrolled", (string?)enrolled["status"]);
        await t.Registrar.Client.PostAsync($"/api/applications/{id}/enroll", new { studentId = "S2027-1002" }, HttpStatusCode.Conflict);
        var record = (await t.Registrar.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["enrollment"]!;
        Assert.Equal("S2027-1001", (string?)record["studentId"]);
        Assert.Equal(1, await app.DbAsync(db => db.Enrollments.CountAsync(e => e.ApplicationId == id)));
    }

    [Fact]
    public async Task Conditional_acceptance_becomes_final_when_the_conditions_are_met()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.ToCommitteeAsync(id, "RecommendConditionalAcceptance");

        var none = await t.Committee.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "ConditionallyAccepted", internalJustification = "x" }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)none!["errors"]!["conditions"]);
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new
        {
            outcome = "ConditionallyAccepted", internalJustification = "Final transcript outstanding.", applicantMessage = "Admitted subject to one condition.",
            conditions = new[] { new { title = "Final official transcript", description = "Stamped by the registrar.", deadline = app.Clock.Now.AddDays(30), mandatory = true } },
        });
        var conditions = (await a.Client.GetJsonAsync($"/api/applications/{id}/conditions")).AsArray();
        var conditionId = (int)conditions.Single()!["id"]!;
        Assert.Equal("Pending", (string?)conditions[0]!["status"]);

        // The applicant may accept while the condition is open (configurable); admission stays conditional.
        var accepted = await a.Client.PostOkAsync($"/api/applications/{id}/offer/accept");
        Assert.Equal("ConditionallyAccepted", (string?)accepted["status"]);
        await t.Registrar.Client.PostAsync($"/api/applications/{id}/enroll", new { studentId = "S2027-2001" }, HttpStatusCode.Conflict);

        await Http.ExpectAsync(await Evidence(a.Client, conditionId, "First attempt"), HttpStatusCode.OK);
        var noFeedback = await t.Registrar.Client.PostAsync($"/api/conditions/{conditionId}/verify", new { approved = false }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noFeedback!["errors"]!["applicantFeedback"]);
        await t.Registrar.Client.PostOkAsync($"/api/conditions/{conditionId}/verify", new { approved = false, feedback = "The stamp is missing.", comments = "REGISTRAR-SECRET" });
        var rejected = (await a.Client.GetJsonAsync($"/api/applications/{id}/conditions")).AsArray().Single()!;
        Assert.Equal("Rejected", (string?)rejected["status"]);
        Assert.Equal("The stamp is missing.", (string?)rejected["feedback"]);
        Assert.DoesNotContain("REGISTRAR-SECRET", rejected.ToJsonString());

        await Http.ExpectAsync(await Evidence(a.Client, conditionId, "Stamped copy"), HttpStatusCode.OK);
        await t.Registrar.Client.PostOkAsync($"/api/conditions/{conditionId}/verify", new { approved = true });
        // All mandatory conditions met: fully accepted, and since the offer was already accepted, offer accepted.
        Assert.Equal("OfferAccepted", await t.Registrar.Client.StatusAsync(id));
        var history = (await a.Client.GetJsonAsync($"/api/applications/{id}/timeline")).AsArray().Select(e => (string?)e!["toStatus"]).Where(s => s is not null).TakeLast(3);
        Assert.Equal(["ConditionallyAccepted", "Accepted", "OfferAccepted"], history);
        await t.Registrar.Client.PostOkAsync($"/api/applications/{id}/enroll", new { studentId = "S2027-2001" });

        // Student numbers are unique.
        var (otherApplicant, other, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(other);
        await t.ToCommitteeAsync(other);
        await t.Committee.Client.PostOkAsync($"/api/applications/{other}/decision", new { outcome = "Accepted", internalJustification = "ok" });
        await otherApplicant.Client.PostOkAsync($"/api/applications/{other}/offer/accept");
        var taken = await t.Registrar.Client.PostAsync($"/api/applications/{other}/enroll", new { studentId = "S2027-2001" }, HttpStatusCode.Conflict);
        Assert.Equal("studentIdTaken", (string?)taken!["error"]);
    }

    [Fact]
    public async Task Waitlist_never_overbooks_and_promotion_stays_a_human_decision()
    {
        var t = await app.TeamAsync();
        var intakes = (await t.SysAdmin.Client.GetJsonAsync("/api/admin/intakes?cycle=1")).AsArray();
        var dsai = (int)intakes.Single(i => (string?)i!["program"] == "dsai")!["id"]!;
        await Http.ExpectAsync(await t.SysAdmin.Client.PutAsJsonAsync($"/api/admin/intakes/{dsai}", new { capacity = 1 }), HttpStatusCode.OK);

        var ids = new List<int>();
        var applicants = new List<TestApplicant>();
        for (var i = 0; i < 3; i++)
        {
            var (a, id, _) = await app.SubmittedAsync("dsai");
            await t.Officer.VerifyAsync(id);
            await t.ToCommitteeAsync(id);
            ids.Add(id);
            applicants.Add(a);
        }
        var committee = t.Committee.Client;
        await committee.PostOkAsync($"/api/applications/{ids[0]}/decision", new { outcome = "Accepted", internalJustification = "first" });
        var full = await committee.PostAsync($"/api/applications/{ids[1]}/decision", new { outcome = "Accepted", internalJustification = "second" }, HttpStatusCode.Conflict);
        Assert.Equal("noSeats", (string?)full!["error"]);
        await committee.PostOkAsync($"/api/applications/{ids[1]}/decision", new { outcome = "Waitlisted", internalJustification = "second" });
        await committee.PostOkAsync($"/api/applications/{ids[2]}/decision", new { outcome = "Waitlisted", internalJustification = "third" });
        Assert.Equal(1, (int)(await committee.GetJsonAsync($"/api/applications/{ids[1]}/workflow"))["waitlist"]!["rank"]!);
        Assert.Equal(2, (int)(await committee.GetJsonAsync($"/api/applications/{ids[2]}/workflow"))["waitlist"]!["rank"]!);

        // No seat: no promotion. A seat comes free when the first applicant declines, and the committee is told.
        Assert.Equal("noSeats", (string?)(await committee.PostAsync($"/api/applications/{ids[1]}/promote", new { }, HttpStatusCode.Conflict))!["error"]);
        await applicants[0].Client.PostOkAsync($"/api/applications/{ids[0]}/offer/decline", new { reason = "Another university." });
        Assert.Contains((await committee.GetJsonAsync("/api/admin/inbox"))["items"]!.AsArray(), n => (string?)n!["event"] == "seatAvailable");
        Assert.Equal("Waitlisted", await committee.StatusAsync(ids[1]));   // nobody is promoted automatically

        // Skipping the head of the list needs a justification; a rank change is recorded with its reason.
        var skip = await committee.PostAsync($"/api/applications/{ids[2]}/promote", new { }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)skip!["errors"]!["internalJustification"]);
        await committee.PostAsync($"/api/applications/{ids[2]}/waitlist-rank", new { rank = 1 }, HttpStatusCode.BadRequest);
        await committee.PostOkAsync($"/api/applications/{ids[2]}/waitlist-rank", new { rank = 1, reason = "Interview results." });
        Assert.Equal(2, (int)(await committee.GetJsonAsync($"/api/applications/{ids[1]}/workflow"))["waitlist"]!["rank"]!);
        var promoted = await committee.PostOkAsync($"/api/applications/{ids[2]}/promote", new { applicantMessage = "A place has become available." });
        Assert.Equal("Accepted", (string?)promoted["status"]);
        Assert.Equal(1, (int)(await committee.GetJsonAsync($"/api/applications/{ids[1]}/workflow"))["waitlist"]!["rank"]!);

        // One more seat, two decisions racing for it: exactly one wins.
        await Http.ExpectAsync(await t.SysAdmin.Client.PutAsJsonAsync($"/api/admin/intakes/{dsai}", new { capacity = 2 }), HttpStatusCode.OK);
        var (_, fourth, _) = await app.SubmittedAsync("dsai");
        await t.Officer.VerifyAsync(fourth);
        await t.ToCommitteeAsync(fourth);
        var race = await Task.WhenAll(
            committee.PostAsJsonAsync($"/api/applications/{ids[1]}/promote", new { }),
            committee.PostAsJsonAsync($"/api/applications/{fourth}/decision", new { outcome = "Accepted", internalJustification = "race" }));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        var holding = await app.DbAsync(db => db.Applications.CountAsync(x => x.Program == "dsai"
            && (x.Status == Domain.ApplicationStatus.Accepted || x.Status == Domain.ApplicationStatus.OfferAccepted)));
        Assert.Equal(2, holding);
    }

    [Fact]
    public async Task Withdrawal_follows_the_policy_and_closes_open_work()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } });

        var withdrawn = await a.Client.PostOkAsync($"/api/applications/{id}/withdraw", new { reason = "Personal reasons." });
        Assert.Equal("Withdrawn", (string?)withdrawn["status"]);
        await a.Client.PostAsync($"/api/applications/{id}/withdraw", null, HttpStatusCode.Conflict);
        await t.Reviewer1.Client.PostAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(5, 5, 5, "RecommendRejection"), HttpStatusCode.Conflict);
        var wf = await t.Officer.Client.GetJsonAsync($"/api/applications/{id}/workflow");
        Assert.All(wf["assignments"]!.AsArray(), x => Assert.False((bool)x!["active"]!));

        // A rejected application cannot be withdrawn.
        var (b, rejected, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(rejected);
        await t.ToCommitteeAsync(rejected, "RecommendRejection");
        await t.Committee.Client.PostOkAsync($"/api/applications/{rejected}/decision", new { outcome = "Rejected", internalJustification = "Below the bar.", applicantMessage = "We are unable to offer you a place." });
        await b.Client.PostAsync($"/api/applications/{rejected}/withdraw", null, HttpStatusCode.Conflict);
        Assert.Equal("rejected", (string?)(await b.Client.GetJsonAsync("/api/application"))["submitted"]!["decision"]);
    }

    /* ---------- permissions, confidentiality, concurrency, history ---------- */

    [Fact]
    public async Task Unauthorized_and_invalid_transitions_are_refused()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();

        await t.Officer.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "x" }, HttpStatusCode.Forbidden);
        var early = await t.Committee.Client.PostAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "x" }, HttpStatusCode.Conflict);
        Assert.Equal("invalidStatus", (string?)early!["error"]);
        await t.Reviewer1.Client.PostAsync($"/api/applications/{id}/start-verification", null, HttpStatusCode.NotFound);   // not theirs to see
        await t.Interviewer.Client.GetAsync($"/api/applications/{id}/workflow").ContinueWith(r => Assert.Equal(HttpStatusCode.NotFound, r.Result.StatusCode));
        await Http.ExpectAsync(await a.Client.PostAsJsonAsync($"/api/applications/{id}/verify", new { }), HttpStatusCode.Unauthorized);

        // No generic way to set a status: the old endpoints are gone, and returns follow the transition table.
        await Http.ExpectAsync(await (await app.StaffAsync()).PostAsJsonAsync($"/api/admin/applications/{id}/stage", new { stage = 3 }), HttpStatusCode.Gone);
        await Http.ExpectAsync(await (await app.StaffAsync()).PostAsJsonAsync($"/api/admin/applications/{id}/decision", new { decision = "accepted" }), HttpStatusCode.Gone);
        var jump = await t.Supervisor.Client.PostAsync($"/api/applications/{id}/return", new { toStatus = "CommitteeReview", reason = "skip" }, HttpStatusCode.Conflict);
        Assert.Equal("noReturnAvailable", (string?)jump!["error"]);

        // Available actions match what the backend allows.
        var officerActions = (await t.Officer.Client.GetJsonAsync($"/api/applications/{id}/available-actions"))["availableActions"]!.AsArray()
            .Select(x => (string?)x!["action"]).ToList();
        Assert.Contains("startVerification", officerActions);
        Assert.DoesNotContain("decide", officerActions);
        var applicantActions = (await a.Client.GetJsonAsync($"/api/applications/{id}/available-actions"))["availableActions"]!.AsArray()
            .Select(x => (string?)x!["action"]).ToList();
        Assert.Contains("withdraw", applicantActions);
        Assert.DoesNotContain("submit", applicantActions);

        // A system administrator runs the system but sees no applications.
        Assert.Equal(0, (int)(await t.SysAdmin.Client.GetJsonAsync("/api/admissions/applications"))["total"]!);
        await Http.ExpectAsync(await t.Officer.Client.GetAsync("/api/workflows"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Applicants_only_see_their_own_application_and_never_internal_notes()
    {
        var t = await app.TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        var stranger = await app.NewApplicantAsync();
        foreach (var path in new[] { "status", "timeline", "corrections", "interviews", "offer", "conditions", "messages", "documents" })
            await Http.ExpectAsync(await stranger.Client.GetAsync($"/api/applications/{id}/{path}"), HttpStatusCode.NotFound);
        await stranger.Client.PostAsync($"/api/applications/{id}/withdraw", null, HttpStatusCode.NotFound);

        // Internal material on every stage.
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/comments", new { kind = "InternalNote", body = "SECRET-INTERNAL-NOTE" });
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/comments", new { kind = "ApplicantMessage", body = "Your file is being reviewed." });
        await t.Officer.VerifyAsync(id);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/comments", new { kind = "DepartmentComment", body = "SECRET-DEPARTMENT" });
        await t.ToCommitteeAsync(id);
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/comments", new { kind = "CommitteeComment", body = "SECRET-COMMITTEE" });
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "SECRET-JUSTIFICATION", applicantMessage = "Welcome." });
        await a.Client.PostOkAsync($"/api/applications/{id}/messages", new { body = "Thank you!" });

        var secrets = new[] { "SECRET-INTERNAL-NOTE", "SECRET-DEPARTMENT", "SECRET-COMMITTEE", "SECRET-JUSTIFICATION", "Internal reviewer note.", "Strong candidate." };
        foreach (var url in new[]
        {
            $"/api/applications/{id}/status", $"/api/applications/{id}/timeline", $"/api/applications/{id}/corrections",
            $"/api/applications/{id}/interviews", $"/api/applications/{id}/offer", $"/api/applications/{id}/conditions",
            $"/api/applications/{id}/messages", $"/api/applications/{id}/documents", $"/api/applications/{id}/available-actions",
            "/api/application", "/api/me", "/api/notifications",
        })
        {
            var body = await (await a.Client.GetAsync(url)).Content.ReadAsStringAsync();
            foreach (var secret in secrets) Assert.DoesNotContain(secret, body);
        }
        var messages = (await a.Client.GetJsonAsync($"/api/applications/{id}/messages")).AsArray();
        Assert.Equal(["admissions", "applicant"], messages.Select(m => (string?)m!["from"]));

        // Among staff, committee comments are for those who may read them.
        var reviewerView = await (await t.Reviewer1.Client.GetAsync($"/api/applications/{id}/workflow")).Content.ReadAsStringAsync();
        Assert.Contains("SECRET-DEPARTMENT", reviewerView);
        Assert.DoesNotContain("SECRET-COMMITTEE", reviewerView);
        Assert.Contains("SECRET-COMMITTEE", await (await t.Committee.Client.GetAsync($"/api/applications/{id}/workflow")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Concurrent_and_repeated_changes_are_detected()
    {
        var t = await app.TeamAsync();
        var (_, id, _) = await app.SubmittedAsync();
        var version = (int)(await t.Officer.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["version"]!;

        // If-Match with an older version is refused instead of overwriting.
        var stale = await SendAsync(t.Officer.Client, HttpMethod.Post, $"/api/applications/{id}/start-verification", new { }, ifMatch: version - 1);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("staleVersion", await stale.Content.ReadAsStringAsync());
        var fresh = await SendAsync(t.Officer.Client, HttpMethod.Post, $"/api/applications/{id}/start-verification", new { }, ifMatch: version);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);

        // Two people changing the same application at once: one wins, the other is told.
        await t.Officer.ApproveAllDocumentsAsync(id);
        var both = await Task.WhenAll(
            t.Officer.Client.PostAsJsonAsync($"/api/applications/{id}/verify", new { }),
            t.Supervisor.Client.PostAsJsonAsync($"/api/applications/{id}/verify", new { }));
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await app.DbAsync(db => db.Events.CountAsync(e => e.ApplicationId == id && e.Action == "verified")));

        // The same decision sent twice with one Idempotency-Key is made once; the key cannot be reused for another request.
        await t.ToCommitteeAsync(id);
        var body = new { outcome = "Rejected", internalJustification = "Once." };
        var first = await SendAsync(t.Committee.Client, HttpMethod.Post, $"/api/applications/{id}/decision", body, idempotencyKey: "decision-0001-abc");
        var second = await SendAsync(t.Committee.Client, HttpMethod.Post, $"/api/applications/{id}/decision", body, idempotencyKey: "decision-0001-abc");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(1, await app.DbAsync(db => db.Decisions.CountAsync(d => d.ApplicationId == id)));
        var reused = await SendAsync(t.Committee.Client, HttpMethod.Post, $"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "Other." }, idempotencyKey: "decision-0001-abc");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
    }

    [Fact]
    public async Task History_is_complete_consistent_and_append_only()
    {
        var t = await app.TeamAsync();
        var (_, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.ToCommitteeAsync(id);
        // A justified return from the committee to the department, then forward again.
        await t.Committee.Client.PostAsync($"/api/applications/{id}/return", new { toStatus = "DepartmentReview" }, HttpStatusCode.BadRequest);
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/return", new { toStatus = "DepartmentReview", reason = "Clarify the recommendation." });
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/forward-to-committee");

        var audit = await t.Supervisor.Client.GetJsonAsync($"/api/applications/{id}/audit-history");
        var moves = audit["events"]!.AsArray().Where(e => e!["to"] is not null).ToList();
        for (var i = 1; i < moves.Count; i++) Assert.Equal((string?)moves[i - 1]!["to"], (string?)moves[i]!["from"]);
        Assert.All(moves, e => Assert.NotNull((string?)e!["actorType"]));
        var back = moves.Single(e => (string?)e!["action"] == "returned");
        var wrong = await t.Committee.Client.PostAsync($"/api/applications/{id}/return", new { toStatus = "Verified", reason = "no" }, HttpStatusCode.Conflict);
        Assert.Equal("invalidTransition", (string?)wrong!["error"]);
        Assert.Equal("Clarify the recommendation.", (string?)back!["reason"]);

        // The history cannot be edited or deleted.
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.DbAsync(async db =>
        {
            var e = await db.Events.FirstAsync(x => x.ApplicationId == id);
            e.Reason = "rewritten";
            return await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.DbAsync(async db =>
        {
            db.Events.Remove(await db.Events.FirstAsync(x => x.ApplicationId == id));
            return await db.SaveChangesAsync();
        }));
    }

    /* ---------- helpers ---------- */

    private async Task ToInterviewRequiredAsync(Team t, int id)
    {
        await t.Officer.VerifyAsync(id);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } });
        await t.Reviewer1.Client.PostOkAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(8, 8, 8, "RecommendInterview"));
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/department-recommendation", new { recommendation = "RecommendInterview", comments = "Meet the candidate." });
        Assert.Equal("InterviewRequired", await t.DeptHead.Client.StatusAsync(id));
    }

    private static Task<HttpResponseMessage> UploadCorrection(HttpClient client, int id, string key)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Files.Pdf);
        content.Headers.ContentType = new("application/pdf");
        form.Add(content, "file", $"{key}-v2.pdf");
        return client.PostAsync($"/api/applications/{id}/corrections/documents/{key}", form);
    }

    private static Task<HttpResponseMessage> Evidence(HttpClient client, int conditionId, string note)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Files.Pdf);
        content.Headers.ContentType = new("application/pdf");
        form.Add(content, "file", "evidence.pdf");
        form.Add(new StringContent(note), "note");
        return client.PostAsync($"/api/conditions/{conditionId}/evidence", form);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, object? body, int? ifMatch = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (ifMatch is { } v) request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{v}\""));
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return client.SendAsync(request);
    }
}
