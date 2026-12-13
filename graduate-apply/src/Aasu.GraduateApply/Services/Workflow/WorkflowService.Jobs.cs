using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>What one run of the scheduled jobs did.</summary>
public sealed record JobRun(int OffersExpired, int OfferReminders, int CorrectionReminders, int CorrectionsExpired,
    int ConditionReminders, int ConditionsExpired, int OverdueAlerts, int IdempotencyRecordsRemoved);

/// <summary>
/// Time-based work: expiring offers, conditions and correction requests, and reminders and overdue alerts.
/// Each application is handled on its own and saved on its own, so one failure (or a concurrent change, which
/// is simply retried on the next run) never holds up the rest. Every job is safe to run again.
/// </summary>
public sealed partial class WorkflowService
{
    public async Task<JobRun> RunScheduledJobsAsync(CancellationToken ct)
    {
        var run = new JobRun(
            await ForEachAsync(await DueOffersAsync(ct), ExpireOfferAsync, ct),
            await ForEachAsync(await OffersToRemindAsync(ct), RemindOfferAsync, ct),
            await ForEachAsync(await CorrectionsToRemindAsync(ct), RemindCorrectionAsync, ct),
            await ForEachAsync(await DueCorrectionsAsync(ct), ExpireCorrectionAsync, ct),
            await ForEachAsync(await ConditionsToRemindAsync(ct), RemindConditionAsync, ct),
            await ForEachAsync(await DueConditionsAsync(ct), ExpireConditionAsync, ct),
            await ForEachAsync(await OverdueCandidatesAsync(ct), AlertOverdueAsync, ct),
            await db.IdempotencyRecords.Where(r => r.CreatedAt < clock.UtcNow.AddDays(-2)).ExecuteDeleteAsync(ct));
        return run;
    }

    private async Task<int> ForEachAsync(List<int> ids, Func<int, CancellationToken, Task<bool>> job, CancellationToken ct)
    {
        var done = 0;
        foreach (var id in ids)
        {
            try
            {
                if (await job(id, ct)) done++;
            }
            catch (Exception ex) when (ex is WorkflowException or DbUpdateException)
            {
                log.LogInformation("Scheduled job skipped item {Id} ({Error}); it is retried on the next run.", id, ex is WorkflowException w ? w.Code : ex.GetType().Name);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return done;
    }

    /* ---------- offers ---------- */

    private Task<List<int>> DueOffersAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return db.Offers.Where(o => o.Status == OfferStatus.Pending && o.ExpiresAt <= now).Select(o => o.ApplicationId).Distinct().ToListAsync(ct);
    }

    /// <summary>The applicant did not answer in time: the offer expires and the seat is free again.</summary>
    private async Task<bool> ExpireOfferAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        var offer = ctx.PendingOffer;
        if (offer is null || offer.ExpiresAt > clock.UtcNow) return false;
        offer.Status = OfferStatus.Expired;
        offer.RespondedAt = clock.UtcNow;
        if (ctx.App.Status is S.Accepted or S.ConditionallyAccepted)
        {
            Move(ctx, S.OfferExpired, Actor.System, "offerExpired");
            await notify.ApplicantAsync(NotificationEvents.OfferExpired, ctx.App, ct: ct);
            await SeatFreedAsync(ctx, ct);
        }
        await SaveAsync(ct);
        return true;
    }

