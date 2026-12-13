using System.Text.Json;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>
/// Workflow configurations: a default one and optional ones per program, each a series of immutable versions.
/// Submitted applications keep the version they were submitted under until an administrator migrates them.
/// </summary>
public sealed class WorkflowConfigService(AppDbContext db, AdmissionsClock clock)
{
    private readonly Dictionary<int, WorkflowSettings> _versions = [];

    public async Task<WorkflowSettings> ForApplicationAsync(Application app, CancellationToken ct) =>
        app.WorkflowVersionId is { } v ? await VersionAsync(v, ct) : (await CurrentForProgramAsync(app.Program, ct)).Settings;

    public async Task<WorkflowSettings> VersionAsync(int versionId, CancellationToken ct)
    {
        if (_versions.TryGetValue(versionId, out var s)) return s;
        var json = await db.WorkflowVersions.Where(v => v.Id == versionId).Select(v => v.SettingsJson).FirstOrDefaultAsync(ct);
        return _versions[versionId] = WorkflowSettings.FromJson(json);
    }

    /// <summary>The configuration a new submission to this program gets: the program's own, else the default.</summary>
    public async Task<(int? VersionId, WorkflowSettings Settings)> CurrentForProgramAsync(string? program, CancellationToken ct)
    {
        var definitions = await db.Workflows.AsNoTracking()
            .Where(w => w.CurrentVersionId != null && (w.Program == null || w.Program == program)).ToListAsync(ct);
        var def = definitions.FirstOrDefault(d => program is not null && d.Program == program) ?? definitions.FirstOrDefault(d => d.Program is null);
        return def?.CurrentVersionId is { } v ? (v, await VersionAsync(v, ct)) : (null, new WorkflowSettings());
    }

    /// <summary>Creates the default configuration on first start.</summary>
    public static async Task EnsureDefaultAsync(AppDbContext db, DateTime now, CancellationToken ct)
    {
        if (await db.Workflows.AnyAsync(w => w.Program == null, ct)) return;
        var def = new WorkflowDefinition { Name = "Default graduate admissions workflow", CreatedAt = now };
        def.Versions.Add(new WorkflowDefinitionVersion { Number = 1, SettingsJson = new WorkflowSettings().ToJson(), CreatedAt = now, Note = "Initial configuration" });
        db.Workflows.Add(def);
        await db.SaveChangesAsync(ct);
        def.CurrentVersionId = def.Versions[0].Id;
        await db.SaveChangesAsync(ct);
    }

    /* ---------- administration ---------- */

