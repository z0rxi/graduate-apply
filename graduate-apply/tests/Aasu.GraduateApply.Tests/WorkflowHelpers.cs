using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aasu.GraduateApply.Tests;

/// <summary>A staff member made for a test: their signed-in client, id and user name.</summary>
public sealed class TestStaff(TestApp app, int id, string userName, HttpClient client)
{
    public int Id { get; } = id;
    public string UserName { get; } = userName;
    public HttpClient Client { get; private set; } = client;

    /// <summary>Signs in again (after the test clock jumps past the cookie lifetime).</summary>
    public async Task RefreshAsync() => Client = await app.StaffAsync(UserName, Wf.StaffPassword);
}

/// <summary>One person per workflow role, created once per test class (the class's TestApp).</summary>
public sealed record Team(TestStaff Officer, TestStaff Supervisor, TestStaff Reviewer1, TestStaff Reviewer2, TestStaff DeptHead,
    TestStaff Interviewer, TestStaff Committee, TestStaff Registrar, TestStaff SysAdmin)
{
    public IEnumerable<TestStaff> All => [Officer, Supervisor, Reviewer1, Reviewer2, DeptHead, Interviewer, Committee, Registrar, SysAdmin];

    public async Task RefreshAsync()
    {
        foreach (var s in All) await s.RefreshAsync();
    }
}

public static class Wf
{
    public const string StaffPassword = "Staff-Pass-2027";
    private static readonly ConcurrentDictionary<TestApp, Lazy<Task<Team>>> Teams = new();

    /// <summary>A new staff account holding one role (optionally limited to a department or program), signed in.</summary>
    public static async Task<TestStaff> NewStaffAsync(this TestApp app, string role, string? department = null, string? program = null,
        string? civilId = null, string? email = null)
    {
        var admin = await app.StaffAsync();
        var userName = $"{role.ToLowerInvariant()[..4]}{Guid.NewGuid().ToString("N")[..8]}";
        var created = await Http.ExpectAsync(await admin.PostAsJsonAsync("/api/admin/staff", new
        {
            userName, displayName = $"{role} {userName[4..]}", password = StaffPassword,
            grants = new[] { new { role, department, program } }, email = email ?? $"{userName}@staff.example.com", civilId,
        }), HttpStatusCode.OK);
        return new TestStaff(app, (int)created!["id"]!, userName, await app.StaffAsync(userName, StaffPassword));
    }

    /// <summary>The class's team: one officer (so every submission is assigned to them), two reviewers, a head of the cse department …</summary>
    public static Task<Team> TeamAsync(this TestApp app) => Teams.GetOrAdd(app, a => new Lazy<Task<Team>>(async () => new Team(
        await a.NewStaffAsync("AdmissionOfficer"),
        await a.NewStaffAsync("AdmissionSupervisor"),
        await a.NewStaffAsync("AcademicReviewer"),
        await a.NewStaffAsync("AcademicReviewer"),
        await a.NewStaffAsync("DepartmentHead", department: "cse"),
        await a.NewStaffAsync("Interviewer"),
        await a.NewStaffAsync("AdmissionsCommittee"),
        await a.NewStaffAsync("Registrar"),
        await a.NewStaffAsync("SystemAdministrator")))).Value;

    /// <summary>Submits a complete application and returns its id.</summary>
    public static async Task<(TestApplicant Applicant, int Id, string Reference)> SubmittedAsync(this TestApp app, string program = "cyber", string gpa = "3.50")
    {
        var a = await app.NewApplicantAsync("سارة", $"مسار{Guid.NewGuid().ToString("N")[..6]}");
        var state = await TestApp.SubmitCompleteAsync(a.Client, gpa: gpa, program: program);
        return (a, (int)state["submitted"]!["applicationId"]!, (string)state["submitted"]!["ref"]!);
    }

    public static async Task<JsonNode> PostOkAsync(this HttpClient client, string url, object? body = null) =>
        (await Http.ExpectAsync(await client.PostAsJsonAsync(url, body ?? new { }), HttpStatusCode.OK))!;

    public static async Task<JsonNode?> PostAsync(this HttpClient client, string url, object? body, HttpStatusCode expected) =>
        await Http.ExpectAsync(await client.PostAsJsonAsync(url, body ?? new { }), expected);

    public static async Task<string> StatusAsync(this HttpClient staff, int id) =>
        (string)(await staff.GetJsonAsync($"/api/applications/{id}/workflow"))["status"]!;

