namespace Aasu.GraduateApply.Domain;

/// <summary>Where an application is in the admissions workflow. Stored by name.</summary>
public enum ApplicationStatus
{
    Draft, Submitted, UnderVerification, ActionRequired, Resubmitted, Verified,
    AcademicReview, InterviewRequired, InterviewScheduled, InterviewCompleted, DepartmentReview, CommitteeReview,
    Accepted, ConditionallyAccepted, Waitlisted, Rejected,
    OfferAccepted, OfferDeclined, OfferExpired, Withdrawn, Enrolled,
}

/// <summary>
/// Why a transition is allowed. Normal and System edges are the default workflow; the others need a
/// justification (Return, Exceptional) or come from a policy (Withdrawal, Correction).
/// </summary>
public enum TransitionKind { Normal, System, Return, Exceptional, Withdrawal, Correction }

public sealed record StatusTransition(ApplicationStatus From, ApplicationStatus To, TransitionKind Kind);

/// <summary>The status transition table and the values derived from a status.</summary>
public static class StatusFlow
{
    private const ApplicationStatus Draft = ApplicationStatus.Draft, Submitted = ApplicationStatus.Submitted,
        UnderVerification = ApplicationStatus.UnderVerification, ActionRequired = ApplicationStatus.ActionRequired,
        Resubmitted = ApplicationStatus.Resubmitted, Verified = ApplicationStatus.Verified, AcademicReview = ApplicationStatus.AcademicReview,
        InterviewRequired = ApplicationStatus.InterviewRequired, InterviewScheduled = ApplicationStatus.InterviewScheduled,
        InterviewCompleted = ApplicationStatus.InterviewCompleted, DepartmentReview = ApplicationStatus.DepartmentReview,
        CommitteeReview = ApplicationStatus.CommitteeReview, Accepted = ApplicationStatus.Accepted,
        ConditionallyAccepted = ApplicationStatus.ConditionallyAccepted, Waitlisted = ApplicationStatus.Waitlisted,
        Rejected = ApplicationStatus.Rejected, OfferAccepted = ApplicationStatus.OfferAccepted, OfferDeclined = ApplicationStatus.OfferDeclined,
        OfferExpired = ApplicationStatus.OfferExpired, Withdrawn = ApplicationStatus.Withdrawn, Enrolled = ApplicationStatus.Enrolled;

    /// <summary>The default transitions (the specification's table).</summary>
    public static readonly IReadOnlyList<StatusTransition> DefaultTable =
    [
        new(Draft, Submitted, TransitionKind.Normal),
        new(Submitted, UnderVerification, TransitionKind.Normal),
        new(UnderVerification, ActionRequired, TransitionKind.Normal),
        new(UnderVerification, Verified, TransitionKind.Normal),
        new(ActionRequired, Resubmitted, TransitionKind.Normal),
        new(Resubmitted, UnderVerification, TransitionKind.Normal),
        new(Verified, AcademicReview, TransitionKind.Normal),
        new(AcademicReview, InterviewRequired, TransitionKind.Normal),
        new(AcademicReview, DepartmentReview, TransitionKind.Normal),
        new(InterviewRequired, InterviewScheduled, TransitionKind.Normal),
        new(InterviewScheduled, InterviewCompleted, TransitionKind.System),
        new(InterviewCompleted, DepartmentReview, TransitionKind.System),
        new(DepartmentReview, AcademicReview, TransitionKind.Return),
        new(DepartmentReview, InterviewRequired, TransitionKind.Normal),
        new(DepartmentReview, CommitteeReview, TransitionKind.Normal),
        new(CommitteeReview, Accepted, TransitionKind.Normal),
        new(CommitteeReview, ConditionallyAccepted, TransitionKind.Normal),
        new(CommitteeReview, Waitlisted, TransitionKind.Normal),
        new(CommitteeReview, Rejected, TransitionKind.Normal),
        new(CommitteeReview, DepartmentReview, TransitionKind.Return),
        new(Waitlisted, Accepted, TransitionKind.Normal),
        new(Waitlisted, ConditionallyAccepted, TransitionKind.Normal),
        new(Waitlisted, Rejected, TransitionKind.Normal),
        new(ConditionallyAccepted, Accepted, TransitionKind.System),
        new(ConditionallyAccepted, OfferDeclined, TransitionKind.Normal),
        new(ConditionallyAccepted, OfferExpired, TransitionKind.System),
        new(Accepted, OfferAccepted, TransitionKind.Normal),
        new(Accepted, OfferDeclined, TransitionKind.Normal),
        new(Accepted, OfferExpired, TransitionKind.System),
        new(OfferAccepted, Enrolled, TransitionKind.Normal),
    ];

