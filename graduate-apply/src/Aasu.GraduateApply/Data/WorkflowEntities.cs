using Aasu.GraduateApply.Domain;

namespace Aasu.GraduateApply.Data;

/// <summary>A role held by a staff member, optionally limited to one department or one program.</summary>
public sealed class StaffRoleGrant
{
    public int Id { get; set; }
    public int StaffUserId { get; set; }
    public StaffUser StaffUser { get; set; } = null!;
    public string Role { get; set; } = "";
    public string? Department { get; set; }
    public string? Program { get; set; }
    public DateTime GrantedAt { get; set; }
}

/// <summary>An admission round: its dates, its reference numbers and whether it takes submissions.</summary>
public sealed class AdmissionCycle
{
    public const int DefaultId = 1;

    public int Id { get; set; }
    public string Name { get; set; } = "";               // 2027-2028
    public string AcademicYear { get; set; } = "";       // 2027/2028
    public string Semester { get; set; } = "";           // Fall | Spring | Summer
    public DateOnly? OpensOn { get; set; }
    public DateOnly Deadline { get; set; }               // last day to submit, Kuwait time
    public DateOnly LanguageTestMinDate { get; set; }
    public string ReferencePrefix { get; set; } = "";
    public CycleStatus Status { get; set; } = CycleStatus.Open;
    public DateTime CreatedAt { get; set; }
}

/// <summary>A program in a cycle: its seats and the department its applications are routed to.</summary>
public sealed class ProgramIntake
{
    public int Id { get; set; }
    public int CycleId { get; set; }
    public string Program { get; set; } = "";
    public string Department { get; set; } = "";
    public int? Capacity { get; set; }                   // seats; null = no limit
    public bool IsOpen { get; set; } = true;
    public int Version { get; set; }                     // concurrency token: seat-taking decisions increment it
}

/// <summary>Who works on an application: its admissions officer, or one of its academic reviewers.</summary>
public sealed class ApplicationAssignment
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public Application Application { get; set; } = null!;
    public int StaffUserId { get; set; }
    public StaffUser StaffUser { get; set; } = null!;
    public AssignmentKind Kind { get; set; }
    public DateTime AssignedAt { get; set; }
    public int? AssignedById { get; set; }               // null: assigned automatically
    public string? Reason { get; set; }
    public DateTime? CompletedAt { get; set; }           // reviewers: when the evaluation was submitted
    public DateTime? EndedAt { get; set; }               // reassigned or removed; the row stays as history
    public int? EndedById { get; set; }
    public string? EndReason { get; set; }
}

/// <summary>A staff member who must not handle an applicant's application (relative, own application, …).</summary>
public sealed class ConflictOfInterest
{
    public int Id { get; set; }
    public int StaffUserId { get; set; }
    public int ApplicantId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int? CreatedById { get; set; }
}

/// <summary>One review of one document version (approved, rejected, waived …). History; never changed.</summary>
public sealed class DocumentReview
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int ApplicationId { get; set; }
    public DocumentStatus Decision { get; set; }
    public string? Reason { get; set; }                  // shown to the applicant
    public string? InternalNote { get; set; }
    public int ReviewedById { get; set; }
    public DateTime ReviewedAt { get; set; }
}

/// <summary>Corrections asked of the applicant: the fields and documents to fix, by when, and where to return afterwards.</summary>
public sealed class CorrectionRequest
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int RequestedById { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime Deadline { get; set; }
    public string Instructions { get; set; } = "";       // shown to the applicant
    public string? InternalNote { get; set; }
    public CorrectionStatus Status { get; set; } = CorrectionStatus.Open;
    public ApplicationStatus? ReturnToStatus { get; set; }   // requested after verification: go back here once verified again
    public DateTime? RespondedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
    public List<CorrectionRequestItem> Items { get; set; } = [];
}

