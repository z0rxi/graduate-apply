using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Aasu.GraduateApply.Tests;

/// <summary>
/// Routing to admission officers (§5). Each scenario uses its own program, with officers limited to that program,
/// so the scenarios do not take each other's officers.
/// </summary>
public sealed class AssignmentTests(TestApp app) : IClassFixture<TestApp>
{
    private Task<TestStaff> OfficerAsync(string program) => app.NewStaffAsync("AdmissionOfficer", program: program);

    private static async Task<int?> OfficerOfAsync(TestStaff viewer, int id)
    {
        var officer = (await viewer.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["officer"];
        return officer is null ? null : (int)officer["staffUserId"]!;
    }

    [Fact]
    public async Task Without_an_eligible_officer_the_application_waits_and_supervisors_are_told()
    {
        var supervisor = await app.NewStaffAsync("AdmissionSupervisor");
        var (_, id, reference) = await app.SubmittedAsync(program: "energy");

        Assert.Null(await OfficerOfAsync(supervisor, id));
        var queue = await supervisor.Client.GetJsonAsync($"/api/admissions/unassigned?q={Uri.EscapeDataString(reference)}");
        Assert.Equal([id], queue.Ids());
        Assert.Equal(1, await app.NotificationsAsync(id, "unassigned", staffUserId: supervisor.Id));

        // Only those who assign work see the queue or assign.
        var first = await OfficerAsync("energy");
        await Http.ExpectAsync(await first.Client.GetAsync("/api/admissions/unassigned"), HttpStatusCode.Forbidden);
        await first.Client.PostAsync($"/api/applications/{id}/assign", new { staffUserId = first.Id }, HttpStatusCode.NotFound);

        await supervisor.Client.PostOkAsync($"/api/applications/{id}/assign", new { staffUserId = first.Id, reason = "Picked up from the queue." });
        Assert.Equal(first.Id, await OfficerOfAsync(first, id));
        Assert.Equal(1, await app.NotificationsAsync(id, "assigned", staffUserId: first.Id));
        Assert.Empty((await supervisor.Client.GetJsonAsync($"/api/admissions/unassigned?q={Uri.EscapeDataString(reference)}")).Ids());
        var again = await supervisor.Client.PostAsync($"/api/applications/{id}/assign", new { staffUserId = first.Id }, HttpStatusCode.Conflict);
        Assert.Equal("alreadyAssigned", (string?)again!["error"]);

        // Reassigning needs a reason; the work done so far stays with the application.
        var second = await OfficerAsync("energy");
        var noWhy = await supervisor.Client.PostAsync($"/api/applications/{id}/reassign", new { staffUserId = second.Id }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noWhy!["errors"]!["reason"]);
        await supervisor.Client.PostAsync($"/api/applications/{id}/reassign", new { staffUserId = first.Id, reason = "x" }, HttpStatusCode.BadRequest);
        await supervisor.Client.PostOkAsync($"/api/applications/{id}/reassign", new { staffUserId = second.Id, reason = "First officer is on leave." });
        Assert.Equal(second.Id, await OfficerOfAsync(second, id));
        Assert.Equal(1, await app.NotificationsAsync(id, "reassigned", staffUserId: first.Id));
        Assert.Contains((await second.Client.GetJsonAsync("/api/admissions/assigned")).Ids(), x => x == id);
        Assert.DoesNotContain((await first.Client.GetJsonAsync("/api/admissions/assigned")).Ids(), x => x == id);

        var events = (await supervisor.Client.GetJsonAsync($"/api/applications/{id}/audit-history"))["events"]!.AsArray();
        var moved = events.Single(e => (string?)e!["action"] == "reassigned");
        Assert.Equal("First officer is on leave.", (string?)moved!["reason"]);

        // An officer of another program is not eligible.
        var other = await OfficerAsync("cyber");
        var wrong = await supervisor.Client.PostAsync($"/api/applications/{id}/reassign", new { staffUserId = other.Id, reason = "x" }, HttpStatusCode.BadRequest);
        Assert.Equal("notEligible", (string?)wrong!["errors"]!["staffUserId"]);
    }

    [Fact]
    public async Task Automatic_assignment_goes_to_the_lightest_workload_and_breaks_ties_fairly()
    {
        var supervisor = await app.NewStaffAsync("AdmissionSupervisor");
        var o1 = await OfficerAsync("biomedical");
        var o2 = await OfficerAsync("biomedical");
        var picks = new List<int?>();
        for (var i = 0; i < 4; i++)
        {
            var (_, id, _) = await app.SubmittedAsync(program: "biomedical");
            picks.Add(await OfficerOfAsync(supervisor, id));
        }
        // Equal workloads: whoever was assigned least recently goes next, so the two alternate.
        Assert.Equal([o1.Id, o2.Id, o1.Id, o2.Id], picks);

        // A newcomer with nothing open takes the next ones until the workloads even out.
        var o3 = await OfficerAsync("biomedical");
        var (_, fifth, _) = await app.SubmittedAsync(program: "biomedical");
        var (_, sixth, _) = await app.SubmittedAsync(program: "biomedical");
        Assert.Equal(o3.Id, await OfficerOfAsync(supervisor, fifth));
        Assert.Equal(o3.Id, await OfficerOfAsync(supervisor, sixth));

        var rows = (await supervisor.Client.GetJsonAsync("/api/dashboard/workloads"))["items"]!.AsArray();
        foreach (var o in new[] { o1, o2, o3 })
            Assert.Equal(2, (int)rows.Single(r => (int)r!["staffUserId"]! == o.Id)!["openApplications"]!);
    }

    [Fact]
    public async Task Unavailable_and_full_officers_are_skipped_unless_a_supervisor_overrides()
    {
        var away = await OfficerAsync("fintech");
        var busy = await OfficerAsync("fintech");
        var supervisor = await app.NewStaffAsync("AdmissionSupervisor");

        // Officers set their own availability, but not their workload limit.
        await away.Client.PutAsJsonAsync($"/api/admin/staff/{away.Id}/availability", new { isAvailable = false });
        await Http.ExpectAsync(await away.Client.PutAsJsonAsync($"/api/admin/staff/{away.Id}/availability", new { maxWorkload = 99 }), HttpStatusCode.Forbidden);
        await Http.ExpectAsync(await away.Client.PutAsJsonAsync($"/api/admin/staff/{busy.Id}/availability", new { isAvailable = false }), HttpStatusCode.Forbidden);

        var (_, first, _) = await app.SubmittedAsync(program: "fintech");
        Assert.Equal(busy.Id, await OfficerOfAsync(busy, first));

        await Http.ExpectAsync(await supervisor.Client.PutAsJsonAsync($"/api/admin/staff/{busy.Id}/availability", new { maxWorkload = 1 }), HttpStatusCode.OK);
        var (_, second, _) = await app.SubmittedAsync(program: "fintech");
        Assert.Null(await OfficerOfAsync(supervisor, second));

        var full = await supervisor.Client.PostAsync($"/api/applications/{second}/assign", new { staffUserId = busy.Id }, HttpStatusCode.Conflict);
        Assert.Equal("officerAtCapacity", (string?)full!["error"]);
        var off = await supervisor.Client.PostAsync($"/api/applications/{second}/assign", new { staffUserId = away.Id }, HttpStatusCode.Conflict);
        Assert.Equal("officerUnavailable", (string?)off!["error"]);
        var noWhy = await supervisor.Client.PostAsync($"/api/applications/{second}/assign", new { staffUserId = busy.Id, @override = true }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noWhy!["errors"]!["reason"]);
        await supervisor.Client.PostOkAsync($"/api/applications/{second}/assign", new { staffUserId = busy.Id, @override = true, reason = "Urgent file; officer agreed." });
        Assert.Equal(busy.Id, await OfficerOfAsync(busy, second));

        // Back from leave: assignments resume.
        await away.Client.PutAsJsonAsync($"/api/admin/staff/{away.Id}/availability", new { isAvailable = true });
        var (_, third, _) = await app.SubmittedAsync(program: "fintech");
        Assert.Equal(away.Id, await OfficerOfAsync(away, third));

        // A leave with an end date counts only until that date.
        var until = app.Clock.Now.AddDays(3).UtcDateTime;
        await supervisor.Client.PutAsJsonAsync($"/api/admin/staff/{away.Id}/availability", new { unavailableUntil = until });
        var row = (await supervisor.Client.GetJsonAsync("/api/dashboard/workloads"))["items"]!.AsArray().Single(r => (int)r!["staffUserId"]! == away.Id)!;
        Assert.False((bool)row["available"]!);
    }
}

/// <summary>Conflicts of interest (§5, §18): nobody handles their own application or one they declared a conflict with.</summary>
public sealed class ConflictOfInterestTests(TestApp app) : IClassFixture<TestApp>
{
    /// <summary>Officers from the class's other test may have taken the application: hand it to this one.</summary>
    private static async Task EnsureOfficerAsync(TestStaff supervisor, int id, TestStaff officer)
    {
        if ((int?)(await supervisor.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["officer"]?["staffUserId"] != officer.Id)
            await supervisor.Client.PostOkAsync($"/api/applications/{id}/reassign", new { staffUserId = officer.Id, reason = "Test routing." });
    }

    [Fact]
    public async Task Staff_never_handle_their_own_application_or_a_declared_conflict()
    {
        var applicant = await app.NewApplicantAsync();
        // Created first, so with equal workloads they would be picked first: the Civil ID and email matches must stop it.
        var self = await app.NewStaffAsync("AdmissionOfficer", civilId: applicant.CivilId);
        var sameEmail = await app.NewStaffAsync("AdmissionOfficer", email: applicant.Email.ToUpperInvariant());
        var officer = await app.NewStaffAsync("AdmissionOfficer");
        var supervisorSelf = await app.NewStaffAsync("AdmissionSupervisor", civilId: applicant.CivilId);
        var supervisor = await app.NewStaffAsync("AdmissionSupervisor");

        var state = await TestApp.SubmitCompleteAsync(applicant.Client);
        var id = (int)state["submitted"]!["applicationId"]!;
        var reference = (string)state["submitted"]!["ref"]!;
        var routedTo = (int)(await supervisor.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["officer"]!["staffUserId"]!;
        Assert.DoesNotContain(routedTo, new[] { self.Id, sameEmail.Id });
        await Http.ExpectAsync(await self.Client.GetAsync($"/api/applications/{id}/workflow"), HttpStatusCode.NotFound);
        await EnsureOfficerAsync(supervisor, id, officer);

        // A supervisor who is the applicant cannot see it, in lists or directly.
        await Http.ExpectAsync(await supervisorSelf.Client.GetAsync($"/api/applications/{id}/workflow"), HttpStatusCode.NotFound);
        await Http.ExpectAsync(await supervisorSelf.Client.GetAsync($"/api/admin/applications/{id}"), HttpStatusCode.NotFound);
        Assert.Empty((await supervisorSelf.Client.GetJsonAsync($"/api/admissions/applications?q={Uri.EscapeDataString(reference)}")).Ids());
        Assert.Empty((await supervisorSelf.Client.GetJsonAsync($"/api/admin/applications?q={Uri.EscapeDataString(reference)}"))["items"]!.AsArray());

        // Nor can the application be handed to them.
        foreach (var conflicted in new[] { self, sameEmail })
        {
            var res = await supervisor.Client.PostAsync($"/api/applications/{id}/reassign", new { staffUserId = conflicted.Id, reason = "x" }, HttpStatusCode.Forbidden);
            Assert.Equal("conflictOfInterest", (string?)res!["error"]);
        }

        // A declared conflict (a relative, say) works the same way, for reviewers too.
        await officer.VerifyAsync(id);
        var head = await app.NewStaffAsync("DepartmentHead", department: "cse");
        var reviewer = await app.NewStaffAsync("AcademicReviewer");
        var admin = await app.NewStaffAsync("SystemAdministrator");
        await admin.Client.PostAsync("/api/admin/conflicts", new { staffUserId = reviewer.Id, applicationReference = reference }, HttpStatusCode.BadRequest);
        var conflict = await admin.Client.PostOkAsync("/api/admin/conflicts", new { staffUserId = reviewer.Id, applicationReference = reference, reason = "Cousin of the applicant." });
        await admin.Client.PostAsync("/api/admin/conflicts", new { staffUserId = reviewer.Id, applicationReference = reference, reason = "again" }, HttpStatusCode.Conflict);
        var listed = (await admin.Client.GetJsonAsync("/api/admin/conflicts")).AsArray();
        Assert.Contains(listed, c => (int)c!["id"]! == (int)conflict["id"]! && c["references"]!.AsArray().Any(r => (string?)r == reference));

        async Task<List<int>> PickableAsync() => (await head.Client.GetJsonAsync($"/api/applications/{id}/eligible-staff?role=AcademicReviewer"))["items"]!
            .AsArray().Select(x => (int)x!["staffUserId"]!).ToList();
        Assert.DoesNotContain(reviewer.Id, await PickableAsync());
        await Http.ExpectAsync(await officer.Client.GetAsync($"/api/applications/{id}/eligible-staff?role=AdmissionOfficer"), HttpStatusCode.Forbidden);
        var officers = (await supervisor.Client.GetJsonAsync($"/api/applications/{id}/eligible-staff?role=AdmissionOfficer"))["items"]!.AsArray().Select(x => (int)x!["staffUserId"]!).ToList();
        Assert.Contains(officer.Id, officers);
        Assert.DoesNotContain(self.Id, officers);
        Assert.DoesNotContain(sameEmail.Id, officers);
        var blocked = await head.Client.PostAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { reviewer.Id } }, HttpStatusCode.Forbidden);
        Assert.Equal("conflictOfInterest", (string?)blocked!["error"]);
        await Http.ExpectAsync(await reviewer.Client.GetAsync($"/api/applications/{id}/workflow"), HttpStatusCode.NotFound);

        // Removing the declaration lifts the block; it is audited both ways.
        await Http.ExpectAsync(await admin.Client.DeleteAsync($"/api/admin/conflicts/{(int)conflict["id"]!}"), HttpStatusCode.NoContent);
        Assert.Contains(reviewer.Id, await PickableAsync());
        await head.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { reviewer.Id } });
        await reviewer.Client.GetJsonAsync($"/api/applications/{id}/workflow");
        var audit = (await admin.Client.GetJsonAsync($"/api/admin/audit-logs?entityType=StaffUser&entityId={reviewer.Id}"))["items"]!.AsArray().Select(a => (string?)a!["action"]).ToList();
        Assert.Contains("conflict.added", audit);
        Assert.Contains("conflict.removed", audit);