    /// <summary>Officer's part: start verification, approve every document, verify.</summary>
    public static async Task VerifyAsync(this TestStaff officer, int id)
    {
        await officer.Client.PostOkAsync($"/api/applications/{id}/start-verification");
        await officer.ApproveAllDocumentsAsync(id);
        await officer.Client.PostOkAsync($"/api/applications/{id}/verify", new { comment = "All in order." });
    }

    public static async Task ApproveAllDocumentsAsync(this TestStaff officer, int id)
    {
        var detail = await officer.Client.GetJsonAsync($"/api/applications/{id}/workflow");
        foreach (var d in detail["documents"]!.AsArray().Where(d => (bool)d!["isCurrent"]! && (string)d["status"]! != "Approved"))
            await officer.Client.PostOkAsync($"/api/documents/{(int)d!["id"]!}/approve");
    }

    /// <summary>From Verified to Committee Review: two evaluations, a department recommendation, forwarded.</summary>
    public static async Task ToCommitteeAsync(this Team t, int id, string recommendation = "RecommendAcceptance")
    {
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/assign-reviewers", new { reviewerIds = new[] { t.Reviewer1.Id, t.Reviewer2.Id } });
        await t.Reviewer1.Client.PostOkAsync($"/api/applications/{id}/evaluations", Evaluation(8, 7, 9, "RecommendAcceptance"));
        await t.Reviewer2.Client.PostOkAsync($"/api/applications/{id}/evaluations", Evaluation(7, 7, 8, "RecommendAcceptance"));
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/department-recommendation", new { recommendation, comments = "Strong candidate." });
        await t.DeptHead.Client.PostOkAsync($"/api/applications/{id}/forward-to-committee");
    }

    public static object Evaluation(double academic, double preparation, double potential, string recommendation, string? comments = "Internal reviewer note.") =>
        new { scores = new Dictionary<string, double> { ["academic"] = academic, ["preparation"] = preparation, ["potential"] = potential }, recommendation, comments };

    /// <summary>Runs the scheduled jobs and sends queued emails, as the background service would.</summary>
    public static async Task<JobRun> RunJobsAsync(this TestApp app)
    {
        using var scope = app.Services.CreateScope();
        var run = await scope.ServiceProvider.GetRequiredService<WorkflowService>().RunScheduledJobsAsync(CancellationToken.None);
        await app.DispatchAsync();
        return run;
    }

    /// <summary>Sends every email that is due, batch after batch, as the background service does over several ticks.</summary>
    public static async Task<int> DispatchAsync(this TestApp app)
    {
        var total = 0;
        while (true)
        {
            using var scope = app.Services.CreateScope();
            var n = await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchAsync();
            total += n;
            if (n < 50) return total;
        }
    }

    /// <summary>Signs the applicant in again on a new client (after the test clock jumps past the cookie lifetime).</summary>
    public static async Task<HttpClient> SignInAsync(this TestApp app, TestApplicant a)
    {
        var client = app.Browser();
        await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);
        return client;
    }

    /// <summary>Prepares a complete application for the program and tries to submit it; returns the response.</summary>
    public static async Task<HttpResponseMessage> TrySubmitAsync(this TestApp app, string program)
    {
        var a = await app.NewApplicantAsync();
        foreach (var key in new[] { "transcript", "gradCert", "passport", "langReport" })
            await Http.ExpectAsync(await TestApp.Upload(a.Client, key), HttpStatusCode.OK);
        await Http.ExpectAsync(await a.Client.PutAsJsonAsync("/api/application", TestApp.Draft(program: program)), HttpStatusCode.OK);
        return await a.Client.PostAsync("/api/application/submit", null);
    }

    /// <summary>Notifications stored for an application (both channels unless one is named).</summary>
    public static Task<int> NotificationsAsync(this TestApp app, int applicationId, string evt, NotificationChannel channel = NotificationChannel.InApp,
        int? staffUserId = null, NotificationAudience? audience = null) =>
        app.DbAsync(db => db.Notifications.CountAsync(n => n.ApplicationId == applicationId && n.Event == evt && n.Channel == channel
            && (staffUserId == null || n.StaffUserId == staffUserId) && (audience == null || n.Audience == audience)));

    public static List<int> Ids(this JsonNode list) => list["items"]!.AsArray().Select(x => (int)x!["id"]!).ToList();

    public static async Task<T> DbAsync<T>(this TestApp app, Func<AppDbContext, Task<T>> query)
    {
        using var scope = app.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
