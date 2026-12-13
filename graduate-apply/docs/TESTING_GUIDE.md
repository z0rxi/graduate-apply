# Testing guide

## Running the tests

You need the .NET 10 SDK.

```bash
cd graduate-apply
dotnet test
```

The suite has **99 test cases**: 58 facts, plus 6 theories with 41 data rows. It takes about 30 seconds. To run part of it:

```bash
dotnet test --filter "FullyQualifiedName~WorkflowTests"
dotnet test --filter "FullyQualifiedName~Conditional_acceptance"
```

## How the tests run

`tests/Aasu.GraduateApply.Tests/TestApp.cs` starts the whole application in memory (`WebApplicationFactory`), once per test class.

| Part | In the tests |
|---|---|
| Environment | `Testing` |
| Database | Its own SQLite file in a temporary folder, created through the real migrations and deleted afterwards. Your development database is never touched. |
| Clock | `TestClock`, starting at 2026-12-13 09:00 UTC. Tests move it forward to reach deadlines, reminders and expiries. |
| Email | `CapturingEmail` keeps emails in memory, so **nothing is sent**. Setting `Fail = true` makes it throw, to test delivery failures. |
| Background jobs | Off. Tests run the scheduled jobs and email delivery directly (`RunJobsAsync`, `DispatchAsync`), so the timing is predictable. |
| Demo data | None. Each test creates the applicants and staff it needs. |
| Rate limits | Raised so that the tests are not throttled |

`WorkflowHelpers.cs` holds the shared steps:

- `NewStaffAsync(role, department, program)` creates a staff member with a role, optionally limited.
- `TeamAsync()` gives one staff member per role.
- `SubmittedAsync()` gives a complete, submitted application.
- `VerifyAsync`, `ApproveAllDocumentsAsync` and `ToCommitteeAsync` take an application through the early stages.
- `Evaluation(...)` builds an evaluation.
- `NotificationsAsync` counts queued notifications.
- `DbAsync` reads the database directly to check what was stored.

## What is covered

The tests go through the HTTP API, as the portals do, and check both the answers and what was stored.

### Workflow (`WorkflowTests`, 15 tests)

| Test | What it proves |
|---|---|
| `Submission_locks_routes_assigns_and_notifies` | Submission locks the form, numbers the application, pins the workflow version, routes it to its department, assigns an officer and queues notifications |
| `Duplicate_submissions_are_refused_and_retries_are_safe` | A second submission is refused; the same `Idempotency-Key` returns the first answer |
| `Documents_are_approved_or_rejected_and_verification_waits_for_them` | Document reviews; verification is blocked until every document is approved or waived |
| `Corrections_unlock_only_the_requested_items_and_keep_every_version` | Only the requested fields and documents can change; every document version is kept |
| `A_correction_asked_later_returns_the_application_to_its_stage` | A correction requested in a later stage returns there after verification |
| `Reviewers_evaluate_independently_and_scores_never_decide` | Blind review; the review completes when all reviewers submit; scores never change the status |
| `Interviews_are_optional_scheduled_confirmed_rescheduled_and_evaluated` | The whole interview cycle, including a cancellation and rescheduling |
| `Accepted_applicant_accepts_the_offer_and_is_enrolled_once` | Offer acceptance; enrollment happens once only |
| `Conditional_acceptance_becomes_final_when_the_conditions_are_met` | Evidence, verification, automatic Accepted, then OfferAccepted |
| `Waitlist_never_overbooks_and_promotion_stays_a_human_decision` | Seat limits under competing decisions; promotion needs the committee; skipping the queue needs a reason |
| `Withdrawal_follows_the_policy_and_closes_open_work` | The withdrawal policy; offers, interviews, the waitlist and corrections are closed |
| `Unauthorized_and_invalid_transitions_are_refused` | Wrong role, wrong status, and moves outside the table; returns need a reason |
| `Applicants_only_see_their_own_application_and_never_internal_notes` | Another applicant's application gives 404. Every applicant response is searched for internal notes, justifications, reviewer comments and staff names. |
| `Concurrent_and_repeated_changes_are_detected` | `If-Match` returns `staleVersion`; parallel requests do not both succeed; key reuse is refused |
| `History_is_complete_consistent_and_append_only` | Every change is recorded and the history only grows; the applicant timeline hides internal rows |

### Assignment (`AssignmentTests`, 5 tests)

| Test | What it proves |
|---|---|
| `Automatic_assignment_goes_to_the_lightest_workload_and_breaks_ties_fairly` | Lowest workload first, then whoever was assigned least recently |
| `Unavailable_and_full_officers_are_skipped_unless_a_supervisor_overrides` | Availability and maximum workload; an override needs a reason |
| `Without_an_eligible_officer_the_application_waits_and_supervisors_are_told` | The unassigned queue and the supervisor alert |
| `Staff_never_handle_their_own_application_or_a_declared_conflict` | A matching Civil ID or email, or a declared conflict, blocks visibility, assignment and action |
| `A_conflicted_staff_member_cannot_sit_on_the_interview_panel` | Conflicts also apply to interview panels |

