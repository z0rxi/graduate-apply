using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

/* ---------- what the applicant sees ----------
 * These records are the only shapes applicant endpoints return. They are explicit types, not entities or
 * anonymous objects, so no internal field (internal notes, justifications, reviewer comments, scores,
 * staff names) can reach an applicant through a nested object. */

public sealed record ApplicantStatusDto(
    int ApplicationId, string? Reference, string Status, string Group, string LabelAr, string LabelEn, DateTime? SubmittedAt,
    DateTime? StatusChangedAt, int Version, ApplicantDecisionDto? Decision, ApplicantOfferDto? Offer, int OpenConditions,
    ApplicantCorrectionDto? Correction, ApplicantInterviewDto? NextInterview, IReadOnlyList<AvailableAction> AvailableActions);

public sealed record ApplicantDecisionDto(string Outcome, DateTime DecidedAt, string? Message);

public sealed record ApplicantOfferDto(int Id, string Status, bool IsConditional, DateTime IssuedAt, DateTime ExpiresAt, DateTime? RespondedAt);

public sealed record ApplicantCorrectionDto(int Id, string Status, DateTime RequestedAt, DateTime Deadline, string Instructions,
    DateTime? RespondedAt, IReadOnlyList<ApplicantCorrectionItemDto> Items);

public sealed record ApplicantCorrectionItemDto(int Id, string Kind, string Key, string? Instructions, bool Resolved);

public sealed record ApplicantInterviewDto(int Id, string Status, DateTime StartsAt, int DurationMinutes, string TimeZone, string Mode,
    string? Location, string? MeetingUrl, DateTime? ConfirmedAt);

public sealed record ApplicantConditionDto(int Id, string Title, string? Description, DateTime? Deadline, bool Mandatory, string Status,
    string? Feedback, DateTime? EvidenceSubmittedAt, DateTime? CompletedAt);

public sealed record ApplicantTimelineDto(DateTime At, string Action, string By, string? FromStatus, string? ToStatus, string? Note);

public sealed record ApplicantMessageDto(int Id, string From, string Body, DateTime At);

public sealed record ApplicantDocumentDto(int Id, string Key, string Name, int Version, bool IsCurrent, string Status, string? Reason, DateTime UploadedAt);

/// <summary>Read models for the applicant and for staff, filtered by who is asking.</summary>
public sealed class WorkflowViews(AppDbContext db, WorkflowService workflow, AccessService access, AdmissionsClock clock)
{
    /* ---------- applicant ---------- */

