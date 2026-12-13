# Workflow API guide

This guide covers the API added for the admissions workflow. The applicant API that was already there (`/api/auth`, `/api/me`, `/api/application`) and the staff portal's API (`/api/admin/...`) work as before, except where this guide says otherwise.

Who may call what is listed in [ROLES_AND_PERMISSIONS.md](ROLES_AND_PERMISSIONS.md). What each action does to an application is in [WORKFLOW.md](WORKFLOW.md).

## Conventions

### Sign-in

- **Sign-in is unchanged.** There are two HttpOnly cookies: one for applicants (`/api/auth/signin`) and one for staff (`/api/admin/auth/signin`).
- **Every call that changes data must send `X-Requested-With: fetch`.** This protects against cross-site request forgery; without the header the call is refused.
- **No sign-in gives 401. A permission the caller lacks gives 403 `forbidden`.** An application the caller may not see gives 404 `notFound`, so its existence is not revealed.

### Concurrency: `If-Match`

- Every application has a `version` that goes up with each change. It is in every workflow answer.
- Send the version you last saw as `If-Match: "7"`; `W/"7"` and `7` are also accepted.
- If the application has changed since, the request is refused with **409 `staleVersion`**, with `details.currentVersion`. Reload and ask the user again.
- Without `If-Match`, a change still cannot overwrite another change made at the same moment. The loser gets 409 `concurrencyConflict`.

### Repeated requests: `Idempotency-Key`

Every workflow command (each POST, PUT or PATCH below except file uploads) accepts an `Idempotency-Key` header. Use a new random key, 8–100 visible ASCII characters, for each action the user takes. Send the same key again when retrying that action.

| Situation | Answer |
|---|---|
| First request with the key | Runs normally. A successful answer is stored for 2 days. |
| Same key, same request, after it succeeded | The stored answer, without running again. A double-click or a network retry cannot decide, enroll or submit twice. |
| Same key while the first is still running | 409 `requestInProgress` |
| Same key, different request body | 422 `idempotencyKeyReused` |
| The first request was refused (any status other than 2xx) | The key is released, so the same request can be tried again once the problem is fixed |

The key is scoped to the caller and the endpoint.

### Errors

Errors always come in one of three shapes:

```json
{ "error": "documentsNotApproved" }
```

```json
{ "error": "validation", "errors": { "reason": "required", "conditions[0].title": "required" } }
```

```json
{ "error": "invalidTransition", "details": { "from": "Submitted", "to": "Verified" } }
```

They never contain personal data or internal details.

| Status | Codes |
|---|---|
| 400 | `validation` (with `errors`), `incomplete` (with `details.step` and `details.errors`, as the form shows them), `deadlinePassed`, `cycleNotOpen`, `programClosed`, `correctionIncomplete`, `fileMissing`, `badIfMatch`, `badIdempotencyKey`, and file errors from the existing upload checks |
| 401 | `unauthorized` |
| 403 | `forbidden`, `conflictOfInterest` |
| 404 | `notFound`, `unknownDocument` |
| 409 | `invalidTransition`, `invalidStatus`, `staleVersion`, `concurrencyConflict`, `requestInProgress`, `submitted`, `duplicateApplication`, `alreadyAssigned`, `notAssigned`, `documentsNotApproved`, `evaluationsPending`, `recommendationRequired`, `interviewRequired`, `interviewNotStarted`, `interviewAlreadyScheduled`, `interviewerConflict`, `interviewsDisabled`, `noSeats`, `usePromote`, `outcomeNotAvailable`, `notWaitlisted`, `conditionsPending`, `correctionExpired`, `offerExpired`, `fieldsLocked`, `documentLocked`, `alreadyEnrolled`, `studentIdTaken`, `noReturnAvailable`, `notCurrentVersion` |
| 410 | `replacedByWorkflow` (the old stage and decision endpoints) |
| 422 | `idempotencyKeyReused` |

Field error codes include `required`, `invalid`, `past`, `range`, `tooMany`, `notAllowed`, `enrollmentOnly`, `duplicateKey`, `disabledStatus`, and `unknown` (an evaluation criterion that is not configured).

### What a command returns

- **Applicant commands** return the applicant's status (`ApplicantStatusDto`, shown below).
- **Staff commands on an application** return `{ "applicationId": 26, "status": "Verified", "version": 14 }`.
- **Staff commands that create or change a record** (a document review, an evaluation, an interview, a condition) also return the record's id: `{ "id": 9, "applicationId": 26, "status": "AcademicReview", "version": 17 }`.

