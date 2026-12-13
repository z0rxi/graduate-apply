using System.Text.Json.Nodes;
using Aasu.GraduateApply.Domain;

namespace Aasu.GraduateApply.Tests;

public sealed class DomainTests
{
    [Theory]
    [InlineData("٣٫٥", "3.5")]
    [InlineData("۹۵", "95")]
    [InlineData("3.50", "3.50")]
    public void Digits_turns_arabic_indic_digits_into_ascii(string input, string expected) =>
        Assert.Equal(expected, Text.Digits(input));

    [Theory]
    [InlineData("أحمد", "احمد")]
    [InlineData("إيمان", "ايمان")]
    [InlineData("مُنى", "مني")]
    [InlineData("فاطمة", "فاطمه")]
    [InlineData("محـــمد", "محمد")]
    [InlineData("Sara AL-Ali", "sara al-ali")]
    public void Search_keys_ignore_hamza_diacritics_tatweel_and_case(string input, string expected) =>
        Assert.Equal(expected, Text.SearchKey(input));

    [Theory]
    [InlineData("3.5", 3.5)]
    [InlineData("4", 4.0)]
    [InlineData("3.", 3.0)]
    [InlineData("٣٫٢٥", 3.25)]
    [InlineData("4.01", null)]
    [InlineData("3.555", null)]
    [InlineData("abc", null)]
    public void Gpa_accepts_the_4_point_scale_with_two_decimals(string input, double? expected)
    {
        var d = FormData.From(new JsonObject { ["gpa"] = input });
        Assert.Equal(expected, ApplicationRules.Gpa(d));
    }

    [Theory]
    [InlineData("toefl", "80", true)]
    [InlineData("toefl", "121", false)]
    [InlineData("ielts", "6.5", true)]
    [InlineData("ielts", "6.25", false)]
    public void Language_scores_follow_each_tests_scale(string test, string score, bool valid)
    {
        var d = FormData.From(new JsonObject { ["langTest"] = test, ["langScore"] = score });
        Assert.Equal(valid, ApplicationRules.LanguageScore(d) is not null);
    }

    [Fact]
    public void Form_data_drops_unknown_fields_and_limits_length()
    {
        var d = FormData.From(new JsonObject { ["firstName"] = new string('x', 500), ["role"] = "admin", ["hasGre"] = true });
        Assert.Equal(120, d["firstName"].Length);
        Assert.Equal("", d["role"]);
        Assert.True(d.Flag("hasGre"));
        Assert.Null(d.ToNode()["role"]);
    }
}

/// <summary>The transition table (§4), its configuration (§15) and the role matrix (§2).</summary>
public sealed class WorkflowRulesTests
{
    private static readonly WorkflowSettings Defaults = new();

    [Fact]
    public void The_default_table_reaches_every_status_and_always_has_a_way_to_finish()
    {
        var edges = StatusFlow.Effective(Defaults);
        Assert.Empty(StatusFlow.Problems(edges));
        var used = edges.SelectMany(t => new[] { t.From, t.To }).ToHashSet();
        Assert.All(Enum.GetValues<ApplicationStatus>(), s => Assert.Contains(s, used));
        // A final status is left only by an exceptional, justified move (a decision reconsidered); there is no generic "set status".
        Assert.All(edges.Where(t => StatusFlow.IsTerminal(t.From)), t => Assert.Equal(TransitionKind.Exceptional, t.Kind));
        Assert.DoesNotContain(edges, t => t.From is ApplicationStatus.Enrolled or ApplicationStatus.Withdrawn);
        Assert.Equal(21, Enum.GetValues<ApplicationStatus>().Length);
        Assert.Equal(edges.Count, edges.Select(t => (t.From, t.To)).Distinct().Count());
    }

    [Theory]
    [InlineData(ApplicationStatus.Draft, ApplicationStatus.Submitted, true)]
    [InlineData(ApplicationStatus.Submitted, ApplicationStatus.UnderVerification, true)]
    [InlineData(ApplicationStatus.UnderVerification, ApplicationStatus.ActionRequired, true)]
    [InlineData(ApplicationStatus.ActionRequired, ApplicationStatus.Resubmitted, true)]
    [InlineData(ApplicationStatus.UnderVerification, ApplicationStatus.Verified, true)]
    [InlineData(ApplicationStatus.CommitteeReview, ApplicationStatus.Waitlisted, true)]
    [InlineData(ApplicationStatus.Waitlisted, ApplicationStatus.Accepted, true)]
    [InlineData(ApplicationStatus.Accepted, ApplicationStatus.OfferAccepted, true)]
    [InlineData(ApplicationStatus.OfferAccepted, ApplicationStatus.Enrolled, true)]
    [InlineData(ApplicationStatus.DepartmentReview, ApplicationStatus.ActionRequired, true)]   // a late correction
    [InlineData(ApplicationStatus.Submitted, ApplicationStatus.Accepted, false)]
    [InlineData(ApplicationStatus.Draft, ApplicationStatus.Verified, false)]
    [InlineData(ApplicationStatus.Rejected, ApplicationStatus.Accepted, false)]
    [InlineData(ApplicationStatus.Enrolled, ApplicationStatus.Withdrawn, false)]
    [InlineData(ApplicationStatus.Verified, ApplicationStatus.CommitteeReview, false)]
    public void Only_listed_transitions_are_allowed(ApplicationStatus from, ApplicationStatus to, bool allowed) =>
        Assert.Equal(allowed, StatusFlow.Find(Defaults, from, to) is not null);

