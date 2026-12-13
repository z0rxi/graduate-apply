using System.Net;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Tests;

/// <summary>
/// Time-based work (§9, §10, §13): reminders, expiry and overdue alerts, run the way the background service runs
/// them, and email delivery that fails and is retried without touching the application.
/// The tests move the shared clock forward, so each signs its staff in again first.
/// </summary>
public sealed class WorkflowJobTests(TestApp app) : IClassFixture<TestApp>
{
    private async Task<Team> TeamAsync()
    {
        var t = await app.TeamAsync();
        await t.RefreshAsync();
        return t;
    }

    private static TimeSpan Days(double d) => TimeSpan.FromDays(d);

    [Fact]
    public async Task An_unanswered_offer_is_reminded_once_then_expires()
    {
        var t = await TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.ToCommitteeAsync(id);
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new { outcome = "Accepted", internalJustification = "Strong file." });
        var offer = await a.Client.GetJsonAsync($"/api/applications/{id}/offer");
        Assert.Equal(app.Clock.Now.AddDays(14).UtcDateTime, (DateTime)offer["offer"]!["expiresAt"]!, TimeSpan.FromMinutes(1));

        app.Clock.Advance(Days(11));   // three days left: too early for the reminder
        await app.RunJobsAsync();
        Assert.Equal(0, await app.NotificationsAsync(id, "offerReminder", NotificationChannel.Email));

        app.Clock.Advance(Days(1.5));
        var run = await app.RunJobsAsync();
        Assert.True(run.OfferReminders >= 1);
        await app.RunJobsAsync();
        Assert.Equal(1, await app.NotificationsAsync(id, "offerReminder", NotificationChannel.Email));

        app.Clock.Advance(Days(2));
        run = await app.RunJobsAsync();
        Assert.True(run.OffersExpired >= 1);
        await t.RefreshAsync();
        Assert.Equal("OfferExpired", await t.Committee.Client.StatusAsync(id));
        Assert.Equal(1, await app.NotificationsAsync(id, "offerExpired", NotificationChannel.Email));

        var applicant = await app.SignInAsync(a);
        var late = await applicant.PostAsync($"/api/applications/{id}/offer/accept", null, HttpStatusCode.Conflict);
        Assert.Equal("invalidStatus", (string?)late!["error"]);
        Assert.Equal("Expired", (string?)(await applicant.GetJsonAsync($"/api/applications/{id}/offer"))["offer"]!["status"]);
        var timeline = (await applicant.GetJsonAsync($"/api/applications/{id}/timeline")).AsArray();
        Assert.Equal("OfferExpired", (string?)timeline[^1]!["toStatus"]);

