using System.Globalization;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Aasu.GraduateApply.Endpoints;

/// <summary>
/// Filters, sort and page for the applications table, the Excel export and the dashboard (query string).
/// Status takes a workflow status, a status group or one of the portal's earlier values; see DashboardService.Filter.
/// </summary>
public sealed record AdminQuery(
    string? Q = null, string? Program = null, string? Status = null, string? Screening = null, string? StudyMode = null,
    string? Gender = null, string? Nationality = null, double? GpaMin = null, double? GpaMax = null,
    string? From = null, string? To = null, string? Sort = null, int Page = 1, int PageSize = 10, string? Lang = null,
    int? Cycle = null, string? AcademicYear = null, string? Semester = null, string? Department = null, string? College = null,
    string? Assignee = null);

/// <summary>A row of the applications table. CivilId is null unless the reader may see Civil IDs.</summary>
public sealed record AdminListItem(
    int Id, int? Number, string? Ref, DateTime? SubmittedAt, int Stage, string? Decision, bool MeetsMinimum,
    string Name, string? CivilId, string Email, string? Mobile, string? Nationality, string? Gender,
    string? Program, string? StudyMode, double? Gpa, string? LangTest, double? LangScore, int? GradYear,
    ApplicationStatus Status, string? Department, int CycleId, DateTime? StatusChangedAt, int Version, string? Assignee);

public sealed record StaffSignInRequest(string? UserName, string? Password);
public sealed record StageRequest(int Stage);
public sealed record DecisionRequest(string? Decision);
public sealed record StaffGrantRequest(string? Role, string? Department, string? Program);

/// <summary>Role is the earlier single role (Admin or Reviewer) and is still accepted; Grants takes the workflow roles.</summary>
public sealed record StaffCreateRequest(string? UserName, string? DisplayName, string? Password, string? Role,
    List<StaffGrantRequest>? Grants = null, string? Email = null, string? CivilId = null, int? MaxWorkload = null);

public sealed record StaffUpdateRequest(string? DisplayName, string? Role, bool? IsActive, string? Password,
    List<StaffGrantRequest>? Grants = null, string? Email = null, string? CivilId = null, int? MaxWorkload = null,
    bool? IsAvailable = null, DateTime? UnavailableUntil = null, bool? ClearUnavailableUntil = null);

/// <summary>The staff portal's API (admin.html · admin-en.html).</summary>
public static partial class AdminEndpoints
{
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    private const int MaxFailedSignIns = 5;
    private const int MaxExportRows = 10_000;

    public static void MapAdminApi(this IEndpointRouteBuilder routes)
    {
        var admin = routes.MapGroup("/api/admin").DisableAntiforgery();
        admin.MapPost("/auth/signin", SignIn).RequireRateLimiting(RateLimits.Auth);
        admin.MapPost("/auth/signout", (Delegate)SignOut);   // see ApplicantEndpoints
        admin.MapGet("/auth/me", Me).RequireAuthorization(Policies.Staff);

        var staff = admin.MapGroup("").RequireAuthorization(Policies.Staff).WithWorkflowErrors();
        staff.MapGet("/applications", List);
        staff.MapGet("/applications/export", Export).RequirePermission(Permissions.Export);
        staff.MapGet("/applications/{id:int}", Detail);
        // Replaced by the workflow: statuses only change through its actions (see WorkflowEndpoints).
        staff.MapPost("/applications/{id:int}/stage", () => Http.Error("replacedByWorkflow", StatusCodes.Status410Gone));
        staff.MapPost("/applications/{id:int}/decision", () => Http.Error("replacedByWorkflow", StatusCodes.Status410Gone));
        staff.MapGet("/documents/{id:int}", Document);
        staff.MapGet("/notifications", Notifications);
        staff.MapGet("/overview", Overview);
        staff.MapGet("/lookups", Lookups);

        var accounts = admin.MapGroup("/staff").RequireAuthorization(Policies.StaffAdmin).WithWorkflowErrors();
        accounts.MapGet("", ListStaff);
        accounts.MapPost("", CreateStaff);
        accounts.MapPut("/{id:int}", UpdateStaff);
    }

    /* ---------- staff sign-in ---------- */

