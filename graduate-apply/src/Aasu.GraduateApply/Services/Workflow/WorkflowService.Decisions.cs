using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

public sealed record ConditionInput(string? Title, string? Description, DateTimeOffset? Deadline, bool? Mandatory, string? Kind, int? VerifierId);

public sealed record DecisionInput(string? Outcome, string? InternalJustification, string? ApplicantMessage, List<ConditionInput>? Conditions);

/// <summary>Committee decisions, offers, conditions, the waitlist, enrollment and returns to earlier stages.</summary>
public sealed partial class WorkflowService
{
    /* ---------- decisions ---------- */

    /// <summary>
    /// The committee's decision. The internal justification and the message to the applicant are kept apart.
    /// Accepting needs a free seat; two decisions racing for the last seat cannot both succeed.
    /// </summary>
    public async Task<Application> DecideAsync(int id, StaffActor s, DecisionInput input, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Decide, ct);
        var outcome = ParseEnum<DecisionOutcome>(input.Outcome, "outcome");
        if (ctx.App.Status == S.Waitlisted && outcome != DecisionOutcome.Rejected) throw new WorkflowException("usePromote");
        if (!Allowed(ctx, WorkflowRules.ToStatus(outcome))) throw new WorkflowException("outcomeNotAvailable");
        var justification = Required(input.InternalJustification, "internalJustification", 4000);
        var conditions = ParseConditions(ctx, s, outcome, input.Conditions);
        if (outcome is DecisionOutcome.Accepted or DecisionOutcome.ConditionallyAccepted) ReserveSeat(ctx);
        await ApplyDecisionAsync(ctx, s, outcome, justification, Clip(input.ApplicantMessage, 4000), conditions, "decision", ct);
        if (outcome == DecisionOutcome.Rejected) await RemoveFromWaitlistAsync(ctx.App, ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>Admits a waitlisted applicant when a seat is free. Skipping the head of the list needs a justification.</summary>
    public async Task<Application> PromoteAsync(int id, StaffActor s, DecisionInput input, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Promote, ct);
        var outcome = ParseEnum<DecisionOutcome>(input.Outcome ?? nameof(DecisionOutcome.Accepted), "outcome");
        if (outcome is not (DecisionOutcome.Accepted or DecisionOutcome.ConditionallyAccepted)) throw WorkflowException.Fields(new() { ["outcome"] = "invalid" });
        if (!Allowed(ctx, WorkflowRules.ToStatus(outcome))) throw new WorkflowException("outcomeNotAvailable");
        var entry = await db.Waitlist.FirstOrDefaultAsync(w => w.ApplicationId == id && w.Status == WaitlistStatus.Active, ct);
        var justification = Clip(input.InternalJustification, 4000);
        if (entry is { Rank: > 1 } && justification is null) throw WorkflowException.Fields(new() { ["internalJustification"] = "required" });
        var conditions = ParseConditions(ctx, s, outcome, input.Conditions);
        ReserveSeat(ctx);
        await ApplyDecisionAsync(ctx, s, outcome, justification ?? "Promoted from the waitlist.", Clip(input.ApplicantMessage, 4000), conditions, "promoted", ct);
        if (entry is not null)
        {
            entry.Status = WaitlistStatus.Promoted;
            entry.UpdatedAt = clock.UtcNow;
            await RenumberAsync(entry.CycleId, entry.Program, ct);
        }
        await SaveAsync(ct);
        return ctx.App;
    }