        // Running again changes nothing.
        run = await app.RunJobsAsync();
        Assert.Equal(1, await app.NotificationsAsync(id, "offerExpired", NotificationChannel.Email));
    }

    [Fact]
    public async Task An_unanswered_correction_request_is_reminded_then_expires_and_a_person_decides()
    {
        var t = await TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/start-verification");
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/request-corrections", new
        {
            instructions = "Please upload a clearer transcript.",
            items = new[] { new { kind = "Document", key = "transcript", instructions = "A clear scan of every page." } },
        });

        app.Clock.Advance(Days(5.5));
        var run = await app.RunJobsAsync();
        Assert.True(run.CorrectionReminders >= 1);
        Assert.Equal(1, await app.NotificationsAsync(id, "correctionReminder", NotificationChannel.Email));

        app.Clock.Advance(Days(2));
        run = await app.RunJobsAsync();
        Assert.True(run.CorrectionsExpired >= 1);
        await t.RefreshAsync();
        Assert.Equal("ActionRequired", await t.Officer.Client.StatusAsync(id));   // nothing is decided automatically
        Assert.Equal(1, await app.NotificationsAsync(id, "correctionExpired", staffUserId: t.Officer.Id));

        var applicant = await app.SignInAsync(a);
        var corrections = (await applicant.GetJsonAsync($"/api/applications/{id}/corrections")).AsArray();
        Assert.Equal("Expired", (string?)corrections[0]!["status"]);
        await applicant.PostAsync($"/api/applications/{id}/resubmit", null, HttpStatusCode.Conflict);
        await Http.ExpectAsync(await TestApp.Upload(applicant, "transcript"), HttpStatusCode.Conflict);

        await t.Officer.Client.PostAsync($"/api/applications/{id}/return", new { toStatus = "UnderVerification" }, HttpStatusCode.BadRequest);
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/return", new { toStatus = "UnderVerification", reason = "Verify with the documents on file." });
        Assert.Equal("UnderVerification", await t.Officer.Client.StatusAsync(id));
    }

    [Fact]
    public async Task Condition_deadlines_remind_expire_and_hold_enrollment_until_the_committee_acts()
    {
        var t = await TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        await t.Officer.VerifyAsync(id);
        await t.ToCommitteeAsync(id, "RecommendConditionalAcceptance");
        await t.Committee.Client.PostOkAsync($"/api/applications/{id}/decision", new
        {
            outcome = "ConditionallyAccepted", internalJustification = "Final transcript outstanding.",
            conditions = new[] { new { title = "Final official transcript", deadline = app.Clock.Now.AddDays(5), mandatory = true } },
        });
        await a.Client.PostOkAsync($"/api/applications/{id}/offer/accept");

        app.Clock.Advance(Days(3.5));
        var run = await app.RunJobsAsync();
        Assert.True(run.ConditionReminders >= 1);
        Assert.Equal(1, await app.NotificationsAsync(id, "conditionDeadline", NotificationChannel.Email, audience: NotificationAudience.Applicant));

        app.Clock.Advance(Days(2));
        run = await app.RunJobsAsync();
        Assert.True(run.ConditionsExpired >= 1);
        await t.RefreshAsync();
        var wf = await t.Registrar.Client.GetJsonAsync($"/api/applications/{id}/workflow");
        var condition = wf["conditions"]!.AsArray().Single()!;
        Assert.Equal("Expired", (string?)condition["status"]);
        Assert.Equal("ConditionallyAccepted", (string?)wf["status"]);
        Assert.Equal(1, await app.NotificationsAsync(id, "conditionDeadline", staffUserId: t.Committee.Id));
        Assert.Equal(1, await app.NotificationsAsync(id, "conditionDeadline", staffUserId: t.Registrar.Id));

        // The registrar cannot enroll a conditional admission; the committee decides what the missed deadline means.
        await t.Registrar.Client.PostAsync($"/api/applications/{id}/enroll", new { studentId = "S-27-0001" }, HttpStatusCode.Conflict);
        await t.Committee.Client.PostOkAsync($"/api/conditions/{(int)condition["id"]!}/waive", new { reason = "Transcript received by post; verified by phone." });
        Assert.Equal("OfferAccepted", await t.Registrar.Client.StatusAsync(id));
        await t.Registrar.Client.PostOkAsync($"/api/applications/{id}/enroll", new { studentId = "S-27-0001" });
        Assert.Equal("Enrolled", await t.Registrar.Client.StatusAsync(id));
    }

    [Fact]
    public async Task Overdue_work_alerts_the_holder_and_the_supervisors_once()
    {
        var t = await TeamAsync();
        var (_, id, _) = await app.SubmittedAsync();

        app.Clock.Advance(Days(6));
        await app.RunJobsAsync();
        Assert.Equal(0, await app.NotificationsAsync(id, "reviewOverdue", staffUserId: t.Officer.Id));

        app.Clock.Advance(Days(2));
        await app.RunJobsAsync();
        await app.RunJobsAsync();
        Assert.Equal(1, await app.NotificationsAsync(id, "reviewOverdue", staffUserId: t.Officer.Id));
        Assert.Equal(1, await app.NotificationsAsync(id, "reviewOverdue", staffUserId: t.Supervisor.Id));

        await t.RefreshAsync();
        var overdue = (await t.Supervisor.Client.GetJsonAsync("/api/dashboard/overdue"))["items"]!.AsArray();
        var item = overdue.First(i => (int)i!["applicationId"]! == id)!;
        Assert.Equal("stageOverdue", (string?)item["reason"]);
        Assert.Equal(t.Officer.Id, (int?)item["staffUserId"]);
        var inbox = (await t.Officer.Client.GetJsonAsync("/api/admin/inbox"))["items"]!.AsArray();
        Assert.Contains(inbox, n => (string?)n!["event"] == "reviewOverdue" && (int?)n["applicationId"] == id);

        // Moving on starts the clock again.
        await t.Officer.Client.PostOkAsync($"/api/applications/{id}/start-verification");
        Assert.DoesNotContain((await t.Supervisor.Client.GetJsonAsync("/api/dashboard/overdue"))["items"]!.AsArray(),
            i => (int)i!["applicationId"]! == id);
    }

    [Fact]
    public async Task A_failed_email_never_undoes_the_change_and_is_retried()
    {
        await TeamAsync();
        var (a, id, _) = await app.SubmittedAsync();
        app.Email.Fail = true;
        try
        {
            await app.DispatchAsync();
        }
        finally
        {
            app.Email.Fail = false;
        }

        var row = await app.DbAsync(db => db.Notifications.AsNoTracking()
            .FirstAsync(n => n.ApplicationId == id && n.Event == "submitted" && n.Channel == NotificationChannel.Email));
        Assert.Equal(NotificationStatus.Pending, row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("InvalidOperationException", row.LastError);   // the type only: messages can contain addresses
        Assert.Equal("Submitted", (string?)(await a.Client.GetJsonAsync($"/api/applications/{id}/status"))["status"]);

        var before = app.Email.CountFor(a.Email);
        await app.DispatchAsync();   // not due yet: it waits for the back-off
        Assert.Equal(before, app.Email.CountFor(a.Email));
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DispatchAsync();
        Assert.Equal(before + 1, app.Email.CountFor(a.Email));

        // After the last attempt it is marked failed; an administrator can send it again.
        var (b, other, _) = await app.SubmittedAsync();
        app.Email.Fail = true;
        try
        {
            for (var i = 0; i < 5; i++)
            {
                await app.DispatchAsync();
                app.Clock.Advance(TimeSpan.FromMinutes(61));
            }
        }
        finally
        {
            app.Email.Fail = false;
        }
        var failed = await app.DbAsync(db => db.Notifications.AsNoTracking()
            .FirstAsync(n => n.ApplicationId == other && n.Event == "submitted" && n.Channel == NotificationChannel.Email));
        Assert.Equal(NotificationStatus.Failed, failed.Status);

        var t = await TeamAsync();
        var list = (await t.SysAdmin.Client.GetJsonAsync("/api/admin/notification-deliveries?status=Failed"))["items"]!.AsArray();
        Assert.Contains(list, n => (int)n!["id"]! == failed.Id);
        await Http.ExpectAsync(await t.Officer.Client.PostAsync($"/api/admin/notification-deliveries/{failed.Id}/retry", null), HttpStatusCode.Forbidden);
        await Http.ExpectAsync(await t.SysAdmin.Client.PostAsync($"/api/admin/notification-deliveries/{failed.Id}/retry", null), HttpStatusCode.NoContent);
        before = app.Email.CountFor(b.Email);
        await app.DispatchAsync();
        Assert.Equal(before + 1, app.Email.CountFor(b.Email));
    }
}
