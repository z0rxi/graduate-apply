using System.Globalization;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using S = Aasu.GraduateApply.Domain.ApplicationStatus;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>What the applicant does: submit, correct and resubmit, answer an offer, withdraw.</summary>
public sealed partial class WorkflowService
{
    public const string ConditionEvidenceKey = "conditionEvidence";

    /* ---------- submission ---------- */

    /// <summary>
    /// Validates with the existing rules, checks the cycle and duplicates, numbers the application, locks it,
    /// pins the workflow version, routes it to its department and assigns an officer, all in one transaction.
    /// </summary>
    public async Task<Application> SubmitAsync(int id, int applicantId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var ctx = await LoadForApplicantAsync(id, applicantId, ct);
            var app = ctx.App;
            if (app.Status != S.Draft || app.SubmittedAt is not null) throw new WorkflowException("submitted");
            var cycle = app.Cycle!;
            var today = clock.Today;
            if (cycle.Status != CycleStatus.Open || today > cycle.Deadline) throw WorkflowException.Invalid("deadlinePassed");
            if (cycle.OpensOn is { } opens && today < opens) throw WorkflowException.Invalid("cycleNotOpen");

            var data = FormData.FromJson(app.DataJson);
            var current = app.Documents.Where(d => d.IsCurrent).ToList();
            var errors = ApplicationRules.Validate(data, current.Select(d => d.Key).ToHashSet(), app.Declarations, today, cycle.LanguageTestMinDate);
            if (errors.Count > 0) throw new WorkflowException("incomplete", StatusCodes.Status400BadRequest, new { step = errors.Min(x => x.Step), errors });
            if (ctx.Intake is { IsOpen: false }) throw WorkflowException.Invalid("programClosed");
            if (await db.Applications.AnyAsync(a => a.ApplicantId == app.ApplicantId && a.CycleId == app.CycleId && a.Program == app.Program
                    && a.Id != app.Id && a.SubmittedAt != null, ct))
                throw new WorkflowException("duplicateApplication");

            var (versionId, settings) = await configs.CurrentForProgramAsync(app.Program, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var number = (await db.Applications.Where(a => a.CycleId == app.CycleId).MaxAsync(a => a.Number, ct) ?? 0) + 1;
            app.Number = number;
            app.Reference = $"{cycle.ReferencePrefix}{number:D4}";
            app.SubmittedAt = clock.UtcNow;
            app.Step = 5;
            app.WorkflowVersionId = versionId;
            app.Department = ctx.Intake?.Department ?? Catalog.Program(app.Program)?.College;
            ApplicationService.Refresh(app, app.Applicant, data);   // puts the reference into the search text
            foreach (var d in current) d.Status = DocumentStatus.PendingReview;

            var pinned = new WorkflowContext(app, settings, ctx.Intake);
            Move(pinned, S.Submitted, Actor.Applicant(applicantId), "submitted");
            await notify.ApplicantAsync(NotificationEvents.Submitted, app, ct: ct);
            if (settings.AutoAssignment) await AutoAssignAsync(pinned, ct);
            else await QueueUnassignedAsync(pinned, ct);
            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return app;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                // Another submission took this number at the same moment: try again with the next one.
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
    }

    /* ---------- corrections ---------- */

    /// <summary>Saves corrected values. Only the fields listed in the open correction request can change.</summary>
    public async Task SaveCorrectionsAsync(int id, int applicantId, JsonObject? data, CancellationToken ct)
    {
        if (data is null) throw WorkflowException.Invalid("badRequest");
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.EditCorrections, ct);
        var items = ctx.Correction!.Items.Where(i => i.Kind == CorrectionItemKind.Field).ToDictionary(i => i.Key);
        var locked = data.Select(p => p.Key).Where(k => !items.ContainsKey(k)).ToList();
        if (locked.Count > 0) throw new WorkflowException("fieldsLocked", StatusCodes.Status409Conflict, new { fields = locked });

        var form = FormData.FromJson(ctx.App.DataJson);
        var changed = new List<string>();
        foreach (var (key, node) in data)
        {
            var item = items[key];
            if (FormData.FlagFields.Contains(key))
            {
                if (node is not JsonValue v || !v.TryGetValue<bool>(out var flag)) throw WorkflowException.Fields(new() { [key] = "invalid" });
                item.PreviousValue ??= Clip(form.Flag(key) ? "true" : "false", 600);
                form.SetFlag(key, flag);
                item.NewValue = flag ? "true" : "false";
            }
            else
            {
                string? text = node is JsonValue v && v.TryGetValue<string>(out var s) ? s
                    : node is JsonValue n && n.TryGetValue<double>(out var d) ? d.ToString(CultureInfo.InvariantCulture) : null;
                if (text is null) throw WorkflowException.Fields(new() { [key] = "invalid" });
                item.PreviousValue ??= Clip(form[key], 600) ?? "";
                form.Set(key, text);
                item.NewValue = Clip(form[key], 600);
            }
            changed.Add(key);
        }
        ApplicationService.Refresh(ctx.App, ctx.App.Applicant, form);
        ctx.App.SavedAt = clock.UtcNow;
        Record(ctx.App, "correctionSaved", Actor.Applicant(applicantId), data: new { fields = changed });
        await SaveAsync(ct);
    }