    private static async Task<IResult> SignIn(
        StaffSignInRequest body, HttpContext http, AppDbContext db, IPasswordHasher<StaffUser> hasher, AdmissionsClock clock, CancellationToken ct)
    {
        var name = (body.UserName ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0 || string.IsNullOrEmpty(body.Password)) return Http.Error("signInError");
        var user = await db.Staff.Include(s => s.Grants).FirstOrDefaultAsync(s => s.NormalizedUserName == name, ct);
        if (user is null || !user.IsActive)
        {
            hasher.HashPassword(new StaffUser(), body.Password);   // same work either way, so timing does not reveal accounts
            return Http.Error("signInError");
        }
        if (user.LockedUntil > clock.UtcNow) return Http.Error("locked", StatusCodes.Status429TooManyRequests);
        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, body.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            if (++user.FailedSignIns >= MaxFailedSignIns) { user.FailedSignIns = 0; user.LockedUntil = clock.UtcNow + LockFor; }
            await db.SaveChangesAsync(ct);
            return Http.Error("signInError");
        }
        if (result == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = hasher.HashPassword(user, body.Password);
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.LastSignInAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        await http.SignInAsync(Schemes.Staff, Principal(user));
        return Results.Ok(StaffDto(user));
    }

    private static async Task<IResult> SignOut(HttpContext http)
    {
        await http.SignOutAsync(Schemes.Staff);
        return Results.NoContent();
    }

    private static async Task<IResult> Me(ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        await db.Staff.Include(s => s.Grants).FirstOrDefaultAsync(s => s.Id == user.UserId(), ct) is { } s ? Results.Ok(StaffDto(s)) : Results.Unauthorized();

    /// <summary>
    /// The staff cookie: one role claim per role held, plus the earlier single role. What each person may do is
    /// read from their grants on every request; the claims only let the policies turn away other callers early.
    /// </summary>
    internal static ClaimsPrincipal Principal(StaffUser s) => new(new ClaimsIdentity(
        new[]
        {
            new Claim(ClaimTypes.NameIdentifier, s.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, s.DisplayName),
            new Claim(ClaimTypes.Role, s.Role),
            new Claim(ClaimNames.Stamp, s.SecurityStamp),
        }.Concat(s.Grants.Select(g => g.Role).Distinct().Where(r => r != s.Role).Select(r => new Claim(ClaimTypes.Role, r))),
        Schemes.Staff));

    private static object StaffDto(StaffUser s) => new
    {
        s.Id, s.UserName, s.DisplayName, s.Role, s.IsActive, s.CreatedAt, s.LastSignInAt, s.Email, s.CivilId,
        s.IsAvailable, s.UnavailableUntil, s.MaxWorkload,
        roles = s.Grants.Select(g => g.Role).Distinct().ToList(),
        grants = s.Grants.OrderBy(g => g.Role).Select(g => new { g.Id, g.Role, g.Department, g.Program }),
        permissions = Permissions.For(s.Grants.Select(g => g.Role)).OrderBy(p => p).ToList(),
    };

    /* ---------- applications ---------- */

    private static async Task<IResult> List([AsParameters] AdminQuery query, AccessService access, DashboardService dashboard, CancellationToken ct) =>
        Results.Ok(await dashboard.ListAsync(await access.StaffAsync(ct), query, null, ct));

    private static async Task<IResult> Export([AsParameters] AdminQuery query, AccessService access, DashboardService dashboard, AdmissionsClock clock, CancellationToken ct)
    {
        var s = await access.StaffAsync(ct);
        var apps = await DashboardService.Sort(dashboard.Query(s, query), query.Sort, s).Include(x => x.Applicant).Take(MaxExportRows).ToListAsync(ct);
        var bytes = ExcelExport.Build(apps, Http.Lang(query.Lang), clock, civilIds: s.Has(Permissions.ViewCivilId));
        return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"graduate-applications-{clock.Today:yyyy-MM-dd}.xlsx");
    }

