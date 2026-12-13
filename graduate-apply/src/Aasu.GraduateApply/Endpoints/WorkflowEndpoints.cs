using System.Security.Claims;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Endpoints;

public sealed record ReasonRequest(string? Reason);
public sealed record CommentRequest(string? Comment);
public sealed record AssignRequest(int? StaffUserId, string? Reason, bool? Override);
public sealed record CorrectionsRequest(string? Instructions, DateTimeOffset? Deadline, List<CorrectionItemInput>? Items, string? InternalNote);
public sealed record DocumentReviewRequest(string? Reason, string? Note);
public sealed record ReviewersRequest(List<int>? ReviewerIds, string? Reason);
public sealed record EvaluationRequest(Dictionary<string, double>? Scores, string? Recommendation, string? Comments);
public sealed record RecommendationRequest(string? Recommendation, string? Comments);
public sealed record RescheduleRequest(DateTimeOffset? StartsAt, string? Reason);
public sealed record AttendanceRequest(bool? Attended);
public sealed record InterviewEvaluationRequest(double? Score, string? Recommendation, string? Comments);
public sealed record RankRequest(int? Rank, string? Reason);
public sealed record EnrollRequest(string? StudentId, string? Notes);
public sealed record ReturnRequest(string? ToStatus, string? Reason);
public sealed record AddCommentRequest(string? Kind, string? Body);
public sealed record ConditionVerifyRequest(bool? Approved, string? Comments, string? Feedback);
public sealed record MessageRequest(string? Body);
public sealed record CorrectionDataRequest(JsonObject? Data);