### Scheduled jobs and notifications (`WorkflowJobTests`, 5 tests)

| Test | What it proves |
|---|---|
| `An_unanswered_offer_is_reminded_once_then_expires` | One reminder; then expiry frees the seat |
| `An_unanswered_correction_request_is_reminded_then_expires_and_a_person_decides` | The correction request expires and the application is not moved automatically |
| `Condition_deadlines_remind_expire_and_hold_enrollment_until_the_committee_acts` | Condition reminders and expiry; enrollment stays blocked |
| `Overdue_work_alerts_the_holder_and_the_supervisors_once` | One overdue alert per stage |
| `A_failed_email_never_undoes_the_change_and_is_retried` | With the email sender failing, the transition stays saved and the email is retried |

### Configuration and dashboards (`ConfigurationTests`, 4 tests)

| Test | What it proves |
|---|---|
| `Changing_the_workflow_makes_a_new_version_and_submitted_applications_keep_theirs` | Versioning and migration of applications |
| `A_program_can_have_its_own_workflow_that_requires_an_interview` | Per-program configuration |
| `Closed_programs_and_cycles_take_no_submissions` | Cycles and intakes |
| `Dashboards_and_civil_id_search_follow_each_role` | Statistics and lists are scoped by role; Civil ID search only for those allowed |

### Domain rules (`DomainTests`)

- **Workflow:** the default table reaches every status and always has a way to finish; only listed transitions are allowed; switching a feature off removes its statuses; settings are validated; system administrators have no admission permissions; the old Stage and Decision columns follow the status.
- **Existing form rules:** digits, search keys, GPA and language-test scales, and form data limits.

### Upgrade (`UpgradeTests`)

`A_database_from_before_the_workflow_is_upgraded_in_place_without_losing_anything` builds a database the way the old version did (`EnsureCreated`, no migrations history). It fills it with applicants, a draft, applications at different stages, an acceptance, a rejection, documents, history and legacy staff accounts. Then it starts the new version on it and checks:

- every row is still there, and the old Stage and Decision columns keep their values;
- statuses, documents, history visibility, decisions, offers and role grants were mapped as described in [DATABASE_CHANGES.md](DATABASE_CHANGES.md);
- Civil IDs left the search text;
- applicants and staff sign in as before, and a new submission continues the cycle's numbering;
- running the upgrade again changes nothing.

This test found the cycle-1 foreign-key ordering problem described there.

### Existing behaviour (`ApplicantTests`, `AdminTests`)

These are the tests from before the workflow, kept and updated where the behaviour intentionally changed. For example, the old stage and decision endpoints now return 410. They cover sign-up, email codes, sign-in and lockout, drafts, uploads, the submission rules, the deadline, security headers, the CSRF header, staff lists, sorting and filters, document downloads, the Excel export and staff accounts.

## Trying the workflow by hand

1. Give the demo staff accounts a password. This works only in Development:

   ```bash
   cd src/Aasu.GraduateApply
   dotnet user-secrets init        # once
   dotnet user-secrets set "Seed:DemoStaffPassword" "Demo-Staff-2027"
   ```

2. To start with fresh demo data, stop the server and move `App_Data` aside. **Keep a copy if you need the data in it.**
3. Run `dotnet run --launch-profile http` and open http://localhost:5080/admin.html.
4. Walk one application through, signing in as each role in turn:
   1. `supervisor` assigns it to `officer1`, if it is not assigned already.
   2. `officer1` starts verification, approves the documents and verifies.
   3. `depthead` assigns `reviewer1` and `reviewer2`.
   4. `reviewer1` and `reviewer2` each submit an evaluation.
   5. `depthead` records a recommendation and forwards the application to the committee.
   6. `committee` decides, for example a conditional acceptance with one condition.
   7. The applicant sends evidence and accepts the offer on Track Order. Sign up a new applicant to do this, or use one of yours.
   8. `committee` or `registrar` approves the condition, then `registrar` enrolls.
5. **Corrections:** as `officer1`, request a document and a field from an application under verification. As the applicant, upload, correct and resubmit on Track Order.
6. **Scheduled jobs:** sign in as `admin` and call `POST /api/admin/jobs/run` to run them now, instead of waiting for the one-minute cycle.

**Emails** are written to the server log in Development (`Email:Mode=Log`), including the notification emails.

## Browser check done for this change

Before handing over, the two portals were driven in headless Firefox against a scratch copy of the application. The scratch database was separate; the development database was not used. The checks:

- **Staff flow.** One application went through the full path, every step through the real dialogs:
  - assignment and verification;
  - two independent evaluations;
  - department recommendation;
  - conditional acceptance;
  - evidence and offer acceptance by the applicant;
  - condition approval and enrollment.
- **Corrections flow.** Resubmitting early was refused with the missing item named. The applicant then uploaded a replacement, corrected the GPA and resubmitted.
- **Staff accounts.** Several roles per person; the Civil ID check; saving grants.
- **Languages.** Both the Arabic (right-to-left) and English pages were used.

There were no JavaScript errors. The problems found (labels, a missing event name, duplicate approve buttons, text direction in Arabic) were fixed before the final test run.