    public async Task<List<object>> ListAsync(CancellationToken ct)
    {
        var defs = await db.Workflows.AsNoTracking().Include(w => w.Versions).OrderBy(w => w.Program != null).ThenBy(w => w.Program).ToListAsync(ct);
        var counts = await db.Applications.Where(a => a.WorkflowVersionId != null).GroupBy(a => a.WorkflowVersionId)
            .Select(g => new { Id = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        return defs.Select(d => Dto(d, counts, includeVersions: false)).ToList();
    }

    public async Task<object> GetAsync(int id, CancellationToken ct)
    {
        var def = await db.Workflows.AsNoTracking().Include(w => w.Versions).FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw WorkflowException.NotFound();
        var ids = def.Versions.Select(v => v.Id).ToList();
        var counts = await db.Applications.Where(a => a.WorkflowVersionId != null && ids.Contains(a.WorkflowVersionId.Value)).GroupBy(a => a.WorkflowVersionId)
            .Select(g => new { Id = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, ct);
        return Dto(def, counts, includeVersions: true);
    }

    private static object Dto(WorkflowDefinition d, Dictionary<int, int> counts, bool includeVersions)
    {
        var current = d.Versions.FirstOrDefault(v => v.Id == d.CurrentVersionId);
        return new
        {
            d.Id, d.Name, d.Program, d.CreatedAt,
            currentVersion = current is null ? null : new { current.Id, current.Number, current.CreatedAt, current.Note, settings = WorkflowSettings.FromJson(current.SettingsJson) },
            versions = includeVersions
                ? d.Versions.OrderByDescending(v => v.Number).Select(v => new { v.Id, v.Number, v.CreatedAt, v.Note, applications = counts.GetValueOrDefault(v.Id) })
                : null,
            applications = d.Versions.Sum(v => counts.GetValueOrDefault(v.Id)),
        };
    }

    public async Task<int> CreateAsync(string? name, string? program, WorkflowSettings? settings, string? note, StaffActor s, CancellationToken ct)
    {
        var e = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120) e["name"] = "required";
        if (Catalog.Program(program) is null) e["program"] = "invalid";   // the default exists already; new ones are per program
        else if (await db.Workflows.AnyAsync(w => w.Program == program, ct)) e["program"] = "exists";
        settings ??= new WorkflowSettings();
        foreach (var (k, v) in settings.Validate()) e[$"settings.{k}"] = v;
        if (e.Count > 0) throw WorkflowException.Fields(e);

        var def = new WorkflowDefinition { Name = name!.Trim(), Program = program, CreatedAt = clock.UtcNow };
        def.Versions.Add(new WorkflowDefinitionVersion { Number = 1, SettingsJson = settings.ToJson(), CreatedAt = clock.UtcNow, CreatedById = s.Id, Note = WorkflowService.Clip(note) });
        db.Workflows.Add(def);
        await db.SaveChangesAsync(ct);
        def.CurrentVersionId = def.Versions[0].Id;
        Audit(s, "workflow.created", def.Id, new { def.Program, version = 1 });
        await db.SaveChangesAsync(ct);
        return def.Id;
    }

    /// <summary>Saves new settings as a new version. Applications already submitted keep theirs.</summary>
    public async Task UpdateAsync(int id, string? name, WorkflowSettings? settings, string? note, StaffActor s, CancellationToken ct)
    {
        var def = await db.Workflows.Include(w => w.Versions).FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw WorkflowException.NotFound();
        var e = new Dictionary<string, string>();
        if (name is not null && (name.Trim().Length is 0 or > 120)) e["name"] = "required";
        if (settings is null) e["settings"] = "required";
        else foreach (var (k, v) in settings.Validate()) e[$"settings.{k}"] = v;
        if (e.Count > 0) throw WorkflowException.Fields(e);

        if (name is not null) def.Name = name.Trim();
        var number = def.Versions.Max(v => v.Number) + 1;
        var version = new WorkflowDefinitionVersion { Number = number, SettingsJson = settings!.ToJson(), CreatedAt = clock.UtcNow, CreatedById = s.Id, Note = WorkflowService.Clip(note) };
        def.Versions.Add(version);
        await db.SaveChangesAsync(ct);
        def.CurrentVersionId = version.Id;
        Audit(s, "workflow.updated", def.Id, new { version = number });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Moves submitted applications onto the current version (all of the definition's, or the ones listed).
    /// Applications whose current status the new version no longer allows are left where they are and reported.
    /// </summary>
    public async Task<object> MigrateAsync(int id, List<int>? applicationIds, string? reason, StaffActor s, CancellationToken ct)
    {
        var def = await db.Workflows.Include(w => w.Versions).FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw WorkflowException.NotFound();
        var why = WorkflowService.Clip(reason) ?? throw WorkflowException.Fields(new() { ["reason"] = "required" });
        var target = def.CurrentVersionId ?? throw new WorkflowException("noVersion");
        var settings = await VersionAsync(target, ct);
        var versionIds = def.Versions.Select(v => v.Id).Where(v => v != target).ToList();
        var q = db.Applications.Where(a => a.WorkflowVersionId != null && versionIds.Contains(a.WorkflowVersionId.Value));
        if (applicationIds is { Count: > 0 }) q = q.Where(a => applicationIds.Contains(a.Id));
        var apps = await q.ToListAsync(ct);
        var used = StatusFlow.Effective(settings).SelectMany(t => new[] { t.From, t.To }).ToHashSet();
        var moved = new List<int>();
        var skipped = new List<int>();
        foreach (var app in apps)
        {
            if (!used.Contains(app.Status)) { skipped.Add(app.Id); continue; }
            var from = app.WorkflowVersionId;
            app.WorkflowVersionId = target;
            app.Version++;
            db.Events.Add(new ApplicationEvent
            {
                ApplicationId = app.Id, At = clock.UtcNow, Action = "workflowMigrated", ActorType = ActorType.Staff, StaffUserId = s.Id, StaffName = s.Name,
                Reason = why, DataJson = JsonSerializer.Serialize(new { from, to = target }), Stage = app.Stage, Decision = app.Decision,
            });
            moved.Add(app.Id);
        }
        Audit(s, "workflow.migrated", def.Id, new { to = target, count = moved.Count, skipped = skipped.Count });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new WorkflowException("concurrencyConflict"); }
        return new { migrated = moved, skipped };
    }

    private void Audit(StaffActor s, string action, int id, object data) => db.AuditLogs.Add(new AuditLog
    {
        At = clock.UtcNow, ActorStaffId = s.Id, ActorName = s.Name, Action = action, EntityType = "Workflow",
        EntityId = id.ToString(System.Globalization.CultureInfo.InvariantCulture), DataJson = JsonSerializer.Serialize(data),
    });
}