        // Only those who manage users (or supervisors) may declare conflicts.
        await Http.ExpectAsync(await officer.Client.GetAsync("/api/admin/conflicts"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_conflicted_staff_member_cannot_sit_on_the_interview_panel()
    {
        var applicant = await app.NewApplicantAsync();
        var officer = await app.NewStaffAsync("AdmissionOfficer");
        var interviewer = await app.NewStaffAsync("Interviewer", civilId: applicant.CivilId);
        var head = await app.NewStaffAsync("DepartmentHead", department: "cse");
        var reviewer = await app.NewStaffAsync("AcademicReviewer");

        var state = await TestApp.SubmitCompleteAsync(applicant.Client);
        var id = (int)state["submitted"]!["applicationId"]!;
        await EnsureOfficerAsync(await app.NewStaffAsync("AdmissionSupervisor"), id, officer);
        await officer.VerifyAsync(id);
        await head.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { reviewer.Id } });
        await reviewer.Client.PostOkAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(8, 8, 8, "RecommendAcceptance"));
        await head.Client.PostOkAsync($"/api/applications/{id}/department-recommendation", new { recommendation = "RecommendInterview", comments = "Meet first." });

        var res = await head.Client.PostAsync($"/api/applications/{id}/interviews", new
        {
            startsAt = app.Clock.Now.AddDays(3), durationMinutes = 30, mode = "Online", meetingUrl = "https://meet.example.com/x", interviewerIds = new[] { interviewer.Id },
        }, HttpStatusCode.Forbidden);
        Assert.Equal("conflictOfInterest", (string?)res!["error"]);
    }
}
