# Roles and permissions

## How access works

- **Staff hold roles; endpoints check permissions.** Every endpoint and every workflow action checks a permission, never a role name. `Permissions.ByRole` in `src/Aasu.GraduateApply/Domain/Access.cs` is the single place that says which role grants which permission.
- **A person can hold several roles.** Their permissions are the union of what each role grants. For example, a professor can be both an Academic Reviewer and an Interviewer.
- **A role can be limited to a department or a program.** Each grant (a row in `RoleGrants`) has an optional `Department` and `Program`. A permission applies to an application only when one of the grants giving it covers that application's department and program. A grant with neither applies everywhere.
- **Several checks apply on top of permissions:**
  - **Assignment.** Officers, reviewers and interviewers (`applications.view.assigned`) see only applications they are assigned to now or were assigned to before, or whose interview panel they sit on. Some actions also require being the assigned person, such as verifying (the assigned officer) or evaluating (an assigned reviewer).
  - **Conflicts of interest.** See below.
  - **Status.** Each action is possible only in certain statuses.
- **All of this is enforced on the server.** The `available-actions` endpoint and the staff portal's buttons are a convenience. Each endpoint checks the caller again with the same rules (`WorkflowService.StaffCheck`), whatever the client shows.
- **An application someone may not see is reported as 404**, not 403, so its existence is not revealed.

## Roles

| Role (stored value) | Arabic | What the role is for |
|---|---|---|
| Applicant (not a staff role) | مقدم الطلب | Own application only: submit, correct, respond to an offer, withdraw, send messages |
| `AdmissionOfficer` | موظف القبول | Verifies the applications assigned to them: reviews documents, requests corrections, verifies, and checks condition evidence |
| `AdmissionSupervisor` | مشرف القبول | Sees all applications. Assigns and reassigns officers, steps in for an officer (override), schedules interviews, manages conditions, sees dashboards, workloads and audit history |
| `AcademicReviewer` | مقيّم أكاديمي | Evaluates the applications assigned to them, independently of other reviewers |
| `DepartmentHead` | رئيس القسم | Sees the department's applications. Assigns reviewers, records the department's recommendation, schedules interviews, forwards to the committee |
| `Interviewer` | محاوِر | Sees the applications whose interview panel they sit on. Records attendance and submits interview evaluations |
| `AdmissionsCommittee` | لجنة القبول | Makes admission decisions, manages the waitlist and conditions |
| `Registrar` | المسجّل | Sees applications with a decision. Verifies condition evidence and enrolls accepted applicants |
| `SystemAdministrator` | مسؤول النظام | Manages staff accounts, cycles, workflow configurations, notification templates and settings. Reads the audit log |

**System administrators do not make admission decisions.** The SystemAdministrator role has no permission to view applications, review documents, evaluate, decide, waitlist or enroll. An administrator who also takes part in admissions must be given that role as well, for example Admission Supervisor. A test checks this (`System_administrators_run_the_system_but_make_no_admission_decisions`).

## Permission matrix

✔ = the role grants the permission.

