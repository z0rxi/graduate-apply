using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

public sealed record InterviewInput(DateTimeOffset? StartsAt, int? DurationMinutes, string? TimeZone, string? Mode, string? Location,
    string? MeetingUrl, List<int>? InterviewerIds);

/// <summary>Optional interviews: scheduling, changes, confirmation, attendance and the panel's evaluations.</summary>
public sealed partial class WorkflowService
{
    public async Task<Interview> ScheduleInterviewAsync(int id, StaffActor s, InterviewInput input, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.ScheduleInterview, ct);
        var app = ctx.App;
        var e = new Dictionary<string, string>();
        var startsAt = input.StartsAt?.UtcDateTime;
        if (startsAt is null) e["startsAt"] = "required";
        else if (startsAt <= clock.UtcNow) e["startsAt"] = "past";
        var duration = input.DurationMinutes ?? 30;
        if (duration is < 10 or > 240) e["durationMinutes"] = "range";
        var zone = string.IsNullOrWhiteSpace(input.TimeZone) ? "Asia/Kuwait" : input.TimeZone.Trim();
        if (!ValidZone(zone)) e["timeZone"] = "invalid";
        var mode = Enum.TryParse<InterviewMode>(input.Mode, out var m) && Enum.IsDefined(m) && !int.TryParse(input.Mode, out _) ? m : (InterviewMode?)null;
        if (mode is null) e["mode"] = "choose";
        CheckPlace(mode, input.Location, input.MeetingUrl, e);
        var ids = (input.InterviewerIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > 6) e["interviewerIds"] = "required";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        await CheckInterviewersAsync(ctx, ids, ct);
        await CheckScheduleAsync(ids, startsAt!.Value, duration, null, ct);
        var interview = new Interview
        {
            ApplicationId = id, Status = InterviewStatus.Scheduled, StartsAt = startsAt.Value, DurationMinutes = duration, TimeZone = zone, Mode = mode!.Value,
            Location = mode == InterviewMode.InPerson ? Clip(input.Location, 300) : null, MeetingUrl = mode == InterviewMode.Online ? input.MeetingUrl!.Trim() : null,
            CreatedById = s.Id, CreatedAt = clock.UtcNow,
            Participants = ids.Select(x => new InterviewParticipant { StaffUserId = x }).ToList(),
        };
        app.Interviews.Add(interview);
        Move(ctx, S.InterviewScheduled, s.AsActor, "interviewScheduled", publicNote: notify.Date(interview.StartsAt));
        await NotifyInterviewAsync(NotificationEvents.InterviewScheduled, ctx, interview, ct);
        await SaveAsync(ct);
        return interview;
    }

    /// <summary>Changes the place, length or panel. The time itself changes only through reschedule.</summary>
    public async Task<Interview> UpdateInterviewAsync(int interviewId, StaffActor s, InterviewInput input, CancellationToken ct)
    {
        var (ctx, interview) = await LoadInterviewAsync(interviewId, s, ct);
        if (!s.Has(P.InterviewsSchedule, ctx.App)) throw WorkflowException.Forbidden();
        if (!WorkflowRules.IsActive(interview.Status)) throw new WorkflowException("invalidStatus");
        var e = new Dictionary<string, string>();
        var duration = input.DurationMinutes ?? interview.DurationMinutes;
        if (duration is < 10 or > 240) e["durationMinutes"] = "range";
        var zone = string.IsNullOrWhiteSpace(input.TimeZone) ? interview.TimeZone : input.TimeZone.Trim();
        if (!ValidZone(zone)) e["timeZone"] = "invalid";
        var mode = input.Mode is null ? interview.Mode
            : Enum.TryParse<InterviewMode>(input.Mode, out var m) && Enum.IsDefined(m) && !int.TryParse(input.Mode, out _) ? m : (InterviewMode?)null;
        if (mode is null) e["mode"] = "choose";
        var location = input.Location ?? interview.Location;
        var url = input.MeetingUrl ?? interview.MeetingUrl;
        CheckPlace(mode, location, url, e);
        var ids = input.InterviewerIds?.Distinct().ToList() ?? interview.Participants.Select(p => p.StaffUserId).ToList();
        if (ids.Count is 0 or > 6) e["interviewerIds"] = "required";
        var removing = interview.Participants.Where(p => !ids.Contains(p.StaffUserId)).ToList();
        if (removing.Any(p => p.SubmittedAt is not null)) e["interviewerIds"] = "evaluationSubmitted";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        var adding = ids.Where(x => interview.Participants.All(p => p.StaffUserId != x)).ToList();
        await CheckInterviewersAsync(ctx, adding, ct);
        await CheckScheduleAsync(ids, interview.StartsAt, duration, interview.Id, ct);
        interview.DurationMinutes = duration;
        interview.TimeZone = zone;
        interview.Mode = mode!.Value;
        interview.Location = mode == InterviewMode.InPerson ? Clip(location, 300) : null;
        interview.MeetingUrl = mode == InterviewMode.Online ? url!.Trim() : null;
        foreach (var p in removing) interview.Participants.Remove(p);
        foreach (var x in adding) interview.Participants.Add(new InterviewParticipant { StaffUserId = x });
        interview.UpdatedAt = clock.UtcNow;
        interview.Version++;
        Record(ctx.App, "interviewUpdated", s.AsActor, visibility: EventVisibility.Applicant, data: new { interviewId });
        await NotifyInterviewAsync(NotificationEvents.InterviewChanged, ctx, interview, ct);
        await SaveAsync(ct);
        return interview;
    }

    /// <summary>A new time. Also brings back a cancelled or missed interview without restarting the workflow.</summary>
    public async Task<Interview> RescheduleInterviewAsync(int interviewId, StaffActor s, DateTimeOffset? startsAt, string? reason, CancellationToken ct)
    {
        var (ctx, interview) = await LoadInterviewAsync(interviewId, s, ct);
        if (!s.Has(P.InterviewsSchedule, ctx.App)) throw WorkflowException.Forbidden();
        var revive = interview.Status is InterviewStatus.Cancelled or InterviewStatus.NoShow;
        if (!WorkflowRules.IsActive(interview.Status) && !(revive && ctx.App.Status == S.InterviewRequired)) throw new WorkflowException("invalidStatus");
        if (revive && ctx.ActiveInterviews.Any()) throw new WorkflowException("interviewAlreadyScheduled");
        var at = startsAt?.UtcDateTime ?? throw WorkflowException.Fields(new() { ["startsAt"] = "required" });
        if (at <= clock.UtcNow) throw WorkflowException.Fields(new() { ["startsAt"] = "past" });
        var why = Required(reason, "reason");
        await CheckScheduleAsync(interview.Participants.Select(p => p.StaffUserId).ToList(), at, interview.DurationMinutes, interview.Id, ct);

        var previous = interview.StartsAt;
        interview.StartsAt = at;
        interview.Status = InterviewStatus.Rescheduled;
        interview.ApplicantConfirmedAt = null;
        interview.Attended = null;
        interview.CancelReason = null;
        interview.RescheduleCount++;
        interview.UpdatedAt = clock.UtcNow;
        interview.Version++;
        if (ctx.App.Status == S.InterviewRequired) Move(ctx, S.InterviewScheduled, s.AsActor, "interviewScheduled", reason: why, publicNote: notify.Date(at));
        else Record(ctx.App, "interviewRescheduled", s.AsActor, reason: why, publicNote: notify.Date(at), visibility: EventVisibility.Applicant,
            data: new { interviewId, from = previous, to = at });
        await NotifyInterviewAsync(NotificationEvents.InterviewChanged, ctx, interview, ct);
        await SaveAsync(ct);
        return interview;
    }

    public async Task<Interview> CancelInterviewAsync(int interviewId, StaffActor s, string? reason, CancellationToken ct)
    {
        var (ctx, interview) = await LoadInterviewAsync(interviewId, s, ct);
        if (!s.Has(P.InterviewsSchedule, ctx.App)) throw WorkflowException.Forbidden();
        if (!WorkflowRules.IsActive(interview.Status)) throw new WorkflowException("invalidStatus");
        var why = Required(reason, "reason");
        interview.Status = InterviewStatus.Cancelled;
        interview.CancelReason = why;
        interview.UpdatedAt = clock.UtcNow;
        interview.Version++;
        Record(ctx.App, "interviewCancelled", s.AsActor, reason: why, visibility: EventVisibility.Applicant, data: new { interviewId });
        if (ctx.App.Status == S.InterviewScheduled && !ctx.ActiveInterviews.Any())
            Move(ctx, S.InterviewRequired, Actor.System, "interviewToReschedule");
        await NotifyInterviewAsync(NotificationEvents.InterviewCancelled, ctx, interview, ct);
        await SaveAsync(ct);
        return interview;
    }

    /// <summary>Records whether the applicant attended. A no-show returns the application to Interview Required.</summary>
    public async Task<Interview> RecordAttendanceAsync(int interviewId, StaffActor s, bool attended, CancellationToken ct)
    {
        var (ctx, interview) = await LoadInterviewAsync(interviewId, s, ct);
        var onPanel = interview.Participants.Any(p => p.StaffUserId == s.Id) && s.Has(P.InterviewsConduct);
        if (!onPanel && !s.Has(P.InterviewsSchedule, ctx.App)) throw WorkflowException.Forbidden();
        if (!WorkflowRules.IsActive(interview.Status)) throw new WorkflowException("invalidStatus");
        if (interview.StartsAt > clock.UtcNow) throw new WorkflowException("interviewNotStarted");
        interview.Attended = attended;
        interview.UpdatedAt = clock.UtcNow;
        interview.Version++;
        if (!attended)
        {
            interview.Status = InterviewStatus.NoShow;
            Record(ctx.App, "interviewNoShow", s.AsActor, visibility: EventVisibility.Applicant, data: new { interviewId });
            if (ctx.App.Status == S.InterviewScheduled && !ctx.ActiveInterviews.Any())
                Move(ctx, S.InterviewRequired, Actor.System, "interviewToReschedule");
        }
        else Record(ctx.App, "interviewAttended", s.AsActor, data: new { interviewId });
        await SaveAsync(ct);
        return interview;
    }

    /// <summary>
    /// One interviewer's evaluation. When the whole panel has submitted, the interview is complete and the
    /// application goes back to its department with the results.
    /// </summary>
    public async Task<Interview> SubmitInterviewEvaluationAsync(int interviewId, StaffActor s, double? score, string? recommendation, string? comments, CancellationToken ct)
    {
        var (ctx, interview) = await LoadInterviewAsync(interviewId, s, ct);
        var me = interview.Participants.FirstOrDefault(p => p.StaffUserId == s.Id);
        if (me is null || !s.Has(P.InterviewsConduct)) throw WorkflowException.Forbidden();
        if (!WorkflowRules.IsActive(interview.Status)) throw new WorkflowException("invalidStatus");
        if (interview.StartsAt > clock.UtcNow) throw new WorkflowException("interviewNotStarted");
        if (me.SubmittedAt is not null) throw new WorkflowException("alreadySubmitted");
        var e = new Dictionary<string, string>();
        if (score is null or < 0 or > 10) e["score"] = "range";
        var rec = Enum.TryParse<Recommendation>(recommendation, out var r) && Enum.IsDefined(r) && !int.TryParse(recommendation, out _) ? r : (Recommendation?)null;
        if (rec is null) e["recommendation"] = "required";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        me.Score = score;
        me.Recommendation = rec;
        me.Comments = Clip(comments, 4000);
        me.SubmittedAt = clock.UtcNow;
        interview.Attended ??= true;
        interview.UpdatedAt = clock.UtcNow;
        interview.Version++;
        Record(ctx.App, "interviewEvaluated", s.AsActor, data: new { interviewId, recommendation = rec.ToString() });
        if (interview.Participants.All(p => p.SubmittedAt is not null))
        {
            interview.Status = InterviewStatus.Completed;
            if (ctx.App.Status == S.InterviewScheduled && !ctx.ActiveInterviews.Any())
            {
                Move(ctx, S.InterviewCompleted, Actor.System, "interviewCompleted");
                Move(ctx, S.DepartmentReview, Actor.System, "interviewResultsForwarded");
                await notify.RoleAsync(NotificationEvents.ReadyForDepartment, ctx.App, Roles.DepartmentHead, ct: ct);
            }
        }
        await SaveAsync(ct);
        return interview;
    }

    private async Task<(WorkflowContext, Interview)> LoadInterviewAsync(int interviewId, StaffActor s, CancellationToken ct)
    {
        var appId = await db.Interviews.Where(i => i.Id == interviewId).Select(i => (int?)i.ApplicationId).FirstOrDefaultAsync(ct) ?? throw WorkflowException.NotFound();
        var ctx = await LoadForStaffAsync(appId, s, ct);
        CheckVersion(ctx.App);
        return (ctx, ctx.App.Interviews.First(i => i.Id == interviewId));
    }

    /// <summary>Interviewers must hold the role for the application and have no conflict of interest.</summary>
    private async Task CheckInterviewersAsync(WorkflowContext ctx, List<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        var app = ctx.App;
        var eligible = await access.StaffWithRole(Roles.Interviewer, app.Department, app.Program)
            .Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.CivilId, x.Email }).ToListAsync(ct);
        var conflicted = await db.Conflicts.Where(c => c.ApplicantId == app.ApplicantId).Select(c => c.StaffUserId).ToListAsync(ct);
        foreach (var id in ids)
        {
            var x = eligible.FirstOrDefault(r => r.Id == id) ?? throw WorkflowException.Fields(new() { ["interviewerIds"] = "notEligible" });
            if (conflicted.Contains(id) || x.CivilId == app.Applicant.CivilId
                || (!string.IsNullOrWhiteSpace(x.Email) && Text.NormalizeEmail(x.Email) == app.Applicant.NormalizedEmail))
                throw WorkflowException.Forbidden("conflictOfInterest");
        }
    }

    /// <summary>No interviewer may be on two interviews at overlapping times.</summary>
    private async Task CheckScheduleAsync(List<int> staffIds, DateTime start, int minutes, int? except, CancellationToken ct)
    {
        var end = start.AddMinutes(minutes);
        var active = new[] { InterviewStatus.Scheduled, InterviewStatus.Confirmed, InterviewStatus.Rescheduled };
        var from = start.AddHours(-6);   // interviews last at most four hours
        var busy = await db.InterviewParticipants
            .Where(p => staffIds.Contains(p.StaffUserId) && p.InterviewId != except && active.Contains(p.Interview.Status)
                && p.Interview.StartsAt < end && p.Interview.StartsAt > from)
            .Select(p => new { p.StaffUserId, p.Interview.StartsAt, p.Interview.DurationMinutes })
            .ToListAsync(ct);
        var clash = busy.FirstOrDefault(b => b.StartsAt < end && start < b.StartsAt.AddMinutes(b.DurationMinutes));
        if (clash is not null) throw new WorkflowException("interviewerConflict", StatusCodes.Status409Conflict, new { staffUserId = clash.StaffUserId });
    }

    private static void CheckPlace(InterviewMode? mode, string? location, string? url, Dictionary<string, string> e)
    {
        if (mode == InterviewMode.InPerson && string.IsNullOrWhiteSpace(location)) e["location"] = "required";
        if (mode == InterviewMode.Online && !(Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && url!.Length <= 500))
            e["meetingUrl"] = "httpsUrl";
    }

    private static bool ValidZone(string id)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(id); return true; }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return id == "Asia/Kuwait"; }
    }

    private async Task NotifyInterviewAsync(string evt, WorkflowContext ctx, Interview interview, CancellationToken ct)
    {
        var values = new Dictionary<string, string> { ["date"] = notify.Date(interview.StartsAt) };
        var key = $"interview:{ctx.App.Version}:{interview.Version}";   // the application version changes with every action
        await notify.ApplicantAsync(evt, ctx.App, values, ct, key);
        await notify.StaffAsync(evt, ctx.App, interview.Participants.Select(p => p.StaffUserId), values, ct, key);
    }
}