    public async Task<ApplicantStatusDto> ApplicantStatusAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await workflow.LoadForApplicantAsync(id, applicantId, ct);
        var app = ctx.App;
        var decision = await CurrentDecisionAsync(id, ct);
        var label = StatusFlow.Labels[app.Status];
        return new ApplicantStatusDto(
            app.Id, app.Reference, app.Status.ToString(), StatusFlow.Group(app.Status), label.Ar, label.En, app.SubmittedAt, app.StatusChangedAt,
            app.Version, decision is null ? null : Decision(decision), ctx.CurrentOffer is { } o ? Offer(o) : null,
            app.Conditions.Count(c => c.Kind == ConditionKind.Admission && !WorkflowRules.IsResolved(c.Status) && c.Status != ConditionStatus.Expired),
            ctx.Correction is { } c ? Correction(c) : null,
            ctx.ActiveInterviews.OrderBy(i => i.StartsAt).Select(Interview).FirstOrDefault(),
            workflow.ApplicantActions(ctx).Available);
    }

    public async Task<IReadOnlyList<ApplicantTimelineDto>> ApplicantTimelineAsync(int id, int applicantId, CancellationToken ct)
    {
        await workflow.LoadForApplicantAsync(id, applicantId, ct);
        var events = await db.Events.AsNoTracking()
            .Where(e => e.ApplicationId == id && e.Visibility == EventVisibility.Applicant)
            .OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        return events.Select(e => new ApplicantTimelineDto(e.At, e.Action,
            e.ActorType switch { ActorType.Applicant => "applicant", ActorType.System => "system", _ => "admissions" },
            e.FromStatus?.ToString(), e.ToStatus?.ToString(), e.PublicNote)).ToList();
    }

    public async Task<IReadOnlyList<ApplicantCorrectionDto>> ApplicantCorrectionsAsync(int id, int applicantId, CancellationToken ct)
    {
        await workflow.LoadForApplicantAsync(id, applicantId, ct);
        var list = await db.Corrections.AsNoTracking().Include(c => c.Items).Where(c => c.ApplicationId == id)
            .OrderByDescending(c => c.Id).ToListAsync(ct);
        return list.Select(Correction).ToList();
    }

    public async Task<IReadOnlyList<ApplicantInterviewDto>> ApplicantInterviewsAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await workflow.LoadForApplicantAsync(id, applicantId, ct);
        return ctx.App.Interviews.Where(i => i.Status != InterviewStatus.PendingScheduling)
            .OrderByDescending(i => i.StartsAt).Select(Interview).ToList();
    }

    public async Task<object> ApplicantOfferAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await workflow.LoadForApplicantAsync(id, applicantId, ct);
        var decision = await CurrentDecisionAsync(id, ct);
        return new
        {
            applicationId = id,
            status = ctx.App.Status.ToString(),
            decision = decision is null ? null : Decision(decision),
            offer = ctx.CurrentOffer is { } o ? Offer(o) : null,
        };
    }

    public async Task<IReadOnlyList<ApplicantConditionDto>> ApplicantConditionsAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await workflow.LoadForApplicantAsync(id, applicantId, ct);
        return ctx.App.Conditions.OrderBy(c => c.Id).Select(c => new ApplicantConditionDto(c.Id, c.Title, c.Description, c.Deadline, c.IsMandatory,
            c.Status.ToString(), c.ApplicantFeedback, c.EvidenceSubmittedAt, c.CompletedAt)).ToList();
    }

    /// <summary>Messages between the applicant and admissions. Internal, department and committee comments are never included.</summary>
    public async Task<IReadOnlyList<ApplicantMessageDto>> ApplicantMessagesAsync(int id, int applicantId, CancellationToken ct)
    {
        await workflow.LoadForApplicantAsync(id, applicantId, ct);
        var list = await db.Comments.AsNoTracking()
            .Where(c => c.ApplicationId == id && (c.Kind == CommentKind.ApplicantMessage || c.Kind == CommentKind.CorrectionInstruction))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct);
        return list.Select(c => new ApplicantMessageDto(c.Id, c.AuthorApplicantId is null ? "admissions" : "applicant", c.Body, c.CreatedAt)).ToList();
    }

    /// <summary>Every version of every document, with its review status and any reason given to the applicant.</summary>
    public async Task<IReadOnlyList<ApplicantDocumentDto>> ApplicantDocumentsAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await workflow.LoadForApplicantAsync(id, applicantId, ct);
        return ctx.App.Documents.OrderBy(d => d.Key).ThenBy(d => d.Version)
            .Select(d => new ApplicantDocumentDto(d.Id, d.Key, d.FileName, d.Version, d.IsCurrent, d.Status.ToString(), d.ReviewReason, d.UploadedAt))
            .ToList();
    }

    private Task<AdmissionDecision?> CurrentDecisionAsync(int id, CancellationToken ct) =>
        db.Decisions.AsNoTracking().Where(d => d.ApplicationId == id && d.IsCurrent).OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct);

    private static ApplicantDecisionDto Decision(AdmissionDecision d) => new(d.Outcome.ToString(), d.DecidedAt, d.ApplicantMessage);

    private static ApplicantOfferDto Offer(AdmissionOffer o) => new(o.Id, o.Status.ToString(), o.IsConditional, o.IssuedAt, o.ExpiresAt, o.RespondedAt);

    private static ApplicantCorrectionDto Correction(CorrectionRequest c) => new(c.Id, c.Status.ToString(), c.RequestedAt, c.Deadline, c.Instructions,
        c.RespondedAt, c.Items.OrderBy(i => i.Id).Select(i => new ApplicantCorrectionItemDto(i.Id, i.Kind.ToString(), i.Key, i.Instructions, i.Resolved)).ToList());

    private static ApplicantInterviewDto Interview(Interview i) => new(i.Id, i.Status.ToString(), i.StartsAt, i.DurationMinutes, i.TimeZone,
        i.Mode.ToString(), i.Location, i.MeetingUrl, i.ApplicantConfirmedAt);

    /* ---------- staff ---------- */

    /// <summary>
    /// The workflow side of an application for staff: assignments, documents, corrections, evaluations,
    /// interviews, decisions, offers, conditions, waitlist, enrollment, comments and the internal timeline,
    /// each filtered by the caller's permissions, plus the actions they can take.
    /// </summary>
    public async Task<object> StaffWorkflowAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await workflow.LoadForStaffAsync(id, s, ct);
        var app = ctx.App;
        var (available, blocked) = workflow.StaffActions(ctx, s);
        var staffNames = await db.Staff.AsNoTracking().Select(x => new { x.Id, x.DisplayName }).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        string? Name(int? sid) => sid is { } v ? staffNames.GetValueOrDefault(v) : null;

        var corrections = await db.Corrections.AsNoTracking().Include(c => c.Items).Where(c => c.ApplicationId == id).OrderByDescending(c => c.Id).ToListAsync(ct);
        var reviews = await db.DocumentReviews.AsNoTracking().Where(r => r.ApplicationId == id).OrderBy(r => r.Id).ToListAsync(ct);
        var decisions = await db.Decisions.AsNoTracking().Where(d => d.ApplicationId == id).OrderByDescending(d => d.Id).ToListAsync(ct);
        var waitlist = await db.Waitlist.AsNoTracking().Where(w => w.ApplicationId == id).OrderByDescending(w => w.Id).FirstOrDefaultAsync(ct);
        var waitlistSize = waitlist is null ? 0 : await db.Waitlist.CountAsync(w => w.CycleId == waitlist.CycleId && w.Program == waitlist.Program && w.Status == WaitlistStatus.Active, ct);
        var enrollment = await db.Enrollments.AsNoTracking().FirstOrDefaultAsync(e => e.ApplicationId == id, ct);
        var comments = (await db.Comments.AsNoTracking().Where(c => c.ApplicationId == id).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct))
            .Where(c => AccessService.CanRead(s, app, c.Kind)).ToList();
        var events = await db.Events.AsNoTracking().Where(e => e.ApplicationId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);

        var evaluations = await db.Evaluations.AsNoTracking().Include(x => x.Scores).Include(x => x.Reviewer)
            .Where(x => x.ApplicationId == id).OrderBy(x => x.SubmittedAt).ToListAsync(ct);
        var seesAllEvaluations = s.Has(P.EvaluationsViewAll, app);
        var visibleEvaluations = seesAllEvaluations
            || (evaluations.Any(x => x.ReviewerId == s.Id) && ctx.Settings.ReviewersSeeOthersAfterSubmit)
            ? evaluations : evaluations.Where(x => x.ReviewerId == s.Id).ToList();
        var departmentReviews = seesAllEvaluations || s.Has(P.DepartmentRecommend, app) || s.Has(P.DecisionsMake, app)
            ? await db.Reviews.AsNoTracking().Include(r => r.Reviewer).Where(r => r.ApplicationId == id).OrderByDescending(r => r.Id).ToListAsync(ct)
            : [];
        var seesInterviewEvaluations = seesAllEvaluations || s.Has(P.InterviewsSchedule, app) || s.Has(P.DecisionsMake, app);
        var seesDocuments = s.Has(P.DocumentsView, app);
        var seesJustification = s.Has(P.DecisionsMake, app) || s.Has(P.ViewAll, app) || s.Has(P.Enroll, app);
        var label = StatusFlow.Labels[app.Status];

        return new
        {
            applicationId = app.Id,
            app.Reference,
            status = app.Status.ToString(),
            group = StatusFlow.Group(app.Status),
            label = new { ar = label.Ar, en = label.En },
            app.StatusChangedAt,
            app.SubmittedAt,
            app.Department,
            app.Program,
            cycle = app.Cycle is null ? null : new { app.Cycle.Id, app.Cycle.Name, app.Cycle.AcademicYear, app.Cycle.Semester },
            app.Version,
            app.WorkflowVersionId,
            settings = new
            {
                ctx.Settings.MinimumReviewers, interviewPolicy = ctx.Settings.InterviewPolicy.ToString(), ctx.Settings.RequireDepartmentRecommendation,
                ctx.Settings.ConditionalAcceptanceEnabled, ctx.Settings.WaitlistEnabled, ctx.Settings.AllowOfferAcceptanceWithPendingConditions,
                criteria = ctx.Settings.Criteria.Select(c => new { c.Key, c.NameAr, c.NameEn, c.Weight, c.MaxScore }),
            },
            seats = ctx.Intake is null ? null : new
            {
                capacity = ctx.Intake.Capacity,
                taken = await db.Applications.CountAsync(a => a.CycleId == app.CycleId && a.Program == app.Program && StatusFlow.SeatHolding.Contains(a.Status), ct),
            },
            availableActions = available,
            blockedActions = blocked,
            officer = ctx.Officer is { } o ? new { o.StaffUserId, name = o.StaffUser?.DisplayName, o.AssignedAt } : null,
            assignments = app.Assignments.OrderBy(a => a.Id).Select(a => new
            {
                a.Id, kind = a.Kind.ToString(), a.StaffUserId, name = a.StaffUser?.DisplayName, a.AssignedAt, assignedBy = a.AssignedById is null ? "system" : Name(a.AssignedById),
                a.Reason, a.CompletedAt, a.EndedAt, endedBy = Name(a.EndedById), a.EndReason, active = a.EndedAt is null,
            }),
            documents = !seesDocuments ? null : app.Documents.OrderBy(d => d.Key).ThenBy(d => d.Version).Select(d => new
            {
                d.Id, d.Key, d.FileName, d.ContentType, d.Size, d.Version, d.IsCurrent, status = d.Status.ToString(), d.ReviewReason,
                d.ReviewedAt, reviewedBy = Name(d.ReviewedById), d.UploadedAt, d.SupersededAt, d.CorrectionRequestId,
            }),
            documentReviews = !seesDocuments ? null : reviews.Select(r => new
            {
                r.Id, r.DocumentId, decision = r.Decision.ToString(), r.Reason, r.InternalNote, reviewedBy = Name(r.ReviewedById), r.ReviewedAt,
            }),
            corrections = corrections.Select(c => new
            {
                c.Id, status = c.Status.ToString(), c.RequestedAt, requestedBy = Name(c.RequestedById), c.Deadline, c.Instructions, c.InternalNote,
                returnTo = c.ReturnToStatus?.ToString(), c.RespondedAt, c.ClosedAt,
                items = c.Items.OrderBy(i => i.Id).Select(i => new { i.Id, kind = i.Kind.ToString(), i.Key, i.Instructions, i.Resolved, i.ResolvedAt, i.PreviousValue, i.NewValue }),
            }),
            evaluations = new
            {
                required = ctx.Settings.MinimumReviewers,
                assigned = ctx.Reviewers.Count(),
                submitted = ctx.Reviewers.Count(a => a.CompletedAt is not null),
                hidden = evaluations.Count - visibleEvaluations.Count,
                averageScore = seesAllEvaluations && evaluations.Any(x => x.WeightedScore is not null)
                    ? Math.Round(evaluations.Where(x => x.WeightedScore is not null).Average(x => x.WeightedScore!.Value), 1) : (double?)null,
                items = visibleEvaluations.Select(WorkflowService.EvaluationDto),
            },
            departmentRecommendations = departmentReviews.Select(r => new
            {
                r.Id, recommendation = r.Recommendation.ToString(), r.Comments, reviewer = r.Reviewer?.DisplayName, r.CreatedAt, r.IsCurrent,
            }),
            interviews = app.Interviews.OrderByDescending(i => i.StartsAt).Select(i => new
            {
                i.Id, status = i.Status.ToString(), i.StartsAt, i.DurationMinutes, i.TimeZone, mode = i.Mode.ToString(), i.Location, i.MeetingUrl,
                i.ApplicantConfirmedAt, i.Attended, i.CancelReason, i.RescheduleCount, i.Version,
                participants = i.Participants.Select(p => new
                {
                    p.StaffUserId, name = p.StaffUser?.DisplayName, submitted = p.SubmittedAt is not null, p.SubmittedAt,
                    score = seesInterviewEvaluations || p.StaffUserId == s.Id ? p.Score : null,
                    recommendation = seesInterviewEvaluations || p.StaffUserId == s.Id ? p.Recommendation?.ToString() : null,
                    comments = seesInterviewEvaluations || p.StaffUserId == s.Id ? p.Comments : null,
                }),
            }),
            decisions = decisions.Select(d => new
            {
                d.Id, outcome = d.Outcome.ToString(), d.DecidedAt, decidedBy = d.DecidedByName,
                // The committee's reasoning is for the committee, supervisors and the registrar.
                internalJustification = seesJustification ? d.InternalJustification : null,
                d.ApplicantMessage, d.IsCurrent, d.SupersededAt,
            }),
            offers = app.Offers.OrderByDescending(x => x.Id).Select(x => new
            {
                x.Id, x.DecisionId, status = x.Status.ToString(), x.IsConditional, x.IssuedAt, x.ExpiresAt, x.RespondedAt, x.ReminderSentAt,
            }),
            conditions = app.Conditions.OrderBy(c => c.Id).Select(c => new
            {
                c.Id, kind = c.Kind.ToString(), c.Title, c.Description, c.Deadline, mandatory = c.IsMandatory, status = c.Status.ToString(),
                c.EvidenceDocumentId, c.EvidenceNote, c.EvidenceSubmittedAt, c.VerifierId, verifier = Name(c.VerifierId), c.VerifiedAt,
                verifiedBy = Name(c.VerifiedById), c.ReviewerComments, c.ApplicantFeedback, c.CompletedAt, c.CreatedAt, createdBy = Name(c.CreatedById),
            }),
            waitlist = waitlist is null ? null : new { waitlist.Rank, of = waitlistSize, waitlist.Score, status = waitlist.Status.ToString(), waitlist.CreatedAt },
            enrollment = enrollment is null ? null : new { enrollment.StudentId, enrollment.EnrolledAt, enrolledBy = Name(enrollment.EnrolledById), enrollment.Notes },
            comments = comments.Select(c => new
            {
                c.Id, kind = c.Kind.ToString(), author = c.AuthorApplicantId is null ? c.AuthorName : "applicant", c.Body, c.CreatedAt,
            }),
            timeline = events.Select(TimelineItem),
        };
    }

    /// <summary>
    /// Who can be picked for this application in a role (officer, reviewer or interviewer): active, holding the role
    /// for its department and program, and without a conflict of interest. Only for those who make that choice.
    /// </summary>
    public async Task<object> EligibleStaffAsync(int id, StaffActor s, string? role, CancellationToken ct)
    {
        var permission = role switch
        {
            Roles.AdmissionOfficer => P.Assign,
            Roles.AcademicReviewer => P.ReviewersAssign,
            Roles.Interviewer => P.InterviewsSchedule,
            _ => throw WorkflowException.Fields(new() { ["role"] = "invalid" }),
        };
        var ctx = await workflow.LoadForStaffAsync(id, s, ct);
        var app = ctx.App;
        if (!s.Has(permission, app)) throw WorkflowException.Forbidden();
        var now = clock.UtcNow;
        var officerStages = StatusFlow.OfficerStages.ToList();
        var active = new[] { InterviewStatus.Scheduled, InterviewStatus.Confirmed, InterviewStatus.Rescheduled };
        var rows = await access.StaffWithRole(role!, app.Department, app.Program)
            .Select(x => new
            {
                x.Id, x.DisplayName, x.CivilId, x.Email, x.MaxWorkload,
                available = x.IsAvailable && (x.UnavailableUntil == null || x.UnavailableUntil <= now),
                openApplications = db.Assignments.Count(a => a.StaffUserId == x.Id && a.Kind == AssignmentKind.Officer && a.EndedAt == null && officerStages.Contains(a.Application.Status)),
                pendingEvaluations = db.Assignments.Count(a => a.StaffUserId == x.Id && a.Kind == AssignmentKind.AcademicReviewer && a.EndedAt == null && a.CompletedAt == null),
                pendingInterviews = db.InterviewParticipants.Count(p => p.StaffUserId == x.Id && p.SubmittedAt == null && active.Contains(p.Interview.Status)),
            })
            .OrderBy(x => x.DisplayName).ToListAsync(ct);
        var conflicted = await db.Conflicts.Where(c => c.ApplicantId == app.ApplicantId).Select(c => c.StaffUserId).ToListAsync(ct);
        return new
        {
            role,
            items = rows.Where(r => !conflicted.Contains(r.Id) && (r.CivilId is null || r.CivilId != app.Applicant.CivilId)
                    && (string.IsNullOrWhiteSpace(r.Email) || Text.NormalizeEmail(r.Email) != app.Applicant.NormalizedEmail))
                .Select(r => new { staffUserId = r.Id, name = r.DisplayName, r.available, r.MaxWorkload, r.openApplications, r.pendingEvaluations, r.pendingInterviews }),
        };
    }

    /// <summary>The internal timeline plus the audit records about this application (supervisors and auditors).</summary>
    public async Task<object> AuditHistoryAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await workflow.LoadForStaffAsync(id, s, ct);
        if (!s.Has(P.AuditView) && !s.Has(P.ViewAll, ctx.App)) throw WorkflowException.Forbidden();
        var key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var events = await db.Events.AsNoTracking().Where(e => e.ApplicationId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityType == "Application" && a.EntityId == key).OrderBy(a => a.Id).ToListAsync(ct);
        return new
        {
            applicationId = id,
            events = events.Select(TimelineItem),
            audit = audit.Select(a => new { a.Id, a.At, a.ActorName, a.Action, a.DataJson }),
        };
    }

    private static object TimelineItem(ApplicationEvent e) => new
    {
        e.Id, e.At, e.Action, actorType = e.ActorType.ToString(), by = e.StaffName, from = e.FromStatus?.ToString(), to = e.ToStatus?.ToString(),
        e.Reason, e.PublicNote, visibility = e.Visibility.ToString(), data = e.DataJson, e.Stage, e.Decision,
    };

    /// <summary>The caller's view of what they can do now (the backend still checks each action on its own).</summary>
    public async Task<object> AvailableActionsAsync(int id, CancellationToken ct, bool asApplicant)
    {
        if (asApplicant)
        {
            var ctx = await workflow.LoadForApplicantAsync(id, access.ApplicantId(), ct);
            var (available, blocked) = workflow.ApplicantActions(ctx);
            return new { applicationId = id, currentStatus = ctx.App.Status.ToString(), version = ctx.App.Version, availableActions = available, blockedActions = blocked };
        }
        var s = await access.StaffAsync(ct);
        var sctx = await workflow.LoadForStaffAsync(id, s, ct);
        var (a, b) = workflow.StaffActions(sctx, s);
        return new { applicationId = id, currentStatus = sctx.App.Status.ToString(), version = sctx.App.Version, availableActions = a, blockedActions = b };
    }
}
