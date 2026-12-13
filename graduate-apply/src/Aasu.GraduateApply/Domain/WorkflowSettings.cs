using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Aasu.GraduateApply.Domain;

/// <summary>
/// The configurable part of the workflow, stored as JSON in a workflow version. A submitted application keeps
/// the version it was submitted under, so later changes do not alter its rules unless it is migrated on purpose.
/// </summary>
public sealed partial class WorkflowSettings
{
    public bool AutoAssignment { get; set; } = true;
    public int DefaultMaxWorkload { get; set; } = 30;
    public int MinimumReviewers { get; set; } = 1;
    public InterviewPolicy InterviewPolicy { get; set; } = InterviewPolicy.Optional;
    public bool RequireDepartmentRecommendation { get; set; } = true;
    public bool RequireDocumentApproval { get; set; } = true;
    public int CorrectionDeadlineDays { get; set; } = 7;
    public int OfferExpiryDays { get; set; } = 14;
    public int ReviewDeadlineDays { get; set; } = 7;
    public int ReminderDaysBefore { get; set; } = 2;
    public bool EnforceCapacity { get; set; } = true;
    public bool WaitlistEnabled { get; set; } = true;
    public WaitlistRanking WaitlistRanking { get; set; } = WaitlistRanking.Score;
    public bool ConditionalAcceptanceEnabled { get; set; } = true;
    public bool AllowOfferAcceptanceWithPendingConditions { get; set; } = true;
    public bool ReviewersSeeOthersAfterSubmit { get; set; } = true;
    public List<ApplicationStatus> WithdrawableStatuses { get; set; } = [.. StatusFlow.DefaultWithdrawable];
    public List<EvaluationCriterion> Criteria { get; set; } =
    [
        new() { Key = "academic", NameAr = "التحصيل الأكاديمي", NameEn = "Academic record", Weight = 40, MaxScore = 10 },
        new() { Key = "preparation", NameAr = "الإعداد للتخصص", NameEn = "Subject preparation", Weight = 35, MaxScore = 10 },
        new() { Key = "potential", NameAr = "القدرة البحثية والمهنية", NameEn = "Research and professional potential", Weight = 25, MaxScore = 10 },
    ];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static WorkflowSettings FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<WorkflowSettings>(json, Json) ?? new();

    /// <summary>Field → error code, empty when the settings can be used. Includes the transition-table checks.</summary>
    public Dictionary<string, string> Validate()
    {
        var e = new Dictionary<string, string>();
        if (DefaultMaxWorkload is < 1 or > 500) e["defaultMaxWorkload"] = "range";
        if (MinimumReviewers is < 0 or > 10) e["minimumReviewers"] = "range";
        if (CorrectionDeadlineDays is < 1 or > 90) e["correctionDeadlineDays"] = "range";
        if (OfferExpiryDays is < 1 or > 120) e["offerExpiryDays"] = "range";
        if (ReviewDeadlineDays is < 1 or > 90) e["reviewDeadlineDays"] = "range";
        if (ReminderDaysBefore < 0 || ReminderDaysBefore >= Math.Min(CorrectionDeadlineDays, OfferExpiryDays)) e["reminderDaysBefore"] = "range";
        if (!Enum.IsDefined(InterviewPolicy)) e["interviewPolicy"] = "invalid";
        if (!Enum.IsDefined(WaitlistRanking)) e["waitlistRanking"] = "invalid";
        if (WithdrawableStatuses.Any(s => !Enum.IsDefined(s) || s == ApplicationStatus.Draft || StatusFlow.IsTerminal(s)))
            e["withdrawableStatuses"] = "invalid";
        else if (!WaitlistEnabled && WithdrawableStatuses.Contains(ApplicationStatus.Waitlisted)
            || !ConditionalAcceptanceEnabled && WithdrawableStatuses.Contains(ApplicationStatus.ConditionallyAccepted))
            e["withdrawableStatuses"] = "disabledStatus";

        if (MinimumReviewers > 0 && Criteria.Count == 0) e["criteria"] = "required";
        else if (Criteria.Count > 20) e["criteria"] = "tooMany";
        else if (Criteria.Select(c => c.Key).Distinct().Count() != Criteria.Count) e["criteria"] = "duplicateKey";
        else if (Criteria.Any(c => !KeyRe().IsMatch(c.Key ?? "") || string.IsNullOrWhiteSpace(c.NameAr) || string.IsNullOrWhiteSpace(c.NameEn)
                     || c.NameAr.Length > 120 || c.NameEn.Length > 120 || c.Weight is <= 0 or > 100 || c.MaxScore is < 1 or > 100))
            e["criteria"] = "invalid";

        if (e.Count == 0 && StatusFlow.Problems(StatusFlow.Effective(this)) is { Count: > 0 } problems)
            e["transitions"] = string.Join(',', problems);
        return e;
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_-]{0,39}$")] private static partial Regex KeyRe();
}

public sealed class EvaluationCriterion
{
    public string Key { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public double Weight { get; set; }
    public double MaxScore { get; set; } = 10;
}
