using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;
using P = Aasu.GraduateApply.Domain.Permissions;

namespace Aasu.GraduateApply.Services.Workflow;

public sealed record CorrectionItemInput(string? Kind, string? Key, string? Instructions);

/// <summary>Assignment to admission officers, document review, corrections and verification.</summary>
public sealed partial class WorkflowService
{
    /* ---------- automatic assignment ---------- */

    private sealed record Candidate(int Id, string Name, int Open, int Max, DateTime? LastAssignedAt, int Sequence, bool Available);

    /// <summary>
    /// Officers who may take the application: active, holding the officer role for its department and program,
    /// with no conflict of interest. Open = applications they are working on now.
    /// </summary>
    private async Task<List<Candidate>> OfficerCandidatesAsync(WorkflowContext ctx, CancellationToken ct)
    {
        var app = ctx.App;
        var now = clock.UtcNow;
        var stages = StatusFlow.OfficerStages.ToList();
        var rows = await access.StaffWithRole(Roles.AdmissionOfficer, app.Department, app.Program)
            .Select(s => new
            {
                s.Id, s.DisplayName, s.CivilId, s.Email, s.MaxWorkload, s.LastAssignedAt, s.AssignmentSequence,
                Available = s.IsAvailable && (s.UnavailableUntil == null || s.UnavailableUntil <= now),
                Open = db.Assignments.Count(a => a.StaffUserId == s.Id && a.Kind == AssignmentKind.Officer && a.EndedAt == null && stages.Contains(a.Application.Status)),
            })
            .ToListAsync(ct);
        var conflicted = await db.Conflicts.Where(c => c.ApplicantId == app.ApplicantId).Select(c => c.StaffUserId).ToListAsync(ct);
        return rows
            .Where(r => !conflicted.Contains(r.Id) && (r.CivilId is null || r.CivilId != app.Applicant.CivilId)
                && (string.IsNullOrWhiteSpace(r.Email) || Text.NormalizeEmail(r.Email) != app.Applicant.NormalizedEmail))
            .Select(r => new Candidate(r.Id, r.DisplayName, r.Open, r.MaxWorkload ?? ctx.Settings.DefaultMaxWorkload, r.LastAssignedAt, r.AssignmentSequence, r.Available))
            .ToList();
    }

