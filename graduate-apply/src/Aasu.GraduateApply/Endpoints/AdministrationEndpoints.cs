using System.Globalization;
using System.Text.Json;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Endpoints;

public sealed record WorkflowCreateRequest(string? Name, string? Program, JsonElement? Settings, string? Note);
public sealed record WorkflowUpdateRequest(string? Name, JsonElement? Settings, string? Note);
public sealed record WorkflowMigrateRequest(List<int>? ApplicationIds, string? Reason);
public sealed record WorkflowValidateRequest(JsonElement? Settings);
public sealed record CycleRequest(string? Name, string? AcademicYear, string? Semester, DateOnly? OpensOn, DateOnly? Deadline,
    DateOnly? LanguageTestMinDate, string? ReferencePrefix, string? Status);
public sealed record IntakeRequest(int? Capacity, bool? NoLimit, bool? IsOpen, string? Department);
public sealed record AvailabilityRequest(bool? IsAvailable, DateTime? UnavailableUntil, bool? ClearUnavailableUntil, int? MaxWorkload);
public sealed record ConflictRequest(int? StaffUserId, string? ApplicationReference, int? ApplicantId, string? Reason);
public sealed record TemplateRequest(string? SubjectAr, string? SubjectEn, string? BodyAr, string? BodyEn, bool? SendEmail, bool? SendInApp, bool? IsActive);

