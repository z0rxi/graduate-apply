using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aasu.GraduateApply.Tests;

/// <summary>
/// §16: a database made by the version before the workflow (EnsureCreated, so no migration history) is upgraded
/// in place on first start. Nothing is lost, the old stage and decision columns keep their values, and the
/// rows are mapped to workflow statuses, decisions, offers and role grants.
/// </summary>
public sealed class UpgradeTests
{
    private const string LegacyStaffPassword = "Legacy-Staff-2026";

    private sealed record LegacyApp(int Id, string CivilId, string Email, int Stage, string? Decision, bool Submitted);

    private static readonly LegacyApp[] Apps =
    [
        new(1, "298019990001", "first@example.com", 0, null, true),
        new(2, "298019990002", "second@example.com", 2, null, true),
        new(3, "298019990003", "third@example.com", 3, "accepted", true),
        new(4, "298019990004", "fourth@example.com", 0, null, false),
        new(5, "298019990005", "fifth@example.com", 3, "rejected", true),
    ];

    [Fact]
    public async Task A_database_from_before_the_workflow_is_upgraded_in_place_without_losing_anything()
    {
        using var app = new TestApp();
        Directory.CreateDirectory(app.Root);
        var path = Path.Combine(app.Root, "graduate-apply.db");
        await CreateLegacyDatabaseAsync(path);

        // Starting the application runs the baseline, the migrations and the one-time upgrade.
        var admin = await app.StaffAsync("legacyadmin", LegacyStaffPassword);

        await app.DbAsync(async db =>
        {
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Equal(db.Database.GetMigrations().ToList(), applied);

            Assert.Equal(5, await db.Applicants.CountAsync());
            Assert.Equal(Apps.Select(a => a.Email), await db.Applicants.OrderBy(a => a.Id).Select(a => a.Email).ToListAsync());
            var apps = await db.Applications.AsNoTracking().Include(a => a.Documents).OrderBy(a => a.Id).ToListAsync();
            Assert.Equal(
                [ApplicationStatus.Submitted, ApplicationStatus.AcademicReview, ApplicationStatus.Accepted, ApplicationStatus.Draft, ApplicationStatus.Rejected],
                apps.Select(a => a.Status));
            // The columns the portal used before keep their values.
            Assert.Equal(Apps.Select(a => a.Stage), apps.Select(a => a.Stage));
            Assert.Equal(Apps.Select(a => a.Decision), apps.Select(a => a.Decision));
            Assert.All(apps.Where(a => a.SubmittedAt is not null), a =>
            {
                Assert.Equal(1, a.CycleId);
                Assert.Equal("cse", a.Department);
                Assert.NotNull(a.WorkflowVersionId);
                Assert.NotNull(a.StatusChangedAt);
                Assert.DoesNotContain(Apps[a.Id - 1].CivilId, a.SearchText);   // Civil IDs leave the search text
                Assert.Contains(Apps[a.Id - 1].Email, a.SearchText);
                Assert.All(a.Documents, d => Assert.Equal(DocumentStatus.PendingReview, d.Status));
            });
            Assert.All(apps.Single(a => a.Id == 4).Documents, d => Assert.True(d.IsCurrent));

            var decisions = await db.Decisions.AsNoTracking().Where(d => d.IsCurrent).OrderBy(d => d.ApplicationId).ToListAsync();
            Assert.Equal([(3, DecisionOutcome.Accepted), (5, DecisionOutcome.Rejected)], decisions.Select(d => (d.ApplicationId, d.Outcome)));
            var offer = await db.Offers.AsNoTracking().SingleAsync();
            Assert.Equal((3, OfferStatus.Pending), (offer.ApplicationId, offer.Status));

            Assert.Equal(9, await db.Events.CountAsync(e => e.Action == "submitted" || e.Action == "stage" || e.Action == "decision"));
            Assert.True(await db.Events.Where(e => e.Action == "submitted").AllAsync(e => e.Visibility == EventVisibility.Applicant && e.ActorType == ActorType.Applicant));

            var grants = await db.Staff.AsNoTracking().Include(s => s.Grants).Where(s => s.UserName.StartsWith("legacy"))
                .ToDictionaryAsync(s => s.UserName, s => s.Grants.Select(g => g.Role).OrderBy(r => r).ToList());
            Assert.Equal([Roles.AdmissionSupervisor, Roles.SystemAdministrator], grants["legacyadmin"]);
            Assert.Equal([Roles.AdmissionOfficer], grants["legacyofficer"]);
            Assert.Equal("Open", (await db.Cycles.SingleAsync()).Status.ToString());
            Assert.Equal(Catalog.Programs.Count, await db.Intakes.CountAsync(i => i.CycleId == 1));
            return 0;
        });

        // Everyone signs in as before, and the upgraded applications carry on through the workflow.
        var applicant = app.Browser();
        await Http.ExpectAsync(await applicant.PostAsJsonAsync("/api/auth/signin", new { identifier = Apps[0].CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);
        var state = await applicant.GetJsonAsync("/api/application");
        Assert.Equal("AASU-PG-2027-0001", (string?)state["submitted"]!["ref"]);
        Assert.Equal("Submitted", (string?)state["submitted"]!["status"]);
        Assert.Equal("submitted", (string?)(await applicant.GetJsonAsync("/api/applications/1/timeline")).AsArray()[0]!["action"]);

        var officer = await app.StaffAsync("legacyofficer", LegacyStaffPassword);
        var me = await officer.GetJsonAsync("/api/admin/auth/me");
        Assert.Contains(me["roles"]!.AsArray(), r => (string?)r == Roles.AdmissionOfficer);
        await admin.PostOkAsync("/api/applications/1/assign", new { staffUserId = (int)me["id"]!, reason = "Upgraded file." });
        await officer.PostOkAsync("/api/applications/1/start-verification");

        // A new submission continues the numbering of the cycle.
        var a = await app.NewApplicantAsync();
        var submitted = await TestApp.SubmitCompleteAsync(a.Client);
        Assert.Equal("AASU-PG-2027-0006", (string?)submitted["submitted"]!["ref"]);

        // Running the upgrade again changes nothing.
        using var scope = app.Services.CreateScope();
        var db2 = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = (await db2.Decisions.CountAsync(), await db2.Offers.CountAsync(), await db2.RoleGrants.CountAsync(), await db2.Intakes.CountAsync(), await db2.Workflows.CountAsync());
        await DatabaseMigrator.MigrateAsync(db2, NullLogger.Instance, CancellationToken.None);
        await DatabaseMigrator.UpgradeAsync(db2, scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AdmissionsOptions>>().Value,
            scope.ServiceProvider.GetRequiredService<AdmissionsClock>(), NullLogger.Instance, CancellationToken.None);
        Assert.Equal(before, (await db2.Decisions.CountAsync(), await db2.Offers.CountAsync(), await db2.RoleGrants.CountAsync(), await db2.Intakes.CountAsync(), await db2.Workflows.CountAsync()));
    }

    /// <summary>The schema the earlier version made (InitialCreate), without migration history, with its kind of data.</summary>
    private static async Task CreateLegacyDatabaseAsync(string path)
    {
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite($"Data Source={path}").Options;
        await using (var db = new SqliteAppDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync("InitialCreate");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE \"__EFMigrationsHistory\"");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"__EFMigrationsLock\"");
        }

        var applicantHash = new PasswordHasher<Applicant>().HashPassword(null!, TestApp.ApplicantPassword);
        var staffHash = new PasswordHasher<StaffUser>().HashPassword(null!, LegacyStaffPassword);
        var data = JsonSerializer.SerializeToNode(TestApp.Draft())!["data"]!.ToJsonString();
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        async Task Exec(string sql, params (string Name, object? Value)[] values)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        await Exec("""
            INSERT INTO Staff (Id, UserName, NormalizedUserName, DisplayName, PasswordHash, Role, IsActive, SecurityStamp, CreatedAt, FailedSignIns)
            VALUES (1, 'legacyadmin', 'legacyadmin', 'Legacy Admin', $h, 'Admin', 1, 'stamp-1', '2026-10-01 08:00:00', 0),
                   (2, 'legacyofficer', 'legacyofficer', 'Legacy Officer', $h, 'Reviewer', 1, 'stamp-2', '2026-10-01 08:00:00', 0)
            """, ("$h", staffHash));
        foreach (var a in Apps)
        {
            var submittedAt = a.Submitted ? $"2026-11-{a.Id + 10:D2} 08:00:00" : null;
            await Exec("""
                INSERT INTO Applicants (Id, CivilId, Email, NormalizedEmail, PasswordHash, EmailVerified, CreatedAt, FirstName, LastName, Birthday, Nationality, CodeAttempts, FailedSignIns)
                VALUES ($id, $civil, $email, $email, $hash, 1, '2026-11-01 08:00:00', 'سارة', 'العلي', '1998-05-01', 'كويتي', 0, 0)
                """, ("$id", a.Id), ("$civil", a.CivilId), ("$email", a.Email), ("$hash", applicantHash));
            await Exec("""
                INSERT INTO Applications (Id, ApplicantId, CreatedAt, Step, MaxStep, DataJson, Declarations, SavedAt, Number, Reference, SubmittedAt, Stage, Decision, DecidedAt,
                    FullName, SearchText, Program, StudyMode, Gender, Nationality, Mobile, Gpa, LangTest, LangScore, LangScorePct, GradYear, MeetsMinimum)
                VALUES ($id, $id, '2026-11-01 08:00:00', 5, 5, $data, '1111', '2026-11-02 08:00:00', $number, $ref, $submitted, $stage, $decision, $decided,
                    'سارة العلي', $search, 'cyber', 'full', 'female', 'كويتي', '51234567', 3.5, 'toefl', 95, 95, 2021, 1)
                """,
                ("$id", a.Id), ("$data", data), ("$number", a.Submitted ? a.Id : null), ("$ref", a.Submitted ? $"AASU-PG-2027-{a.Id:D4}" : null),
                ("$submitted", submittedAt), ("$stage", a.Stage), ("$decision", a.Decision), ("$decided", a.Decision is null ? null : "2026-12-01 08:00:00"),
                // The earlier version put the Civil ID into the search text.
                ("$search", $"ساره العلي {a.Email} {a.CivilId} aasu-pg-2027-{a.Id:D4}"));
            foreach (var key in new[] { "transcript", "gradCert", "passport", "langReport" })
                await Exec("""
                    INSERT INTO Documents (ApplicationId, Key, FileName, ContentType, Size, StoragePath, Source, UploadedAt)
                    VALUES ($id, $key, $key || '.pdf', 'application/pdf', 100, $key || '-' || $id || '.pdf', 'step1', '2026-11-02 08:00:00')
                    """, ("$id", a.Id), ("$key", key));
            if (!a.Submitted) continue;
            await Exec("INSERT INTO Events (ApplicationId, At, Action, Stage) VALUES ($id, $at, 'submitted', 0)", ("$id", a.Id), ("$at", submittedAt));
            if (a.Stage > 0)
                await Exec("INSERT INTO Events (ApplicationId, At, Action, Stage, StaffUserId, StaffName) VALUES ($id, '2026-11-20 08:00:00', 'stage', $stage, 1, 'Legacy Admin')",
                    ("$id", a.Id), ("$stage", a.Stage));
            if (a.Decision is not null)
                await Exec("INSERT INTO Events (ApplicationId, At, Action, Stage, Decision, StaffUserId, StaffName) VALUES ($id, '2026-12-01 08:00:00', 'decision', $stage, $decision, 1, 'Legacy Admin')",
                    ("$id", a.Id), ("$stage", a.Stage), ("$decision", a.Decision));
        }
        await connection.CloseAsync();
        SqliteConnection.ClearAllPools();
    }
}