    private Task<List<int>> OffersToRemindAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var horizon = now.AddDays(30);
        return db.Offers.Where(o => o.Status == OfferStatus.Pending && o.ReminderSentAt == null && o.ExpiresAt > now && o.ExpiresAt <= horizon)
            .Select(o => o.ApplicationId).Distinct().ToListAsync(ct);
    }

    private async Task<bool> RemindOfferAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        if (ctx.PendingOffer is not { ReminderSentAt: null } offer) return false;
        if (offer.ExpiresAt - clock.UtcNow > TimeSpan.FromDays(ctx.Settings.ReminderDaysBefore)) return false;
        offer.ReminderSentAt = clock.UtcNow;
        await notify.ApplicantAsync(NotificationEvents.OfferReminder, ctx.App, new() { ["deadline"] = notify.Date(offer.ExpiresAt) }, ct, $"offer:{offer.Id}");
        await SaveAsync(ct);
        return true;
    }

    /* ---------- corrections ---------- */

    private Task<List<int>> CorrectionsToRemindAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return db.Corrections.Where(c => c.Status == CorrectionStatus.Open && c.ReminderSentAt == null && c.Deadline > now)
            .Select(c => c.ApplicationId).Distinct().ToListAsync(ct);
    }

    private async Task<bool> RemindCorrectionAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        if (ctx.Correction is not { Status: CorrectionStatus.Open, ReminderSentAt: null } c) return false;
        if (c.Deadline - clock.UtcNow > TimeSpan.FromDays(ctx.Settings.ReminderDaysBefore)) return false;
        c.ReminderSentAt = clock.UtcNow;
        await notify.ApplicantAsync(NotificationEvents.CorrectionReminder, ctx.App, new() { ["deadline"] = notify.Date(c.Deadline) }, ct, $"correction:{c.Id}");
        await SaveAsync(ct);
        return true;
    }

    private Task<List<int>> DueCorrectionsAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return db.Corrections.Where(c => c.Status == CorrectionStatus.Open && c.Deadline <= now).Select(c => c.ApplicationId).Distinct().ToListAsync(ct);
    }

    /// <summary>
    /// The deadline passed without an answer. The request is marked expired and the officer (or, without one, the
    /// supervisors) is told; the application stays where it is so a person decides what happens next (a new
    /// request, verification as it is, or a return with a justification).
    /// </summary>
    private async Task<bool> ExpireCorrectionAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        if (ctx.Correction is not { Status: CorrectionStatus.Open } c || c.Deadline > clock.UtcNow) return false;
        c.Status = CorrectionStatus.Expired;
        c.ClosedAt = clock.UtcNow;
        Record(ctx.App, "correctionExpired", Actor.System, visibility: EventVisibility.Applicant,
            publicNote: "The deadline for the requested corrections has passed.", data: new { correctionId = c.Id });
        if (ctx.Officer is { } officer) await notify.StaffAsync(NotificationEvents.CorrectionExpired, ctx.App, [officer.StaffUserId], ct: ct, key: $"correction:{c.Id}");
        else await notify.RoleAsync(NotificationEvents.CorrectionExpired, ctx.App, Roles.AdmissionSupervisor, ct: ct, key: $"correction:{c.Id}");
        await SaveAsync(ct);
        return true;
    }

    /* ---------- conditions ---------- */

    private Task<List<int>> ConditionsToRemindAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return db.Conditions.Where(c => (c.Status == ConditionStatus.Pending || c.Status == ConditionStatus.Rejected)
                && c.ReminderSentAt == null && c.Deadline != null && c.Deadline > now)
            .Select(c => c.ApplicationId).Distinct().ToListAsync(ct);
    }

    private async Task<bool> RemindConditionAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        var window = TimeSpan.FromDays(ctx.Settings.ReminderDaysBefore);
        var due = ctx.App.Conditions.Where(c => c.Status is ConditionStatus.Pending or ConditionStatus.Rejected
            && c.ReminderSentAt is null && c.Deadline is { } d && d > clock.UtcNow && d - clock.UtcNow <= window).ToList();
        if (due.Count == 0) return false;
        foreach (var c in due)
        {
            c.ReminderSentAt = clock.UtcNow;
            await notify.ApplicantAsync(NotificationEvents.ConditionDeadline, ctx.App,
                new() { ["deadline"] = notify.Date(c.Deadline!.Value), ["message"] = c.Title }, ct, $"condition:{c.Id}");
        }
        await SaveAsync(ct);
        return true;
    }

    private Task<List<int>> DueConditionsAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return db.Conditions.Where(c => (c.Status == ConditionStatus.Pending || c.Status == ConditionStatus.Rejected) && c.Deadline != null && c.Deadline <= now)
            .Select(c => c.ApplicationId).Distinct().ToListAsync(ct);
    }

    /// <summary>
    /// A condition not met by its deadline expires (evidence already sent and waiting for review is left alone).
    /// The committee and the registrar are told; an expired mandatory condition keeps the admission conditional
    /// until the committee reconsiders it, and blocks enrollment.
    /// </summary>
    private async Task<bool> ExpireConditionAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        var due = ctx.App.Conditions.Where(c => c.Status is ConditionStatus.Pending or ConditionStatus.Rejected && c.Deadline <= clock.UtcNow).ToList();
        if (due.Count == 0) return false;
        foreach (var c in due)
        {
            c.Status = ConditionStatus.Expired;
            Record(ctx.App, "conditionExpired", Actor.System, publicNote: c.Title, visibility: EventVisibility.Applicant, data: new { conditionId = c.Id });
        }
        var key = $"conditions:{string.Join(',', due.Select(c => c.Id))}";
        await notify.RoleAsync(NotificationEvents.ConditionDeadline, ctx.App, Roles.AdmissionsCommittee, ct: ct, key: key);
        await notify.RoleAsync(NotificationEvents.ConditionDeadline, ctx.App, Roles.Registrar, ct: ct, key: key);
        await SaveAsync(ct);
        return true;
    }

    /* ---------- overdue work ---------- */

    private static readonly S[] Watched =
        [S.Submitted, S.UnderVerification, S.Resubmitted, S.Verified, S.AcademicReview, S.InterviewCompleted, S.DepartmentReview, S.CommitteeReview];

    private Task<List<int>> OverdueCandidatesAsync(CancellationToken ct)
    {
        var watched = Watched.ToList();
        var earliest = clock.UtcNow.AddDays(-1);   // the shortest review deadline is one day
        return db.Applications.Where(a => watched.Contains(a.Status) && a.StatusChangedAt != null && a.StatusChangedAt < earliest)
            .Select(a => a.Id).ToListAsync(ct);
    }

    /// <summary>
    /// One alert per stage: when an application has waited longer than the review deadline, whoever holds it
    /// (the officer, pending reviewers, the department head or the committee) and the supervisors are told once.
    /// </summary>
    private async Task<bool> AlertOverdueAsync(int appId, CancellationToken ct)
    {
        var ctx = await LoadAsync(appId, ct);
        var app = ctx.App;
        if (!Watched.Contains(app.Status) || app.StatusChangedAt is not { } since) return false;
        if (clock.UtcNow - since <= TimeSpan.FromDays(ctx.Settings.ReviewDeadlineDays)) return false;
        var key = $"overdue:{app.Status}:{since.Ticks}";
        if (await db.Notifications.AnyAsync(n => n.ApplicationId == appId && n.Event == NotificationEvents.ReviewOverdue && n.DedupKey.Contains(key), ct)) return false;
        var values = new Dictionary<string, string> { ["date"] = notify.Date(since) };
        switch (app.Status)
        {
            case S.Submitted or S.UnderVerification or S.Resubmitted when ctx.Officer is { } officer:
                await notify.StaffAsync(NotificationEvents.ReviewOverdue, app, [officer.StaffUserId], values, ct, key);
                break;
            case S.AcademicReview:
                await notify.StaffAsync(NotificationEvents.ReviewOverdue, app, ctx.Reviewers.Where(r => r.CompletedAt is null).Select(r => r.StaffUserId), values, ct, key);
                await notify.RoleAsync(NotificationEvents.ReviewOverdue, app, Roles.DepartmentHead, values, ct, key);
                break;
            case S.Verified or S.InterviewCompleted or S.DepartmentReview:
                await notify.RoleAsync(NotificationEvents.ReviewOverdue, app, Roles.DepartmentHead, values, ct, key);
                break;
            case S.CommitteeReview:
                await notify.RoleAsync(NotificationEvents.ReviewOverdue, app, Roles.AdmissionsCommittee, values, ct, key);
                break;
        }
        await notify.RoleAsync(NotificationEvents.ReviewOverdue, app, Roles.AdmissionSupervisor, values, ct, key);
        await SaveAsync(ct);
        return true;
    }
}

/// <summary>
/// Runs the scheduled jobs and sends queued emails every minute (Workflow:JobIntervalSeconds). Off when
/// Workflow:BackgroundJobs is false, as in the automated tests, which run the jobs directly.
/// </summary>
public sealed class WorkflowBackgroundService(IServiceScopeFactory scopes, IConfiguration config, ILogger<WorkflowBackgroundService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Workflow:JobIntervalSeconds", 60), 5, 3600));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var run = await scope.ServiceProvider.GetRequiredService<WorkflowService>().RunScheduledJobsAsync(stoppingToken);
                var sent = await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>().DispatchAsync(ct: stoppingToken);
                if (sent > 0 || run.OffersExpired + run.CorrectionsExpired + run.ConditionsExpired > 0)
                    log.LogInformation("Workflow jobs: {Run}; {Sent} notifications processed.", run, sent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Workflow jobs failed; they run again at the next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