/// <summary>
/// Administration (§15, §2 System Administrator): workflow configuration and its versions, admission cycles,
/// seats and routing per program, availability and workload limits, conflicts of interest, notification
/// wording and delivery, the audit log, and running the scheduled jobs on demand.
/// </summary>
public static class AdministrationEndpoints
{
    public static void MapAdministrationApi(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api").RequireAuthorization(Policies.Staff).DisableAntiforgery().WithWorkflowErrors();

        /* ---------- workflow configuration ---------- */
        var wf = api.MapGroup("/workflows");
        wf.MapGet("", async (WorkflowConfigService c, CancellationToken ct) => Results.Ok(await c.ListAsync(ct))).RequirePermission(Permissions.WorkflowsManage);
        wf.MapGet("/{id:int}", async (int id, WorkflowConfigService c, CancellationToken ct) => Results.Ok(await c.GetAsync(id, ct))).RequirePermission(Permissions.WorkflowsManage);
        wf.MapPost("", async (WorkflowCreateRequest b, WorkflowConfigService c, AccessService a, CancellationToken ct) =>
        {
            var id = await c.CreateAsync(b.Name, b.Program, Settings(b.Settings, required: false), b.Note, await a.StaffAsync(ct), ct);
            return Results.Created($"/api/workflows/{id}", await c.GetAsync(id, ct));
        }).RequirePermission(Permissions.WorkflowsManage);
        wf.MapPut("/{id:int}", async (int id, WorkflowUpdateRequest b, WorkflowConfigService c, AccessService a, CancellationToken ct) =>
        {
            await c.UpdateAsync(id, b.Name, Settings(b.Settings, required: true), b.Note, await a.StaffAsync(ct), ct);
            return Results.Ok(await c.GetAsync(id, ct));
        }).RequirePermission(Permissions.WorkflowsManage);
        wf.MapPost("/{id:int}/migrate", async (int id, WorkflowMigrateRequest b, WorkflowConfigService c, AccessService a, CancellationToken ct) =>
            Results.Ok(await c.MigrateAsync(id, b.ApplicationIds, b.Reason, await a.StaffAsync(ct), ct))).RequirePermission(Permissions.WorkflowsManage);
        // Checks settings without saving them: field errors, and transition-table problems (unreachable stages, no way to finish).
        wf.MapPost("/validate", (WorkflowValidateRequest b) =>
        {
            var settings = Settings(b.Settings, required: true)!;
            var edges = StatusFlow.Effective(settings);
            return Results.Ok(new
            {
                valid = settings.Validate().Count == 0,
                errors = settings.Validate(),
                transitions = edges.Select(t => new { from = t.From.ToString(), to = t.To.ToString(), kind = t.Kind.ToString() }),
            });
        }).RequirePermission(Permissions.WorkflowsManage);
        wf.MapGet("/defaults", () =>
        {
            var settings = new WorkflowSettings();
            return Results.Ok(new
            {
                settings,
                transitions = StatusFlow.Effective(settings).Select(t => new { from = t.From.ToString(), to = t.To.ToString(), kind = t.Kind.ToString() }),
                statuses = Enum.GetValues<ApplicationStatus>().Select(x => new { value = x.ToString(), group = StatusFlow.Group(x), ar = StatusFlow.Labels[x].Ar, en = StatusFlow.Labels[x].En }),
            });
        }).RequirePermission(Permissions.WorkflowsManage);

        /* ---------- cycles and intakes ---------- */
        var cycles = api.MapGroup("/admin/cycles");
        cycles.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Cycles.AsNoTracking().OrderByDescending(c => c.Id).ToListAsync(ct))).RequirePermission(Permissions.CyclesManage);
        cycles.MapPost("", async (CycleRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var cycle = new AdmissionCycle { CreatedAt = clock.UtcNow, Status = CycleStatus.Planned };
            ApplyCycle(cycle, b, isNew: true);
            if (await db.Cycles.AnyAsync(c => c.ReferencePrefix == cycle.ReferencePrefix, ct)) throw WorkflowException.Fields(new() { ["referencePrefix"] = "exists" });
            db.Cycles.Add(cycle);
            await db.SaveChangesAsync(ct);
            foreach (var p in Catalog.Programs)
                db.Intakes.Add(new ProgramIntake { CycleId = cycle.Id, Program = p.Id, Department = p.College, Capacity = Catalog.SeatsPerProgram });
            Audit(db, await a.StaffAsync(ct), clock, "cycle.created", "AdmissionCycle", cycle.Id, new { cycle.Name, cycle.Deadline });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/cycles/{cycle.Id}", cycle);
        }).RequirePermission(Permissions.CyclesManage);
        cycles.MapPut("/{id:int}", async (int id, CycleRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var cycle = await db.Cycles.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw WorkflowException.NotFound();
            var hasSubmitted = await db.Applications.AnyAsync(x => x.CycleId == id && x.SubmittedAt != null, ct);
            if (hasSubmitted && b.ReferencePrefix is not null && b.ReferencePrefix != cycle.ReferencePrefix)
                throw WorkflowException.Fields(new() { ["referencePrefix"] = "inUse" });   // references already issued never change
            ApplyCycle(cycle, b, isNew: false);
            if (cycle.Status == CycleStatus.Open && await db.Cycles.AnyAsync(c => c.Id != id && c.Status == CycleStatus.Open, ct))
                throw WorkflowException.Fields(new() { ["status"] = "anotherOpen" });
            Audit(db, await a.StaffAsync(ct), clock, "cycle.updated", "AdmissionCycle", id, b);
            await db.SaveChangesAsync(ct);
            return Results.Ok(cycle);
        }).RequirePermission(Permissions.CyclesManage);

        var intakes = api.MapGroup("/admin/intakes");
        intakes.MapGet("", async (int? cycle, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.Intakes.AsNoTracking();
            if (cycle is { } c) q = q.Where(i => i.CycleId == c);
            return Results.Ok(await q.OrderBy(i => i.CycleId).ThenBy(i => i.Program).ToListAsync(ct));
        }).RequirePermission(Permissions.CyclesManage);
        intakes.MapPut("/{id:int}", async (int id, IntakeRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var intake = await db.Intakes.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw WorkflowException.NotFound();
            var e = new Dictionary<string, string>();
            if (b.NoLimit == true) intake.Capacity = null;
            else if (b.Capacity is { } cap)
            {
                var taken = await db.Applications.CountAsync(x => x.CycleId == intake.CycleId && x.Program == intake.Program
                    && StatusFlow.SeatHolding.Contains(x.Status), ct);
                if (cap is < 0 or > 10_000) e["capacity"] = "range";
                else if (cap < taken) e["capacity"] = "belowTaken";   // cannot take back seats already given
                else intake.Capacity = cap;
            }
            if (b.Department is { } dept)
            {
                if (!Catalog.Programs.Any(p => p.College == dept)) e["department"] = "invalid";
                else intake.Department = dept;   // new submissions are routed here; submitted ones keep theirs
            }
            if (b.IsOpen is { } open) intake.IsOpen = open;
            if (e.Count > 0) throw WorkflowException.Fields(e);
            intake.Version++;
            Audit(db, await a.StaffAsync(ct), clock, "intake.updated", "ProgramIntake", id, b);
            await db.SaveChangesAsync(ct);
            return Results.Ok(intake);
        }).RequirePermission(Permissions.CyclesManage);

        /* ---------- availability and workload limits ---------- */
        // Staff set their own availability; supervisors and administrators set anyone's, and workload limits.
        api.MapPut("/admin/staff/{id:int}/availability", async (int id, AvailabilityRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var me = await a.StaffAsync(ct);
            var manager = me.Has(Permissions.Assign) || me.Has(Permissions.UsersManage);
            if (id != me.Id && !manager) throw WorkflowException.Forbidden();
            if (b.MaxWorkload is not null && !manager) throw WorkflowException.Forbidden();
            var user = await db.Staff.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw WorkflowException.NotFound();
            if (b.MaxWorkload is { } max && max is < 0 or > 1000) throw WorkflowException.Fields(new() { ["maxWorkload"] = "range" });
            if (b.IsAvailable is { } available) user.IsAvailable = available;
            if (b.ClearUnavailableUntil == true) user.UnavailableUntil = null;
            else if (b.UnavailableUntil is { } until) user.UnavailableUntil = DateTime.SpecifyKind(until, DateTimeKind.Utc);
            if (b.MaxWorkload is { } m) user.MaxWorkload = m == 0 ? null : m;
            Audit(db, me, clock, "staff.availability", "StaffUser", id, new { user.IsAvailable, user.UnavailableUntil, user.MaxWorkload });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { user.Id, user.IsAvailable, user.UnavailableUntil, user.MaxWorkload });
        });

        /* ---------- conflicts of interest ---------- */
        var conflicts = api.MapGroup("/admin/conflicts");
        conflicts.MapGet("", async (AppDbContext db, AccessService a, CancellationToken ct) =>
        {
            Require(await a.StaffAsync(ct), Permissions.UsersManage, Permissions.Override);
            var list = await (from c in db.Conflicts
                              join s in db.Staff on c.StaffUserId equals s.Id
                              select new { c.Id, c.StaffUserId, staff = s.DisplayName, c.ApplicantId, c.Reason, c.CreatedAt,
                                  references = db.Applications.Where(x => x.ApplicantId == c.ApplicantId && x.Reference != null).Select(x => x.Reference).ToList() })
                .OrderByDescending(c => c.Id).ToListAsync(ct);
            return Results.Ok(list);
        });
        conflicts.MapPost("", async (ConflictRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var me = await a.StaffAsync(ct);
            Require(me, Permissions.UsersManage, Permissions.Override);
            var e = new Dictionary<string, string>();
            var reason = WorkflowService.Clip(b.Reason, 500);
            if (reason is null) e["reason"] = "required";
            if (b.StaffUserId is not { } staffId || !await db.Staff.AnyAsync(s => s.Id == staffId, ct)) e["staffUserId"] = "invalid";
            var applicantId = b.ApplicantId
                ?? await db.Applications.Where(x => x.Reference == b.ApplicationReference).Select(x => (int?)x.ApplicantId).FirstOrDefaultAsync(ct);
            if (applicantId is null || !await db.Applicants.AnyAsync(x => x.Id == applicantId, ct)) e["applicationReference"] = "invalid";
            if (e.Count > 0) throw WorkflowException.Fields(e);
            if (await db.Conflicts.AnyAsync(c => c.StaffUserId == b.StaffUserId && c.ApplicantId == applicantId, ct)) throw new WorkflowException("exists");
            var conflict = new ConflictOfInterest { StaffUserId = b.StaffUserId!.Value, ApplicantId = applicantId!.Value, Reason = reason!, CreatedAt = clock.UtcNow, CreatedById = me.Id };
            db.Conflicts.Add(conflict);
            Audit(db, me, clock, "conflict.added", "StaffUser", conflict.StaffUserId, new { conflict.ApplicantId });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { conflict.Id, conflict.StaffUserId, conflict.ApplicantId, conflict.Reason, conflict.CreatedAt });
        });
        conflicts.MapDelete("/{id:int}", async (int id, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var me = await a.StaffAsync(ct);
            Require(me, Permissions.UsersManage, Permissions.Override);
            var c = await db.Conflicts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw WorkflowException.NotFound();
            db.Conflicts.Remove(c);
            Audit(db, me, clock, "conflict.removed", "StaffUser", c.StaffUserId, new { c.ApplicantId });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        /* ---------- notifications: wording and delivery ---------- */
        var templates = api.MapGroup("/admin/notification-templates");
        templates.MapGet("", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(await db.NotificationTemplates.AsNoTracking().OrderBy(t => t.Event).ToListAsync(ct))).RequirePermission(Permissions.SettingsManage);
        templates.MapPut("/{evt}", async (string evt, TemplateRequest b, AppDbContext db, AccessService a, AdmissionsClock clock, CancellationToken ct) =>
        {
            var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.Event == evt, ct) ?? throw WorkflowException.NotFound();
            var e = new Dictionary<string, string>();
            string? Text(string? v, string field, int max)
            {
                if (v is null) return null;
                if (v.Trim().Length is 0 || v.Length > max) { e[field] = "required"; return null; }
                return v.Trim();
            }
            var subjectAr = Text(b.SubjectAr, "subjectAr", 200);
            var subjectEn = Text(b.SubjectEn, "subjectEn", 200);
            var bodyAr = Text(b.BodyAr, "bodyAr", 4000);
            var bodyEn = Text(b.BodyEn, "bodyEn", 4000);
            if (e.Count > 0) throw WorkflowException.Fields(e);
            t.SubjectAr = subjectAr ?? t.SubjectAr;
            t.SubjectEn = subjectEn ?? t.SubjectEn;
            t.BodyAr = bodyAr ?? t.BodyAr;
            t.BodyEn = bodyEn ?? t.BodyEn;
            if (b.SendEmail is { } email) t.SendEmail = email;
            if (b.SendInApp is { } inApp) t.SendInApp = inApp;
            if (b.IsActive is { } active) t.IsActive = active;
            t.UpdatedAt = clock.UtcNow;
            Audit(db, await a.StaffAsync(ct), clock, "template.updated", "NotificationTemplate", t.Id, new { t.Event });
            await db.SaveChangesAsync(ct);
            return Results.Ok(t);
        }).RequirePermission(Permissions.SettingsManage);

        // Delivery tracking: what was sent, what failed and why (the error type only), and retrying failures.
        api.MapGet("/admin/notification-deliveries", async (string? status, int? page, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.Notifications.AsNoTracking().Where(n => n.Channel == NotificationChannel.Email);
            if (Enum.TryParse<NotificationStatus>(status, out var st)) q = q.Where(n => n.Status == st);
            var total = await q.CountAsync(ct);
            var p = Math.Max(1, page ?? 1);
            var items = await q.OrderByDescending(n => n.Id).Skip((p - 1) * 50).Take(50)
                .Select(n => new { n.Id, n.Event, n.Audience, n.ApplicationId, n.Status, n.Attempts, n.NextAttemptAt, n.SentAt, n.LastError, n.CreatedAt })
                .ToListAsync(ct);
            return Results.Ok(new { total, page = p, items });
        }).RequirePermission(Permissions.SettingsManage);
        api.MapPost("/admin/notification-deliveries/{id:int}/retry", async (int id, AppDbContext db, AdmissionsClock clock, CancellationToken ct) =>
        {
            var now = clock.UtcNow;
            var n = await db.Notifications.Where(x => x.Id == id && x.Status == NotificationStatus.Failed)
                .ExecuteUpdateAsync(x => x.SetProperty(v => v.Status, NotificationStatus.Pending).SetProperty(v => v.Attempts, 0).SetProperty(v => v.NextAttemptAt, now), ct);
            return n == 0 ? Results.NotFound() : Results.NoContent();
        }).RequirePermission(Permissions.SettingsManage);

        /* ---------- audit log ---------- */
        api.MapGet("/admin/audit-logs", async (string? entityType, string? entityId, int? page, AppDbContext db, CancellationToken ct) =>
        {
            var q = db.AuditLogs.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(x => x.EntityType == entityType);
            if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(x => x.EntityId == entityId);
            var total = await q.CountAsync(ct);
            var p = Math.Max(1, page ?? 1);
            var items = await q.OrderByDescending(x => x.Id).Skip((p - 1) * 50).Take(50).ToListAsync(ct);
            return Results.Ok(new { total, page = p, items });
        }).RequirePermission(Permissions.AuditView);

        /* ---------- scheduled jobs on demand ---------- */
        api.MapPost("/admin/jobs/run", async (WorkflowService wf, NotificationDispatcher dispatcher, CancellationToken ct) =>
        {
            var run = await wf.RunScheduledJobsAsync(ct);
            var sent = await dispatcher.DispatchAsync(ct: ct);
            return Results.Ok(new { run, notificationsProcessed = sent });
        }).RequirePermission(Permissions.SettingsManage);
    }

    private static WorkflowSettings? Settings(JsonElement? raw, bool required)
    {
        if (raw is not { ValueKind: JsonValueKind.Object } json)
            return required ? throw WorkflowException.Fields(new() { ["settings"] = "required" }) : null;
        try { return WorkflowSettings.FromJson(json.GetRawText()); }
        catch (JsonException) { throw WorkflowException.Fields(new() { ["settings"] = "invalid" }); }
    }

    private static void ApplyCycle(AdmissionCycle cycle, CycleRequest b, bool isNew)
    {
        var e = new Dictionary<string, string>();
        string? Value(string? v, string field, int max)
        {
            if (v is null) { if (isNew) e[field] = "required"; return null; }
            var t = v.Trim();
            if (t.Length is 0 || t.Length > max) { e[field] = "required"; return null; }
            return t;
        }
        var name = Value(b.Name, "name", 40);
        var year = Value(b.AcademicYear, "academicYear", 20);
        var semester = Value(b.Semester, "semester", 20);
        var prefix = Value(b.ReferencePrefix, "referencePrefix", 30);
        if (semester is not null && semester is not ("Fall" or "Spring" or "Summer")) e["semester"] = "invalid";
        if (prefix is not null && !System.Text.RegularExpressions.Regex.IsMatch(prefix, "^[A-Z0-9-]{3,30}$")) e["referencePrefix"] = "format";
        if (isNew && b.Deadline is null) e["deadline"] = "required";
        if (isNew && b.LanguageTestMinDate is null) e["languageTestMinDate"] = "required";
        CycleStatus? status = null;
        if (b.Status is not null)
        {
            if (Enum.TryParse<CycleStatus>(b.Status, out var st) && Enum.IsDefined(st) && !int.TryParse(b.Status, out _)) status = st;
            else e["status"] = "invalid";
        }
        var opens = b.OpensOn ?? cycle.OpensOn;
        var deadline = b.Deadline ?? cycle.Deadline;
        if (opens is { } o && o > deadline) e["opensOn"] = "afterDeadline";
        if (e.Count > 0) throw WorkflowException.Fields(e);

        if (name is not null) cycle.Name = name;
        if (year is not null) cycle.AcademicYear = year;
        if (semester is not null) cycle.Semester = semester;
        if (prefix is not null) cycle.ReferencePrefix = prefix;
        if (b.OpensOn is not null) cycle.OpensOn = b.OpensOn;
        if (b.Deadline is { } d) cycle.Deadline = d;
        if (b.LanguageTestMinDate is { } l) cycle.LanguageTestMinDate = l;
        if (status is { } s) cycle.Status = s;
    }

    private static void Require(StaffActor s, params string[] anyOf)
    {
        if (!anyOf.Any(s.Has)) throw WorkflowException.Forbidden();
    }

    private static void Audit(AppDbContext db, StaffActor me, AdmissionsClock clock, string action, string entityType, int id, object data) => db.AuditLogs.Add(new AuditLog
    {
        At = clock.UtcNow, ActorStaffId = me.Id, ActorName = me.Name, Action = action, EntityType = entityType,
        EntityId = id.ToString(CultureInfo.InvariantCulture), DataJson = JsonSerializer.Serialize(data),
    });
}
