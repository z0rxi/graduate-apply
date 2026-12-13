using Aasu.GraduateApply.Domain;

namespace Aasu.GraduateApply.Data;

/// <summary>An applicant account. One account per Civil ID; it holds one application per admission cycle.</summary>
public sealed class Applicant
{
    public int Id { get; set; }
    public string CivilId { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool EmailVerified { get; set; }
    public DateTime CreatedAt { get; set; }

    // Read from the Civil ID at sign-up; the application form starts from these.
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Birthday { get; set; } = "";       // yyyy-MM-dd
    public string Nationality { get; set; } = "";

    // Email verification: only a hash of the current one-time code is kept.
    public string? CodeHash { get; set; }
    public DateTime? CodeExpiresAt { get; set; }
    public DateTime? CodeSentAt { get; set; }
    public int CodeAttempts { get; set; }

    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }

    public List<Application> Applications { get; set; } = [];

    /// <summary>The application the portal works with: the most recent one (applications must be loaded).</summary>
    public Application? Application => Applications.OrderByDescending(x => x.CycleId).ThenByDescending(x => x.Id).FirstOrDefault();
}

/// <summary>The application: a draft until it is submitted, then moved through the admissions workflow.</summary>
public sealed class Application
{
    public int Id { get; set; }
    public int ApplicantId { get; set; }
    public Applicant Applicant { get; set; } = null!;
    public DateTime CreatedAt { get; set; }

    // Workflow. Status is the single source of truth; Stage and Decision below are kept in step with it
    // (WorkflowService.Project) for the applicant portal and older reports.
    public int CycleId { get; set; } = AdmissionCycle.DefaultId;
    public AdmissionCycle? Cycle { get; set; }
    public ApplicationStatus Status { get; set; } = ApplicationStatus.Draft;
    public DateTime? StatusChangedAt { get; set; }
    public string? Department { get; set; }              // routing: the department that reviews this program (set at submission)
    public int? WorkflowVersionId { get; set; }          // the workflow configuration it was submitted under
    public int Version { get; set; }                     // optimistic concurrency: every workflow change increments it

    // Draft state, as the portal's wizard keeps it
    public int Step { get; set; } = 1;
    public int MaxStep { get; set; } = 1;
    public string DataJson { get; set; } = "{}";
    public string Declarations { get; set; } = "0000";  // one '1' or '0' per declaration
    public DateTime? SavedAt { get; set; }

    // Submission and review
    public int? Number { get; set; }                     // 1, 2, 3 … in submission order, per admission cycle
    public string? Reference { get; set; }               // AASU-PG-2027-0001, never changes
    public DateTime? SubmittedAt { get; set; }
    public int Stage { get; set; }                       // 0 Submitted … 4 Final Decision (derived from Status)
    public string? Decision { get; set; }                // accepted | rejected | null (derived from Status)
    public DateTime? DecidedAt { get; set; }             // when the current decision was made

    // Copies of form values kept in columns so staff can search, filter and sort.
    // Refreshed from DataJson on every save (see ApplicationService.Refresh).
    public string FullName { get; set; } = "";
    public string SearchText { get; set; } = "";
    public string? Program { get; set; }
    public string? StudyMode { get; set; }
    public string? Gender { get; set; }
    public string? Nationality { get; set; }
    public string? Mobile { get; set; }
    public double? Gpa { get; set; }
    public string? LangTest { get; set; }
    public double? LangScore { get; set; }
    public double? LangScorePct { get; set; }            // score as % of the test maximum, to compare TOEFL with IELTS
    public int? GradYear { get; set; }
    public bool MeetsMinimum { get; set; }               // GPA ≥ 3.0 and language score ≥ the test minimum

    public List<ApplicationDocument> Documents { get; set; } = [];
    public List<ApplicationEvent> Events { get; set; } = [];
    public List<ApplicationAssignment> Assignments { get; set; } = [];
    public List<Interview> Interviews { get; set; } = [];
    public List<AdmissionOffer> Offers { get; set; } = [];
    public List<AdmissionCondition> Conditions { get; set; } = [];
}

public sealed class ApplicationDocument
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public Application Application { get; set; } = null!;
    public string Key { get; set; } = "";                // transcript, passport, … or transcriptExtra
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string StoragePath { get; set; } = "";        // relative to the upload folder; never inside wwwroot
    public string Source { get; set; } = "step1";        // signup | step1
    public string? Autofill { get; set; }                // ok | demo | failed, for documents read automatically
    public DateTime UploadedAt { get; set; }

    // Review. Before submission a new file replaces the old one; afterwards every file is kept as a version.
    public DocumentStatus Status { get; set; } = DocumentStatus.Uploaded;
    public int Version { get; set; } = 1;
    public bool IsCurrent { get; set; } = true;
    public DateTime? SupersededAt { get; set; }
    public string? ReviewReason { get; set; }            // shown to the applicant when the file is rejected
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public int? CorrectionRequestId { get; set; }        // uploaded in answer to this correction request
}

/// <summary>
/// The application's history: one row per thing that happened, never changed or deleted afterwards.
/// Applicant-visible rows form the applicant's timeline; all rows form the internal timeline.
/// </summary>
public sealed class ApplicationEvent
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public DateTime At { get; set; }
    public string Action { get; set; } = "";             // submitted, status, assigned, documentReviewed, decision, … (before the workflow: stage, undo)
    public int? Stage { get; set; }
    public string? Decision { get; set; }
    public int? StaffUserId { get; set; }
    public string? StaffName { get; set; }
    public ApplicationStatus? FromStatus { get; set; }
    public ApplicationStatus? ToStatus { get; set; }
    public EventVisibility Visibility { get; set; } = EventVisibility.Internal;
    public ActorType ActorType { get; set; } = ActorType.Staff;
    public string? Reason { get; set; }                  // internal: the justification or comment
    public string? PublicNote { get; set; }              // shown to the applicant
    public string? DataJson { get; set; }                // small details (document key, rank …); never personal data
}

/// <summary>
/// The two roles staff accounts had before the workflow. Still accepted when creating an account
/// (Admin = system administrator + admission supervisor, Reviewer = admission officer) and still written to
/// StaffUser.Role for older reports; access is decided by <see cref="StaffRoleGrant"/>.
/// </summary>
public static class StaffRoles
{
    public const string Admin = "Admin";
    public const string Reviewer = "Reviewer";
    public static bool IsValid(string? r) => r is Admin or Reviewer;

    public static string[] Expand(string legacy) => legacy == Admin
        ? [Roles.SystemAdministrator, Roles.AdmissionSupervisor]
        : [Roles.AdmissionOfficer];

    public static string Legacy(IEnumerable<string> roles) => roles.Contains(Roles.SystemAdministrator) ? Admin : Reviewer;
}

public sealed class StaffUser
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    public string NormalizedUserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = StaffRoles.Reviewer;   // derived from Grants (see StaffRoles)
    public bool IsActive { get; set; } = true;
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");  // changes sign out existing sessions
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }
    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }

    // Workflow
    public string? Email { get; set; }
    public string? CivilId { get; set; }                 // optional: lets the system stop staff reviewing their own application
    public bool IsAvailable { get; set; } = true;        // false while on leave: no new assignments
    public DateTime? UnavailableUntil { get; set; }
    public int? MaxWorkload { get; set; }                // open applications at once; null = the workflow default
    public DateTime? LastAssignedAt { get; set; }        // fair tie-breaking: the least recently assigned officer goes first
    public int AssignmentSequence { get; set; }          // claimed atomically when assigning, so two submissions cannot both take the last slot

    public List<StaffRoleGrant> Grants { get; set; } = [];
}
