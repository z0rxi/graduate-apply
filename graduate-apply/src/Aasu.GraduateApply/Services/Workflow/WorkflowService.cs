using System.Text.Json;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>Names of workflow actions, as returned by available-actions and checked by every endpoint.</summary>
public static class WorkflowActions
{
    // staff, on the application
    public const string Assign = "assign", Reassign = "reassign", StartVerification = "startVerification",
        RequestCorrections = "requestCorrections", Verify = "verify", AssignReviewers = "assignReviewers",
        SubmitEvaluation = "submitEvaluation", CompleteAcademicReview = "completeAcademicReview",
        DepartmentRecommendation = "departmentRecommendation", ForwardToCommittee = "forwardToCommittee",
        ScheduleInterview = "scheduleInterview", Decide = "decide", AddCondition = "addCondition", Promote = "promote",
        ChangeWaitlistRank = "changeWaitlistRank", Enroll = "enroll", Return = "return", Comment = "comment";

    // staff, on one document, interview or condition
    public const string ApproveDocument = "approveDocument", RejectDocument = "rejectDocument", WaiveDocument = "waiveDocument",
        UpdateInterview = "updateInterview", RescheduleInterview = "rescheduleInterview", CancelInterview = "cancelInterview",
        RecordAttendance = "recordAttendance", SubmitInterviewEvaluation = "submitInterviewEvaluation",
        VerifyCondition = "verifyCondition", WaiveCondition = "waiveCondition";

    // applicant
    public const string Submit = "submit", Resubmit = "resubmit", EditCorrections = "editCorrections", Withdraw = "withdraw",
        AcceptOffer = "acceptOffer", DeclineOffer = "declineOffer", ConfirmInterview = "confirmInterview",
        SubmitConditionEvidence = "submitConditionEvidence", SendMessage = "sendMessage";

    public static readonly string[] StaffApplicationActions =
    [
        Assign, Reassign, StartVerification, RequestCorrections, Verify, AssignReviewers, SubmitEvaluation, CompleteAcademicReview,
        DepartmentRecommendation, ForwardToCommittee, ScheduleInterview, Decide, AddCondition, Promote, ChangeWaitlistRank, Enroll,
        Return, Comment,
    ];
}

/// <summary>An action the caller can take now, with where to send it.</summary>
public sealed record AvailableAction(string Action, string Method, string Href, int? TargetId = null, IReadOnlyList<string>? Options = null);

/// <summary>An action the caller's role allows here, held back until something else is done first.</summary>
public sealed record BlockedAction(string Action, string Reason);