    /// <summary>
    /// The eligible officer with the fewest open applications; ties go to whoever was assigned least recently.
    /// The pick is claimed with an atomic update, so two submissions at once cannot both take an officer's last slot.
    /// Must run inside the caller's transaction.
    /// </summary>
    private async Task AutoAssignAsync(WorkflowContext ctx, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var pick = (await OfficerCandidatesAsync(ctx, ct))
                .Where(c => c.Available && c.Open < c.Max)
                .OrderBy(c => c.Open).ThenBy(c => c.LastAssignedAt ?? DateTime.MinValue).ThenBy(c => c.Id)
                .FirstOrDefault();
            if (pick is null) break;
            var now = clock.UtcNow;
            var claimed = await db.Staff.Where(s => s.Id == pick.Id && s.AssignmentSequence == pick.Sequence)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.AssignmentSequence, s => s.AssignmentSequence + 1).SetProperty(s => s.LastAssignedAt, now), ct);
            if (claimed == 0) continue;   // someone else was assigned this officer at the same moment: look again
            await AddOfficerAsync(ctx, pick.Id, null, null, Actor.System, ct);
            return;
        }
        await QueueUnassignedAsync(ctx, ct);
    }

    /// <summary>No eligible officer: the application waits in the unassigned queue and supervisors are told.</summary>
    private async Task QueueUnassignedAsync(WorkflowContext ctx, CancellationToken ct)
    {
        Record(ctx.App, "assignmentPending", Actor.System);
        await notify.RoleAsync(NotificationEvents.Unassigned, ctx.App, Roles.AdmissionSupervisor, ct: ct);
    }

    private async Task AddOfficerAsync(WorkflowContext ctx, int staffId, int? assignedBy, string? reason, Actor actor, CancellationToken ct)
    {
        ctx.App.Assignments.Add(new ApplicationAssignment
        {
            StaffUserId = staffId, Kind = AssignmentKind.Officer, AssignedAt = clock.UtcNow, AssignedById = assignedBy, Reason = Clip(reason),
        });
        Record(ctx.App, "assigned", actor, reason: reason, data: new { staffUserId = staffId, automatic = assignedBy is null });
        await notify.StaffAsync(NotificationEvents.Assigned, ctx.App, [staffId], ct: ct);
    }

    /* ---------- manual assignment ---------- */

    public async Task<Application> AssignAsync(int id, StaffActor s, int staffUserId, string? reason, bool overrideLimits, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Assign, ct);
        await CheckOfficerAsync(ctx, s, staffUserId, reason, overrideLimits, ct);
        await AddOfficerAsync(ctx, staffUserId, s.Id, reason, s.AsActor, ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>Hands the application to another officer. Reviews, comments and history stay with the application.</summary>
    public async Task<Application> ReassignAsync(int id, StaffActor s, int staffUserId, string? reason, bool overrideLimits, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Reassign, ct);
        var why = Required(reason, "reason");
        var current = ctx.Officer!;
        if (current.StaffUserId == staffUserId) throw WorkflowException.Fields(new() { ["staffUserId"] = "sameOfficer" });
        await CheckOfficerAsync(ctx, s, staffUserId, why, overrideLimits, ct);
        current.EndedAt = clock.UtcNow;
        current.EndedById = s.Id;
        current.EndReason = why;
        ctx.App.Assignments.Add(new ApplicationAssignment
        {
            StaffUserId = staffUserId, Kind = AssignmentKind.Officer, AssignedAt = clock.UtcNow, AssignedById = s.Id, Reason = why,
        });
        Record(ctx.App, "reassigned", s.AsActor, reason: why, data: new { from = current.StaffUserId, to = staffUserId });
        await notify.StaffAsync(NotificationEvents.Assigned, ctx.App, [staffUserId], ct: ct);
        await notify.StaffAsync(NotificationEvents.Reassigned, ctx.App, [current.StaffUserId], ct: ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>
    /// The officer must hold the role for this application and have no conflict. An unavailable officer, or one at
    /// their maximum workload, can be chosen only as a supervisor override with a justification.
    /// </summary>
    private async Task CheckOfficerAsync(WorkflowContext ctx, StaffActor s, int staffUserId, string? reason, bool overrideLimits, CancellationToken ct)
    {
        var candidate = (await OfficerCandidatesAsync(ctx, ct)).FirstOrDefault(c => c.Id == staffUserId);
        if (candidate is null)
        {
            var exists = await access.StaffWithRole(Roles.AdmissionOfficer, ctx.App.Department, ctx.App.Program).AnyAsync(x => x.Id == staffUserId, ct);
            throw exists ? WorkflowException.Forbidden("conflictOfInterest") : WorkflowException.Fields(new() { ["staffUserId"] = "notEligible" });
        }
        if (candidate.Available && candidate.Open < candidate.Max) return;
        if (!overrideLimits) throw new WorkflowException(candidate.Available ? "officerAtCapacity" : "officerUnavailable");
        if (!s.Has(P.Override, ctx.App)) throw WorkflowException.Forbidden();
        if (string.IsNullOrWhiteSpace(reason)) throw WorkflowException.Fields(new() { ["reason"] = "required" });
    }

    /* ---------- verification ---------- */

    public async Task<Application> StartVerificationAsync(int id, StaffActor s, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.StartVerification, ct);
        Move(ctx, S.UnderVerification, s.AsActor, "verificationStarted");
        await SaveAsync(ct);
        return ctx.App;
    }

    /// <summary>Approves, rejects (with a reason the applicant sees), marks expired or waives the current version of a document.</summary>
    public async Task<ApplicationDocument> ReviewDocumentAsync(int documentId, StaffActor s, DocumentStatus decision, string? reason, string? internalNote, CancellationToken ct)
    {
        var appId = await db.Documents.Where(d => d.Id == documentId).Select(d => (int?)d.ApplicationId).FirstOrDefaultAsync(ct) ?? throw WorkflowException.NotFound();
        var action = decision switch
        {
            DocumentStatus.Approved => WorkflowActions.ApproveDocument,
            DocumentStatus.Waived => WorkflowActions.WaiveDocument,
            _ => WorkflowActions.RejectDocument,
        };
        var ctx = await ForStaffActionAsync(appId, s, action, ct);
        var doc = ctx.App.Documents.First(d => d.Id == documentId);
        if (!doc.IsCurrent) throw new WorkflowException("notCurrentVersion");
        if (decision is DocumentStatus.Rejected or DocumentStatus.Expired or DocumentStatus.Waived) Required(reason, "reason");
        doc.Status = decision;
        doc.ReviewReason = decision is DocumentStatus.Rejected or DocumentStatus.Expired ? Clip(reason) : null;
        doc.ReviewedById = s.Id;
        doc.ReviewedAt = clock.UtcNow;
        db.DocumentReviews.Add(new DocumentReview
        {
            DocumentId = doc.Id, ApplicationId = appId, Decision = decision, Reason = Clip(reason), InternalNote = Clip(internalNote),
            ReviewedById = s.Id, ReviewedAt = clock.UtcNow,
        });
        Record(ctx.App, "documentReviewed", s.AsActor, reason: internalNote, data: new { documentId = doc.Id, key = doc.Key, version = doc.Version, decision = decision.ToString() });
        await SaveAsync(ct);
        return doc;
    }

    /// <summary>
    /// Asks the applicant to correct fields and replace documents, all in one request. Only those items unlock; the
    /// rest stays locked. Asked after verification, the application returns to where it was once verified again.
    /// </summary>
    public async Task<CorrectionRequest> RequestCorrectionsAsync(int id, StaffActor s, string? instructions, DateTimeOffset? deadline,
        List<CorrectionItemInput>? items, string? internalNote, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.RequestCorrections, ct);
        var text = Required(instructions, "instructions");
        var e = new Dictionary<string, string>();
        var list = new List<CorrectionRequestItem>();
        foreach (var (item, i) in (items ?? []).Select((x, i) => (x, i)))
        {
            var kind = Enum.TryParse<CorrectionItemKind>(item.Kind, out var k) && Enum.IsDefined(k) && !int.TryParse(item.Kind, out _) ? k : (CorrectionItemKind?)null;
            var key = item.Key?.Trim() ?? "";
            var valid = kind switch
            {
                CorrectionItemKind.Field => FormData.TextFields.Contains(key) || FormData.FlagFields.Contains(key),
                CorrectionItemKind.Document => Catalog.IsDocumentKey(key),
                _ => false,
            };
            if (!valid) { e[$"items[{i}]"] = "invalid"; continue; }
            if (list.Any(x => x.Kind == kind && x.Key == key)) continue;
            list.Add(new CorrectionRequestItem { Kind = kind!.Value, Key = key, Instructions = Clip(item.Instructions) });
        }
        if (list.Count == 0 && e.Count == 0) e["items"] = "required";
        var due = deadline?.UtcDateTime ?? clock.UtcNow.AddDays(ctx.Settings.CorrectionDeadlineDays);
        if (due <= clock.UtcNow || due > clock.UtcNow.AddDays(90)) e["deadline"] = "range";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        var request = new CorrectionRequest
        {
            ApplicationId = id, RequestedById = s.Id, RequestedAt = clock.UtcNow, Deadline = due, Instructions = text,
            InternalNote = Clip(internalNote), ReturnToStatus = ctx.App.Status == S.UnderVerification ? null : ctx.App.Status, Items = list,
        };
        db.Corrections.Add(request);
        Move(ctx, S.ActionRequired, s.AsActor, "correctionsRequested", reason: internalNote, publicNote: text,
            data: new { items = list.Select(x => new { kind = x.Kind.ToString(), x.Key }) });
        var lines = string.Join("\n", list.Select(x => $"• {x.Key}{(x.Instructions is null ? "" : $": {x.Instructions}")}"));
        await notify.ApplicantAsync(NotificationEvents.CorrectionsRequested, ctx.App,
            new() { ["deadline"] = notify.Date(due), ["instructions"] = $"{text}\n{lines}" }, ct);
        await SaveAsync(ct);
        return request;
    }

    /// <summary>
    /// Verifies the application. Normally it moves to Verified and its department is told; after a later-stage
    /// correction it returns to the stage it came from.
    /// </summary>
    public async Task<Application> VerifyAsync(int id, StaffActor s, string? comment, CancellationToken ct)
    {
        var ctx = await ForStaffActionAsync(id, s, WorkflowActions.Verify, ct);
        var responded = await db.Corrections.Where(c => c.ApplicationId == id && c.Status == CorrectionStatus.Responded)
            .OrderByDescending(c => c.Id).ToListAsync(ct);
        foreach (var c in responded) { c.Status = CorrectionStatus.Closed; c.ClosedAt = clock.UtcNow; }
        if (responded.FirstOrDefault()?.ReturnToStatus is { } back)
        {
            Move(ctx, back, s.AsActor, "verified", reason: comment, data: new { resumed = back.ToString() });
        }
        else
        {
            Move(ctx, S.Verified, s.AsActor, "verified", reason: comment);
            await notify.RoleAsync(NotificationEvents.Verified, ctx.App, Roles.DepartmentHead, ct: ct);
        }
        await SaveAsync(ct);
        return ctx.App;
    }
}
