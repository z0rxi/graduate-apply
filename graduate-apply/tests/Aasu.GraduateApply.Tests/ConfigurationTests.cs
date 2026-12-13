using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Aasu.GraduateApply.Tests;

/// <summary>Configuration (§15), cycles and intakes, and the dashboard (§14) with its permission checks.</summary>
public sealed class ConfigurationTests(TestApp app) : IClassFixture<TestApp>
{
    private static async Task<int?> VersionOfAsync(TestStaff viewer, int id) =>
        (int?)(await viewer.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["workflowVersionId"];

    [Fact]
    public async Task Changing_the_workflow_makes_a_new_version_and_submitted_applications_keep_theirs()
    {
        var t = await app.TeamAsync();
        var admin = t.SysAdmin.Client;
        var def = (await admin.GetJsonAsync("/api/workflows")).AsArray().Single(w => w!["program"] is null)!;
        var defId = (int)def["id"]!;
        var v1 = (int)def["currentVersion"]!["id"]!;
        var (_, first, _) = await app.SubmittedAsync();
        Assert.Equal(v1, await VersionOfAsync(t.Supervisor, first));

        // Invalid settings are refused and nothing is saved.
        var settings = def["currentVersion"]!["settings"]!.DeepClone().AsObject();
        var bad = settings.DeepClone().AsObject();
        bad["minimumReviewers"] = 50;
        bad["reminderDaysBefore"] = 30;
        var refused = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/workflows/{defId}", new { settings = bad }), HttpStatusCode.BadRequest);
        Assert.Equal("range", (string?)refused!["errors"]!["settings.minimumReviewers"]);
        Assert.Equal("range", (string?)refused["errors"]!["settings.reminderDaysBefore"]);
        var check = await admin.PostOkAsync("/api/workflows/validate", new { settings = bad });
        Assert.False((bool)check["valid"]!);
        Assert.Equal(1, (int)(await admin.GetJsonAsync($"/api/workflows/{defId}"))["currentVersion"]!["number"]!);

        settings["offerExpiryDays"] = 30;
        var updated = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/workflows/{defId}", new { settings, note = "Longer offers." }), HttpStatusCode.OK);
        var v2 = (int)updated!["currentVersion"]!["id"]!;
        Assert.Equal(2, (int)updated["currentVersion"]!["number"]!);
        Assert.Equal(30, (int)updated["currentVersion"]!["settings"]!["offerExpiryDays"]!);

        var (_, second, _) = await app.SubmittedAsync();
        Assert.Equal(v2, await VersionOfAsync(t.Supervisor, second));
        Assert.Equal(v1, await VersionOfAsync(t.Supervisor, first));   // unchanged until migrated on purpose
        var versions = (await admin.GetJsonAsync($"/api/workflows/{defId}"))["versions"]!.AsArray();
        Assert.True((int)versions.Single(v => (int)v!["id"]! == v1)!["applications"]! >= 1);

        // Moving an application to the new version is deliberate and recorded.
        var noWhy = await admin.PostAsync($"/api/workflows/{defId}/migrate", new { applicationIds = new[] { first } }, HttpStatusCode.BadRequest);
        Assert.Equal("required", (string?)noWhy!["errors"]!["reason"]);
        var moved = await admin.PostOkAsync($"/api/workflows/{defId}/migrate", new { applicationIds = new[] { first }, reason = "Apply the new offer period." });
        Assert.Equal([first], moved["migrated"]!.AsArray().Select(x => (int)x!).ToList());
        Assert.Equal(v2, await VersionOfAsync(t.Supervisor, first));
        var events = (await t.Supervisor.Client.GetJsonAsync($"/api/applications/{first}/audit-history"))["events"]!.AsArray();
        Assert.Contains(events, e => (string?)e!["action"] == "workflowMigrated" && (string?)e["reason"] == "Apply the new offer period.");

        // Only system administrators change workflows; they still make no admission decisions.
        await Http.ExpectAsync(await t.Supervisor.Client.GetAsync("/api/workflows"), HttpStatusCode.Forbidden);
        await Http.ExpectAsync(await t.Committee.Client.PutAsJsonAsync($"/api/workflows/{defId}", new { settings }), HttpStatusCode.Forbidden);
        await admin.PostAsync($"/api/applications/{second}/decision", new { outcome = "Accepted", internalJustification = "x" }, HttpStatusCode.NotFound);
        var defaults = await admin.GetJsonAsync("/api/workflows/defaults");
        Assert.Contains(defaults["transitions"]!.AsArray(), x => (string?)x!["from"] == "CommitteeReview" && (string?)x["to"] == "Accepted");
        Assert.Equal(21, defaults["statuses"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_program_can_have_its_own_workflow_that_requires_an_interview()
    {
        var t = await app.TeamAsync();
        var created = await Http.ExpectAsync(await t.SysAdmin.Client.PostAsJsonAsync("/api/workflows", new
        {
            name = "Data science, interview required", program = "dsai", settings = new { interviewPolicy = "Required" }, note = "Panel interview for every candidate.",
        }), HttpStatusCode.Created);
        Assert.Equal("Required", (string?)created!["currentVersion"]!["settings"]!["interviewPolicy"]);
        var duplicate = await Http.ExpectAsync(await t.SysAdmin.Client.PostAsJsonAsync("/api/workflows", new { name = "Again", program = "dsai" }), HttpStatusCode.BadRequest);
        Assert.Equal("exists", (string?)duplicate!["errors"]!["program"]);

        var (_, id, _) = await app.SubmittedAsync(program: "dsai");
        var (_, other, _) = await app.SubmittedAsync(program: "cyber");
        Assert.Equal("Required", (string?)(await t.Supervisor.Client.GetJsonAsync($"/api/applications/{id}/workflow"))["settings"]!["interviewPolicy"]);
        Assert.Equal("Optional", (string?)(await t.Supervisor.Client.GetJsonAsync($"/api/applications/{other}/workflow"))["settings"]!["interviewPolicy"]);

        await t.Officer.VerifyAsync(id);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } });
        await t.Reviewer1.Client.PostOkAsync($"/api/applications/{id}/evaluations", Wf.Evaluation(9, 9, 9, "RecommendAcceptance"));
        Assert.Equal("InterviewRequired", await t.DeptHead.Client.StatusAsync(id));

        // The interview cannot be skipped: the way round it that the optional policy allows is closed here.
        var skip = await t.DeptHead.Client.PostAsync($"/api/applications/{id}/return", new { toStatus = "DepartmentReview", reason = "Skip it." }, HttpStatusCode.Conflict);
        Assert.Equal("noReturnAvailable", (string?)skip!["error"]);
        await t.DeptHead.Client.PostAsync($"/api/applications/{id}/forward-to-committee", null, HttpStatusCode.Conflict);
        var actions = await t.DeptHead.Client.GetJsonAsync($"/api/applications/{id}/available-actions");
        var available = actions["availableActions"]!.AsArray().Select(x => (string?)x!["action"]).ToList();
        Assert.Contains("scheduleInterview", available);
        Assert.DoesNotContain("forwardToCommittee", available);
        Assert.DoesNotContain("return", available);

        // Under the default (optional) policy the department head may decide no interview is needed after all.
        await t.Officer.VerifyAsync(other);
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{other}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id } });
        await t.Reviewer1.Client.PostOkAsync($"/api/applications/{other}/evaluations", Wf.Evaluation(9, 9, 9, "RecommendAcceptance"));
        Assert.Equal("DepartmentReview", await t.DeptHead.Client.StatusAsync(other));
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{other}/department-recommendation", new { recommendation = "RecommendInterview", comments = "Meet first." });
        Assert.Equal("InterviewRequired", await t.DeptHead.Client.StatusAsync(other));
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{other}/return", new { toStatus = "DepartmentReview", reason = "The file is clear enough." });
        Assert.Equal("DepartmentReview", await t.DeptHead.Client.StatusAsync(other));
    }

    [Fact]
    public async Task Closed_programs_and_cycles_take_no_submissions()
    {
        var t = await app.TeamAsync();
        var admin = t.SysAdmin.Client;
        var cycle = (await admin.GetJsonAsync("/api/admin/cycles")).AsArray().Single(c => (string?)c!["status"] == "Open")!;
        var cycleId = (int)cycle["id"]!;
        var energy = (await admin.GetJsonAsync($"/api/admin/intakes?cycle={cycleId}")).AsArray().Single(i => (string?)i!["program"] == "energy")!;
        var intakeId = (int)energy["id"]!;

        await Http.ExpectAsync(await t.Supervisor.Client.GetAsync("/api/admin/cycles"), HttpStatusCode.Forbidden);
        var range = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/intakes/{intakeId}", new { capacity = -1 }), HttpStatusCode.BadRequest);
        Assert.Equal("range", (string?)range!["errors"]!["capacity"]);

        await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/intakes/{intakeId}", new { isOpen = false }), HttpStatusCode.OK);
        try
        {
            var closed = await Http.ExpectAsync(await app.TrySubmitAsync("energy"), HttpStatusCode.BadRequest);
            Assert.Equal("programClosed", (string?)closed!["error"]);
        }
        finally
        {
            await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/intakes/{intakeId}", new { isOpen = true }), HttpStatusCode.OK);
        }

        // Another open cycle at the same time is refused; closing this one stops submissions.
        var next = await Http.ExpectAsync(await admin.PostAsJsonAsync("/api/admin/cycles", new
        {
            name = "2028-2029", academicYear = "2028/2029", semester = "Fall", deadline = "2028-03-07", languageTestMinDate = "2026-03-07", referencePrefix = "AASU-PG-2028-",
        }), HttpStatusCode.Created);
        var anotherOpen = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/cycles/{(int)next!["id"]!}", new { status = "Open" }), HttpStatusCode.BadRequest);
        Assert.Equal("anotherOpen", (string?)anotherOpen!["errors"]!["status"]);
        var prefixInUse = await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/cycles/{cycleId}", new { referencePrefix = "AASU-X-" }), HttpStatusCode.BadRequest);
        Assert.Equal("inUse", (string?)prefixInUse!["errors"]!["referencePrefix"]);

        await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/cycles/{cycleId}", new { status = "Closed" }), HttpStatusCode.OK);
        try
        {
            var late = await Http.ExpectAsync(await app.TrySubmitAsync("cyber"), HttpStatusCode.BadRequest);
            Assert.Equal("deadlinePassed", (string?)late!["error"]);
        }
        finally
        {
            await Http.ExpectAsync(await admin.PutAsJsonAsync($"/api/admin/cycles/{cycleId}", new { status = "Open" }), HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Dashboards_and_civil_id_search_follow_each_role()
    {
        var t = await app.TeamAsync();
        // An email without the Civil ID in it, so only the Civil ID itself could match.
        var a = await app.NewApplicantAsync(email: $"dash{Guid.NewGuid():N}@example.com");
        var submitted = (await TestApp.SubmitCompleteAsync(a.Client))["submitted"]!;
        var (id, reference) = ((int)submitted["applicationId"]!, (string)submitted["ref"]!);

        // Those allowed to see Civil IDs find an application by one, and see it in the list.
        var found = await t.Supervisor.Client.GetJsonAsync($"/api/admissions/applications?q={a.CivilId}");
        Assert.Equal([id], found.Ids());
        Assert.Equal(a.CivilId, (string?)found["items"]![0]!["civilId"]);
        Assert.Equal("Submitted", (string?)found["items"]![0]!["status"]);

        // The department head sees the department's applications, without Civil IDs, and cannot search by one.
        var seen = await t.DeptHead.Client.GetJsonAsync($"/api/admissions/applications?q={Uri.EscapeDataString(reference)}");
        Assert.Equal([id], seen.Ids());
        Assert.Null((string?)seen["items"]![0]!["civilId"]);
        Assert.Empty((await t.DeptHead.Client.GetJsonAsync($"/api/admissions/applications?q={a.CivilId}")).Ids());
        // Part of a Civil ID matches nothing, for anyone: the number is not in the search text.
        Assert.DoesNotContain(id, (await t.Supervisor.Client.GetJsonAsync($"/api/admissions/applications?q={a.CivilId[..10]}&pageSize=100")).Ids());

        // Status filters accept workflow statuses and groups.
        Assert.Contains(id, (await t.Supervisor.Client.GetJsonAsync("/api/admissions/applications?status=Submitted&pageSize=100")).Ids());
        Assert.DoesNotContain(id, (await t.Supervisor.Client.GetJsonAsync("/api/admissions/applications?status=CommitteeReview&pageSize=100")).Ids());

        var stats = await t.Supervisor.Client.GetJsonAsync("/api/dashboard/statistics");
        Assert.True((int)stats["statuses"]!["Submitted"]! >= 1);
        Assert.NotNull(stats["groups"]);
        Assert.NotEmpty(stats["seats"]!.AsArray());
        var workloads = (await t.Supervisor.Client.GetJsonAsync("/api/dashboard/workloads"))["items"]!.AsArray();
        Assert.Contains(workloads, w => (int)w!["staffUserId"]! == t.Officer.Id && (int)w["openApplications"]! >= 1);

        // Officers, reviewers and interviewers have no dashboard; the registrar sees only decided applications.
        foreach (var s in new[] { t.Officer, t.Reviewer1, t.Interviewer })
            await Http.ExpectAsync(await s.Client.GetAsync("/api/dashboard/statistics"), HttpStatusCode.Forbidden);
        Assert.DoesNotContain(id, (await t.Registrar.Client.GetJsonAsync("/api/admissions/applications?pageSize=100")).Ids());
        Assert.Empty((await t.Reviewer1.Client.GetJsonAsync("/api/admissions/applications?pageSize=100")).Ids().Where(x => x == id));
    }
}