| Permission | Officer | Supervisor | Reviewer | Dept. head | Interviewer | Committee | Registrar | Sys. admin |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `applications.view.assigned` | ✔ | | ✔ | | ✔ | | | |
| `applications.view.all` | | ✔ | | | | ✔ | | |
| `applications.view.department` | | | | ✔ | | | | |
| `applications.view.decided` | | | | | | | ✔ | |
| `applicants.civilId.view` | ✔ | ✔ | | | | | ✔ | |
| `applications.export` | ✔ | ✔ | | | | ✔ | ✔ | |
| `documents.view` | ✔ | ✔ | ✔ | ✔ | | ✔ | ✔ | |
| `documents.review` | ✔ | ✔ | | | | | | |
| `applications.verify` | ✔ | ✔ | | | | | | |
| `applications.assign` | | ✔ | | | | | | |
| `applications.override` | | ✔ | | | | | | |
| `comments.internal` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | |
| `comments.department` | | ✔ | ✔ | ✔ | | ✔ | | |
| `comments.committee` | | ✔ | | | | ✔ | | |
| `messages.applicant` | ✔ | ✔ | | | | ✔ | ✔ | |
| `evaluations.submit` | | | ✔ | | | | | |
| `evaluations.view.all` | | ✔ | | ✔ | | ✔ | | |
| `reviewers.assign` | | | | ✔ | | | | |
| `department.recommend` | | | | ✔ | | | | |
| `interviews.schedule` | | ✔ | | ✔ | | | | |
| `interviews.conduct` | | | | | ✔ | | | |
| `decisions.make` | | | | | | ✔ | | |
| `waitlist.manage` | | | | | | ✔ | | |
| `conditions.manage` | | ✔ | | | | ✔ | | |
| `conditions.verify` | ✔ | ✔ | | | | | ✔ | |
| `enrollment.manage` | | | | | | | ✔ | |
| `dashboard.view` | | ✔ | | ✔ | | ✔ | | ✔ |
| `workload.view` | | ✔ | | ✔ | | | | ✔ |
| `audit.view` | | ✔ | | | | | | ✔ |
| `admin.users` | | | | | | | | ✔ |
| `admin.cycles` | | | | | | | | ✔ |
| `admin.workflows` | | | | | | | | ✔ |
| `admin.settings` | | | | | | | | ✔ |

**Dashboards count only what the person may see.** Statistics, lists, search and exports all start from the same visibility query (`AccessService.Visible`). A system administrator with no admissions role therefore sees the dashboard with zero applications.

## Who may take each action