    /// <summary>
    /// Edges added to the default table: they keep cancelled interviews, late corrections and reconsidered
    /// decisions inside the workflow instead of forcing a generic status change.
    /// </summary>
    public static readonly IReadOnlyList<StatusTransition> Extensions =
    [
        new(InterviewScheduled, InterviewRequired, TransitionKind.System),          // interview cancelled or missed: schedule again
        new(InterviewRequired, DepartmentReview, TransitionKind.Exceptional),       // proceed without the interview (not when interviews are required)
        new(ActionRequired, UnderVerification, TransitionKind.Exceptional),         // withdraw a correction request
        new(Accepted, CommitteeReview, TransitionKind.Exceptional),                 // reconsider a decision before the applicant responds
        new(ConditionallyAccepted, CommitteeReview, TransitionKind.Exceptional),
        new(Waitlisted, CommitteeReview, TransitionKind.Exceptional),
        new(Rejected, CommitteeReview, TransitionKind.Exceptional),
    ];

    /// <summary>Review stages after verification where a correction can still be requested; the application returns there afterwards.</summary>
    public static readonly IReadOnlyList<ApplicationStatus> LaterReviewStages =
        [Verified, AcademicReview, InterviewRequired, InterviewScheduled, InterviewCompleted, DepartmentReview, CommitteeReview];

    public static readonly IReadOnlyList<ApplicationStatus> Terminal = [Rejected, OfferDeclined, OfferExpired, Withdrawn, Enrolled];

    /// <summary>The admissions officer's part of the workflow; these count towards an officer's workload.</summary>
    public static readonly IReadOnlyList<ApplicationStatus> OfficerStages = [Submitted, UnderVerification, ActionRequired, Resubmitted];

    /// <summary>Statuses that hold one of the program's seats.</summary>
    public static readonly IReadOnlyList<ApplicationStatus> SeatHolding = [Accepted, ConditionallyAccepted, OfferAccepted, Enrolled];

    /// <summary>Statuses the registrar works with.</summary>
    public static readonly IReadOnlyList<ApplicationStatus> PostDecision =
        [Accepted, ConditionallyAccepted, OfferAccepted, OfferDeclined, OfferExpired, Enrolled];

    public static readonly IReadOnlyList<ApplicationStatus> DefaultWithdrawable =
    [
        Submitted, UnderVerification, ActionRequired, Resubmitted, Verified, AcademicReview, InterviewRequired, InterviewScheduled,
        InterviewCompleted, DepartmentReview, CommitteeReview, Accepted, ConditionallyAccepted, Waitlisted, OfferAccepted,
    ];

    private static readonly ApplicationStatus[] InterviewStatuses = [InterviewRequired, InterviewScheduled, InterviewCompleted];

    public static bool IsTerminal(ApplicationStatus s) => Terminal.Contains(s);

    /// <summary>The transitions allowed under a workflow configuration.</summary>
    public static IReadOnlyList<StatusTransition> Effective(WorkflowSettings settings)
    {
        var edges = DefaultTable.Concat(Extensions).ToList();
        edges.AddRange(LaterReviewStages.Select(s => new StatusTransition(s, ActionRequired, TransitionKind.Correction)));
        edges.AddRange(LaterReviewStages.Select(s => new StatusTransition(UnderVerification, s, TransitionKind.Correction)));
        edges.AddRange(settings.WithdrawableStatuses.Distinct().Where(s => s != Draft && !IsTerminal(s))
            .Select(s => new StatusTransition(s, Withdrawn, TransitionKind.Withdrawal)));

        bool Keep(StatusTransition t, ApplicationStatus s) => t.From != s && t.To != s;
        if (!settings.WaitlistEnabled) edges = edges.Where(t => Keep(t, Waitlisted)).ToList();
        if (!settings.ConditionalAcceptanceEnabled) edges = edges.Where(t => Keep(t, ConditionallyAccepted)).ToList();
        if (settings.InterviewPolicy == InterviewPolicy.Disabled)
            edges = edges.Where(t => InterviewStatuses.All(s => Keep(t, s))).ToList();
        if (settings.InterviewPolicy == InterviewPolicy.Required)
            edges = edges.Where(t => !(t.From == InterviewRequired && t.To == DepartmentReview)).ToList();

        // One entry per pair: a pair listed twice keeps its first (most specific) kind.
        return edges.GroupBy(t => (t.From, t.To)).Select(g => g.First()).ToList();
    }

