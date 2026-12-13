using System.Security.Claims;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace Aasu.GraduateApply.Services.Workflow;

/// <summary>
/// A business rule said no. The endpoint filter turns it into { error: code, … } with the status code;
/// codes never contain personal data or internal details.
/// </summary>
public sealed class WorkflowException(string code, int status = StatusCodes.Status409Conflict, object? details = null) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public object? Details { get; } = details;

    public static WorkflowException NotFound() => new("notFound", StatusCodes.Status404NotFound);
    public static WorkflowException Forbidden(string code = "forbidden") => new(code, StatusCodes.Status403Forbidden);
    public static WorkflowException Invalid(string code) => new(code, StatusCodes.Status400BadRequest);
    public static WorkflowException Fields(Dictionary<string, string> errors) => new("validation", StatusCodes.Status400BadRequest, errors);
}

/// <summary>Who did something, as recorded in the history.</summary>
public sealed record Actor(ActorType Type, int? StaffId, int? ApplicantId, string? Name)
{
    public static readonly Actor System = new(ActorType.System, null, null, null);
    public static Actor Applicant(int id) => new(ActorType.Applicant, null, id, null);
}

/// <summary>A signed-in staff member with their role grants (loaded once per request).</summary>
public sealed class StaffActor(StaffUser user)
{
    public int Id { get; } = user.Id;
    public string Name { get; } = user.DisplayName;
    public string? CivilId { get; } = user.CivilId;
    public string? NormalizedEmail { get; } = string.IsNullOrWhiteSpace(user.Email) ? null : Text.NormalizeEmail(user.Email);
    public IReadOnlyList<StaffRoleGrant> Grants { get; } = user.Grants;
    public IReadOnlySet<string> Roles { get; } = user.Grants.Select(g => g.Role).ToHashSet();
    public IReadOnlySet<string> Permissions { get; } = Domain.Permissions.For(user.Grants.Select(g => g.Role)).ToHashSet();

    public Actor AsActor => new(ActorType.Staff, Id, null, Name);

    /// <summary>Holds the permission through any role, whatever its scope.</summary>
    public bool Has(string permission) => Permissions.Contains(permission);

    /// <summary>Holds the permission through a role whose scope covers this application.</summary>
    public bool Has(string permission, Application app) => GrantsFor(permission).Any(g => Covers(g, app.Department, app.Program));

    public IEnumerable<StaffRoleGrant> GrantsFor(string permission) =>
        Grants.Where(g => Domain.Permissions.ByRole.TryGetValue(g.Role, out var p) && p.Contains(permission));

    public static bool Covers(StaffRoleGrant g, string? department, string? program) =>
        (g.Department is null || g.Department == department) && (g.Program is null || g.Program == program);

    /// <summary>The scopes a permission reaches: everything, or these departments and programs.</summary>
    public (bool All, List<string> Departments, List<string> Programs) Scope(string permission)
    {
        var grants = GrantsFor(permission).ToList();
        return (grants.Any(g => g.Department is null && g.Program is null),
            grants.Where(g => g.Department is not null && g.Program is null).Select(g => g.Department!).Distinct().ToList(),
            grants.Where(g => g.Program is not null).Select(g => g.Program!).Distinct().ToList());
    }
}

/// <summary>Per-request values set by endpoint filters (the If-Match version the client expects).</summary>
public sealed class RequestState
{
    public int? ExpectedVersion { get; set; }
}

/// <summary>An application loaded for a workflow action, with the workflow settings that apply to it.</summary>
public sealed class WorkflowContext(Application app, WorkflowSettings settings, ProgramIntake? intake)
{
    public Application App { get; } = app;
    public WorkflowSettings Settings { get; } = settings;
    public ProgramIntake? Intake { get; } = intake;

    /// <summary>The open or answered correction request, if any.</summary>
    public CorrectionRequest? Correction { get; init; }

    /// <summary>The department head's current recommendation, if one was made.</summary>
    public Recommendation? DepartmentRecommendation { get; set; }

    public ApplicationAssignment? Officer => App.Assignments.FirstOrDefault(a => a.Kind == AssignmentKind.Officer && a.EndedAt is null);

    public IEnumerable<ApplicationAssignment> Reviewers => App.Assignments.Where(a => a.Kind == AssignmentKind.AcademicReviewer && a.EndedAt is null);

    public AdmissionOffer? PendingOffer => App.Offers.Where(o => o.Status == OfferStatus.Pending).OrderByDescending(o => o.Id).FirstOrDefault();

    public AdmissionOffer? CurrentOffer => App.Offers.OrderByDescending(o => o.Id).FirstOrDefault();

    public IEnumerable<Interview> ActiveInterviews => App.Interviews.Where(i => WorkflowRules.IsActive(i.Status));
}

/// <summary>Who may see what: scope, assignments and conflicts of interest. Loads the signed-in staff member.</summary>
public sealed class AccessService(AppDbContext db, IHttpContextAccessor http)
{
    private StaffActor? _staff;

