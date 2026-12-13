namespace Aasu.GraduateApply.Domain;

/// <summary>Staff roles. A person can hold several, each optionally limited to a department or a program.</summary>
public static class Roles
{
    public const string AdmissionOfficer = "AdmissionOfficer";
    public const string AdmissionSupervisor = "AdmissionSupervisor";
    public const string AcademicReviewer = "AcademicReviewer";
    public const string DepartmentHead = "DepartmentHead";
    public const string Interviewer = "Interviewer";
    public const string AdmissionsCommittee = "AdmissionsCommittee";
    public const string Registrar = "Registrar";
    public const string SystemAdministrator = "SystemAdministrator";

    public static readonly IReadOnlyList<string> All =
    [
        AdmissionOfficer, AdmissionSupervisor, AcademicReviewer, DepartmentHead, Interviewer, AdmissionsCommittee, Registrar, SystemAdministrator,
    ];

    public static bool IsValid(string? role) => role is not null && All.Contains(role);

    public static readonly IReadOnlyDictionary<string, Label> Labels = new Dictionary<string, Label>
    {
        [AdmissionOfficer] = new("موظف القبول", "Admission officer"),
        [AdmissionSupervisor] = new("مشرف القبول", "Admission supervisor"),
        [AcademicReviewer] = new("مقيّم أكاديمي", "Academic reviewer"),
        [DepartmentHead] = new("رئيس القسم", "Department head"),
        [Interviewer] = new("محاوِر", "Interviewer"),
        [AdmissionsCommittee] = new("لجنة القبول", "Admissions committee"),
        [Registrar] = new("المسجّل", "Registrar"),
        [SystemAdministrator] = new("مسؤول النظام", "System administrator"),
    };
}

/// <summary>
/// What a role allows. Endpoints check permissions, never role names, so the matrix below is the one place
/// that says who may do what. Scope (department, program, assignment) is checked separately.
/// </summary>
public static class Permissions
{
    public const string ViewAssigned = "applications.view.assigned";      // applications the person is assigned to
    public const string ViewAll = "applications.view.all";                // every application in the role's scope
    public const string ViewDepartment = "applications.view.department";  // the department's applications
    public const string ViewDecided = "applications.view.decided";        // applications with a decision (registrar)
    public const string ViewCivilId = "applicants.civilId.view";
    public const string Export = "applications.export";
    public const string DocumentsView = "documents.view";
    public const string DocumentsReview = "documents.review";
    public const string Verify = "applications.verify";                   // start verification, request corrections, verify
    public const string Assign = "applications.assign";
    public const string Override = "applications.override";               // exceptional actions, with a justification
    public const string CommentInternal = "comments.internal";
    public const string CommentDepartment = "comments.department";
    public const string CommentCommittee = "comments.committee";
    public const string MessageApplicant = "messages.applicant";
    public const string EvaluationsSubmit = "evaluations.submit";
    public const string EvaluationsViewAll = "evaluations.view.all";
    public const string ReviewersAssign = "reviewers.assign";
    public const string DepartmentRecommend = "department.recommend";
    public const string InterviewsSchedule = "interviews.schedule";
    public const string InterviewsConduct = "interviews.conduct";
    public const string DecisionsMake = "decisions.make";
    public const string WaitlistManage = "waitlist.manage";
    public const string ConditionsManage = "conditions.manage";
    public const string ConditionsVerify = "conditions.verify";
    public const string Enroll = "enrollment.manage";
    public const string DashboardView = "dashboard.view";
    public const string WorkloadView = "workload.view";
    public const string AuditView = "audit.view";
    public const string UsersManage = "admin.users";
    public const string CyclesManage = "admin.cycles";
    public const string WorkflowsManage = "admin.workflows";
    public const string SettingsManage = "admin.settings";

    /// <summary>The role → permission matrix (docs/ROLES_AND_PERMISSIONS.md describes it).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ByRole = new Dictionary<string, IReadOnlySet<string>>
    {
        [Roles.AdmissionOfficer] = new HashSet<string>
        {
            ViewAssigned, ViewCivilId, Export, DocumentsView, DocumentsReview, Verify, CommentInternal, MessageApplicant, ConditionsVerify,
        },
        [Roles.AdmissionSupervisor] = new HashSet<string>
        {
            ViewAll, ViewCivilId, Export, DocumentsView, DocumentsReview, Verify, Assign, Override, CommentInternal, CommentDepartment,
            CommentCommittee, MessageApplicant, EvaluationsViewAll, InterviewsSchedule, ConditionsManage, ConditionsVerify,
            DashboardView, WorkloadView, AuditView,
        },
        [Roles.AcademicReviewer] = new HashSet<string> { ViewAssigned, DocumentsView, EvaluationsSubmit, CommentInternal, CommentDepartment },
        [Roles.DepartmentHead] = new HashSet<string>
        {
            ViewDepartment, DocumentsView, EvaluationsViewAll, ReviewersAssign, DepartmentRecommend, InterviewsSchedule,
            CommentInternal, CommentDepartment, DashboardView, WorkloadView,
        },
        [Roles.Interviewer] = new HashSet<string> { ViewAssigned, InterviewsConduct, CommentInternal },
        [Roles.AdmissionsCommittee] = new HashSet<string>
        {
            ViewAll, DocumentsView, EvaluationsViewAll, DecisionsMake, WaitlistManage, ConditionsManage, CommentInternal,
            CommentDepartment, CommentCommittee, MessageApplicant, DashboardView, Export,
        },
        [Roles.Registrar] = new HashSet<string>
        {
            ViewDecided, ViewCivilId, Export, DocumentsView, ConditionsVerify, Enroll, CommentInternal, MessageApplicant,
        },
        // Runs the system; deliberately no access to applicants' files or admission decisions.
        [Roles.SystemAdministrator] = new HashSet<string>
        {
            UsersManage, CyclesManage, WorkflowsManage, SettingsManage, AuditView, DashboardView, WorkloadView,
        },
    };

    public static IEnumerable<string> For(IEnumerable<string> roles) =>
        roles.SelectMany(r => ByRole.TryGetValue(r, out var p) ? p : Enumerable.Empty<string>()).Distinct();
}
