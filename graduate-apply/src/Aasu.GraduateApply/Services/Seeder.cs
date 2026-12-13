using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aasu.GraduateApply.Services;

/// <summary>appsettings.json → "Staff:BootstrapAdmin": the first staff account, created only when there is none.</summary>
public sealed class BootstrapAdminOptions
{
    public string UserName { get; set; } = "admin";
    public string DisplayName { get; set; } = "Admissions Administrator";
    public string? Password { get; set; }   // leave empty to have a random one generated and written to the log once
}

/// <summary>appsettings → "Seed:DemoApplications": sample applications for a test environment, added to an empty database.</summary>
public sealed class SeedOptions
{
    public int DemoApplications { get; set; }

    /// <summary>Development only: one demo staff account per workflow role, all with this password.</summary>
    public string? DemoStaffPassword { get; set; }
}

public static class Seeder
{
    public static async Task RunAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Aasu.GraduateApply.Seeder");
        var clock = services.GetRequiredService<AdmissionsClock>();
        var admissions = services.GetRequiredService<IOptions<AdmissionsOptions>>().Value;
        await DatabaseMigrator.MigrateAsync(db, log, ct);
        await DatabaseMigrator.UpgradeAsync(db, admissions, clock, log, ct);

        if (!await db.Staff.AnyAsync(ct))
        {
            var o = services.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value;
            var generated = string.IsNullOrWhiteSpace(o.Password);
            var password = generated ? RandomPassword() : o.Password!;
            var admin = new StaffUser
            {
                UserName = o.UserName.Trim().ToLowerInvariant(), NormalizedUserName = o.UserName.Trim().ToLowerInvariant(),
                DisplayName = o.DisplayName, Role = StaffRoles.Admin, CreatedAt = clock.UtcNow,
                // System administration and supervision; academic decisions need the committee role, given separately.
                Grants = StaffRoles.Expand(StaffRoles.Admin).Select(r => new StaffRoleGrant { Role = r, GrantedAt = clock.UtcNow }).ToList(),
            };
            admin.PasswordHash = services.GetRequiredService<IPasswordHasher<StaffUser>>().HashPassword(admin, password);
            db.Staff.Add(admin);
            await db.SaveChangesAsync(ct);
            if (generated)
                log.LogWarning("Created the first staff account \"{User}\" with the one-time password {Password} — sign in at /admin.html, then set a new password on the Staff accounts page.", admin.UserName, password);
            else
                log.LogInformation("Created the first staff account \"{User}\" from Staff:BootstrapAdmin.", admin.UserName);
        }

        var seed = services.GetRequiredService<IOptions<SeedOptions>>().Value;
        var env = services.GetRequiredService<IHostEnvironment>();
        if (!string.IsNullOrWhiteSpace(seed.DemoStaffPassword) && (env.IsDevelopment() || env.IsEnvironment("Testing")))
            await DemoStaffAsync(db, services.GetRequiredService<IPasswordHasher<StaffUser>>(), clock, seed.DemoStaffPassword, log, ct);