    private async Task ApplyDecisionAsync(WorkflowContext ctx, StaffActor s, DecisionOutcome outcome, string justification, string? message,
        List<AdmissionCondition> conditions, string action, CancellationToken ct)
    {
        var app = ctx.App;
        foreach (var old in await db.Decisions.Where(d => d.ApplicationId == app.Id && d.IsCurrent).ToListAsync(ct))
        {
            old.IsCurrent = false;
            old.SupersededAt = clock.UtcNow;
        }
        var decision = new AdmissionDecision
        {
            ApplicationId = app.Id, Outcome = outcome, DecidedById = s.Id, DecidedByName = s.Name, DecidedAt = clock.UtcNow,
            InternalJustification = justification, ApplicantMessage = message,
        };
        db.Decisions.Add(decision);
        app.DecidedAt = null;   // set again by Project for an acceptance or rejection
        Move(ctx, WorkflowRules.ToStatus(outcome), s.AsActor, action, reason: justification, publicNote: message, data: new { outcome = outcome.ToString() });
        var values = new Dictionary<string, string> { ["message"] = message ?? "" };
        if (outcome is DecisionOutcome.Accepted or DecisionOutcome.ConditionallyAccepted)
        {
            var offer = new AdmissionOffer
            {
                ApplicationId = app.Id, Decision = decision, IsConditional = outcome == DecisionOutcome.ConditionallyAccepted,
                IssuedAt = clock.UtcNow, ExpiresAt = clock.UtcNow.AddDays(ctx.Settings.OfferExpiryDays),
            };
            app.Offers.Add(offer);
            values["deadline"] = notify.Date(offer.ExpiresAt);
        }
        foreach (var c in conditions) app.Conditions.Add(c);
        if (outcome == DecisionOutcome.Waitlisted) await AddToWaitlistAsync(ctx, ct);
        await notify.ApplicantAsync(outcome == DecisionOutcome.ConditionallyAccepted ? NotificationEvents.ConditionalAcceptance : NotificationEvents.Decision,
            app, values, ct);
    }

    private List<AdmissionCondition> ParseConditions(WorkflowContext ctx, StaffActor s, DecisionOutcome outcome, List<ConditionInput>? input)
    {
        var list = input ?? [];
        if (outcome == DecisionOutcome.ConditionallyAccepted && list.Count == 0) throw WorkflowException.Fields(new() { ["conditions"] = "required" });
        if (outcome != DecisionOutcome.ConditionallyAccepted && list.Count > 0) throw WorkflowException.Fields(new() { ["conditions"] = "notAllowed" });
        if (list.Count > 20) throw WorkflowException.Fields(new() { ["conditions"] = "tooMany" });
        return list.Select((c, i) => NewCondition(ctx, s, c, ConditionKind.Admission, $"conditions[{i}]")).ToList();
    }

    private AdmissionCondition NewCondition(WorkflowContext ctx, StaffActor s, ConditionInput c, ConditionKind defaultKind, string prefix)
    {
        var e = new Dictionary<string, string>();
        var title = Clip(c.Title, 200);
        if (title is null) e[$"{prefix}.title"] = "required";
        var kind = c.Kind is null ? defaultKind
            : Enum.TryParse<ConditionKind>(c.Kind, out var k) && Enum.IsDefined(k) && !int.TryParse(c.Kind, out _) ? k : (ConditionKind?)null;
        if (kind is null) e[$"{prefix}.kind"] = "invalid";
        var deadline = c.Deadline?.UtcDateTime;
        if (deadline is not null && deadline <= clock.UtcNow) e[$"{prefix}.deadline"] = "past";
        if (e.Count > 0) throw WorkflowException.Fields(e);
        return new AdmissionCondition
        {
            ApplicationId = ctx.App.Id, Kind = kind!.Value, Title = title!, Description = Clip(c.Description), Deadline = deadline,
            IsMandatory = c.Mandatory ?? true, VerifierId = c.VerifierId, CreatedById = s.Id, CreatedAt = clock.UtcNow,
        };
    }

    /// <summary>Checks a seat is free and claims it: the intake's version is a concurrency token.</summary>
    private void ReserveSeat(WorkflowContext ctx)
    {
        if (SeatsLeft(ctx) is 0) throw new WorkflowException("noSeats");
        if (ctx.Intake is { } intake) intake.Version++;
    }

    /* ---------- conditions ---------- */