public sealed class CorrectionRequestItem
{
    public int Id { get; set; }
    public int CorrectionRequestId { get; set; }
    public CorrectionItemKind Kind { get; set; }
    public string Key { get; set; } = "";                // a form field or a document key
    public string? Instructions { get; set; }            // shown to the applicant
    public bool Resolved { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public string? PreviousValue { get; set; }           // fields: the value before the correction
    public string? NewValue { get; set; }
}

/// <summary>One academic reviewer's independent evaluation.</summary>
public sealed class AcademicEvaluation
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int AssignmentId { get; set; }
    public int ReviewerId { get; set; }
    public StaffUser Reviewer { get; set; } = null!;
    public Recommendation Recommendation { get; set; }
    public string? Comments { get; set; }                // internal
    public double? WeightedScore { get; set; }           // 0–100
    public DateTime SubmittedAt { get; set; }
    public List<EvaluationScore> Scores { get; set; } = [];
}

/// <summary>A score for one criterion, with the weight and maximum in force when it was given.</summary>
public sealed class EvaluationScore
{
    public int Id { get; set; }
    public int EvaluationId { get; set; }
    public string CriterionKey { get; set; } = "";
    public double Score { get; set; }
    public double MaxScore { get; set; }
    public double Weight { get; set; }
}

/// <summary>A recommendation on the whole application (the department head's).</summary>
public sealed class ApplicationReview
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ReviewKind Kind { get; set; }
    public int ReviewerId { get; set; }
    public StaffUser Reviewer { get; set; } = null!;
    public Recommendation Recommendation { get; set; }
    public string? Comments { get; set; }                // internal
    public DateTime CreatedAt { get; set; }
    public bool IsCurrent { get; set; } = true;          // a newer recommendation replaces it; the row stays as history
}

public sealed class Interview
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public Application Application { get; set; } = null!;
    public InterviewStatus Status { get; set; } = InterviewStatus.Scheduled;
    public DateTime StartsAt { get; set; }               // UTC
    public int DurationMinutes { get; set; } = 30;
    public string TimeZone { get; set; } = "Asia/Kuwait";
    public InterviewMode Mode { get; set; }
    public string? Location { get; set; }
    public string? MeetingUrl { get; set; }
    public DateTime? ApplicantConfirmedAt { get; set; }
    public bool? Attended { get; set; }
    public string? CancelReason { get; set; }
    public int RescheduleCount { get; set; }
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int Version { get; set; }                     // concurrency token
    public List<InterviewParticipant> Participants { get; set; } = [];

    public DateTime EndsAt => StartsAt.AddMinutes(DurationMinutes);
}

/// <summary>An interviewer on an interview, with their evaluation once submitted.</summary>
public sealed class InterviewParticipant
{
    public int Id { get; set; }
    public int InterviewId { get; set; }
    public Interview Interview { get; set; } = null!;
    public int StaffUserId { get; set; }
    public StaffUser StaffUser { get; set; } = null!;
    public double? Score { get; set; }                   // 0–10
    public Recommendation? Recommendation { get; set; }
    public string? Comments { get; set; }                // internal
    public DateTime? SubmittedAt { get; set; }
}

/// <summary>An admission decision. A later decision (a waitlisted applicant admitted) replaces it as current.</summary>
public sealed class AdmissionDecision
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public DecisionOutcome Outcome { get; set; }
    public int? DecidedById { get; set; }                // null: recorded before the workflow existed
    public string? DecidedByName { get; set; }
    public DateTime DecidedAt { get; set; }
    public string? InternalJustification { get; set; }
    public string? ApplicantMessage { get; set; }
    public bool IsCurrent { get; set; } = true;
    public DateTime? SupersededAt { get; set; }
}

/// <summary>The place offered to an accepted applicant, and their answer.</summary>
public sealed class AdmissionOffer
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int DecisionId { get; set; }
    public AdmissionDecision? Decision { get; set; }
    public bool IsConditional { get; set; }
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public OfferStatus Status { get; set; } = OfferStatus.Pending;
    public DateTime? RespondedAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
}