    /// <summary>The application form and files as before, plus its workflow (status, actions, reviews, history …).</summary>
    private static async Task<IResult> Detail(int id, AccessService access, WorkflowService workflow, WorkflowViews views, CancellationToken ct)
    {
        var s = await access.StaffAsync(ct);
        var ctx = await workflow.LoadForStaffAsync(id, s, ct);
        var app = ctx.App;
        var events = await workflow.EventsAsync(id, ct);
        var order = Catalog.Documents.Select(d => d.Key).Append(Catalog.TranscriptExtra).ToList();
        var seesDocuments = s.Has(Permissions.DocumentsView, app);
        return Results.Ok(new
        {
            item = DashboardService.ToItem(s.Has(Permissions.ViewCivilId)).Compile()(app),
            data = FormData.FromJson(app.DataJson).ToNode(),
            declarations = ApplicationService.Declarations(app.Declarations),
            decidedAt = app.DecidedAt,
            documents = !seesDocuments ? [] : app.Documents
                .Where(d => d.IsCurrent && Catalog.IsDocumentKey(d.Key))
                .OrderBy(d => order.IndexOf(d.Key)).ThenBy(d => d.UploadedAt)
                .Select(d => (object)new { d.Id, d.Key, Name = d.FileName, d.Size, Type = d.ContentType, d.Source, At = d.UploadedAt, d.Autofill,
                    Status = d.Status.ToString(), d.Version, d.ReviewReason }).ToList(),
            events = events.OrderByDescending(e => e.At).ThenByDescending(e => e.Id)
                .Select(e => new { e.At, e.Action, e.Stage, e.Decision, Staff = e.StaffName, From = e.FromStatus?.ToString(), To = e.ToStatus?.ToString(), e.Reason }),
            workflow = await views.StaffWorkflowAsync(id, s, ct),
        });
    }