### Available actions

```
GET /api/applications/{id}/available-actions[?as=applicant]
```

Staff and applicants both use this. A staff member signed in to both portals gets the staff view unless they add `?as=applicant`.

```json
{
  "applicationId": 26,
  "currentStatus": "UnderVerification",
  "version": 9,
  "availableActions": [
    { "action": "requestCorrections", "method": "POST", "href": "/api/applications/26/request-corrections" },
    { "action": "comment", "method": "POST", "href": "/api/applications/26/comments",
      "options": ["InternalNote", "ApplicantMessage"] },
    { "action": "approveDocument", "method": "POST", "href": "/api/documents/131/approve", "targetId": 131 }
  ],
  "blockedActions": [ { "action": "verify", "reason": "documentsNotApproved" } ]
}
```

- **`availableActions`** lists what the caller can do now. `options` lists the allowed values for `decide` (outcomes), `return` (target statuses), `comment` (kinds) and `departmentRecommendation`. `targetId` is the document, interview or condition the action applies to.
- **`blockedActions`** lists actions the caller's role allows here but which have to wait for something. Reasons: `documentsNotApproved`, `evaluationsPending`, `recommendationRequired`, `interviewRequired`, `noSeats`, `conditionsPending`, `noReturnAvailable`, `interviewNotStarted`, `correctionExpired` and `offerExpired`.
- **The list is a convenience.** Each endpoint checks the same rules again.

## Applicant endpoints

These need the applicant's sign-in, and only work on the applicant's own application.

### Reading

| Method and path | Returns |
|---|---|
| `GET /api/applications/{id}/status` | Status, labels, version, decision, offer, open conditions, the open correction request, the next interview, available actions |
| `GET /api/applications/{id}/timeline` | Applicant-visible history: `at`, `action`, `by` (`applicant`, `admissions` or `system`), `fromStatus`, `toStatus`, `note` |
| `GET /api/applications/{id}/corrections` | Correction requests and their items |
| `GET /api/applications/{id}/interviews` | Interviews: time, mode, location or link, confirmation |
| `GET /api/applications/{id}/offer` | The current offer, or `null` |
| `GET /api/applications/{id}/conditions` | Conditions, their status and the feedback given to the applicant |
| `GET /api/applications/{id}/messages` | Messages between the applicant and admissions (never internal comments) |
| `GET /api/applications/{id}/documents` | Every version of every document, with its review status and any reason given |
| `GET /api/notifications` | In-app notifications |

Example `GET /api/applications/26/status`:

```json
{
  "applicationId": 26,
  "reference": "AASU-PG-2027-0026",
  "status": "ConditionallyAccepted",
  "group": "decided",
  "labelAr": "مقبول بشروط",
  "labelEn": "Conditionally accepted",
  "submittedAt": "2026-12-01T08:12:40Z",
  "statusChangedAt": "2026-12-13T10:02:11Z",
  "version": 31,
  "decision": { "outcome": "ConditionallyAccepted", "decidedAt": "2026-12-13T10:02:11Z", "message": "Congratulations…" },
  "offer": { "id": 4, "status": "Pending", "isConditional": true, "issuedAt": "2026-12-13T10:02:11Z",
             "expiresAt": "2026-12-27T10:02:11Z", "respondedAt": null },
  "openConditions": 1,
  "correction": null,
  "nextInterview": null,
  "availableActions": [
    { "action": "acceptOffer", "method": "POST", "href": "/api/applications/26/offer/accept" },
    { "action": "declineOffer", "method": "POST", "href": "/api/applications/26/offer/decline" },
    { "action": "submitConditionEvidence", "method": "POST", "href": "/api/conditions/7/evidence", "targetId": 7 }
  ]
}
```

### Commands

| Method and path | Body |
|---|---|
| `POST /api/applications/{id}/submit` | none |
| `PUT /api/applications/{id}/corrections` | `{ "data": { "gpa": "3.25" } }`. Only fields listed in the open correction request can change; any other gives `fieldsLocked`. |
| `POST /api/applications/{id}/corrections/documents/{key}` | `multipart/form-data` with `file`. Only documents listed in the request (`documentLocked` otherwise). The previous version is kept. |
| `POST /api/applications/{id}/resubmit` | none. `correctionIncomplete` until every requested item has been answered. |
| `POST /api/applications/{id}/withdraw` | `{ "reason": "…" }` (optional) |
| `POST /api/applications/{id}/offer/accept` | none |
| `POST /api/applications/{id}/offer/decline` | `{ "reason": "…" }` (optional) |
| `POST /api/applications/{id}/messages` | `{ "body": "…" }` |
| `POST /api/interviews/{id}/confirm` | none |
| `POST /api/conditions/{id}/evidence` | `multipart/form-data` with `file`, `note`, or both |
| `POST /api/notifications/{id}/read` | none |