    /// <summary>A replacement document for an open correction request. The earlier versions are kept.</summary>
    public async Task<ApplicationDocument> UploadCorrectionAsync(int id, int applicantId, string key, CheckedUpload upload, CancellationToken ct)
    {
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.EditCorrections, ct);
        var request = ctx.Correction!;
        if (!request.Items.Any(i => i.Kind == CorrectionItemKind.Document && i.Key == key)) throw new WorkflowException("documentLocked");
        var app = ctx.App;
        var same = app.Documents.Where(d => d.Key == key).ToList();
        string stored;
        await using (var s = upload.File.OpenReadStream()) stored = await files.SaveAsync(s, upload.Extension, ct);
        // Extra transcripts can be several files: only the rejected ones are replaced. Other documents have one current file.
        foreach (var old in same.Where(d => d.IsCurrent && (key != Catalog.TranscriptExtra || d.Status is DocumentStatus.Rejected or DocumentStatus.Expired)))
        {
            old.IsCurrent = false;
            old.SupersededAt = clock.UtcNow;
        }
        var doc = new ApplicationDocument
        {
            Key = key, FileName = upload.Name, ContentType = upload.ContentType, Size = upload.File.Length, StoragePath = stored,
            Source = "correction", UploadedAt = clock.UtcNow, Status = DocumentStatus.PendingReview,
            Version = same.Count == 0 ? 1 : same.Max(d => d.Version) + 1, CorrectionRequestId = request.Id,
        };
        app.Documents.Add(doc);
        Record(app, "documentUploaded", Actor.Applicant(applicantId), data: new { key, version = doc.Version });
        try { await SaveAsync(ct); }
        catch
        {
            files.Delete(stored);
            throw;
        }
        return doc;
    }

    /// <summary>Sends the corrections back. The application keeps its reference and returns to its officer.</summary>
    public async Task<Application> ResubmitAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.Resubmit, ct);
        var app = ctx.App;
        var request = ctx.Correction!;
        var missing = request.Items
            .Where(i => i.Kind == CorrectionItemKind.Document && !app.Documents.Any(d => d.Key == i.Key && d.IsCurrent && d.CorrectionRequestId == request.Id))
            .Select(i => i.Key).ToList();
        if (missing.Count > 0) throw new WorkflowException("correctionIncomplete", StatusCodes.Status400BadRequest, new { documents = missing });

        // Re-check the corrected data with the same rules as at submission.
        var unlocked = request.Items.Select(i => i.Kind == CorrectionItemKind.Document ? $"doc-{i.Key}" : i.Key).ToHashSet();
        var errors = ApplicationRules.Validate(FormData.FromJson(app.DataJson), app.Documents.Where(d => d.IsCurrent).Select(d => d.Key).ToHashSet(),
                app.Declarations, clock.Today, app.Cycle!.LanguageTestMinDate)
            .Where(e => unlocked.Contains(e.Field)).ToList();
        if (errors.Count > 0) throw new WorkflowException("incomplete", StatusCodes.Status400BadRequest, new { step = errors.Min(x => x.Step), errors });

        foreach (var item in request.Items) { item.Resolved = true; item.ResolvedAt = clock.UtcNow; }
        request.Status = CorrectionStatus.Responded;
        request.RespondedAt = clock.UtcNow;
        Move(ctx, S.Resubmitted, Actor.Applicant(applicantId), "resubmitted");
        if (ctx.Officer is { } officer) await notify.StaffAsync(NotificationEvents.Resubmitted, app, [officer.StaffUserId], ct: ct);
        else await notify.RoleAsync(NotificationEvents.Resubmitted, app, Roles.AdmissionSupervisor, ct: ct);
        await SaveAsync(ct);
        return app;
    }

    /* ---------- withdrawal ---------- */

    public async Task<Application> WithdrawAsync(int id, int applicantId, string? reason, CancellationToken ct)
    {
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.Withdraw, ct);
        var app = ctx.App;
        var heldSeat = StatusFlow.SeatHolding.Contains(app.Status);
        var staff = app.Assignments.Where(a => a.EndedAt is null).Select(a => a.StaffUserId).ToList();
        await CloseOpenWorkAsync(ctx, "withdrawn", ct);
        Move(ctx, S.Withdrawn, Actor.Applicant(applicantId), "withdrawn", reason: Clip(reason));
        await notify.StaffAsync(NotificationEvents.Withdrawn, app, staff, ct: ct);
        if (heldSeat) await SeatFreedAsync(ctx, ct);
        await SaveAsync(ct);
        return app;
    }

    /// <summary>Ends what is still open when an application leaves the workflow: offers, interviews, the waitlist, corrections, assignments.</summary>
    private async Task CloseOpenWorkAsync(WorkflowContext ctx, string why, CancellationToken ct)
    {
        var app = ctx.App;
        var now = clock.UtcNow;
        foreach (var o in app.Offers.Where(o => o.Status == OfferStatus.Pending)) o.Status = OfferStatus.Withdrawn;
        foreach (var i in ctx.ActiveInterviews.ToList()) { i.Status = InterviewStatus.Cancelled; i.CancelReason = why; i.UpdatedAt = now; i.Version++; }
        foreach (var c in await db.Corrections.Where(c => c.ApplicationId == app.Id && c.Status == CorrectionStatus.Open).ToListAsync(ct))
        {
            c.Status = CorrectionStatus.Cancelled;
            c.ClosedAt = now;
        }
        foreach (var a in app.Assignments.Where(a => a.EndedAt is null)) { a.EndedAt = now; a.EndReason = why; }
        await RemoveFromWaitlistAsync(app, ct);
    }

    /* ---------- the offer ---------- */

    public async Task<Application> AcceptOfferAsync(int id, int applicantId, CancellationToken ct)
    {
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.AcceptOffer, ct);
        var offer = ctx.PendingOffer!;
        offer.Status = OfferStatus.Accepted;
        offer.RespondedAt = clock.UtcNow;
        var actor = Actor.Applicant(applicantId);
        if (ctx.App.Status == S.Accepted) Move(ctx, S.OfferAccepted, actor, "offerAccepted");
        else Record(ctx.App, "offerAccepted", actor, visibility: EventVisibility.Applicant,
            publicNote: "The offer is accepted; the admission becomes final once the conditions are met.");
        await NotifyOfferResponseAsync(ctx, ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    public async Task<Application> DeclineOfferAsync(int id, int applicantId, string? reason, CancellationToken ct)
    {
        var ctx = await ForApplicantActionAsync(id, applicantId, WorkflowActions.DeclineOffer, ct);
        var offer = ctx.PendingOffer!;
        offer.Status = OfferStatus.Declined;
        offer.RespondedAt = clock.UtcNow;
        Move(ctx, S.OfferDeclined, Actor.Applicant(applicantId), "offerDeclined", reason: Clip(reason));
        await NotifyOfferResponseAsync(ctx, ct);
        await SeatFreedAsync(ctx, ct);
        await SaveAsync(ct);
        return ctx.App;
    }

    private async Task NotifyOfferResponseAsync(WorkflowContext ctx, CancellationToken ct)
    {
        await notify.RoleAsync(NotificationEvents.OfferResponse, ctx.App, Roles.AdmissionsCommittee, ct: ct);
        await notify.RoleAsync(NotificationEvents.OfferResponse, ctx.App, Roles.Registrar, ct: ct);
    }

    /// <summary>A seat came free: tell the committee when someone is waiting for it. Promotion stays a human decision.</summary>
    private async Task SeatFreedAsync(WorkflowContext ctx, CancellationToken ct)
    {
        var app = ctx.App;
        if (!ctx.Settings.WaitlistEnabled) return;
        if (await db.Waitlist.AnyAsync(w => w.CycleId == app.CycleId && w.Program == app.Program && w.Status == WaitlistStatus.Active, ct))
            await notify.RoleAsync(NotificationEvents.SeatAvailable, app, Roles.AdmissionsCommittee, ct: ct);
    }

    /* ---------- interviews and conditions, applicant side ---------- */

    public async Task<Interview> ConfirmInterviewAsync(int interviewId, int applicantId, CancellationToken ct)
    {
        var appId = await db.Interviews.Where(i => i.Id == interviewId).Select(i => (int?)i.ApplicationId).FirstOrDefaultAsync(ct) ?? throw WorkflowException.NotFound();
        var ctx = await LoadForApplicantAsync(appId, applicantId, ct);
        var interview = ctx.App.Interviews.First(i => i.Id == interviewId);
        if (interview.Status is not (InterviewStatus.Scheduled or InterviewStatus.Rescheduled)) throw new WorkflowException("invalidStatus");
        interview.Status = InterviewStatus.Confirmed;
        interview.ApplicantConfirmedAt = clock.UtcNow;
        interview.Version++;
        Record(ctx.App, "interviewConfirmed", Actor.Applicant(applicantId), visibility: EventVisibility.Applicant, data: new { interviewId });
        await SaveAsync(ct);
        return interview;
    }

    /// <summary>The applicant's evidence for a condition: a file, a note, or both.</summary>
    public async Task<AdmissionCondition> SubmitConditionEvidenceAsync(int conditionId, int applicantId, CheckedUpload? upload, string? note, CancellationToken ct)
    {
        var appId = await db.Conditions.Where(c => c.Id == conditionId).Select(c => (int?)c.ApplicationId).FirstOrDefaultAsync(ct) ?? throw WorkflowException.NotFound();
        var ctx = await LoadForApplicantAsync(appId, applicantId, ct);
        CheckVersion(ctx.App);
        var condition = ctx.App.Conditions.First(c => c.Id == conditionId);
        if (ctx.App.Status is not (S.Accepted or S.ConditionallyAccepted or S.OfferAccepted)
            || condition.Status is not (ConditionStatus.Pending or ConditionStatus.Rejected or ConditionStatus.Submitted))
            throw new WorkflowException("invalidStatus");
        if (upload is null && string.IsNullOrWhiteSpace(note)) throw WorkflowException.Fields(new() { ["file"] = "fileMissing" });

        string? stored = null;
        if (upload is not null)
        {
            await using (var s = upload.File.OpenReadStream()) stored = await files.SaveAsync(s, upload.Extension, ct);
            if (ctx.App.Documents.FirstOrDefault(d => d.Id == condition.EvidenceDocumentId) is { } previous)
            {
                previous.IsCurrent = false;   // kept as an earlier version
                previous.SupersededAt = clock.UtcNow;
            }
            condition.EvidenceDocument = new ApplicationDocument
            {
                ApplicationId = appId, Key = ConditionEvidenceKey, FileName = upload.Name, ContentType = upload.ContentType, Size = upload.File.Length,
                StoragePath = stored, Source = "condition", UploadedAt = clock.UtcNow, Status = DocumentStatus.PendingReview,
                Version = ctx.App.Documents.Count(d => d.Key == ConditionEvidenceKey) + 1,
            };
        }
        condition.EvidenceNote = Clip(note);
        condition.EvidenceSubmittedAt = clock.UtcNow;
        condition.Status = ConditionStatus.Submitted;
        Record(ctx.App, "conditionEvidence", Actor.Applicant(applicantId), visibility: EventVisibility.Applicant, data: new { conditionId });
        var verifiers = condition.VerifierId is { } v ? [v] : ctx.Officer is { } o ? [o.StaffUserId] : new List<int>();
        if (verifiers.Count > 0) await notify.StaffAsync(NotificationEvents.ConditionEvidence, ctx.App, verifiers, ct: ct);
        else await notify.RoleAsync(NotificationEvents.ConditionEvidence, ctx.App, Roles.Registrar, ct: ct);
        try { await SaveAsync(ct); }
        catch
        {
            if (stored is not null) files.Delete(stored);
            throw;
        }
        return condition;
    }
}