    /// <summary>The signed-in staff member (the Staff cookie has already been validated).</summary>
    public async Task<StaffActor> StaffAsync(CancellationToken ct = default)
    {
        if (_staff is not null) return _staff;
        var principal = http.HttpContext?.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Schemes.Staff);
        var id = principal is null ? 0 : new ClaimsPrincipal(principal).UserId();
        var user = await db.Staff.Include(s => s.Grants).AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.IsActive, ct)
            ?? throw new WorkflowException("unauthorized", StatusCodes.Status401Unauthorized);
        return _staff = new StaffActor(user);
    }

    /// <summary>The signed-in applicant's id.</summary>
    public int ApplicantId()
    {
        var identity = http.HttpContext?.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == Schemes.Applicant);
        return identity is null ? throw new WorkflowException("unauthorized", StatusCodes.Status401Unauthorized) : new ClaimsPrincipal(identity).UserId();
    }

    /// <summary>
    /// Staff may not handle the application of someone they have a conflict with: one recorded by an
    /// administrator, or their own (same Civil ID or email).
    /// </summary>
    public async Task<bool> ConflictedAsync(int staffId, string? staffCivilId, string? staffEmail, Applicant applicant, CancellationToken ct) =>
        (staffCivilId is not null && staffCivilId == applicant.CivilId)
        || (staffEmail is not null && staffEmail == applicant.NormalizedEmail)
        || await db.Conflicts.AnyAsync(c => c.StaffUserId == staffId && c.ApplicantId == applicant.Id, ct);

    public Task<bool> ConflictedAsync(StaffActor s, Applicant applicant, CancellationToken ct) =>
        ConflictedAsync(s.Id, s.CivilId, s.NormalizedEmail, applicant, ct);

    /// <summary>Whether a staff member may open the application (Assignments and Interviews must be loaded).</summary>
    public static bool CanView(StaffActor s, Application app)
    {
        if (app.SubmittedAt is null) return false;
        if (s.Has(Permissions.ViewAll, app) || s.Has(Permissions.ViewDepartment, app)) return true;
        if (s.Has(Permissions.ViewDecided, app) && StatusFlow.PostDecision.Contains(app.Status)) return true;
        return s.Has(Permissions.ViewAssigned) && IsInvolved(s.Id, app);
    }

    /// <summary>Assigned to it (now or before), or on one of its interview panels.</summary>
    public static bool IsInvolved(int staffId, Application app) =>
        app.Assignments.Any(a => a.StaffUserId == staffId) || app.Interviews.Any(i => i.Participants.Any(p => p.StaffUserId == staffId));

    /// <summary>The submitted applications a staff member may see, for lists, dashboards and exports.</summary>
    public IQueryable<Application> Visible(StaffActor s)
    {
        var all = s.Scope(Permissions.ViewAll);
        var dept = s.Scope(Permissions.ViewDepartment);
        var decided = s.Scope(Permissions.ViewDecided);
        bool anyAll = all.All || dept.All;
        var depts = all.Departments.Concat(dept.Departments).Distinct().ToList();
        var progs = all.Programs.Concat(dept.Programs).Distinct().ToList();
        var decidedAll = decided.All;
        var decidedDepts = decided.Departments;
        var decidedProgs = decided.Programs;
        var post = StatusFlow.PostDecision.ToList();
        var assigned = s.Has(Permissions.ViewAssigned);
        var me = s.Id;
        var civil = s.CivilId;
        var email = s.NormalizedEmail;

        return db.Applications.Where(a => a.SubmittedAt != null
            && (anyAll || depts.Contains(a.Department!) || progs.Contains(a.Program!)
                || ((decidedAll || decidedDepts.Contains(a.Department!) || decidedProgs.Contains(a.Program!)) && post.Contains(a.Status))
                || (assigned && (a.Assignments.Any(x => x.StaffUserId == me) || a.Interviews.Any(i => i.Participants.Any(p => p.StaffUserId == me)))))
            && (civil == null || a.Applicant.CivilId != civil)
            && (email == null || a.Applicant.NormalizedEmail != email)
            && !db.Conflicts.Any(c => c.StaffUserId == me && c.ApplicantId == a.ApplicantId));
    }

    /// <summary>Active staff holding a role whose scope covers the application (for routing and notifications).</summary>
    public IQueryable<StaffUser> StaffWithRole(string role, string? department, string? program) =>
        db.Staff.Where(s => s.IsActive && s.Grants.Any(g => g.Role == role
            && (g.Department == null || g.Department == department) && (g.Program == null || g.Program == program)));

    /// <summary>Who may read a comment of this kind.</summary>
    public static bool CanRead(StaffActor s, Application app, CommentKind kind) => kind switch
    {
        CommentKind.DepartmentComment => s.Has(Permissions.CommentDepartment, app),
        CommentKind.CommitteeComment => s.Has(Permissions.CommentCommittee, app),
        _ => true,
    };

    public static string? PermissionToWrite(CommentKind kind) => kind switch
    {
        CommentKind.InternalNote => Permissions.CommentInternal,
        CommentKind.DepartmentComment => Permissions.CommentDepartment,
        CommentKind.CommitteeComment => Permissions.CommentCommittee,
        CommentKind.ApplicantMessage => Permissions.MessageApplicant,
        _ => null,   // correction instructions come only with a correction request
    };
}