/// <summary>A condition of a conditional acceptance, or one the registrar needs before enrollment.</summary>
public sealed class AdmissionCondition
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public ConditionKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime? Deadline { get; set; }
    public bool IsMandatory { get; set; } = true;
    public ConditionStatus Status { get; set; } = ConditionStatus.Pending;
    public int? EvidenceDocumentId { get; set; }
    public ApplicationDocument? EvidenceDocument { get; set; }
    public string? EvidenceNote { get; set; }            // the applicant's note with the evidence
    public DateTime? EvidenceSubmittedAt { get; set; }
    public int? VerifierId { get; set; }                 // the staff member asked to check it
    public DateTime? VerifiedAt { get; set; }
    public int? VerifiedById { get; set; }
    public string? ReviewerComments { get; set; }        // internal
    public string? ApplicantFeedback { get; set; }       // shown to the applicant (why evidence was not accepted)
    public DateTime? CompletedAt { get; set; }
    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReminderSentAt { get; set; }
}

/// <summary>A waitlisted application's place in its program's queue for a cycle.</summary>
public sealed class WaitlistEntry
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int CycleId { get; set; }
    public string Program { get; set; } = "";
    public int Rank { get; set; }
    public double? Score { get; set; }
    public WaitlistStatus Status { get; set; } = WaitlistStatus.Active;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class Enrollment
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public string StudentId { get; set; } = "";
    public int EnrolledById { get; set; }
    public DateTime EnrolledAt { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A note or message on an application. Who may read it follows from its kind (see CommentRules).</summary>
public sealed class ApplicationComment
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public CommentKind Kind { get; set; }
    public int? AuthorStaffId { get; set; }
    public int? AuthorApplicantId { get; set; }
    public string? AuthorName { get; set; }              // staff display name; null for the applicant
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>A named workflow: the default one, or one for a single program. Its settings live in versions.</summary>
public sealed class WorkflowDefinition
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Program { get; set; }                 // null: the default for every program without its own
    public int? CurrentVersionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<WorkflowDefinitionVersion> Versions { get; set; } = [];
}

/// <summary>One saved configuration. Never changed: an update adds a version.</summary>
public sealed class WorkflowDefinitionVersion
{
    public int Id { get; set; }
    public int DefinitionId { get; set; }
    public int Number { get; set; }
    public string SettingsJson { get; set; } = "{}";
    public string? Note { get; set; }
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A message to an applicant or staff member: an email in the outbox, or an in-app notice.</summary>
public sealed class Notification
{
    public int Id { get; set; }
    public NotificationAudience Audience { get; set; }
    public int? ApplicantId { get; set; }
    public int? StaffUserId { get; set; }
    public int? ApplicationId { get; set; }
    public string Event { get; set; } = "";
    public NotificationChannel Channel { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public NotificationStatus Status { get; set; } = NotificationStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
    public DateTime? ReadAt { get; set; }
    public string DedupKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>The wording of a notification, editable by the system administrator. {{placeholders}} are filled in.</summary>
public sealed class NotificationTemplate
{
    public int Id { get; set; }
    public string Event { get; set; } = "";
    public string SubjectAr { get; set; } = "";
    public string SubjectEn { get; set; } = "";
    public string BodyAr { get; set; } = "";
    public string BodyEn { get; set; } = "";
    public bool SendEmail { get; set; } = true;
    public bool SendInApp { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Changes to accounts, cycles and settings (application history is in ApplicationEvent). Append-only.</summary>
public sealed class AuditLog
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    public int? ActorStaffId { get; set; }
    public string? ActorName { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? DataJson { get; set; }                // what changed; never passwords or applicants' personal data
}

/// <summary>The stored answer to a request sent with an Idempotency-Key header, replayed if the request is repeated.</summary>
public sealed class IdempotencyRecord
{
    public int Id { get; set; }
    public string Scope { get; set; } = "";              // who sent it and to which endpoint
    public string Key { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public int StatusCode { get; set; }                  // 0 while the first request is still running
    public string? ResponseJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Small values the system keeps for itself, such as which data upgrades have run.</summary>
public sealed class SystemSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}