/// <summary>
/// The workflow API (§17). Each route is a thin wrapper: the service checks the caller, the status, the
/// prerequisites and the transition table, and records the history. State-changing routes accept
/// Idempotency-Key and If-Match headers.
/// </summary>
public static class WorkflowEndpoints
{
    public static void MapWorkflowApi(this IEndpointRouteBuilder routes)
    {
        MapApplicant(routes);
        MapStaff(routes);
        MapDashboard(routes);

        // Either side may ask; ?as=applicant picks the applicant view when someone is signed in as both.
        routes.MapGroup("/api/applications").RequireAuthorization(Policies.AnyUser).WithWorkflowErrors()
            .MapGet("/{id:int}/available-actions", async (int id, string? @as, HttpContext http, WorkflowViews views, CancellationToken ct) =>
            {
                var staff = http.User.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == Schemes.Staff);
                return Results.Ok(await views.AvailableActionsAsync(id, ct, asApplicant: !staff || @as == "applicant"));
            });
    }

    /* ---------- applicant ---------- */

    private static void MapApplicant(IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup("/api/applications/{id:int}").RequireAuthorization(Policies.Applicant).DisableAntiforgery().WithWorkflowErrors();

        g.MapGet("/status", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantStatusAsync(id, u.UserId(), ct)));
        g.MapGet("/timeline", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantTimelineAsync(id, u.UserId(), ct)));
        g.MapGet("/corrections", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantCorrectionsAsync(id, u.UserId(), ct)));
        g.MapGet("/interviews", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantInterviewsAsync(id, u.UserId(), ct)));
        g.MapGet("/offer", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantOfferAsync(id, u.UserId(), ct)));
        g.MapGet("/conditions", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantConditionsAsync(id, u.UserId(), ct)));
        g.MapGet("/messages", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantMessagesAsync(id, u.UserId(), ct)));
        g.MapGet("/documents", (int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct) => Ok(v.ApplicantDocumentsAsync(id, u.UserId(), ct)));

        g.MapPost("/submit", async (int id, ClaimsPrincipal u, WorkflowService wf, WorkflowViews v, CancellationToken ct) =>
        {
            try { await wf.SubmitAsync(id, u.UserId(), ct); }
            catch (WorkflowException ex) when (ex.Code == "incomplete" && ex.Details is not null)
            {
                var details = System.Text.Json.JsonSerializer.SerializeToNode(ex.Details, System.Text.Json.JsonSerializerOptions.Web)!.AsObject();
                details["error"] = "incomplete";
                return Results.Json(details, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.Ok(await v.ApplicantStatusAsync(id, u.UserId(), ct));
        }).WorkflowCommand();
        g.MapPut("/corrections", async (int id, CorrectionDataRequest body, ClaimsPrincipal u, WorkflowService wf, CancellationToken ct) =>
        {
            await wf.SaveCorrectionsAsync(id, u.UserId(), body.Data, ct);
            return Results.NoContent();
        }).WorkflowCommand();
        g.MapPost("/corrections/documents/{key}", async (int id, string key, HttpRequest request, ClaimsPrincipal u, WorkflowService wf, CancellationToken ct) =>
        {
            var upload = await UploadAsync(request, ct);
            var doc = await wf.UploadCorrectionAsync(id, u.UserId(), key, upload, ct);
            return Results.Ok(new ApplicantDocumentDto(doc.Id, doc.Key, doc.FileName, doc.Version, doc.IsCurrent, doc.Status.ToString(), doc.ReviewReason, doc.UploadedAt));
        }).RequireRateLimiting(RateLimits.Upload);
        g.MapPost("/resubmit", (int id, ClaimsPrincipal u, WorkflowService wf, WorkflowViews v, CancellationToken ct) =>
            Applicant(id, u, v, ct, wf.ResubmitAsync(id, u.UserId(), ct))).WorkflowCommand();
        g.MapPost("/withdraw", (int id, ReasonRequest? body, ClaimsPrincipal u, WorkflowService wf, WorkflowViews v, CancellationToken ct) =>
            Applicant(id, u, v, ct, wf.WithdrawAsync(id, u.UserId(), body?.Reason, ct))).WorkflowCommand();
        g.MapPost("/offer/accept", (int id, ClaimsPrincipal u, WorkflowService wf, WorkflowViews v, CancellationToken ct) =>
            Applicant(id, u, v, ct, wf.AcceptOfferAsync(id, u.UserId(), ct))).WorkflowCommand();
        g.MapPost("/offer/decline", (int id, ReasonRequest? body, ClaimsPrincipal u, WorkflowService wf, WorkflowViews v, CancellationToken ct) =>
            Applicant(id, u, v, ct, wf.DeclineOfferAsync(id, u.UserId(), body?.Reason, ct))).WorkflowCommand();
        g.MapPost("/messages", async (int id, MessageRequest body, ClaimsPrincipal u, WorkflowService wf, CancellationToken ct) =>
        {
            var c = await wf.AddApplicantMessageAsync(id, u.UserId(), body.Body, ct);
            return Results.Ok(new ApplicantMessageDto(c.Id, "applicant", c.Body, c.CreatedAt));
        }).WorkflowCommand();

        var other = routes.MapGroup("/api").RequireAuthorization(Policies.Applicant).DisableAntiforgery().WithWorkflowErrors();
        other.MapPost("/interviews/{id:int}/confirm", async (int id, ClaimsPrincipal u, WorkflowService wf, CancellationToken ct) =>
        {
            var i = await wf.ConfirmInterviewAsync(id, u.UserId(), ct);
            return Results.Ok(new { interviewId = i.Id, status = i.Status.ToString(), confirmedAt = i.ApplicantConfirmedAt });
        }).WorkflowCommand();
        other.MapPost("/conditions/{id:int}/evidence", async (int id, HttpRequest request, ClaimsPrincipal u, WorkflowService wf, CancellationToken ct) =>
        {
            var form = request.HasFormContentType ? await request.ReadFormAsync(ct) : null;
            CheckedUpload? upload = null;
            if (form?.Files["file"] is { } file)
            {
                var (checkedUpload, error) = await Uploads.CheckAsync(file, ct);
                upload = checkedUpload ?? throw WorkflowException.Invalid(error!);
            }
            var c = await wf.SubmitConditionEvidenceAsync(id, u.UserId(), upload, form?["note"].ToString(), ct);
            return Results.Ok(new ApplicantConditionDto(c.Id, c.Title, c.Description, c.Deadline, c.IsMandatory, c.Status.ToString(),
                c.ApplicantFeedback, c.EvidenceSubmittedAt, c.CompletedAt));
        }).RequireRateLimiting(RateLimits.Upload);

        // In-app notifications for the signed-in applicant.
        other.MapGet("/notifications", async (ClaimsPrincipal u, AppDbContext db, CancellationToken ct) =>
        {
            var id = u.UserId();
            var items = await db.Notifications.AsNoTracking()
                .Where(n => n.ApplicantId == id && n.Channel == NotificationChannel.InApp && n.Audience == NotificationAudience.Applicant)
                .OrderByDescending(n => n.Id).Take(50)
                .Select(n => new { n.Id, n.Event, n.ApplicationId, n.Subject, n.Body, at = n.CreatedAt, n.ReadAt }).ToListAsync(ct);
            return Results.Ok(new { unread = items.Count(n => n.ReadAt == null), items });
        });
        other.MapPost("/notifications/{id:int}/read", async (int id, ClaimsPrincipal u, AppDbContext db, AdmissionsClock clock, CancellationToken ct) =>
        {
            var me = u.UserId();
            var now = clock.UtcNow;
            await db.Notifications.Where(n => n.Id == id && n.ApplicantId == me && n.Channel == NotificationChannel.InApp && n.ReadAt == null)
                .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAt, now), ct);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> Applicant(int id, ClaimsPrincipal u, WorkflowViews v, CancellationToken ct, Task change)
    {
        await change;
        return Results.Ok(await v.ApplicantStatusAsync(id, u.UserId(), ct));
    }

    private static async Task<CheckedUpload> UploadAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType) throw WorkflowException.Invalid("fileMissing");
        var form = await request.ReadFormAsync(ct);
        var (upload, error) = await Uploads.CheckAsync(form.Files["file"], ct);
        return upload ?? throw WorkflowException.Invalid(error!);
    }

    private static async Task<IResult> Ok<T>(Task<T> task) => Results.Ok(await task);

    /* ---------- staff ---------- */

    private static void MapStaff(IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api").RequireAuthorization(Policies.Staff).DisableAntiforgery().WithWorkflowErrors();

        // Lists (scoped to what the caller may see).
        api.MapGet("/admissions/applications", async ([AsParameters] AdminQuery q, AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.ListAsync(await a.StaffAsync(ct), q, null, ct)));
        api.MapGet("/admissions/assigned", async ([AsParameters] AdminQuery q, AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.ListAsync(await a.StaffAsync(ct), q, "assigned", ct)));
        api.MapGet("/admissions/unassigned", async ([AsParameters] AdminQuery q, AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.ListAsync(await a.StaffAsync(ct), q, "unassigned", ct)));

        var app = api.MapGroup("/applications/{id:int}");
        app.MapGet("/workflow", async (int id, AccessService a, WorkflowViews v, CancellationToken ct) =>
            Results.Ok(await v.StaffWorkflowAsync(id, await a.StaffAsync(ct), ct)));
        app.MapGet("/audit-history", async (int id, AccessService a, WorkflowViews v, CancellationToken ct) =>
            Results.Ok(await v.AuditHistoryAsync(id, await a.StaffAsync(ct), ct)));
        app.MapGet("/evaluations", async (int id, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Results.Ok(await wf.EvaluationsAsync(id, await a.StaffAsync(ct), ct)));
        // Pickers: officers (assign), reviewers (assign-reviewers) and interviewers (interviews) who may take this application.
        app.MapGet("/eligible-staff", async (int id, string? role, AccessService a, WorkflowViews v, CancellationToken ct) =>
            Results.Ok(await v.EligibleStaffAsync(id, await a.StaffAsync(ct), role, ct)));

        // Assignment and verification.
        app.MapPost("/assign", (int id, AssignRequest b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.AssignAsync(id, s, b.StaffUserId ?? 0, b.Reason, b.Override == true, ct))).WorkflowCommand();
        app.MapPost("/reassign", (int id, AssignRequest b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.ReassignAsync(id, s, b.StaffUserId ?? 0, b.Reason, b.Override == true, ct))).WorkflowCommand();
        app.MapPost("/start-verification", (int id, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.StartVerificationAsync(id, s, ct))).WorkflowCommand();
        app.MapPost("/request-corrections", (int id, CorrectionsRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var c = await wf.RequestCorrectionsAsync(id, s, b.Instructions, b.Deadline, b.Items, b.InternalNote, ct); return (id, c.Id); })).WorkflowCommand();
        app.MapPost("/verify", (int id, CommentRequest? b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.VerifyAsync(id, s, b?.Comment, ct))).WorkflowCommand();

        api.MapPost("/documents/{id:int}/approve", (int id, DocumentReviewRequest? b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var d = await wf.ReviewDocumentAsync(id, s, DocumentStatus.Approved, b?.Reason, b?.Note, ct); return (d.ApplicationId, d.Id); })).WorkflowCommand();
        api.MapPost("/documents/{id:int}/reject", (int id, DocumentReviewRequest? b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var d = await wf.ReviewDocumentAsync(id, s, DocumentStatus.Rejected, b?.Reason, b?.Note, ct); return (d.ApplicationId, d.Id); })).WorkflowCommand();
        api.MapPost("/documents/{id:int}/waive", (int id, DocumentReviewRequest? b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var d = await wf.ReviewDocumentAsync(id, s, DocumentStatus.Waived, b?.Reason, b?.Note, ct); return (d.ApplicationId, d.Id); })).WorkflowCommand();

        // Academic review.
        app.MapPost("/assign-reviewers", (int id, ReviewersRequest b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.AssignReviewersAsync(id, s, b.ReviewerIds, b.Reason, ct))).WorkflowCommand();
        app.MapPost("/evaluations", (int id, EvaluationRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var e = await wf.SubmitEvaluationAsync(id, s, b.Scores, b.Recommendation, b.Comments, ct); return (id, e.Id); })).WorkflowCommand();
        app.MapPost("/complete-academic-review", (int id, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.CompleteAcademicReviewAsync(id, s, ct))).WorkflowCommand();
        app.MapPost("/department-recommendation", (int id, RecommendationRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var r = await wf.DepartmentRecommendationAsync(id, s, b.Recommendation, b.Comments, ct); return (id, r.Id); })).WorkflowCommand();
        app.MapPost("/forward-to-committee", (int id, CommentRequest? b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.ForwardToCommitteeAsync(id, s, b?.Comment, ct))).WorkflowCommand();

        // Interviews.
        app.MapPost("/interviews", (int id, InterviewInput b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var i = await wf.ScheduleInterviewAsync(id, s, b, ct); return (id, i.Id); })).WorkflowCommand();
        var interview = api.MapGroup("/interviews/{id:int}");
        interview.MapPatch("", (int id, InterviewInput b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var i = await wf.UpdateInterviewAsync(id, s, b, ct); return (i.ApplicationId, i.Id); })).WorkflowCommand();
        interview.MapPost("/reschedule", (int id, RescheduleRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var i = await wf.RescheduleInterviewAsync(id, s, b.StartsAt, b.Reason, ct); return (i.ApplicationId, i.Id); })).WorkflowCommand();
        interview.MapPost("/cancel", (int id, ReasonRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var i = await wf.CancelInterviewAsync(id, s, b.Reason, ct); return (i.ApplicationId, i.Id); })).WorkflowCommand();
        interview.MapPost("/attendance", (int id, AttendanceRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s =>
            {
                if (b.Attended is not { } attended) throw WorkflowException.Fields(new() { ["attended"] = "required" });
                var i = await wf.RecordAttendanceAsync(id, s, attended, ct);
                return (i.ApplicationId, i.Id);
            })).WorkflowCommand();
        interview.MapPost("/evaluation", (int id, InterviewEvaluationRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var i = await wf.SubmitInterviewEvaluationAsync(id, s, b.Score, b.Recommendation, b.Comments, ct); return (i.ApplicationId, i.Id); })).WorkflowCommand();

        // Decisions, offers, conditions, waitlist, enrollment.
        app.MapPost("/decision", (int id, DecisionInput b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.DecideAsync(id, s, b, ct))).WorkflowCommand();
        app.MapPost("/promote", (int id, DecisionInput? b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.PromoteAsync(id, s, b ?? new DecisionInput(null, null, null, null), ct))).WorkflowCommand();
        app.MapPost("/waitlist-rank", (int id, RankRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var w = await wf.ChangeWaitlistRankAsync(id, s, b.Rank ?? 0, b.Reason, ct); return (id, w.Id); })).WorkflowCommand();
        app.MapPost("/conditions", (int id, ConditionInput b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var c = await wf.AddConditionAsync(id, s, b, ct); return (id, c.Id); })).WorkflowCommand();
        app.MapPost("/enroll", (int id, EnrollRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var e = await wf.EnrollAsync(id, s, b.StudentId, b.Notes, ct); return (id, e.Id); })).WorkflowCommand();
        app.MapPost("/return", (int id, ReturnRequest b, AccessService a, WorkflowService wf, CancellationToken ct) =>
            Staff(a, ct, s => wf.ReturnAsync(id, s, b.ToStatus, b.Reason, ct))).WorkflowCommand();
        app.MapPost("/comments", (int id, AddCommentRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var c = await wf.AddCommentAsync(id, s, b.Kind, b.Body, ct); return (id, c.Id); })).WorkflowCommand();

        api.MapPost("/conditions/{id:int}/verify", (int id, ConditionVerifyRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s =>
            {
                if (b.Approved is not { } approved) throw WorkflowException.Fields(new() { ["approved"] = "required" });
                var c = await wf.VerifyConditionAsync(id, s, approved, b.Comments, b.Feedback, ct);
                return (c.ApplicationId, c.Id);
            })).WorkflowCommand();
        api.MapPost("/conditions/{id:int}/waive", (int id, ReasonRequest b, AccessService a, WorkflowService wf, AppDbContext db, CancellationToken ct) =>
            StaffChild(a, db, ct, async s => { var c = await wf.WaiveConditionAsync(id, s, b.Reason, ct); return (c.ApplicationId, c.Id); })).WorkflowCommand();

        // In-app notifications for the signed-in staff member.
        api.MapGet("/admin/inbox", async (AccessService a, AppDbContext db, CancellationToken ct) =>
        {
            var s = await a.StaffAsync(ct);
            var items = await db.Notifications.AsNoTracking()
                .Where(n => n.StaffUserId == s.Id && n.Channel == NotificationChannel.InApp && n.Audience == NotificationAudience.Staff)
                .OrderByDescending(n => n.Id).Take(50)
                .Select(n => new { n.Id, n.Event, n.ApplicationId, n.Subject, n.Body, at = n.CreatedAt, n.ReadAt }).ToListAsync(ct);
            return Results.Ok(new { unread = items.Count(n => n.ReadAt == null), items });
        });
        api.MapPost("/admin/inbox/{id:int}/read", async (int id, AccessService a, AppDbContext db, AdmissionsClock clock, CancellationToken ct) =>
        {
            var s = await a.StaffAsync(ct);
            var now = clock.UtcNow;
            await db.Notifications.Where(n => n.Id == id && n.StaffUserId == s.Id && n.Channel == NotificationChannel.InApp && n.ReadAt == null)
                .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAt, now), ct);
            return Results.NoContent();
        });
    }

    /// <summary>The answer to a staff action on an application: its new status and version.</summary>
    private static async Task<IResult> Staff(AccessService access, CancellationToken ct, Func<StaffActor, Task<Application>> change)
    {
        var app = await change(await access.StaffAsync(ct));
        return Results.Ok(new { applicationId = app.Id, status = app.Status.ToString(), version = app.Version });
    }

    /// <summary>The answer to a staff action that creates or changes a record (a document review, an interview …).</summary>
    private static async Task<IResult> StaffChild(AccessService access, AppDbContext db, CancellationToken ct, Func<StaffActor, Task<(int AppId, int Id)>> change)
    {
        var (appId, id) = await change(await access.StaffAsync(ct));
        var app = db.Applications.Local.FirstOrDefault(a => a.Id == appId)
            ?? await db.Applications.AsNoTracking().FirstAsync(a => a.Id == appId, ct);
        return Results.Ok(new { id, applicationId = app.Id, status = app.Status.ToString(), version = app.Version });
    }

    /* ---------- dashboard ---------- */

    private static void MapDashboard(IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup("/api/dashboard").RequireAuthorization(Policies.Staff).WithWorkflowErrors();
        g.MapGet("/statistics", async ([AsParameters] AdminQuery q, AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.StatisticsAsync(await a.StaffAsync(ct), q, ct)));
        g.MapGet("/workloads", async (AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.WorkloadsAsync(await a.StaffAsync(ct), ct)));
        g.MapGet("/overdue", async ([AsParameters] AdminQuery q, AccessService a, DashboardService d, CancellationToken ct) =>
            Results.Ok(await d.OverdueAsync(await a.StaffAsync(ct), q, ct)));
    }
}
