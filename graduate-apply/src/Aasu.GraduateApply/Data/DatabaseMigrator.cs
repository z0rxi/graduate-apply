using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Aasu.GraduateApply.Data;

/// <summary>
/// Brings the database up to date without losing data. Databases made before migrations existed (by
/// EnsureCreated) are first recorded as being at the InitialCreate migration, whose schema they match; then
/// the pending migrations run, then the data upgrades below. Every step can run again safely.
/// </summary>
public static class DatabaseMigrator
{
    private const string SettingCycleFromOptions = "upgrade:cycle1-from-options";
    private const string SettingSearchText = "upgrade:search-text-without-civil-id";

    public static async Task MigrateAsync(AppDbContext db, ILogger log, CancellationToken ct)
    {
        await BaselineAsync(db, log, ct);
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            log.LogInformation("Applying database migrations: {Migrations}", string.Join(", ", pending));
            await db.Database.MigrateAsync(ct);
        }
    }

    /// <summary>An existing pre-workflow database without a migrations history: record InitialCreate as applied.</summary>
    private static async Task BaselineAsync(AppDbContext db, ILogger log, CancellationToken ct)
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct) || !await creator.HasTablesAsync(ct)) return;
        var history = db.GetService<IHistoryRepository>();
        if (await history.ExistsAsync(ct)) return;
        if (!await TableExistsAsync(db, "Applicants", ct)) return;
        if (await TableExistsAsync(db, "Cycles", ct))
            throw new InvalidOperationException("The database has workflow tables but no migrations history. Restore a backup or add the history rows by hand; nothing was changed.");

        var initial = db.Database.GetMigrations().First();
        log.LogWarning("Existing database without a migrations history: recording {Migration} as applied (its schema matches) before upgrading.", initial);
        await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript(), ct);
        await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(initial, ProductInfo.GetVersion())), ct);
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table, CancellationToken ct)
    {
        var sql = db.Database.IsSqlite()
            ? "SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = {0}"
            : "SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = {0}";
        return await db.Database.SqlQueryRaw<int>(sql, table).SingleAsync(ct) > 0;
    }

    /// <summary>
    /// Reference data and the upgrade of applications made before the workflow: the admission cycle, a seat
    /// intake per program, the default workflow and notification wording; and for older applications their
    /// department, workflow version, decision record and offer. Runs at every start; finds nothing to do once done.
    /// </summary>
    public static async Task UpgradeAsync(AppDbContext db, AdmissionsOptions options, AdmissionsClock clock, ILogger log, CancellationToken ct)
    {
        var now = clock.UtcNow;

        // The first cycle takes its dates from the Admissions settings once; afterwards it is edited through the API.
        if (!await db.Settings.AnyAsync(s => s.Key == SettingCycleFromOptions, ct))
        {
            var cycle = await db.Cycles.FirstOrDefaultAsync(c => c.Id == AdmissionCycle.DefaultId, ct);
            if (cycle is null)
            {
                cycle = new AdmissionCycle { Id = AdmissionCycle.DefaultId, CreatedAt = now };
                db.Cycles.Add(cycle);
            }
            cycle.Deadline = options.Deadline;
            cycle.LanguageTestMinDate = options.LanguageTestMinDate;
            cycle.ReferencePrefix = options.ReferencePrefix;
            var year = options.Deadline.Year;
            if (string.IsNullOrEmpty(cycle.Name)) cycle.Name = $"{year}-{year + 1}";
            if (string.IsNullOrEmpty(cycle.AcademicYear)) cycle.AcademicYear = $"{year}/{year + 1}";
            if (string.IsNullOrEmpty(cycle.Semester)) cycle.Semester = "Fall";
            db.Settings.Add(new SystemSetting { Key = SettingCycleFromOptions, Value = "done", UpdatedAt = now });
            await db.SaveChangesAsync(ct);
        }

        // A seat intake for every program in every cycle (15 seats, as before; routed to the program's college).
        var cycles = await db.Cycles.Select(c => c.Id).ToListAsync(ct);
        var intakes = await db.Intakes.Select(i => new { i.CycleId, i.Program }).ToListAsync(ct);
        foreach (var c in cycles)
            foreach (var p in Catalog.Programs.Where(p => !intakes.Any(i => i.CycleId == c && i.Program == p.Id)))
                db.Intakes.Add(new ProgramIntake { CycleId = c, Program = p.Id, Department = p.College, Capacity = Catalog.SeatsPerProgram });
        await db.SaveChangesAsync(ct);

        await WorkflowConfigService.EnsureDefaultAsync(db, now, ct);
        await NotificationService.EnsureTemplatesAsync(db, now, ct);
        var defaultVersion = await db.Workflows.Where(w => w.Program == null).Select(w => w.CurrentVersionId).FirstAsync(ct);
        var settings = WorkflowSettings.FromJson(await db.WorkflowVersions.Where(v => v.Id == defaultVersion).Select(v => v.SettingsJson).FirstAsync(ct));

        // Submitted applications from before the workflow: department, pinned workflow version, status date.
        var routes = await db.Intakes.ToDictionaryAsync(i => (i.CycleId, i.Program), i => i.Department, ct);
        var older = await db.Applications.Where(a => a.SubmittedAt != null && (a.Department == null || a.WorkflowVersionId == null || a.StatusChangedAt == null))
            .ToListAsync(ct);
        foreach (var a in older)
        {
            a.Department ??= a.Program is null ? null : routes.GetValueOrDefault((a.CycleId, a.Program)) ?? Catalog.Program(a.Program)?.College;
            a.WorkflowVersionId ??= defaultVersion;
            a.StatusChangedAt ??= a.DecidedAt ?? a.SubmittedAt;
        }

        // Decisions made before the workflow get their decision record, and acceptances an offer to answer.
        var decidedStatuses = new[] { ApplicationStatus.Accepted, ApplicationStatus.Rejected, ApplicationStatus.ConditionallyAccepted, ApplicationStatus.Waitlisted };
        var undocumented = await db.Applications
            .Where(a => decidedStatuses.Contains(a.Status) && !db.Decisions.Any(d => d.ApplicationId == a.Id))
            .Include(a => a.Offers).ToListAsync(ct);
        foreach (var a in undocumented)
        {
            var lastDecision = await db.Events.Where(e => e.ApplicationId == a.Id && e.Action == "decision").OrderByDescending(e => e.Id)
                .Select(e => new { e.StaffUserId, e.StaffName, e.At }).FirstOrDefaultAsync(ct);
            var outcome = a.Status switch
            {
                ApplicationStatus.Accepted => DecisionOutcome.Accepted,
                ApplicationStatus.ConditionallyAccepted => DecisionOutcome.ConditionallyAccepted,
                ApplicationStatus.Waitlisted => DecisionOutcome.Waitlisted,
                _ => DecisionOutcome.Rejected,
            };
            var decision = new AdmissionDecision
            {
                ApplicationId = a.Id, Outcome = outcome, DecidedById = lastDecision?.StaffUserId, DecidedByName = lastDecision?.StaffName,
                DecidedAt = a.DecidedAt ?? lastDecision?.At ?? a.StatusChangedAt ?? now,
                InternalJustification = "Recorded before the admissions workflow was introduced.",
            };
            db.Decisions.Add(decision);
            if (outcome == DecisionOutcome.Accepted && a.Offers.Count == 0)
                a.Offers.Add(new AdmissionOffer { Decision = decision, IssuedAt = now, ExpiresAt = now.AddDays(settings.OfferExpiryDays) });
        }
        if (older.Count > 0 || undocumented.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Upgraded {Count} applications and recorded {Decisions} earlier decisions for the workflow.", older.Count, undocumented.Count);
        }

        // The search text no longer holds the Civil ID (only staff allowed to see Civil IDs may search by one).
        if (!await db.Settings.AnyAsync(s => s.Key == SettingSearchText, ct))
        {
            var lastId = 0;
            while (true)
            {
                var batch = await db.Applications.Include(a => a.Applicant).Where(a => a.Id > lastId).OrderBy(a => a.Id).Take(200).ToListAsync(ct);
                if (batch.Count == 0) break;
                foreach (var a in batch) ApplicationService.Refresh(a, a.Applicant, FormData.FromJson(a.DataJson));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                lastId = batch[^1].Id;
            }
            db.Settings.Add(new SystemSetting { Key = SettingSearchText, Value = "done", UpdatedAt = now });
            await db.SaveChangesAsync(ct);
        }
    }
}