    [Fact]
    public void Switching_features_off_removes_their_statuses()
    {
        var noInterview = StatusFlow.Effective(new WorkflowSettings { InterviewPolicy = InterviewPolicy.Disabled });
        Assert.DoesNotContain(noInterview, t => t.To is ApplicationStatus.InterviewRequired or ApplicationStatus.InterviewScheduled);
        Assert.Empty(StatusFlow.Problems(noInterview));

        var required = new WorkflowSettings { InterviewPolicy = InterviewPolicy.Required };
        Assert.Null(StatusFlow.Find(required, ApplicationStatus.InterviewRequired, ApplicationStatus.DepartmentReview));
        Assert.NotNull(StatusFlow.Find(Defaults, ApplicationStatus.InterviewRequired, ApplicationStatus.DepartmentReview));

        var plain = new WorkflowSettings
        {
            WaitlistEnabled = false, ConditionalAcceptanceEnabled = false,
            WithdrawableStatuses = [ApplicationStatus.Submitted, ApplicationStatus.UnderVerification],
        };
        var edges = StatusFlow.Effective(plain);
        Assert.DoesNotContain(edges, t => t.To is ApplicationStatus.Waitlisted or ApplicationStatus.ConditionallyAccepted);
        Assert.Empty(plain.Validate());
        // Withdrawal follows the policy.
        Assert.NotNull(StatusFlow.Find(plain, ApplicationStatus.Submitted, ApplicationStatus.Withdrawn));
        Assert.Null(StatusFlow.Find(plain, ApplicationStatus.CommitteeReview, ApplicationStatus.Withdrawn));
    }

    [Fact]
    public void Settings_are_validated_before_they_can_be_used()
    {
        Assert.Empty(Defaults.Validate());
        var bad = new WorkflowSettings
        {
            DefaultMaxWorkload = 0, OfferExpiryDays = 2, ReminderDaysBefore = 2, MinimumReviewers = 1,
            WithdrawableStatuses = [ApplicationStatus.Enrolled],
        };
        var errors = bad.Validate();
        Assert.Equal("range", errors["defaultMaxWorkload"]);
        Assert.Equal("range", errors["reminderDaysBefore"]);   // a reminder must come before the deadline
        Assert.Equal("invalid", errors["withdrawableStatuses"]);

        var waitlistOff = new WorkflowSettings { WaitlistEnabled = false };
        Assert.Equal("disabledStatus", waitlistOff.Validate()["withdrawableStatuses"]);

        var criteria = new WorkflowSettings();
        criteria.Criteria.Add(new EvaluationCriterion { Key = "academic", NameAr = "x", NameEn = "x", Weight = 10 });
        Assert.Equal("duplicateKey", criteria.Validate()["criteria"]);
        Assert.Equal("required", new WorkflowSettings { Criteria = [] }.Validate()["criteria"]);

        var roundTrip = WorkflowSettings.FromJson(new WorkflowSettings { InterviewPolicy = InterviewPolicy.Required, OfferExpiryDays = 21 }.ToJson());
        Assert.Equal((InterviewPolicy.Required, 21), (roundTrip.InterviewPolicy, roundTrip.OfferExpiryDays));
        Assert.Equal(30, WorkflowSettings.FromJson("""{"interviewPolicy":"Disabled"}""").DefaultMaxWorkload);   // missing values take the defaults
    }

    [Fact]
    public void System_administrators_run_the_system_but_make_no_admission_decisions()
    {
        var admin = Permissions.For([Roles.SystemAdministrator]).ToHashSet();
        Assert.Contains(Permissions.WorkflowsManage, admin);
        Assert.Contains(Permissions.UsersManage, admin);
        foreach (var p in new[] { Permissions.DecisionsMake, Permissions.ViewAll, Permissions.DocumentsView, Permissions.ViewCivilId, Permissions.Enroll, Permissions.EvaluationsSubmit })
            Assert.DoesNotContain(p, admin);

        Assert.Contains(Permissions.DecisionsMake, Permissions.For([Roles.AdmissionsCommittee]));
        Assert.DoesNotContain(Permissions.DecisionsMake, Permissions.For([Roles.AdmissionSupervisor]));
        Assert.DoesNotContain(Permissions.Assign, Permissions.For([Roles.AdmissionOfficer]));
        Assert.DoesNotContain(Permissions.ViewCivilId, Permissions.For([Roles.AcademicReviewer, Roles.DepartmentHead, Roles.Interviewer]));
        // Permissions add up across roles.
        var both = Permissions.For([Roles.AdmissionOfficer, Roles.Registrar]).ToHashSet();
        Assert.Contains(Permissions.Verify, both);
        Assert.Contains(Permissions.Enroll, both);
    }

    [Theory]
    [InlineData(ApplicationStatus.Submitted, 0, null)]
    [InlineData(ApplicationStatus.ActionRequired, 1, null)]
    [InlineData(ApplicationStatus.InterviewScheduled, 2, null)]
    [InlineData(ApplicationStatus.Waitlisted, 3, null)]
    [InlineData(ApplicationStatus.ConditionallyAccepted, 4, "accepted")]
    [InlineData(ApplicationStatus.Rejected, 4, "rejected")]
    public void The_portal_columns_follow_the_status(ApplicationStatus status, int stage, string? decision)
    {
        Assert.Equal(stage, StatusFlow.LegacyStage(status));
        Assert.Equal(decision, StatusFlow.LegacyDecision(status));
    }
}