    public static StatusTransition? Find(WorkflowSettings settings, ApplicationStatus from, ApplicationStatus to) =>
        Effective(settings).FirstOrDefault(t => t.From == from && t.To == to);

    /// <summary>
    /// Checks a transition table: every status it uses can be reached from Draft, and from every reachable
    /// status that is not final, some final status can still be reached (no dead ends).
    /// </summary>
    public static List<string> Problems(IReadOnlyList<StatusTransition> edges)
    {
        var problems = new List<string>();
        var used = edges.SelectMany(t => new[] { t.From, t.To }).Append(Draft).ToHashSet();
        var reachable = new HashSet<ApplicationStatus> { Draft };
        var queue = new Queue<ApplicationStatus>([Draft]);
        while (queue.TryDequeue(out var s))
            foreach (var t in edges.Where(t => t.From == s))
                if (reachable.Add(t.To)) queue.Enqueue(t.To);
        foreach (var s in used.Where(s => !reachable.Contains(s))) problems.Add($"unreachable:{s}");

        var canFinish = Terminal.Where(used.Contains).ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (var t in edges)
                if (!canFinish.Contains(t.From) && canFinish.Contains(t.To)) { canFinish.Add(t.From); changed = true; }
        } while (changed);
        foreach (var s in reachable.Where(s => !canFinish.Contains(s))) problems.Add($"noCompletionPath:{s}");
        if (!Terminal.Any(reachable.Contains)) problems.Add("noFinalStatus");
        return problems;
    }

    /* ---------- values derived from the status (the pre-workflow columns) ---------- */

    /// <summary>The 0–4 stage the applicant portal and older reports show (Application.Stage).</summary>
    public static int LegacyStage(ApplicationStatus s) => s switch
    {
        Draft or Submitted => 0,
        UnderVerification or ActionRequired or Resubmitted or Verified => 1,
        AcademicReview or InterviewRequired or InterviewScheduled or InterviewCompleted or DepartmentReview => 2,
        CommitteeReview or Waitlisted => 3,
        _ => Catalog.FinalStage,
    };

    /// <summary>accepted | rejected | null, as Application.Decision held it before the workflow.</summary>
    public static string? LegacyDecision(ApplicationStatus s) => s switch
    {
        Accepted or ConditionallyAccepted or OfferAccepted or OfferDeclined or OfferExpired or Enrolled => Decision.Accepted,
        Rejected => Decision.Rejected,
        _ => null,
    };

    /// <summary>Groups for dashboards and filters.</summary>
    public static string Group(ApplicationStatus s) => s switch
    {
        Draft => "draft",
        Submitted or UnderVerification or ActionRequired or Resubmitted => "verification",
        Verified or AcademicReview or DepartmentReview => "academic",
        InterviewRequired or InterviewScheduled or InterviewCompleted => "interview",
        CommitteeReview => "committee",
        Accepted or ConditionallyAccepted or Waitlisted or Rejected => "decided",
        OfferAccepted or OfferDeclined or OfferExpired => "offer",
        Enrolled => "enrolled",
        _ => "withdrawn",
    };

    public static readonly IReadOnlyList<string> Groups = ["draft", "verification", "academic", "interview", "committee", "decided", "offer", "enrolled", "withdrawn"];

    public static readonly IReadOnlyDictionary<ApplicationStatus, Label> Labels = new Dictionary<ApplicationStatus, Label>
    {
        [Draft] = new("مسودة", "Draft"),
        [Submitted] = new("تم التقديم", "Submitted"),
        [UnderVerification] = new("قيد التدقيق", "Under verification"),
        [ActionRequired] = new("مطلوب إجراء", "Action required"),
        [Resubmitted] = new("أعيد التقديم", "Resubmitted"),
        [Verified] = new("تم التدقيق", "Verified"),
        [AcademicReview] = new("التقييم الأكاديمي", "Academic review"),
        [InterviewRequired] = new("مطلوب مقابلة", "Interview required"),
        [InterviewScheduled] = new("تم تحديد موعد المقابلة", "Interview scheduled"),
        [InterviewCompleted] = new("اكتملت المقابلة", "Interview completed"),
        [DepartmentReview] = new("مراجعة القسم", "Department review"),
        [CommitteeReview] = new("مراجعة لجنة القبول", "Committee review"),
        [Accepted] = new("مقبول", "Accepted"),
        [ConditionallyAccepted] = new("مقبول بشروط", "Conditionally accepted"),
        [Waitlisted] = new("قائمة الانتظار", "Waitlisted"),
        [Rejected] = new("غير مقبول", "Not accepted"),
        [OfferAccepted] = new("تم قبول العرض", "Offer accepted"),
        [OfferDeclined] = new("تم رفض العرض", "Offer declined"),
        [OfferExpired] = new("انتهت مهلة العرض", "Offer expired"),
        [Withdrawn] = new("منسحب", "Withdrawn"),
        [Enrolled] = new("مسجّل", "Enrolled"),
    };

    public static bool TryParse(string? value, out ApplicationStatus status) =>
        Enum.TryParse(value, ignoreCase: false, out status) && Enum.IsDefined(status);
}