| Action | Endpoint | Who | Also required |
|---|---|---|---|
| Assign an officer | `POST /api/applications/{id}/assign` | `applications.assign` | No officer yet. Officer eligible, or `override: true` with a reason. |
| Reassign | `POST .../reassign` | `applications.assign` | An officer is assigned |
| Start verification | `POST .../start-verification` | `applications.verify`, as the assigned officer or with `applications.override` | Submitted or Resubmitted |
| Review a document | `POST /api/documents/{id}/approve\|reject\|waive` | `documents.review`, as the assigned officer or with `applications.override` | UnderVerification |
| Request corrections | `POST .../request-corrections` | As for start verification | UnderVerification or a later review stage |
| Verify | `POST .../verify` | As for start verification | Documents approved or waived |
| Assign reviewers | `POST .../assign-reviewers` | `reviewers.assign` | Verified, AcademicReview or DepartmentReview |
| Submit an evaluation | `POST .../evaluations` | `evaluations.submit` | Assigned as reviewer, not yet submitted, AcademicReview |
| Complete academic review | `POST .../complete-academic-review` | `reviewers.assign` | All reviews in |
| Department recommendation | `POST .../department-recommendation` | `department.recommend` | AcademicReview or DepartmentReview |
| Forward to committee | `POST .../forward-to-committee` | `department.recommend` | A recommendation (if required). A completed interview (if required). |
| Schedule an interview | `POST .../interviews` | `interviews.schedule` | InterviewRequired |
| Change, reschedule or cancel an interview | `PATCH /api/interviews/{id}`, `POST .../reschedule\|cancel` | `interviews.schedule` | |
| Record attendance | `POST /api/interviews/{id}/attendance` | On the panel with `interviews.conduct`, or `interviews.schedule` | After the start time |
| Interview evaluation | `POST /api/interviews/{id}/evaluation` | On the panel with `interviews.conduct` | After the start time, once per person |
| Decide | `POST .../decision` | `decisions.make` | CommitteeReview, or Waitlisted (to reject) |
| Promote from the waitlist | `POST .../promote` | `decisions.make` and `waitlist.manage` | A free seat |
| Change waitlist rank | `POST .../waitlist-rank` | `waitlist.manage` | Waitlisted |
| Add a condition | `POST .../conditions` | `conditions.manage` | Accepted, ConditionallyAccepted or OfferAccepted |
| Verify condition evidence | `POST /api/conditions/{id}/verify` | `conditions.verify` (the named verifier, if one was set), or `conditions.manage` | |
| Waive a condition | `POST /api/conditions/{id}/waive` | `conditions.manage` | |
| Enroll | `POST .../enroll` | `enrollment.manage` | OfferAccepted, with no mandatory condition unresolved |
| Return or exceptional move | `POST .../return` | Depends on the edge (see [WORKFLOW.md](WORKFLOW.md#returns-and-exceptional-moves)) | A reason |
| Add a comment | `POST .../comments` | The permission for that comment kind | |
| Eligible staff list | `GET .../eligible-staff?role=` | The person who makes that choice: `applications.assign` (officers), `reviewers.assign` (reviewers), `interviews.schedule` (interviewers) | |
| Audit history | `GET .../audit-history` | `audit.view` or `applications.view.all` | Must be able to open the application |

**Applicant actions** need the applicant's own sign-in and their own application. Another applicant's application gives 404.

## Comments

| Comment kind | Written with | Read by |
|---|---|---|
| `InternalNote` | `comments.internal` | Staff who can open the application |
| `DepartmentComment` | `comments.department` | Holders of `comments.department` |
| `CommitteeComment` | `comments.committee` | Holders of `comments.committee` |
| `ApplicantMessage` | `messages.applicant` (staff), or the applicant | The applicant and staff |
| `CorrectionInstruction` | Only as part of a correction request | The applicant and staff |

No applicant endpoint returns internal, department or committee comments, internal justifications, reviewer comments, scores or staff names, at any level of nesting.

## Civil IDs

- **Who sees them.** Only holders of `applicants.civilId.view` (officer, supervisor and registrar) see an applicant's Civil ID in lists, details and the Excel export.
- **Searching by Civil ID.** A full 12-digit Civil ID in the search box matches only for these roles. For everyone else, Civil IDs are not searchable.
- **The search index.** The upgrade removed Civil IDs from the stored search text (`SearchText`), so a partial Civil ID cannot be found through a name search either.

## Conflicts of interest

A staff member cannot see, be assigned to, or act on an application when:

- their Civil ID matches the applicant's, which covers **an employee's own application**;
- their email address matches the applicant's;
- a conflict was recorded for them and this applicant.

To record a conflict, a holder of `admin.users` or `applications.override` uses `POST /api/admin/conflicts` with the staff member and either the application reference or the applicant id, plus a reason. Remove it with `DELETE /api/admin/conflicts/{id}`. Both are written to the audit log.

## Managing staff accounts

Staff accounts are managed at `/api/admin/staff`. This requires the SystemAdministrator role; it is the same `StaffAdmin` policy the portal used before.

- **Grants.** Accounts carry `grants: [{ role, department, program }]`. Each role can be limited to a department or a program.
- **Account details.** Also stored are the email address and Civil ID (for conflict checks), the maximum workload (empty or 0 means the workflow default) and availability.
- **The old `role` field** (`Admin` or `Reviewer`) is still accepted. `Admin` becomes SystemAdministrator + AdmissionSupervisor, and `Reviewer` becomes AdmissionOfficer. Responses still include `role`, derived from the grants.
- **Your own account.** Administrators cannot remove their own unrestricted SystemAdministrator grant or deactivate themselves, so the system always keeps an administrator.
- **Sessions end at once** when someone's grants change, their password is reset, or they are deactivated.
- **Availability.** A staff member can set their own availability with `PUT /api/admin/staff/{id}/availability`. Supervisors (`applications.assign`) and administrators can set anyone's.

## Upgraded accounts

When the database is upgraded, existing accounts are given roles from their old role:

| Old role | New roles |
|---|---|
| `Admin` | SystemAdministrator + AdmissionSupervisor |
| `Reviewer` | AdmissionOfficer |

Review these after the upgrade and assign department heads, reviewers, interviewers, the committee and the registrar.

## Development accounts

In Development:

- **Administrator.** The bootstrap account `admin` / `Aasu-Admin-2027` has SystemAdministrator + AdmissionSupervisor.
- **One account per workflow role.** Setting `Seed:DemoStaffPassword` (with `dotnet user-secrets` or an environment variable) creates `officer1`, `officer2`, `supervisor`, `reviewer1`, `reviewer2`, `depthead`, `interviewer`, `committee` and `registrar`, all with that password.
- The demo accounts are never created outside Development and Testing. The bootstrap administrator is created in any environment when the database has no staff; without `Staff:BootstrapAdmin:Password`, a random password is written to the log once.
