using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>Academic review: reviewers, their independent evaluations, the department's recommendation.</summary>
public sealed partial class WorkflowService
{
    /// <summary>
    /// The department head assigns one or more reviewers. From Verified this starts the academic review; from
    /// Department Review it sends the application back for further review (with a reason).
    /// </summary>
    public async Task<Application> AssignReviewersAsync(int id, StaffActor s, List<int>? reviewerIds, string? reason, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.AssignReviewers, ct);
        var app = ctx.App;
        var ids = (reviewerIds ?? []).Distinct().ToList();
        if (ids.Count == 0 && (ctx.Settings.MinimumReviewers > 0 || app.Status != S.Verified))
            throw WorkflowException.Fields(new() { ["reviewerIds"] = "required" });
        if (ids.Count > 10) throw WorkflowException.Fields(new() { ["reviewerIds"] = "tooMany" });

        var eligible = await access.StaffWithRole(Roles.AcademicReviewer, app.Department, app.Program)
            .Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.CivilId, x.Email }).ToListAsync(ct);
        var conflicted = await db.Conflicts.Where(c => c.ApplicantId == app.ApplicantId).Select(c => c.StaffUserId).ToListAsync(ct);
        foreach (var rid in ids)
        {
            var r = eligible.FirstOrDefault(x => x.Id == rid) ?? throw WorkflowException.Fields(new() { ["reviewerIds"] = "notEligible" });
            if (conflicted.Contains(rid) || r.CivilId == app.Applicant.CivilId
                || (!string.IsNullOrWhiteSpace(r.Email) && Text.NormalizeEmail(r.Email) == app.Applicant.NormalizedEmail))
                throw WorkflowException.Forbidden("conflictOfInterest");
            if (ctx.Reviewers.Any(a => a.StaffUserId == rid && a.CompletedAt is null)) throw new WorkflowException("alreadyAssigned");
        }

        foreach (var rid in ids)
            app.Assignments.Add(new ApplicationAssignment
            {
                StaffUserId = rid, Kind = AssignmentKind.AcademicReviewer, AssignedAt = clock.UtcNow, AssignedById = s.Id, Reason = Clip(reason),
            });
        if (ids.Count > 0) Record(app, "reviewersAssigned", s.AsActor, reason: reason, data: new { reviewerIds = ids });
        if (app.Status is S.Verified or S.DepartmentReview)
            Move(ctx, S.AcademicReview, s.AsActor, app.Status == S.Verified ? "academicReviewStarted" : "furtherReviewRequested", reason: reason);
        await notify.StaffAsync(NotificationEvents.ReviewerAssigned, app, ids, ct: ct);
        await TryCompleteAcademicReviewAsync(ctx, Actor.System, ct);
        await SaveAsync(ct);
        return app;
    }

    /// <summary>One reviewer's evaluation: a score per configured criterion, a recommendation and internal comments.</summary>
    public async Task<AcademicEvaluation> SubmitEvaluationAsync(int id, StaffActor s, Dictionary<string, double>? scores, string? recommendation,
        string? comments, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.SubmitEvaluation, ct);
        var assignment = ctx.Reviewers.First(a => a.StaffUserId == s.Id && a.CompletedAt is null);
        var rec = ParseEnum<Recommendation>(recommendation, "recommendation");
        var criteria = ctx.Settings.Criteria;
        scores ??= [];
        var e = new Dictionary<string, string>();
        foreach (var c in criteria)
        {
            if (!scores.TryGetValue(c.Key, out var v)) e[$"scores.{c.Key}"] = "required";
            else if (v < 0 || v > c.MaxScore || double.IsNaN(v)) e[$"scores.{c.Key}"] = "range";
        }
        foreach (var k in scores.Keys.Where(k => criteria.All(c => c.Key != k))) e[$"scores.{k}"] = "unknown";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        double? weighted = criteria.Count == 0 ? null
            : Math.Round(criteria.Sum(c => scores[c.Key] / c.MaxScore * c.Weight) / criteria.Sum(c => c.Weight) * 100, 1);
        var evaluation = new AcademicEvaluation
        {
            ApplicationId = id, AssignmentId = assignment.Id, ReviewerId = s.Id, Recommendation = rec, Comments = Clip(comments, 4000),
            WeightedScore = weighted, SubmittedAt = clock.UtcNow,
            Scores = criteria.Select(c => new EvaluationScore { CriterionKey = c.Key, Score = scores[c.Key], MaxScore = c.MaxScore, Weight = c.Weight }).ToList(),
        };
        db.Evaluations.Add(evaluation);
        assignment.CompletedAt = clock.UtcNow;
        Record(ctx.App, "evaluationSubmitted", s.AsActor, data: new { recommendation = rec.ToString(), score = weighted });
        await TryCompleteAcademicReviewAsync(ctx, Actor.System, ct);
        await SaveAsync(ct);
        return evaluation;
    }

    /// <summary>The department head closes the academic review by hand (for example when no reviewers are required).</summary>
    public async Task<Application> CompleteAcademicReviewAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.CompleteAcademicReview, ct);
        await TryCompleteAcademicReviewAsync(ctx, s.AsActor, ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>
    /// Once every reviewer has submitted (and enough have), the application moves on: to an interview when the
    /// program requires one, otherwise to the department's review. The scores never decide anything themselves.
    /// </summary>
    private async Task TryCompleteAcademicReviewAsync(WorkflowContext ctx, Actor actor, CancellationToken ct)
    {
        if (ctx.App.Status != S.AcademicReview || !AcademicReviewDone(ctx)) return;
        if (ctx.Settings.InterviewPolicy == InterviewPolicy.Required && !ctx.App.Interviews.Any(i => i.Status == InterviewStatus.Completed))
            Move(ctx, S.InterviewRequired, actor, "interviewRequired");
        else
            Move(ctx, S.DepartmentReview, actor, "academicReviewCompleted");
        await notify.RoleAsync(NotificationEvents.ReadyForDepartment, ctx.App, Roles.DepartmentHead, ct: ct);
    }

    /// <summary>
    /// The department head's recommendation. RecommendInterview sends the application to an interview and
    /// RequestFurtherReview back to academic review; the others are recorded for the committee.
    /// </summary>
    public async Task<ApplicationReview> DepartmentRecommendationAsync(int id, StaffActor s, string? recommendation, string? comments, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.DepartmentRecommendation, ct);
        var rec = ParseEnum<Recommendation>(recommendation, "recommendation");
        var app = ctx.App;
        if (app.Status == S.AcademicReview && rec != Recommendation.RecommendInterview) throw new WorkflowException("evaluationsPending");
        if (rec == Recommendation.RecommendInterview && !Allowed(ctx, S.InterviewRequired)) throw new WorkflowException("interviewsDisabled");
        if (rec == Recommendation.RequestFurtherReview) Required(comments, "comments");

        foreach (var old in await db.Reviews.Where(r => r.ApplicationId == id && r.Kind == ReviewKind.Department && r.IsCurrent).ToListAsync(ct))
            old.IsCurrent = false;
        var review = new ApplicationReview
        {
            ApplicationId = id, Kind = ReviewKind.Department, ReviewerId = s.Id, Recommendation = rec, Comments = Clip(comments, 4000), CreatedAt = clock.UtcNow,
        };
        db.Reviews.Add(review);
        ctx.DepartmentRecommendation = rec;
        Record(app, "departmentRecommendation", s.AsActor, data: new { recommendation = rec.ToString() });
        if (rec == Recommendation.RecommendInterview) Move(ctx, S.InterviewRequired, s.AsActor, "interviewRequested", reason: comments);
        else if (rec == Recommendation.RequestFurtherReview) Move(ctx, S.AcademicReview, s.AsActor, "furtherReviewRequested", reason: comments);
        await SaveAsync(ct);
        return review;
    }

    public async Task<Application> ForwardToCommitteeAsync(int id, StaffActor s, string? comment, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.ForwardToCommittee, ct);
        Move(ctx, S.CommitteeReview, s.AsActor, "forwardedToCommittee", reason: comment);
        await notify.RoleAsync(NotificationEvents.ForwardedToCommittee, ctx.App, Roles.AdmissionsCommittee, ct: ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>
    /// Evaluations the caller may see. Reviewers see only their own until they have submitted it (and, if the
    /// workflow allows, the others' afterwards); the department head, committee and supervisors see all.
    /// </summary>
    public async Task<object> EvaluationsAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await LoadForStaffAsync(id, s, ct);
        var all = await db.Evaluations.AsNoTracking().Include(x => x.Scores).Include(x => x.Reviewer)
            .Where(x => x.ApplicationId == id).OrderBy(x => x.SubmittedAt).ToListAsync(ct);
        var seesAll = s.Has(P.EvaluationsViewAll, ctx.App);
        if (!seesAll && !s.Has(P.EvaluationsSubmit)) throw WorkflowException.Forbidden();
        var own = all.Where(x => x.ReviewerId == s.Id).ToList();
        var visible = seesAll || (own.Count > 0 && ctx.Settings.ReviewersSeeOthersAfterSubmit) ? all : own;
        var assigned = ctx.App.Assignments.Where(a => a.Kind == AssignmentKind.AcademicReviewer && a.EndedAt is null).ToList();
        return new
        {
            applicationId = id,
            criteria = ctx.Settings.Criteria,
            summary = new
            {
                required = ctx.Settings.MinimumReviewers,
                assigned = assigned.Count,
                submitted = assigned.Count(a => a.CompletedAt is not null),
                pending = assigned.Where(a => a.CompletedAt is null).Select(a => new { a.StaffUserId, name = a.StaffUser.DisplayName, a.AssignedAt }),
                averageScore = seesAll && all.Any(x => x.WeightedScore is not null) ? Math.Round(all.Where(x => x.WeightedScore is not null).Average(x => x.WeightedScore!.Value), 1) : (double?)null,
                hidden = all.Count - visible.Count,
            },
            evaluations = visible.Select(EvaluationDto),
        };
    }

    internal static object EvaluationDto(AcademicEvaluation x) => new
    {
        x.Id, x.ReviewerId, reviewer = x.Reviewer?.DisplayName, recommendation = x.Recommendation.ToString(), x.WeightedScore, x.Comments, x.SubmittedAt,
        scores = x.Scores.Select(sc => new { key = sc.CriterionKey, sc.Score, max = sc.MaxScore, sc.Weight }),
    };
}