    public async Task<AdmissionCondition> AddConditionAsync(int id, StaffActor s, ConditionInput input, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.AddCondition, ct);
        var condition = NewCondition(ctx, s, input, ctx.App.Status == S.ConditionallyAccepted ? ConditionKind.Admission : ConditionKind.Enrollment, "condition");
        if (condition.Kind == ConditionKind.Admission && ctx.App.Status != S.ConditionallyAccepted)
            throw WorkflowException.Fields(new() { ["condition.kind"] = "enrollmentOnly" });   // a final acceptance cannot become conditional
        ctx.App.Conditions.Add(condition);
        Record(ctx.App, "conditionAdded", s.AsActor, publicNote: condition.Title, visibility: EventVisibility.Applicant);
        await notify.ApplicantAsync(NotificationEvents.ConditionAdded, ctx.App, new() { ["message"] = condition.Title }, ct);
        await SaveAsync(ct);
        return condition;
    }

    /// <summary>Accepts or rejects the evidence for a condition. Rejected evidence can be sent again.</summary>
    public async Task<AdmissionCondition> VerifyConditionAsync(int conditionId, StaffActor s, bool approved, string? comments, string? feedback, CancellationToken ct)
    {
        var (ctx, condition) = await LoadConditionAsync(conditionId, s, ct);
        if (!CanVerifyCondition(ctx, s, condition)) throw WorkflowException.Forbidden();
        if (WorkflowRules.IsResolved(condition.Status) || condition.Status == ConditionStatus.Expired) throw new WorkflowException("invalidStatus");
        if (!approved) Required(feedback, "applicantFeedback");
        condition.Status = approved ? ConditionStatus.Satisfied : ConditionStatus.Rejected;
        condition.ReviewerComments = Clip(comments);
        condition.ApplicantFeedback = approved ? null : Clip(feedback);
        condition.VerifiedAt = clock.UtcNow;
        condition.VerifiedById = s.Id;
        condition.CompletedAt = approved ? clock.UtcNow : null;
        var doc = condition.EvidenceDocument ?? ctx.App.Documents.FirstOrDefault(d => d.Id == condition.EvidenceDocumentId);
        if (doc is not null)
        {
            doc.Status = approved ? DocumentStatus.Approved : DocumentStatus.Rejected;
            doc.ReviewedAt = clock.UtcNow;
            doc.ReviewedById = s.Id;
        }
        Record(ctx.App, "conditionReviewed", s.AsActor, reason: comments, publicNote: approved ? condition.Title : feedback,
            visibility: EventVisibility.Applicant, data: new { conditionId, status = condition.Status.ToString() });
        await notify.ApplicantAsync(NotificationEvents.ConditionReviewed, ctx.App,
            new() { ["message"] = approved ? condition.Title : $"{condition.Title}: {feedback}" }, ct, $"condition:{conditionId}:{ctx.App.Version}");
        await TryCompleteConditionsAsync(ctx, ct);
        await SaveAsync(ct);
        return condition;
    }

    public async Task<AdmissionCondition> WaiveConditionAsync(int conditionId, StaffActor s, string? reason, CancellationToken ct)
    {
        var (ctx, condition) = await LoadConditionAsync(conditionId, s, ct);
        if (!s.Has(P.ConditionsManage, ctx.App)) throw WorkflowException.Forbidden();
        if (WorkflowRules.IsResolved(condition.Status)) throw new WorkflowException("invalidStatus");
        var why = Required(reason, "reason");
        condition.Status = ConditionStatus.Waived;
        condition.ReviewerComments = why;
        condition.CompletedAt = clock.UtcNow;
        Record(ctx.App, "conditionWaived", s.AsActor, reason: why, publicNote: condition.Title, visibility: EventVisibility.Applicant, data: new { conditionId });
        await TryCompleteConditionsAsync(ctx, ct);
        await SaveAsync(ct);
        return condition;
    }

    private async Task<(WorkflowContext, AdmissionCondition)> LoadConditionAsync(int conditionId, StaffActor s, CancellationToken ct)
    {
        var appId = await db.Conditions.Where(c => c.Id == conditionId).Select(c => (int?)c.ApplicationId).FirstOrDefaultAsync(ct) ?? throw WorkflowException.NotFound();
        var ctx = await LoadForStaffAsync(appId, s, ct);
        CheckVersion(ctx.App);
        return (ctx, ctx.App.Conditions.First(c => c.Id == conditionId));
    }

    /// <summary>
    /// When every mandatory admission condition is met or waived, a conditional acceptance becomes a full one;
    /// if the applicant had already accepted the offer, the offer is then accepted too.
    /// </summary>
    private async Task TryCompleteConditionsAsync(WorkflowContext ctx, CancellationToken ct)
    {
        var app = ctx.App;
        if (app.Status != S.ConditionallyAccepted) return;
        if (!app.Conditions.Where(c => c.IsMandatory && c.Kind == ConditionKind.Admission).All(c => WorkflowRules.IsResolved(c.Status))) return;
        Move(ctx, S.Accepted, Actor.System, "conditionsMet");
        await notify.ApplicantAsync(NotificationEvents.ConditionsMet, app, ct: ct);
        if (ctx.CurrentOffer is { Status: OfferStatus.Accepted }) Move(ctx, S.OfferAccepted, Actor.System, "offerAccepted");
    }

    /* ---------- waitlist ---------- */

    /// <summary>Places the application in its program's waitlist by the configured ranking (score, or decision date).</summary>
    private async Task AddToWaitlistAsync(WorkflowContext ctx, CancellationToken ct)
    {
        var app = ctx.App;
        var score = await db.Evaluations.Where(e => e.ApplicationId == app.Id && e.WeightedScore != null).AverageAsync(e => e.WeightedScore, ct);
        var entries = await ActiveWaitlistAsync(app.CycleId, app.Program!, ct);
        var position = ctx.Settings.WaitlistRanking == WaitlistRanking.Score
            ? entries.Count(e => (e.Score ?? -1) >= (score ?? -1))
            : entries.Count;
        var entry = new WaitlistEntry
        {
            ApplicationId = app.Id, CycleId = app.CycleId, Program = app.Program!, Score = score is null ? null : Math.Round(score.Value, 1),
            CreatedAt = clock.UtcNow,
        };
        entries.Insert(position, entry);
        db.Waitlist.Add(entry);
        Renumber(entries);
    }

    /// <summary>Moves a waitlisted application to another place, with a justification. The ranking history is in the timeline.</summary>
    public async Task<WaitlistEntry> ChangeWaitlistRankAsync(int id, StaffActor s, int rank, string? reason, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.ChangeWaitlistRank, ct);
        var why = Required(reason, "reason");
        var entries = await ActiveWaitlistAsync(ctx.App.CycleId, ctx.App.Program!, ct);
        var entry = entries.FirstOrDefault(e => e.ApplicationId == id) ?? throw new WorkflowException("notWaitlisted");
        if (rank < 1 || rank > entries.Count) throw WorkflowException.Fields(new() { ["rank"] = "range" });
        var from = entry.Rank;
        entries.Remove(entry);
        entries.Insert(rank - 1, entry);
        Renumber(entries);
        Record(ctx.App, "waitlistRank", s.AsActor, reason: why, data: new { from, to = rank });
        await SaveAsync(ct);
        return entry;
    }

    private async Task RemoveFromWaitlistAsync(Application app, CancellationToken ct)
    {
        var entry = await db.Waitlist.FirstOrDefaultAsync(w => w.ApplicationId == app.Id && w.Status == WaitlistStatus.Active, ct);
        if (entry is null) return;
        entry.Status = WaitlistStatus.Removed;
        entry.UpdatedAt = clock.UtcNow;
        await RenumberAsync(entry.CycleId, entry.Program, ct);
    }

    private Task<List<WaitlistEntry>> ActiveWaitlistAsync(int cycleId, string program, CancellationToken ct) =>
        db.Waitlist.Where(w => w.CycleId == cycleId && w.Program == program && w.Status == WaitlistStatus.Active).OrderBy(w => w.Rank).ToListAsync(ct);

    private async Task RenumberAsync(int cycleId, string program, CancellationToken ct) =>
        Renumber((await ActiveWaitlistAsync(cycleId, program, ct)).Where(w => w.Status == WaitlistStatus.Active).ToList());

    private void Renumber(List<WaitlistEntry> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Rank == i + 1) continue;
            entries[i].Rank = i + 1;
            entries[i].UpdatedAt = clock.UtcNow;
        }
    }

    /* ---------- enrollment ---------- */

    public async Task<Enrollment> EnrollAsync(int id, StaffActor s, string? studentId, string? notes, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Enroll, ct);
        var sid = (studentId ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(sid, "^[A-Z0-9-]{4,20}$")) throw WorkflowException.Fields(new() { ["studentId"] = "format" });
        if (await db.Enrollments.AnyAsync(e => e.ApplicationId == id, ct)) throw new WorkflowException("alreadyEnrolled");
        if (await db.Enrollments.AnyAsync(e => e.StudentId == sid, ct)) throw new WorkflowException("studentIdTaken");
        var enrollment = new Enrollment { ApplicationId = id, StudentId = sid, EnrolledById = s.Id, EnrolledAt = clock.UtcNow, Notes = Clip(notes) };
        db.Enrollments.Add(enrollment);
        Move(ctx, S.Enrolled, s.AsActor, "enrolled");
        await notify.ApplicantAsync(NotificationEvents.Enrolled, ctx.App, new() { ["studentId"] = sid }, ct);
        try { await SaveAsync(ct); }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
        {
            throw new WorkflowException("studentIdTaken");   // a concurrent enrollment took the same number
        }
        return enrollment;
    }

    /* ---------- returns and exceptional moves ---------- */

    /// <summary>
    /// Sends the application back to an earlier stage, or makes one of the exceptional moves, always with a
    /// justification. Only the edges marked Return or Exceptional in the transition table are possible here.
    /// </summary>
    public async Task<Application> ReturnAsync(int id, StaffActor s, string? toStatus, string? reason, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Return, ct);
        var to = ParseEnum<S>(toStatus, "toStatus");
        if (!ReturnTargets(ctx, s).Contains(to)) throw new WorkflowException("invalidTransition", StatusCodes.Status409Conflict,
            new { from = ctx.App.Status.ToString(), to = to.ToString() });
        var why = Required(reason, "reason");
        var app = ctx.App;
        var from = app.Status;
        if (from == S.ActionRequired)
        {
            foreach (var c in await db.Corrections.Where(c => c.ApplicationId == id && c.Status == CorrectionStatus.Open).ToListAsync(ct))
            {
                c.Status = CorrectionStatus.Cancelled;
                c.ClosedAt = clock.UtcNow;
            }
        }
        if (to == S.CommitteeReview)
        {
            // The decision is reconsidered: its offer, waitlist place and open conditions no longer apply.
            foreach (var d in await db.Decisions.Where(d => d.ApplicationId == id && d.IsCurrent).ToListAsync(ct)) { d.IsCurrent = false; d.SupersededAt = clock.UtcNow; }
            foreach (var o in app.Offers.Where(o => o.Status == OfferStatus.Pending)) o.Status = OfferStatus.Withdrawn;
            foreach (var c in app.Conditions.Where(c => !WorkflowRules.IsResolved(c.Status)))
            {
                c.Status = ConditionStatus.Waived;
                c.ReviewerComments = "Closed: the decision was reconsidered.";
                c.CompletedAt = clock.UtcNow;
            }
            await RemoveFromWaitlistAsync(app, ct);
        }
        Move(ctx, to, s.AsActor, "returned", reason: why);
        if (StatusFlow.SeatHolding.Contains(from)) await SeatFreedAsync(ctx, ct);
        await SaveAsync(ct);
        return app;
    }
}