    /// <summary>An applicant's uploaded file, for staff who may see the application and its documents.</summary>
    private static async Task<IResult> Document(int id, bool? download, HttpContext http, AppDbContext db, AccessService access,
        WorkflowService workflow, FileStore files, CancellationToken ct)
    {
        var doc = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Application.SubmittedAt != null, ct);
        if (doc is null) return Results.NotFound();
        var s = await access.StaffAsync(ct);
        var ctx = await workflow.LoadForStaffAsync(doc.ApplicationId, s, ct);   // 404 when it is not theirs to see
        if (!s.Has(Permissions.DocumentsView, ctx.App)) return Results.NotFound();
        if (files.Open(doc.StoragePath) is not { } stream) return Results.NotFound();
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue(download == true ? "attachment" : "inline")
        {
            FileNameStar = doc.FileName,
        }.ToString();
        return Results.Stream(stream, doc.ContentType, enableRangeProcessing: true);
    }

    /// <summary>The bell in the top bar: new and resubmitted applications this person can see.</summary>
    private static async Task<IResult> Notifications(AccessService access, CancellationToken ct)
    {
        var s = await access.StaffAsync(ct);
        var fresh = access.Visible(s).Where(x => x.Status == ApplicationStatus.Submitted || x.Status == ApplicationStatus.Resubmitted);
        var count = await fresh.CountAsync(ct);
        var items = await fresh.OrderByDescending(x => x.Number).Take(6)
            .Select(x => new { x.Id, x.Number, Name = x.FullName, x.Program, x.SubmittedAt, x.Status }).ToListAsync(ct);
        return Results.Ok(new { count, items });
    }

    private static async Task<IResult> Overview(AccessService access, AppDbContext db, CancellationToken ct)
    {
        var s = await access.StaffAsync(ct);
        var submitted = access.Visible(s);
        var accepted = StatusFlow.SeatHolding.ToList();
        var programs = await submitted.GroupBy(x => x.Program).Select(g => new
        {
            Program = g.Key,
            Submitted = g.Count(),
            Pending = g.Count(x => x.Decision == null),
            Accepted = g.Count(x => x.Decision == Decision.Accepted),
            Rejected = g.Count(x => x.Decision == Decision.Rejected),
            Meets = g.Count(x => x.MeetsMinimum),
            AvgGpa = g.Average(x => x.Gpa),
        }).ToListAsync(ct);
        var stages = await submitted.Where(x => x.Decision == null).GroupBy(x => x.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() }).ToListAsync(ct);
        var statuses = await submitted.GroupBy(x => x.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var drafts = s.Has(Permissions.ViewAll) ? await db.Applications.CountAsync(x => x.SubmittedAt == null && x.Applicant.EmailVerified, ct) : 0;
        var recent = await submitted.OrderByDescending(x => x.Number).Take(5).Select(DashboardService.ToItem(s.Has(Permissions.ViewCivilId))).ToListAsync(ct);
        var seats = await db.Intakes.AsNoTracking().Where(i => db.Cycles.Any(c => c.Id == i.CycleId && c.Status == CycleStatus.Open)).ToListAsync(ct);
        int Seats(string program) => seats.FirstOrDefault(i => i.Program == program)?.Capacity ?? Catalog.SeatsPerProgram;
        return Results.Ok(new
        {
            totals = new
            {
                submitted = programs.Sum(p => p.Submitted),
                pending = programs.Sum(p => p.Pending),
                accepted = programs.Sum(p => p.Accepted),
                rejected = programs.Sum(p => p.Rejected),
                meets = programs.Sum(p => p.Meets),
                drafts,
            },
            stages = Enumerable.Range(0, Catalog.FinalStage).Select(i => stages.FirstOrDefault(x => x.Stage == i)?.Count ?? 0),
            statuses = statuses.ToDictionary(x => x.Status.ToString(), x => x.Count),
            groups = StatusFlow.Groups.ToDictionary(g => g, g => statuses.Where(x => StatusFlow.Group(x.Status) == g).Sum(x => x.Count)),
            programs = Catalog.Programs.Select(p => programs.FirstOrDefault(x => x.Program == p.Id) is { } x
                ? new { program = p.Id, seats = Seats(p.Id), x.Submitted, x.Pending, x.Accepted, x.Rejected, x.Meets, avgGpa = x.AvgGpa is { } a ? Math.Round(a, 2) : (double?)null }
                : new { program = p.Id, seats = Seats(p.Id), Submitted = 0, Pending = 0, Accepted = 0, Rejected = 0, Meets = 0, avgGpa = (double?)null }),
            recent,
        });
    }

    /// <summary>Values for the filter drop-downs that come from the applications themselves.</summary>
    private static async Task<IResult> Lookups(AccessService access, AppDbContext db, CancellationToken ct)
    {
        var s = await access.StaffAsync(ct);
        var nationalities = await access.Visible(s).Where(x => x.Nationality != null)
            .Select(x => x.Nationality!).Distinct().OrderBy(x => x).Take(200).ToListAsync(ct);
        var cycles = await db.Cycles.AsNoTracking().OrderByDescending(c => c.Id)
            .Select(c => new { c.Id, c.Name, c.AcademicYear, c.Semester, c.Status }).ToListAsync(ct);
        var staff = s.Has(Permissions.Assign) || s.Has(Permissions.ReviewersAssign) || s.Has(Permissions.InterviewsSchedule)
            ? await db.Staff.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.DisplayName)
                .Select(x => new { x.Id, x.DisplayName, roles = x.Grants.Select(g => g.Role).ToList() }).ToListAsync(ct)
            : null;
        return Results.Ok(new
        {
            nationalities,
            cycles,
            statuses = Enum.GetValues<ApplicationStatus>().Select(x => new { value = x.ToString(), group = StatusFlow.Group(x), ar = StatusFlow.Labels[x].Ar, en = StatusFlow.Labels[x].En }),
            groups = StatusFlow.Groups,
            departments = Catalog.Programs.Select(p => p.College).Distinct(),
            roles = Roles.All.Select(r => new { value = r, ar = Roles.Labels[r].Ar, en = Roles.Labels[r].En }),
            staff,
        });
    }

    /* ---------- staff accounts (system administrators) ---------- */

    private static async Task<IResult> ListStaff(AppDbContext db, CancellationToken ct) =>
        Results.Ok((await db.Staff.Include(s => s.Grants).OrderBy(s => s.DisplayName).ToListAsync(ct)).Select(StaffDto));

    /// <summary>
    /// The roles to give: the workflow grants if listed, otherwise the earlier single role expanded
    /// (Admin = system administrator + admission supervisor, Reviewer = admission officer).
    /// </summary>
    private static List<StaffRoleGrant>? Grants(List<StaffGrantRequest>? grants, string? legacyRole, Dictionary<string, string> e, DateTime now)
    {
        if (grants is null) return StaffRoles.IsValid(legacyRole) ? StaffRoles.Expand(legacyRole!).Select(r => new StaffRoleGrant { Role = r, GrantedAt = now }).ToList() : null;
        var list = new List<StaffRoleGrant>();
        for (var i = 0; i < grants.Count; i++)
        {
            var g = grants[i];
            if (!Roles.IsValid(g.Role)) { e[$"grants[{i}].role"] = "choose"; continue; }
            var dept = string.IsNullOrWhiteSpace(g.Department) ? null : g.Department.Trim();
            var program = string.IsNullOrWhiteSpace(g.Program) ? null : g.Program.Trim();
            if (dept is not null && !Catalog.Programs.Any(p => p.College == dept)) e[$"grants[{i}].department"] = "invalid";
            if (program is not null && Catalog.Program(program) is null) e[$"grants[{i}].program"] = "invalid";
            if (list.Any(x => x.Role == g.Role && x.Department == dept && x.Program == program)) continue;
            list.Add(new StaffRoleGrant { Role = g.Role!, Department = dept, Program = program, GrantedAt = now });
        }
        if (list.Count == 0 && !e.Keys.Any(k => k.StartsWith("grants", StringComparison.Ordinal))) e["grants"] = "required";
        return list;
    }

    private static void Profile(StaffUser user, string? email, string? civilId, int? maxWorkload, Dictionary<string, string> e)
    {
        if (email is not null)
        {
            var v = email.Trim();
            if (v.Length > 0 && (v.Length > 254 || !Http.EmailRe().IsMatch(v))) e["email"] = "emailFormat";
            else user.Email = v.Length == 0 ? null : v;
        }
        if (civilId is not null)
        {
            var v = Text.Digits(civilId).Replace(" ", "");
            if (v.Length > 0 && !CivilIdRe().IsMatch(v)) e["civilId"] = "civilFormat";
            else user.CivilId = v.Length == 0 ? null : v;
        }
        if (maxWorkload is { } max)
        {
            if (max is < 0 or > 1000) e["maxWorkload"] = "range";
            else user.MaxWorkload = max == 0 ? null : max;
        }
    }

    private static async Task<IResult> CreateStaff(StaffCreateRequest body, AppDbContext db, IPasswordHasher<StaffUser> hasher, AdmissionsClock clock,
        AccessService access, CancellationToken ct)
    {
        var me = await access.StaffAsync(ct);
        var e = new Dictionary<string, string>();
        var userName = (body.UserName ?? "").Trim().ToLowerInvariant();
        if (!UserNameRe().IsMatch(userName)) e["userName"] = "userNameFormat";
        var displayName = (body.DisplayName ?? "").Trim();
        if (displayName.Length is 0 or > 80) e["displayName"] = "required";
        if (!Http.StrongPassword(body.Password, 10)) e["password"] = "staffPasswordRule";
        var grants = Grants(body.Grants, body.Role, e, clock.UtcNow);
        if (grants is null) e["role"] = "choose";
        var user = new StaffUser { UserName = userName, NormalizedUserName = userName, DisplayName = displayName, CreatedAt = clock.UtcNow };
        Profile(user, body.Email, body.CivilId, body.MaxWorkload, e);
        if (e.Count == 0 && await db.Staff.AnyAsync(s => s.NormalizedUserName == userName, ct)) e["userName"] = "userNameTaken";
        if (e.Count > 0) return Http.Fields(e);

        user.Grants = grants!;
        user.Role = StaffRoles.Legacy(grants!.Select(g => g.Role));
        user.PasswordHash = hasher.HashPassword(user, body.Password!);
        db.Staff.Add(user);
        await db.SaveChangesAsync(ct);
        Audit(db, me, clock, "staff.created", user.Id, new { roles = user.Grants.Select(g => new { g.Role, g.Department, g.Program }) });
        await db.SaveChangesAsync(ct);
        return Results.Ok(StaffDto(user));
    }

    private static async Task<IResult> UpdateStaff(int id, StaffUpdateRequest body, AppDbContext db, IPasswordHasher<StaffUser> hasher,
        AdmissionsClock clock, AccessService access, CancellationToken ct)
    {
        var me = await access.StaffAsync(ct);
        var user = await db.Staff.Include(s => s.Grants).FirstOrDefaultAsync(s => s.Id == id, ct);
        if (user is null) return Results.NotFound();
        var self = user.Id == me.Id;
        var e = new Dictionary<string, string>();
        if (body.DisplayName is not null && body.DisplayName.Trim().Length is 0 or > 80) e["displayName"] = "required";
        if (body.Role is not null && !StaffRoles.IsValid(body.Role)) e["role"] = "choose";
        var grants = body.Grants is not null || (body.Role is not null && body.Role != user.Role) ? Grants(body.Grants, body.Role, e, clock.UtcNow) : null;
        // Keep at least this administrator: nobody can remove their own administration rights or deactivate themselves.
        if (self && (body.IsActive == false || (grants is not null && !grants.Any(g => g.Role == Roles.SystemAdministrator && g.Department == null && g.Program == null))))
            e["role"] = "notSelf";
        if (!string.IsNullOrEmpty(body.Password) && !Http.StrongPassword(body.Password, 10)) e["password"] = "staffPasswordRule";
        Profile(user, body.Email, body.CivilId, body.MaxWorkload, e);
        if (e.Count > 0) return Http.Fields(e);

        if (body.DisplayName is not null) user.DisplayName = body.DisplayName.Trim();
        var signOut = false;
        if (grants is not null)
        {
            var before = user.Grants.Select(g => (g.Role, g.Department, g.Program)).OrderBy(x => x).ToList();
            var after = grants.Select(g => (g.Role, g.Department, g.Program)).OrderBy(x => x).ToList();
            if (!before.SequenceEqual(after))
            {
                db.RoleGrants.RemoveRange(user.Grants.Where(g => !after.Contains((g.Role, g.Department, g.Program))));
                foreach (var g in grants.Where(g => !before.Contains((g.Role, g.Department, g.Program)))) user.Grants.Add(g);
                user.Role = StaffRoles.Legacy(after.Select(x => x.Role));
                Audit(db, me, clock, "staff.rolesChanged", user.Id, new { before = before.Select(x => new { x.Role, x.Department, x.Program }), after = after.Select(x => new { x.Role, x.Department, x.Program }) });
                signOut = true;
            }
        }
        if (body.IsActive is { } active && active != user.IsActive)
        {
            user.IsActive = active;
            Audit(db, me, clock, active ? "staff.activated" : "staff.deactivated", user.Id, new { });
            signOut = true;
        }
        if (body.IsAvailable is { } available) user.IsAvailable = available;
        if (body.ClearUnavailableUntil == true) user.UnavailableUntil = null;
        else if (body.UnavailableUntil is { } until) user.UnavailableUntil = DateTime.SpecifyKind(until, DateTimeKind.Utc);
        if (!string.IsNullOrEmpty(body.Password))
        {
            user.PasswordHash = hasher.HashPassword(user, body.Password);
            user.FailedSignIns = 0;
            user.LockedUntil = null;
            Audit(db, me, clock, "staff.passwordReset", user.Id, new { });
            signOut = true;
        }
        if (signOut) user.SecurityStamp = Guid.NewGuid().ToString("N");   // ends that person's open sessions
        await db.SaveChangesAsync(ct);
        return Results.Ok(StaffDto(user));
    }

    internal static void Audit(AppDbContext db, StaffActor me, AdmissionsClock clock, string action, int staffId, object data) => db.AuditLogs.Add(new AuditLog
    {
        At = clock.UtcNow, ActorStaffId = me.Id, ActorName = me.Name, Action = action, EntityType = "StaffUser",
        EntityId = staffId.ToString(CultureInfo.InvariantCulture), DataJson = System.Text.Json.JsonSerializer.Serialize(data),
    });

    [GeneratedRegex("^[a-z0-9._-]{3,40}$")] private static partial Regex UserNameRe();
    [GeneratedRegex(@"^\d{12}$")] private static partial Regex CivilIdRe();
}