The existing `POST /api/application/submit` still works and runs the same workflow submission.

Example: resubmitting after a correction.

```http
PUT /api/applications/28/corrections
X-Requested-With: fetch
If-Match: "12"
Idempotency-Key: 3f1c2a9e-fix-gpa
Content-Type: application/json

{ "data": { "gpa": "3.25" } }
```

```http
POST /api/applications/28/corrections/documents/transcript
X-Requested-With: fetch
Content-Type: multipart/form-data; boundary=…

(file)
```

```http
POST /api/applications/28/resubmit
X-Requested-With: fetch
If-Match: "14"
Idempotency-Key: 7d0b5c1e-resubmit
```

## Staff endpoints

These need the staff sign-in. The permission each needs is in [ROLES_AND_PERMISSIONS.md](ROLES_AND_PERMISSIONS.md#who-may-take-each-action).

### Lists and dashboards

| Method and path | Notes |
|---|---|
| `GET /api/admissions/applications` | Every application the caller may see |
| `GET /api/admissions/assigned` | Applications assigned to the caller |
| `GET /api/admissions/unassigned` | Applications waiting for an officer |
| `GET /api/dashboard/statistics` | `dashboard.view`. Totals by group and status, seats per program, unassigned, overdue, average days to a decision, open applications per department, and workloads (with `workload.view`). |
| `GET /api/dashboard/workloads` | `workload.view`. For each staff member: open officer work, pending reviews and interviews, capacity and availability. |
| `GET /api/dashboard/overdue` | `dashboard.view` or `workload.view`. Work past its deadline, with the reason and who holds it. |

**Query parameters** for lists and statistics:

- `q` searches the reference, name, email, mobile, university and major. A full 12-digit Civil ID also matches, but only for callers who may see Civil IDs.
- `status` takes a status, a group, or an old filter value.
- Filters: `program`, `department`, `college`, `cycle`, `academicYear`, `semester`, `assignee`, `screening`, `studyMode`, `gender`, `nationality`, `gpaMin`, `gpaMax`, `from`, `to`.
- Sorting: `sort`, for example `gpa:desc,number:asc`.
- Paging: `page`, `pageSize`.

The `civilId` column is empty for callers without `applicants.civilId.view`. The existing staff portal routes `GET /api/admin/applications`, `/overview` and `/applications/export` use the same visibility and filters.

### One application

| Method and path | Body |
|---|---|
| `GET /api/applications/{id}/workflow` | Everything workflow-related, filtered by the caller's permissions: assignments, documents with versions and reviews, corrections, evaluations, interviews, decisions, offers, conditions, waitlist, enrollment, comments, internal timeline, available and blocked actions |
| `GET /api/admin/applications/{id}` | The existing detail endpoint, now with a `workflow` member holding the same view |
| `GET /api/applications/{id}/audit-history` | The internal timeline plus audit-log records |
| `GET /api/applications/{id}/evaluations` | Evaluations the caller may see (blind review applies) |
| `GET /api/applications/{id}/eligible-staff?role=AdmissionOfficer\|AcademicReviewer\|Interviewer` | Staff who can be picked: holding the role for this application, with no conflict of interest, with their workload |
| `POST /api/applications/{id}/assign` | `{ "staffUserId": 5, "reason": "…", "override": false }` |
| `POST /api/applications/{id}/reassign` | Same as assign. `reason` is required. |
| `POST /api/applications/{id}/start-verification` | none |
| `POST /api/documents/{id}/approve` | `{ "note": "…" }` (optional, internal) |
| `POST /api/documents/{id}/reject` | `{ "reason": "Shown to the applicant", "note": "Internal" }`. `reason` is required. |
| `POST /api/documents/{id}/waive` | `{ "reason": "…" }` (required) |
| `POST /api/applications/{id}/request-corrections` | See the example below |
| `POST /api/applications/{id}/verify` | `{ "comment": "…" }` (optional) |
| `POST /api/applications/{id}/assign-reviewers` | `{ "reviewerIds": [7, 8], "reason": "…" }`. `reason` is required from DepartmentReview. |
| `POST /api/applications/{id}/evaluations` | `{ "scores": { "academic": 8, "preparation": 7, "potential": 9 }, "recommendation": "RecommendAcceptance", "comments": "…" }` |
| `POST /api/applications/{id}/complete-academic-review` | none |
| `POST /api/applications/{id}/department-recommendation` | `{ "recommendation": "RecommendAcceptance", "comments": "…" }`. Values: `RecommendAcceptance`, `RecommendConditionalAcceptance`, `RecommendRejection`, `RecommendInterview`, `RequestFurtherReview`; the ones allowed now are in the action's `options`. |
| `POST /api/applications/{id}/forward-to-committee` | `{ "comment": "…" }` (optional) |
| `POST /api/applications/{id}/interviews` | `{ "startsAt": "2027-01-10T09:00:00+03:00", "durationMinutes": 30, "timeZone": "Asia/Kuwait", "mode": "Online", "meetingUrl": "https://…", "interviewerIds": [9] }`. Length 10–240 minutes; 1–6 interviewers; `mode` is `InPerson` (with `location`) or `Online` (with `meetingUrl`). |
| `PATCH /api/interviews/{id}` | Same fields, except the time (place, length, panel) |
| `POST /api/interviews/{id}/reschedule` | `{ "startsAt": "…", "reason": "…" }` |
| `POST /api/interviews/{id}/cancel` | `{ "reason": "…" }` |
| `POST /api/interviews/{id}/attendance` | `{ "attended": true }` |
| `POST /api/interviews/{id}/evaluation` | `{ "score": 8, "recommendation": "RecommendAcceptance", "comments": "…" }`. Score 0–10. |
| `POST /api/applications/{id}/decision` | See the example below |
| `POST /api/applications/{id}/promote` | `{ "outcome": "Accepted", "internalJustification": "…", "applicantMessage": "…" }`. The justification is required unless the application is first on the waitlist. |
| `POST /api/applications/{id}/waitlist-rank` | `{ "rank": 2, "reason": "…" }` |
| `POST /api/applications/{id}/conditions` | `{ "title": "…", "description": "…", "deadline": "…", "mandatory": true, "kind": "Enrollment", "verifierId": 11 }` |
| `POST /api/conditions/{id}/verify` | `{ "approved": true, "comments": "Internal", "feedback": "Shown to the applicant" }` |
| `POST /api/conditions/{id}/waive` | `{ "reason": "…" }` |
| `POST /api/applications/{id}/enroll` | `{ "studentId": "2027001234", "notes": "…" }` |
| `POST /api/applications/{id}/return` | `{ "toStatus": "DepartmentReview", "reason": "…" }` |
| `POST /api/applications/{id}/comments` | `{ "kind": "InternalNote", "body": "…" }` |
| `GET /api/admin/inbox`, `POST /api/admin/inbox/{id}/read` | The caller's in-app notifications |

**Removed:** `POST /api/admin/applications/{id}/stage` and `/decision` now answer **410 `replacedByWorkflow`**. Statuses change only through the actions above.

Example: requesting corrections.

```http
POST /api/applications/28/request-corrections
X-Requested-With: fetch
If-Match: "9"
Idempotency-Key: 0c6e2f7a-corrections
Content-Type: application/json

{
  "instructions": "Please upload your final transcript and correct your GPA.",
  "deadline": "2026-12-20T20:59:59Z",
  "items": [
    { "kind": "Document", "key": "transcript", "instructions": "The final, stamped transcript." },
    { "kind": "Field", "key": "gpa", "instructions": "As shown on the transcript." }
  ],
  "internalNote": "Transcript is a provisional copy."
}
```

```json
{ "id": 3, "applicationId": 28, "status": "ActionRequired", "version": 10 }
```

`kind` is `Field` or `Document`. `key` is a form field name or a document key from `Catalog`. `deadline` is optional. It defaults to `CorrectionDeadlineDays` from now, and must be within 90 days.

Example: a conditional acceptance.

```http
POST /api/applications/26/decision
X-Requested-With: fetch
If-Match: "24"
Idempotency-Key: 5a8e0d43-decision
Content-Type: application/json

{
  "outcome": "ConditionallyAccepted",
  "internalJustification": "Strong reviews; final transcript still outstanding.",
  "applicantMessage": "Congratulations on your conditional admission.",
  "conditions": [
    { "title": "Final transcript", "description": "Stamped by the university.",
      "deadline": "2027-02-01T20:59:59Z", "mandatory": true }
  ]
}
```

```json
{ "applicationId": 26, "status": "ConditionallyAccepted", "version": 25 }
```

- `outcome` is `Accepted`, `ConditionallyAccepted`, `Waitlisted` or `Rejected`, as offered in `options` of the `decide` action.
- Conditions are required for `ConditionallyAccepted` and not allowed otherwise.
- From Waitlisted, use `promote` to accept; `decision` only rejects (`usePromote`).
- Accepting with no seat left gives `noSeats`.

Example: the refusals a client should expect.

```http
POST /api/applications/26/verify          → 409 { "error": "documentsNotApproved" }
POST /api/applications/26/verify          → 409 { "error": "staleVersion", "details": { "currentVersion": 15 } }
POST /api/applications/26/decision        → 403 { "error": "forbidden" }          (a system administrator)
POST /api/applications/26/return {}       → 400 { "error": "validation", "errors": { "reason": "required" } }
```

## Administration endpoints

| Method and path | Permission | Body and notes |
|---|---|---|
| `GET /api/workflows` | `admin.workflows` | Workflow definitions and their versions |
| `GET /api/workflows/{id}` | `admin.workflows` | One definition with every version |
| `POST /api/workflows` | `admin.workflows` | `{ "name": "…", "program": "energy", "settings": { … }, "note": "…" }`. A program-specific workflow. |
| `PUT /api/workflows/{id}` | `admin.workflows` | `{ "name": "…", "settings": { … }, "note": "…" }`. Saves a new version. |
| `POST /api/workflows/{id}/migrate` | `admin.workflows` | `{ "applicationIds": [1, 2], "reason": "…" }`. Moves submitted applications to the latest version (all when `applicationIds` is left out). Applications the new version cannot hold are reported and left as they are. |
| `POST /api/workflows/validate` | `admin.workflows` | `{ "settings": { … } }` gives `{ "valid": true\|false, "errors": { … }, "transitions": [ … ] }` without saving anything |
| `GET /api/workflows/defaults` | `admin.workflows` | The default settings and the transition table |
| `GET`, `POST /api/admin/cycles`; `PUT /api/admin/cycles/{id}` | `admin.cycles` | `{ "name", "academicYear", "semester", "opensOn", "deadline", "status", "referencePrefix", "languageTestMinDate" }` |
| `GET /api/admin/intakes?cycle=1`; `PUT /api/admin/intakes/{id}` | `admin.cycles` | `{ "capacity": 20, "noLimit": false, "isOpen": true, "department": "…" }` |
| `PUT /api/admin/staff/{id}/availability` | Self, `applications.assign` or `admin.users` | `{ "isAvailable": false, "unavailableUntil": "…", "maxWorkload": 25 }` |
| `GET`, `POST /api/admin/conflicts`; `DELETE /api/admin/conflicts/{id}` | `admin.users` or `applications.override` | `{ "staffUserId": 5, "applicationReference": "AASU-PG-2027-0001", "reason": "…" }` (or `applicantId`) |
| `GET /api/admin/notification-templates`; `PUT /api/admin/notification-templates/{event}` | `admin.settings` | `{ "subjectAr", "subjectEn", "bodyAr", "bodyEn", "sendEmail", "sendInApp", "isActive" }` |
| `GET /api/admin/notification-deliveries?status=Failed`; `POST .../{id}/retry` | `admin.settings` | The outbox, and retrying a failed email |
| `POST /api/admin/jobs/run` | `admin.settings` | Runs the scheduled jobs and email delivery now, and returns what they did |
| `GET /api/admin/audit-logs?entityType=&entityId=&page=` | `audit.view` | The audit log |
| `/api/admin/staff` (existing) | SystemAdministrator role | Staff accounts, now with `grants`, `email`, `civilId`, `maxWorkload`, `isAvailable` |

Workflow settings are described in [WORKFLOW.md](WORKFLOW.md#10-configuration-and-versions). An invalid configuration gives 400 `validation`. The keys in `errors` are setting names, for example `"offerExpiryDays": "range"` or `"criteria": "duplicateKey"`. Problems with the resulting transition table are given under `transitions`, as a comma-separated list such as `unreachable:Waitlisted` or `noCompletionPath:InterviewRequired`.