/* ---------- the other workflow records ---------- */

public enum DocumentStatus { Missing, Uploaded, Processing, PendingReview, Approved, Rejected, Expired, Waived }

public enum AssignmentKind { Officer, AcademicReviewer }

public enum CorrectionStatus { Open, Responded, Closed, Cancelled, Expired }

public enum CorrectionItemKind { Field, Document }

public enum Recommendation { RecommendAcceptance, RecommendConditionalAcceptance, RecommendRejection, RecommendInterview, RequestFurtherReview }

public enum ReviewKind { Department }

public enum InterviewStatus { PendingScheduling, Scheduled, Confirmed, Rescheduled, Completed, Cancelled, NoShow }

public enum InterviewMode { InPerson, Online }

public enum DecisionOutcome { Accepted, ConditionallyAccepted, Waitlisted, Rejected }

public enum OfferStatus { Pending, Accepted, Declined, Expired, Withdrawn }

public enum ConditionStatus { Pending, Submitted, UnderReview, Satisfied, Rejected, Expired, Waived }

public enum ConditionKind { Admission, Enrollment }

public enum WaitlistStatus { Active, Promoted, Removed }

public enum CommentKind { InternalNote, ApplicantMessage, CorrectionInstruction, DepartmentComment, CommitteeComment }

public enum EventVisibility { Internal, Applicant }

public enum ActorType { Applicant, Staff, System }

public enum CycleStatus { Planned, Open, Closed, Archived }

public enum NotificationAudience { Applicant, Staff }

public enum NotificationChannel { Email, InApp }

public enum NotificationStatus { Pending, Sent, Failed, Skipped }

public enum InterviewPolicy { Disabled, Optional, Required }

public enum WaitlistRanking { Score, DecisionDate }

public static class WorkflowRules
{
    /// <summary>Outcomes that resolve a condition.</summary>
    public static bool IsResolved(ConditionStatus s) => s is ConditionStatus.Satisfied or ConditionStatus.Waived;

    /// <summary>Documents that may stay on file when an application is verified.</summary>
    public static bool IsAccepted(DocumentStatus s) => s is DocumentStatus.Approved or DocumentStatus.Waived;

    /// <summary>Interviews in these statuses are still to take place.</summary>
    public static bool IsActive(InterviewStatus s) => s is InterviewStatus.Scheduled or InterviewStatus.Confirmed or InterviewStatus.Rescheduled;

    public static ApplicationStatus ToStatus(DecisionOutcome o) => o switch
    {
        DecisionOutcome.Accepted => ApplicationStatus.Accepted,
        DecisionOutcome.ConditionallyAccepted => ApplicationStatus.ConditionallyAccepted,
        DecisionOutcome.Waitlisted => ApplicationStatus.Waitlisted,
        _ => ApplicationStatus.Rejected,
    };
}