        var demo = seed.DemoApplications;
        if (demo > 0 && !await db.Applicants.AnyAsync(ct))
        {
            var staffName = await db.Staff.OrderBy(x => x.Id).Select(x => x.DisplayName).FirstAsync(ct);
            // Demo applicants cannot sign in: they share the hash of a random password nobody knows.
            var hash = services.GetRequiredService<IPasswordHasher<Applicant>>().HashPassword(new Applicant(), RandomPassword());
            await DemoDataAsync(db, services.GetRequiredService<FileStore>(), clock, admissions, Math.Min(demo, 500), hash, staffName, ct);
            await DatabaseMigrator.UpgradeAsync(db, admissions, clock, log, ct);   // departments, versions and decision records for the demo data
            log.LogInformation("Added {Count} demo applications (Seed:DemoApplications).", demo);
        }
    }

    /// <summary>Development: one account per workflow role (user names below), so each part of the workflow can be tried.</summary>
    public static readonly (string UserName, string DisplayName, string Role)[] DemoStaff =
    [
        ("officer1", "موظف القبول ١", Roles.AdmissionOfficer),
        ("officer2", "موظف القبول ٢", Roles.AdmissionOfficer),
        ("supervisor", "مشرف القبول", Roles.AdmissionSupervisor),
        ("reviewer1", "مقيّم أكاديمي ١", Roles.AcademicReviewer),
        ("reviewer2", "مقيّم أكاديمي ٢", Roles.AcademicReviewer),
        ("depthead", "رئيس القسم", Roles.DepartmentHead),
        ("interviewer", "محاوِر", Roles.Interviewer),
        ("committee", "لجنة القبول", Roles.AdmissionsCommittee),
        ("registrar", "المسجّل", Roles.Registrar),
    ];

    private static async Task DemoStaffAsync(AppDbContext db, IPasswordHasher<StaffUser> hasher, AdmissionsClock clock, string password, ILogger log, CancellationToken ct)
    {
        var added = 0;
        foreach (var (userName, displayName, role) in DemoStaff)
        {
            if (await db.Staff.AnyAsync(s => s.NormalizedUserName == userName, ct)) continue;
            var user = new StaffUser
            {
                UserName = userName, NormalizedUserName = userName, DisplayName = displayName, CreatedAt = clock.UtcNow,
                Role = StaffRoles.Legacy([role]), Email = $"{userName}@staff.example.com",
                Grants = [new StaffRoleGrant { Role = role, GrantedAt = clock.UtcNow }],
            };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Staff.Add(user);
            added++;
        }
        await db.SaveChangesAsync(ct);
        if (added > 0) log.LogInformation("Added {Count} demo staff accounts (Seed:DemoStaffPassword): {Names}.", added, string.Join(", ", DemoStaff.Select(d => d.UserName)));
    }

    private static string RandomPassword() =>
        $"{RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ", 10)}{RandomNumberGenerator.GetInt32(10, 100)}";

    /* ---------- demo data (test environments only) ---------- */

    private static readonly string[] MaleNames = ["أحمد", "محمد", "عبدالله", "يوسف", "خالد", "فهد", "عبدالعزيز", "حمد", "سعود", "علي", "مشاري", "بدر"];
    private static readonly string[] FemaleNames = ["سارة", "نورة", "فاطمة", "مريم", "دانة", "شهد", "لولوة", "حصة", "رهف", "جود", "العنود", "بشاير"];
    private static readonly string[] Families = ["العلي", "المطيري", "العنزي", "الرشيدي", "العجمي", "الشمري", "الهاجري", "الكندري", "العتيبي", "الدوسري", "الفضلي", "القطان", "الرومي", "الشطي", "الحربي"];
    private static readonly (string Male, string Female, int Weight)[] Nationalities =
        [("كويتي", "كويتية", 14), ("مصري", "مصرية", 2), ("أردني", "أردنية", 1), ("سوري", "سورية", 1), ("سعودي", "سعودية", 1), ("بحريني", "بحرينية", 1)];
    private static readonly (string Name, string Kind)[] Universities =
    [
        ("جامعة الكويت", "public"), ("جامعة الكويت", "public"), ("جامعة عبدالله السالم", "public"),
        ("الجامعة الأمريكية في الكويت", "private"), ("جامعة الخليج للعلوم والتكنولوجيا", "private"), ("الجامعة الأسترالية", "private"),
        ("جامعة القاهرة", "outside"), ("جامعة الملك سعود", "outside"),
    ];
    private static readonly Dictionary<string, string[]> Majors = new()
    {
        ["energy"] = ["الهندسة الكهربائية", "الهندسة الميكانيكية", "هندسة الطاقة المتجددة"],
        ["biomedical"] = ["الهندسة الطبية الحيوية", "هندسة الإلكترونيات", "هندسة الميكاترونكس"],
        ["cyber"] = ["هندسة الحاسوب", "علوم الحاسوب", "الأمن السيبراني"],
        ["dsai"] = ["علوم الحاسوب", "علوم البيانات", "نظم المعلومات"],
        ["fintech"] = ["التمويل", "الاقتصاد", "الرياضيات والإحصاء", "إدارة الأعمال"],
    };
    private static readonly string[] Areas = ["السالمية", "حولي", "الجابرية", "مشرف", "الفروانية", "الأحمدي", "الجهراء", "القرين", "العديلية", "الروضة"];

    private static async Task DemoDataAsync(
        AppDbContext db, FileStore files, AdmissionsClock clock, AdmissionsOptions admissions, int count, string passwordHash, string staffName, CancellationToken ct)
    {
        var rnd = new Random(2027);
        T Pick<T>(IReadOnlyList<T> items) => items[rnd.Next(items.Count)];
        string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string Num(double n) => n.ToString(CultureInfo.InvariantCulture);
        var now = clock.UtcNow;

        string sample;
        using (var pdf = new MemoryStream(SamplePdf())) sample = await files.SaveAsync(pdf, ".pdf", ct);

        var submittedCount = count - Math.Max(1, count / 7);   // the rest stay drafts
        var submitted = new List<Application>();
        var civilIds = new HashSet<string>();
        for (var i = 0; i < count; i++)
        {
            var female = rnd.Next(2) == 0;
            var nat = Nationalities.SelectMany(n => Enumerable.Repeat(n, n.Weight)).ElementAt(rnd.Next(Nationalities.Sum(n => n.Weight)));
            var birthday = new DateOnly(rnd.Next(1990, 2003), rnd.Next(1, 13), rnd.Next(1, 29));
            string civilId;
            do civilId = $"{(birthday.Year >= 2000 ? 3 : 2)}{birthday:yyMMdd}{rnd.Next(0, 100000):D5}"; while (!civilIds.Add(civilId));
            var applicant = new Applicant
            {
                CivilId = civilId, Email = $"applicant{i + 1:D3}@example.com", NormalizedEmail = $"applicant{i + 1:D3}@example.com",
                PasswordHash = passwordHash, EmailVerified = true, CreatedAt = now.AddDays(-45),
                FirstName = female ? Pick(FemaleNames) : Pick(MaleNames), LastName = Pick(Families),
                Birthday = Day(birthday), Nationality = female ? nat.Female : nat.Male,
            };
            var program = Pick(Catalog.Programs);
            var uni = Pick(Universities);
            var ielts = rnd.Next(5) < 2;
            var d = new FormData();
            void S(string k, string v) => d.Set(k, v);
            S("firstName", applicant.FirstName); S("lastName", applicant.LastName); S("birthday", applicant.Birthday); S("nationality", applicant.Nationality);
            S("program", program.Id); S("studyMode", rnd.Next(3) == 0 ? "part" : "full"); S("gradStatus", rnd.Next(6) == 0 ? "expected" : "graduated");
            S("mobile", $"{Pick(new[] { 5, 6, 9 })}{rnd.Next(0, 10_000_000):D7}"); S("gender", female ? "female" : "male");
            S("address", $"{Pick(Areas)}، قطعة {rnd.Next(1, 13)}، شارع {rnd.Next(1, 40)}، منزل {rnd.Next(1, 90)}");
            S("passportNo", $"{(char)('A' + rnd.Next(26))}{rnd.Next(1_000_000, 9_999_999)}"); S("passportExpiry", Day(clock.Today.AddDays(rnd.Next(300, 3000))));
            S("gpa", Num(Math.Round(2.6 + rnd.NextDouble() * 1.38, 2))); S("university", uni.Name); S("major", Pick(Majors[program.Id]));
            if (d["gradStatus"] == "expected") S("gradDate", Day(clock.Today.AddDays(rnd.Next(120, 300)))); else S("gradYear", rnd.Next(2016, 2027).ToString(CultureInfo.InvariantCulture));
            d.SetFlag("transcriptConfirm", true);
            S("degree", Pick(program.Degrees)); S("institution", uni.Kind);
            S("langTest", ielts ? "ielts" : "toefl");
            if (ielts)
            {
                var bands = Enumerable.Range(0, 4).Select(_ => 5.5 + rnd.Next(0, 6) * 0.5).ToArray();
                S("ieltsReading", Num(bands[0])); S("ieltsListening", Num(bands[1])); S("ieltsSpeaking", Num(bands[2])); S("ieltsWriting", Num(bands[3]));
                S("langScore", Num(Math.Max(6, Math.Round(bands.Average() * 2) / 2)));
            }
            else S("langScore", rnd.Next(80, 114).ToString(CultureInfo.InvariantCulture));
            S("langDate", Day(new DateOnly(2025, 4, 1).AddDays(rnd.Next(0, 560))));
            if (rnd.Next(5) == 0)
            {
                d.SetFlag("hasGre", true);
                S("greVerbal", rnd.Next(140, 166).ToString(CultureInfo.InvariantCulture)); S("greQuant", rnd.Next(145, 170).ToString(CultureInfo.InvariantCulture));
                S("greWriting", Num(3 + rnd.Next(0, 6) * 0.5)); S("greDate", Day(new DateOnly(2025, 1, 10).AddDays(rnd.Next(0, 500))));
            }

            var app = ApplicationService.Create(applicant, now.AddDays(-40));
            ApplicationService.Refresh(app, applicant, d);
            app.Step = app.MaxStep = i < submittedCount ? 5 : rnd.Next(2, 5);
            app.SavedAt = now.AddDays(-rnd.Next(0, 30));
            var keys = new List<string> { "transcript", "gradCert", "civilId", "passport", "langReport" };
            if (uni.Kind == "outside") keys.Add("equivMohe");
            if (uni.Kind == "private") keys.Add("equivPuc");
            if (d.Flag("hasGre")) keys.Add("greReport");
            if (rnd.Next(3) == 0) keys.Add("recommendation");
            foreach (var key in keys)
                app.Documents.Add(new ApplicationDocument
                {
                    Key = key, FileName = $"{key}.pdf", ContentType = "application/pdf", Size = 48_213 + rnd.Next(0, 900_000),
                    StoragePath = sample, Source = key == "civilId" ? "signup" : "step1", UploadedAt = now.AddDays(-41),
                    Autofill = Catalog.Document(key)?.ReadAutomatically == true ? "demo" : null,
                });
            if (i < submittedCount)
            {
                app.Declarations = "1111";
                app.SubmittedAt = now.AddDays(-rnd.Next(0, 38)).AddMinutes(-rnd.Next(0, 1440));
                submitted.Add(app);
            }
            db.Applicants.Add(applicant);
            db.Applications.Add(app);
        }

        // Number in submission order, and spread the applications over the review stages.
        var n = 0;
        foreach (var app in submitted.OrderBy(a => a.SubmittedAt))
        {
            app.Number = ++n;
            app.Reference = $"{admissions.ReferencePrefix}{n:D4}";
            ApplicationService.Refresh(app, app.Applicant, FormData.FromJson(app.DataJson));
            app.Events.Add(new ApplicationEvent
            {
                At = app.SubmittedAt!.Value, Action = "submitted", Stage = 0, ToStatus = ApplicationStatus.Submitted,
                ActorType = ActorType.Applicant, Visibility = EventVisibility.Applicant,
            });
            foreach (var doc in app.Documents) doc.Status = DocumentStatus.PendingReview;
            var roll = rnd.Next(100);
            var stage = roll < 35 ? 0 : roll < 60 ? 1 : roll < 75 ? 2 : roll < 85 ? 3 : 4;
            var at = app.SubmittedAt.Value;
            // The same mapping the upgrade migration uses for applications made before the workflow.
            ApplicationStatus[] path = [ApplicationStatus.Submitted, ApplicationStatus.UnderVerification, ApplicationStatus.AcademicReview, ApplicationStatus.CommitteeReview];
            for (var s = 1; s <= Math.Min(stage, 3); s++)
                app.Events.Add(new ApplicationEvent
                {
                    At = at = at.AddHours(rnd.Next(6, 72)), Action = "stage", Stage = s, StaffName = staffName,
                    FromStatus = path[s - 1], ToStatus = path[s], Visibility = EventVisibility.Applicant,
                });
            app.Status = path[Math.Min(stage, 3)];
            if (stage == 4)
            {
                var accepted = app.MeetsMinimum && rnd.Next(3) > 0;
                app.Status = accepted ? ApplicationStatus.Accepted : ApplicationStatus.Rejected;
                at = at.AddHours(rnd.Next(6, 72));
                app.Events.Add(new ApplicationEvent
                {
                    At = at, Action = "decision", Stage = 4, Decision = accepted ? Decision.Accepted : Decision.Rejected, StaffName = staffName,
                    FromStatus = ApplicationStatus.CommitteeReview, ToStatus = app.Status, Visibility = EventVisibility.Applicant,
                });
            }
            app.StatusChangedAt = at;
            WorkflowService.Project(app, at);   // Stage, Decision and DecidedAt follow from the status
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A one-page PDF reading "Sample document", attached to every demo application.</summary>
    private static byte[] SamplePdf()
    {
        const string text = "BT /F1 28 Tf 72 740 Td (Sample document) Tj /F1 14 Tf 0 -36 Td (AASU Graduate Admissions - demo data, not a real applicant.) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append(CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