/// <summary>
/// The admissions workflow. Every status change goes through <see cref="Move"/>, which checks the transition
/// table, records the history row and keeps the pre-workflow Stage and Decision columns in step.
/// Each public operation loads the application, checks the caller with the same rules available-actions uses,
/// changes it and saves once, so the change, its history and its notifications commit together.
/// </summary>
public sealed partial class WorkflowService(
    AppDbContext db, AccessService access, WorkflowConfigService configs, NotificationService notify,
    AdmissionsClock clock, RequestState request, FileStore files, ILogger<WorkflowService> log)
{
    public const int MaxText = 2000;

    /* ---------- loading ---------- */

    public async Task<WorkflowContext> LoadAsync(int id, CancellationToken ct)
    {
        var app = await db.Applications
            .Include(x => x.Applicant).Include(x => x.Cycle).Include(x => x.Documents)
            .Include(x => x.Assignments).ThenInclude(a => a.StaffUser)
            .Include(x => x.Interviews).ThenInclude(i => i.Participants).ThenInclude(p => p.StaffUser)
            .Include(x => x.Offers).Include(x => x.Conditions)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw WorkflowException.NotFound();
        var settings = await configs.ForApplicationAsync(app, ct);
        var intake = app.Program is null ? null : await db.Intakes.FirstOrDefaultAsync(i => i.CycleId == app.CycleId && i.Program == app.Program, ct);
        var ctx = new WorkflowContext(app, settings, intake)
        {
            Correction = await db.Corrections.Include(c => c.Items)
                .Where(c => c.ApplicationId == id && (c.Status == CorrectionStatus.Open || c.Status == CorrectionStatus.Responded))
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct),
            DepartmentRecommendation = await db.Reviews
                .Where(r => r.ApplicationId == id && r.Kind == ReviewKind.Department && r.IsCurrent)
                .Select(r => (Recommendation?)r.Recommendation).FirstOrDefaultAsync(ct),
        };
        return ctx;
    }

    /// <summary>For staff: loads and checks the caller may see it (404 otherwise, so existence is not revealed).</summary>
    public async Task<WorkflowContext> LoadForStaffAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await LoadAsync(id, ct);
        if (!AccessService.CanView(s, ctx.App) || await access.ConflictedAsync(s, ctx.App.Applicant, ct)) throw WorkflowException.NotFound();
        return ctx;
    }

    /// <summary>For the applicant: their own application only.</summary>
    public async Task<WorkflowContext> LoadForApplicantAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await LoadAsync(id, ct);
        if (ctx.App.ApplicantId != applicantId || !ctx.App.Applicant.EmailVerified) throw WorkflowException.NotFound();
        return ctx;
    }

    /// <summary>A change was asked for against an older version of the application (If-Match).</summary>
    private void CheckVersion(Application app)
    {
        if (request.ExpectedVersion is { } v && v != app.Version)
            throw new WorkflowException("staleVersion", StatusCodes.Status409Conflict, new { currentVersion = app.Version });
    }

    private async Task<WorkflowContext> ForStaffActionAsync(int id, StaffActor s, string action, CancellationToken ct)
    {
        var ctx = await LoadForStaffAsync(id, s, ct);
        CheckVersion(ctx.App);
        Ensure(StaffCheck(ctx, s, action));
        return ctx;
    }

    private async Task<WorkflowContext> ForApplicantActionAsync(int id, int applicantId, string action, CancellationToken ct)
    {
        var ctx = await LoadForApplicantAsync(id, applicantId, ct);
        CheckVersion(ctx.App);
        Ensure(ApplicantCheck(ctx, action));
        return ctx;
    }

    private static void Ensure(string? error)
    {
        if (error is null) return;
        throw error == Forbidden ? WorkflowException.Forbidden() : new WorkflowException(error);
    }

    /* ---------- changing status and recording history ---------- */

    /// <summary>The only place an application's status changes.</summary>
    private ApplicationEvent Move(WorkflowContext ctx, S to, Actor actor, string action, string? reason = null, string? publicNote = null, object? data = null)
    {
        var app = ctx.App;
        var edge = StatusFlow.Find(ctx.Settings, app.Status, to)
            ?? throw new WorkflowException("invalidTransition", StatusCodes.Status409Conflict, new { from = app.Status.ToString(), to = to.ToString() });
        if (edge.Kind is TransitionKind.Return or TransitionKind.Exceptional && string.IsNullOrWhiteSpace(reason))
            throw WorkflowException.Fields(new() { ["reason"] = "required" });
        var from = app.Status;
        app.Status = to;
        app.StatusChangedAt = clock.UtcNow;
        Project(app, clock.UtcNow);
        return Record(app, action, actor, from, to, reason, publicNote, data, EventVisibility.Applicant);
    }

    /// <summary>Keeps Stage, Decision and DecidedAt (the columns from before the workflow) in step with Status.</summary>
    public static void Project(Application app, DateTime now)
    {
        if (app.Status != S.Withdrawn) app.Stage = StatusFlow.LegacyStage(app.Status);
        var decision = StatusFlow.LegacyDecision(app.Status);
        if (decision is null) app.DecidedAt = null;
        else if (app.Decision is null) app.DecidedAt ??= now;
        app.Decision = decision;
    }

    /// <summary>Adds a history row (and bumps the version, so concurrent changes are detected).</summary>
    private ApplicationEvent Record(Application app, string action, Actor actor, S? from = null, S? to = null, string? reason = null,
        string? publicNote = null, object? data = null, EventVisibility visibility = EventVisibility.Internal)
    {
        app.Version++;
        var e = new ApplicationEvent
        {
            At = clock.UtcNow, Action = action, ActorType = actor.Type, StaffUserId = actor.StaffId, StaffName = actor.Name,
            FromStatus = from, ToStatus = to, Reason = Clip(reason), PublicNote = Clip(publicNote),
            DataJson = data is null ? null : JsonSerializer.Serialize(data), Visibility = visibility, Stage = app.Stage, Decision = app.Decision,
        };
        app.Events.Add(e);
        return e;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            log.LogInformation("A workflow change lost a concurrency race and was rolled back.");
            throw new WorkflowException("concurrencyConflict");
        }
    }

    internal static string? Clip(string? s, int max = MaxText) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();

    private static string Required(string? s, string field, int max = MaxText) =>
        Clip(s, max) ?? throw WorkflowException.Fields(new() { [field] = "required" });

    private static T ParseEnum<T>(string? value, string field) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: false, out var v) && Enum.IsDefined(v) && !int.TryParse(value, out _)
            ? v : throw WorkflowException.Fields(new() { [field] = string.IsNullOrEmpty(value) ? "required" : "invalid" });

    /* ---------- who may do what, now (one rule set for available-actions and the endpoints) ---------- */

    private const string Forbidden = "forbidden";

    private static bool IsOfficer(WorkflowContext ctx, StaffActor s) => ctx.Officer?.StaffUserId == s.Id;

    /// <summary>The assigned officer, or a supervisor stepping in (Override).</summary>
    private static bool ActsAsOfficer(WorkflowContext ctx, StaffActor s) =>
        s.Has(P.Verify, ctx.App) && (IsOfficer(ctx, s) || s.Has(P.Override, ctx.App));

    private static bool Allowed(WorkflowContext ctx, S to) => StatusFlow.Find(ctx.Settings, ctx.App.Status, to) is not null;

    /// <summary>Null when the staff member may take the action now; otherwise why not.</summary>
    public string? StaffCheck(WorkflowContext ctx, StaffActor s, string action)
    {
        var app = ctx.App;
        var st = app.Status;
        bool Can(string p) => s.Has(p, app);
        switch (action)
        {
            case WorkflowActions.Assign:
                if (!Can(P.Assign)) return Forbidden;
                if (st == S.Draft || StatusFlow.IsTerminal(st)) return "invalidStatus";
                return ctx.Officer is null ? null : "alreadyAssigned";
            case WorkflowActions.Reassign:
                if (!Can(P.Assign)) return Forbidden;
                if (st == S.Draft || StatusFlow.IsTerminal(st)) return "invalidStatus";
                return ctx.Officer is null ? "notAssigned" : null;
            case WorkflowActions.StartVerification:
                if (!ActsAsOfficer(ctx, s)) return Forbidden;
                return st is S.Submitted or S.Resubmitted ? null : "invalidStatus";
            case WorkflowActions.RequestCorrections:
                if (!ActsAsOfficer(ctx, s)) return Forbidden;
                return Allowed(ctx, S.ActionRequired) ? null : "invalidStatus";
            case WorkflowActions.Verify:
                if (!ActsAsOfficer(ctx, s)) return Forbidden;
                if (st != S.UnderVerification) return "invalidStatus";
                return DocumentsReady(ctx) ? null : "documentsNotApproved";
            case WorkflowActions.ApproveDocument or WorkflowActions.RejectDocument or WorkflowActions.WaiveDocument:
                if (!s.Has(P.DocumentsReview, app) || !(IsOfficer(ctx, s) || s.Has(P.Override, app))) return Forbidden;
                return st == S.UnderVerification ? null : "invalidStatus";
            case WorkflowActions.AssignReviewers:
                if (!Can(P.ReviewersAssign)) return Forbidden;
                return st is S.Verified or S.AcademicReview or S.DepartmentReview ? null : "invalidStatus";
            case WorkflowActions.SubmitEvaluation:
                if (!Can(P.EvaluationsSubmit)) return Forbidden;
                if (!ctx.Reviewers.Any(a => a.StaffUserId == s.Id && a.CompletedAt is null)) return "notAssigned";
                return st == S.AcademicReview ? null : "invalidStatus";
            case WorkflowActions.CompleteAcademicReview:
                if (!Can(P.ReviewersAssign)) return Forbidden;
                if (st != S.AcademicReview) return "invalidStatus";
                return AcademicReviewDone(ctx) ? null : "evaluationsPending";
            case WorkflowActions.DepartmentRecommendation:
                if (!Can(P.DepartmentRecommend)) return Forbidden;
                return st is S.AcademicReview or S.DepartmentReview ? null : "invalidStatus";
            case WorkflowActions.ForwardToCommittee:
                if (!Can(P.DepartmentRecommend)) return Forbidden;
                if (st != S.DepartmentReview) return "invalidStatus";
                if (ctx.Settings.RequireDepartmentRecommendation && ctx.DepartmentRecommendation is not
                    (Recommendation.RecommendAcceptance or Recommendation.RecommendConditionalAcceptance or Recommendation.RecommendRejection))
                    return "recommendationRequired";
                return ctx.Settings.InterviewPolicy == InterviewPolicy.Required && !app.Interviews.Any(i => i.Status == InterviewStatus.Completed)
                    ? "interviewRequired" : null;
            case WorkflowActions.ScheduleInterview:
                if (!Can(P.InterviewsSchedule)) return Forbidden;
                return st == S.InterviewRequired ? null : "invalidStatus";
            case WorkflowActions.Decide:
                if (!Can(P.DecisionsMake)) return Forbidden;
                return st is S.CommitteeReview or S.Waitlisted ? null : "invalidStatus";
            case WorkflowActions.Promote:
                if (!Can(P.DecisionsMake) || !Can(P.WaitlistManage)) return Forbidden;
                if (st != S.Waitlisted) return "invalidStatus";
                return SeatsLeft(ctx) is 0 ? "noSeats" : null;
            case WorkflowActions.ChangeWaitlistRank:
                if (!Can(P.WaitlistManage)) return Forbidden;
                return st == S.Waitlisted ? null : "invalidStatus";
            case WorkflowActions.AddCondition:
                if (!Can(P.ConditionsManage)) return Forbidden;
                return st is S.Accepted or S.ConditionallyAccepted or S.OfferAccepted ? null : "invalidStatus";
            case WorkflowActions.Enroll:
                if (!Can(P.Enroll)) return Forbidden;
                if (st != S.OfferAccepted) return "invalidStatus";
                return app.Conditions.Any(c => c.IsMandatory && !WorkflowRules.IsResolved(c.Status)) ? "conditionsPending" : null;
            case WorkflowActions.Return:
                if (ReturnTargets(ctx, s).Count > 0) return null;
                // Someone who could send applications back, but not from here, is told so; anyone else is refused.
                return Can(P.Override) || Can(P.DecisionsMake) || Can(P.DepartmentRecommend) || IsOfficer(ctx, s) ? "noReturnAvailable" : Forbidden;
            case WorkflowActions.Comment:
                return Enum.GetValues<CommentKind>().Any(k => AccessService.PermissionToWrite(k) is { } p && Can(p)) ? null : Forbidden;
            default:
                return Forbidden;
        }
    }

    /// <summary>Earlier stages (and exceptional moves) this staff member may send the application to, each with a justification.</summary>
    public List<S> ReturnTargets(WorkflowContext ctx, StaffActor s)
    {
        var app = ctx.App;
        var list = new List<S>();
        foreach (var t in StatusFlow.Effective(ctx.Settings).Where(t => t.From == app.Status && t.Kind is TransitionKind.Return or TransitionKind.Exceptional))
        {
            var ok = (t.From, t.To) switch
            {
                (S.CommitteeReview, S.DepartmentReview) => s.Has(P.DecisionsMake, app),
                (S.DepartmentReview, S.AcademicReview) => s.Has(P.DepartmentRecommend, app) || s.Has(P.Override, app),
                (S.InterviewRequired, S.DepartmentReview) => s.Has(P.DepartmentRecommend, app) || s.Has(P.Override, app),
                (S.ActionRequired, S.UnderVerification) => ActsAsOfficer(ctx, s),
                (_, S.CommitteeReview) => s.Has(P.DecisionsMake, app) && !app.Offers.Any(o => o.Status == OfferStatus.Accepted),
                _ => s.Has(P.Override, app),
            };
            if (ok) list.Add(t.To);
        }
        return list;
    }

    /// <summary>Null when the applicant may take the action now; otherwise why not.</summary>
    public string? ApplicantCheck(WorkflowContext ctx, string action)
    {
        var app = ctx.App;
        var st = app.Status;
        switch (action)
        {
            case WorkflowActions.Submit:
                return st == S.Draft ? null : "submitted";
            case WorkflowActions.Resubmit or WorkflowActions.EditCorrections:
                if (st != S.ActionRequired || ctx.Correction is not { Status: CorrectionStatus.Open } c) return "invalidStatus";
                return c.Deadline < clock.UtcNow ? "correctionExpired" : null;
            case WorkflowActions.Withdraw:
                return Allowed(ctx, S.Withdrawn) ? null : "invalidStatus";
            case WorkflowActions.AcceptOffer or WorkflowActions.DeclineOffer:
                if (st is not (S.Accepted or S.ConditionallyAccepted) || ctx.PendingOffer is not { } offer) return "invalidStatus";
                if (offer.ExpiresAt < clock.UtcNow) return "offerExpired";
                if (action == WorkflowActions.AcceptOffer && st == S.ConditionallyAccepted && !ctx.Settings.AllowOfferAcceptanceWithPendingConditions)
                    return "conditionsPending";
                return null;
            case WorkflowActions.SendMessage:
                return app.SubmittedAt is null || st is S.Withdrawn or S.Enrolled ? "invalidStatus" : null;
            default:
                return Forbidden;
        }
    }

    /* ---------- available actions ---------- */

    public (List<AvailableAction> Available, List<BlockedAction> Blocked) StaffActions(WorkflowContext ctx, StaffActor s)
    {
        var id = ctx.App.Id;
        var available = new List<AvailableAction>();
        var blocked = new List<BlockedAction>();
        foreach (var action in WorkflowActions.StaffApplicationActions)
        {
            var error = StaffCheck(ctx, s, action);
            if (error is null)
            {
                var options = action switch
                {
                    WorkflowActions.Return => ReturnTargets(ctx, s).Select(x => x.ToString()).ToList(),
                    WorkflowActions.Decide => DecisionOptions(ctx),
                    WorkflowActions.Comment => Enum.GetValues<CommentKind>()
                        .Where(k => AccessService.PermissionToWrite(k) is { } p && s.Has(p, ctx.App)).Select(k => k.ToString()).ToList(),
                    WorkflowActions.DepartmentRecommendation => RecommendationOptions(ctx),
                    _ => null,
                };
                available.Add(new AvailableAction(action, "POST", $"/api/applications/{id}/{Route(action)}", Options: options));
            }
            else if (error is not (Forbidden or "invalidStatus" or "notAssigned" or "alreadyAssigned")) blocked.Add(new BlockedAction(action, error));
        }

        // A review can be changed until verification ends, so each document offers the reviews it does not already have.
        foreach (var d in ctx.App.Documents.Where(d => d.IsCurrent && d.Status != DocumentStatus.Uploaded))
            foreach (var (action, verb, result) in new[]
            {
                (WorkflowActions.ApproveDocument, "approve", DocumentStatus.Approved), (WorkflowActions.RejectDocument, "reject", DocumentStatus.Rejected),
                (WorkflowActions.WaiveDocument, "waive", DocumentStatus.Waived),
            })
                if (d.Status != result && StaffCheck(ctx, s, action) is null) available.Add(new AvailableAction(action, "POST", $"/api/documents/{d.Id}/{verb}", d.Id));

        foreach (var i in ctx.App.Interviews)
        {
            var scheduler = s.Has(P.InterviewsSchedule, ctx.App);
            var panel = i.Participants.FirstOrDefault(p => p.StaffUserId == s.Id);
            if (scheduler && WorkflowRules.IsActive(i.Status))
            {
                available.Add(new AvailableAction(WorkflowActions.UpdateInterview, "PATCH", $"/api/interviews/{i.Id}", i.Id));
                available.Add(new AvailableAction(WorkflowActions.CancelInterview, "POST", $"/api/interviews/{i.Id}/cancel", i.Id));
            }
            if (scheduler && (WorkflowRules.IsActive(i.Status) || i.Status is InterviewStatus.Cancelled or InterviewStatus.NoShow && ctx.App.Status == S.InterviewRequired))
                available.Add(new AvailableAction(WorkflowActions.RescheduleInterview, "POST", $"/api/interviews/{i.Id}/reschedule", i.Id));
            if (WorkflowRules.IsActive(i.Status) && i.StartsAt <= clock.UtcNow && (panel is not null && s.Has(P.InterviewsConduct) || scheduler))
                available.Add(new AvailableAction(WorkflowActions.RecordAttendance, "POST", $"/api/interviews/{i.Id}/attendance", i.Id));
            if (WorkflowRules.IsActive(i.Status) && panel is { SubmittedAt: null } && s.Has(P.InterviewsConduct))
            {
                if (i.StartsAt <= clock.UtcNow) available.Add(new AvailableAction(WorkflowActions.SubmitInterviewEvaluation, "POST", $"/api/interviews/{i.Id}/evaluation", i.Id));
                else blocked.Add(new BlockedAction(WorkflowActions.SubmitInterviewEvaluation, "interviewNotStarted"));
            }
        }

        foreach (var c in ctx.App.Conditions.Where(c => !WorkflowRules.IsResolved(c.Status) && c.Status != ConditionStatus.Expired))
        {
            if (CanVerifyCondition(ctx, s, c)) available.Add(new AvailableAction(WorkflowActions.VerifyCondition, "POST", $"/api/conditions/{c.Id}/verify", c.Id));
            if (s.Has(P.ConditionsManage, ctx.App)) available.Add(new AvailableAction(WorkflowActions.WaiveCondition, "POST", $"/api/conditions/{c.Id}/waive", c.Id));
        }
        return (available, blocked);
    }

    public (List<AvailableAction> Available, List<BlockedAction> Blocked) ApplicantActions(WorkflowContext ctx)
    {
        var id = ctx.App.Id;
        var available = new List<AvailableAction>();
        var blocked = new List<BlockedAction>();
        foreach (var (action, path) in new[]
        {
            (WorkflowActions.Submit, "submit"), (WorkflowActions.EditCorrections, "corrections"), (WorkflowActions.Resubmit, "resubmit"),
            (WorkflowActions.Withdraw, "withdraw"), (WorkflowActions.AcceptOffer, "offer/accept"), (WorkflowActions.DeclineOffer, "offer/decline"),
            (WorkflowActions.SendMessage, "messages"),
        })
        {
            var error = ApplicantCheck(ctx, action);
            if (error is null) available.Add(new AvailableAction(action, action == WorkflowActions.EditCorrections ? "PUT" : "POST", $"/api/applications/{id}/{path}"));
            else if (error is "correctionExpired" or "offerExpired" or "conditionsPending") blocked.Add(new BlockedAction(action, error));
        }
        foreach (var i in ctx.App.Interviews.Where(i => i.Status is InterviewStatus.Scheduled or InterviewStatus.Rescheduled))
            available.Add(new AvailableAction(WorkflowActions.ConfirmInterview, "POST", $"/api/interviews/{i.Id}/confirm", i.Id));
        if (ctx.App.Status is S.Accepted or S.ConditionallyAccepted or S.OfferAccepted)
            foreach (var c in ctx.App.Conditions.Where(c => c.Status is ConditionStatus.Pending or ConditionStatus.Rejected or ConditionStatus.Submitted))
                available.Add(new AvailableAction(WorkflowActions.SubmitConditionEvidence, "POST", $"/api/conditions/{c.Id}/evidence", c.Id));
        return (available, blocked);
    }

    private static string Route(string action) => action switch
    {
        WorkflowActions.StartVerification => "start-verification",
        WorkflowActions.RequestCorrections => "request-corrections",
        WorkflowActions.AssignReviewers => "assign-reviewers",
        WorkflowActions.SubmitEvaluation => "evaluations",
        WorkflowActions.CompleteAcademicReview => "complete-academic-review",
        WorkflowActions.DepartmentRecommendation => "department-recommendation",
        WorkflowActions.ForwardToCommittee => "forward-to-committee",
        WorkflowActions.ScheduleInterview => "interviews",
        WorkflowActions.Decide => "decision",
        WorkflowActions.AddCondition => "conditions",
        WorkflowActions.ChangeWaitlistRank => "waitlist-rank",
        WorkflowActions.Comment => "comments",
        _ => action,
    };

    private static List<string> DecisionOptions(WorkflowContext ctx) =>
        Enum.GetValues<DecisionOutcome>().Where(o => Allowed(ctx, WorkflowRules.ToStatus(o))).Select(o => o.ToString()).ToList();

    private static List<string> RecommendationOptions(WorkflowContext ctx)
    {
        var list = new List<Recommendation>();
        if (ctx.App.Status == S.DepartmentReview)
            list.AddRange([Recommendation.RecommendAcceptance, Recommendation.RecommendConditionalAcceptance, Recommendation.RecommendRejection, Recommendation.RequestFurtherReview]);
        if (Allowed(ctx, S.InterviewRequired)) list.Add(Recommendation.RecommendInterview);
        return list.Select(r => r.ToString()).ToList();
    }

    /* ---------- shared rules ---------- */

    /// <summary>Every current document has been approved or waived (when the workflow requires approval).</summary>
    private static bool DocumentsReady(WorkflowContext ctx) =>
        !ctx.Settings.RequireDocumentApproval
        || ctx.App.Documents.Where(d => d.IsCurrent && d.Key != ConditionEvidenceKey).All(d => WorkflowRules.IsAccepted(d.Status));

    /// <summary>Every assigned reviewer has submitted, and at least the configured number have.</summary>
    private static bool AcademicReviewDone(WorkflowContext ctx)
    {
        var active = ctx.Reviewers.ToList();
        return active.All(a => a.CompletedAt is not null) && active.Count(a => a.CompletedAt is not null) >= ctx.Settings.MinimumReviewers;
    }

    /// <summary>Seats left in the program for this cycle; null when there is no limit.</summary>
    private int? SeatsLeft(WorkflowContext ctx)
    {
        if (!ctx.Settings.EnforceCapacity || ctx.Intake?.Capacity is not { } capacity) return null;
        var holding = StatusFlow.SeatHolding.ToList();
        var taken = db.Applications.Count(a => a.CycleId == ctx.App.CycleId && a.Program == ctx.App.Program && holding.Contains(a.Status) && a.Id != ctx.App.Id);
        return Math.Max(0, capacity - taken);
    }

    private static bool CanVerifyCondition(WorkflowContext ctx, StaffActor s, AdmissionCondition c) =>
        s.Has(P.ConditionsVerify, ctx.App) && (c.VerifierId is null || c.VerifierId == s.Id || s.Has(P.ConditionsManage, ctx.App) || s.Has(P.Override, ctx.App))
        || s.Has(P.ConditionsManage, ctx.App);

    /// <summary>The whole history of an application, oldest first (callers check access first).</summary>
    public Task<List<ApplicationEvent>> EventsAsync(int id, CancellationToken ct) =>
        db.Events.AsNoTracking().Where(e => e.ApplicationId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);

    /* ---------- comments ---------- */

    public async Task<ApplicationComment> AddCommentAsync(int id, StaffActor s, string? kindValue, string? body, CancellationToken ct)
    {
        var ctx = await LoadForStaffAsync(id, s, ct);
        var kind = ParseEnum<CommentKind>(kindValue, "kind");
        if (AccessService.PermissionToWrite(kind) is not { } permission || !s.Has(permission, ctx.App)) throw WorkflowException.Forbidden();
        var comment = new ApplicationComment
        {
            ApplicationId = id, Kind = kind, AuthorStaffId = s.Id, AuthorName = s.Name, Body = Required(body, "body", 4000), CreatedAt = clock.UtcNow,
        };
        db.Comments.Add(comment);
        if (kind == CommentKind.ApplicantMessage)
        {
            Record(ctx.App, "message", s.AsActor, visibility: EventVisibility.Internal);
            await notify.ApplicantAsync(NotificationEvents.Message, ctx.App, new() { ["message"] = comment.Body }, ct);
        }
        await SaveAsync(ct);
        return comment;
    }

    public async Task<ApplicationComment> AddApplicantMessageAsync(int id, int applicantId, string? body, CancellationToken ct)
    {
        var ctx = await LoadForApplicantAsync(id, applicantId, ct);
        Ensure(ApplicantCheck(ctx, WorkflowActions.SendMessage));
        var comment = new ApplicationComment
        {
            ApplicationId = id, Kind = CommentKind.ApplicantMessage, AuthorApplicantId = applicantId, Body = Required(body, "body", 4000), CreatedAt = clock.UtcNow,
        };
        db.Comments.Add(comment);
        if (ctx.Officer is { } officer)
            await notify.StaffAsync(NotificationEvents.ApplicantMessage, ctx.App, [officer.StaffUserId], ct: ct);
        await SaveAsync(ct);
        return comment;
    }
}
