# Front-end integration

This document explains how the two portals use the workflow API, and how to build another client: a new front end, a mobile app, or an integration.

## Compatibility

- **The applicant API is unchanged.** Sign-up, sign-in, the draft form, uploads and `POST /api/application/submit` work as before. Submitting now also runs the workflow submission (assignment, routing, notifications) and still returns the same state object.
- **Old columns still carry values.** `stage` (0–4) and `decision` are still filled in on every application, calculated from the workflow status. Track Order and any report that reads them keep working.
- **Old staff endpoints.** `GET /api/admin/applications`, `/overview`, `/applications/export`, `/documents/{id}` and `/staff` work as before, now limited to what the caller may see. The detail endpoint `GET /api/admin/applications/{id}` gains a `workflow` member.
- **Removed staff endpoints.** `POST /api/admin/applications/{id}/stage` and `/decision` return **410 `replacedByWorkflow`**. A client that moved applications with them must use the workflow actions instead.

## Rules for every client

1. **Ask the server what the user can do.** Read `availableActions` (from `/available-actions`, `/status` or `/workflow`) and show a button for each one. Don't rebuild the permission rules in the browser. The server checks every action again, so a button shown by mistake only leads to a refusal. A button hidden by mistake blocks real work.
2. **Show `blockedActions` as information.** They are things the user's role allows here but that have to wait. Examples: "Verify: all documents must be approved first" (`documentsNotApproved`), "Enroll: conditions are still pending" (`conditionsPending`).
3. **Send `If-Match` with the version you displayed.** On 409 `staleVersion`, reload the application and tell the user that it changed while they were looking at it. Don't resend automatically: the change may no longer make sense.
4. **Send an `Idempotency-Key` with every command.** Create one key when the user opens a form or presses a button. Reuse it if you retry the same submission, for example after a network error. Make a new one for the next action. The server then never does the same thing twice.
5. **Send `X-Requested-With: fetch`** on every call that changes data, as before.
6. **Show field errors next to their fields.** A 400 `validation` answer has `errors: { field: code }`. Map each code to a message in the user's language. Nested fields use dotted names, for example `conditions[0].title` or `scores.academic`.
7. **Use the labels from the server for statuses.** `/status` returns `labelAr` and `labelEn`. `GET /api/workflows/defaults` (administrators) lists every status with its group and labels.
8. **Treat any text from users as text.** Reasons, comments, messages and instructions may contain anything. Insert them as text, never as HTML. In Arabic pages, wrap them in `<bdi>` so English text keeps its direction.

## The staff portal (`wwwroot/js/admin.js`, `wwwroot/css/admin.css`)

The staff portal now runs entirely on the workflow API.

**Menus and pages**

- Menus and pages follow permissions, not role names. For example, the staff accounts page needs `admin.users`.
- `GET /api/admin/auth/me` returns the signed-in person's roles and permissions; `can(permission)` checks them.

**Lists and filters**

- The status filter offers the workflow groups: new, verification, academic, interview, committee, pending, decided, accepted, rejected, offer, enrolled and withdrawn.
- The overview shows waiting applications by stage group.
- Status pills use the workflow labels and colours.

**Application page**

- **Documents.** Each document shows its review status and version, and the reason given to the applicant. Approve, reject and waive buttons appear for the documents that offer those actions.
- **Workflow panel.** The current status and assigned officer, one button per available action, and the blocked actions with their reasons.
- **Every action opens a dialog built for it.** Some examples:
  - assigning or reassigning, with the eligible staff and their workload, and an override option;
  - requesting corrections, choosing fields and documents;
  - evaluating against the configured criteria;
  - scheduling an interview with its panel;
  - deciding, with conditions for a conditional acceptance;
  - returning to an earlier stage;
  - enrolling.

  Required fields are checked in the dialog. Server field errors appear under their fields. A `staleVersion` answer closes the dialog and reloads the application.
- **Details.** Evaluations (scores out of 100), interviews, decisions and offers, conditions, corrections, and comments with an "add note" button.
- **Timeline.** The internal timeline, showing the status change, the reason and who acted.

**Staff accounts**

- Several roles per person, shown as checkboxes. Grants limited to a department or program are kept when the dialog is saved.
- Email and Civil ID, used for conflict checks. A Civil ID must have 12 digits.
- Maximum workload (0 means the workflow default) and availability.

## The applicant portal (`wwwroot/js/graduate-apply.js`, `wwwroot/css/graduate-apply.css`)

Track Order keeps its layout. Once an application is submitted, the status badge uses the workflow status label, falling back to the stage and decision while it loads. A new card below the decision shows only what applies to the applicant now:

| Section | Shown when | What the applicant can do |
|---|---|---|
| Corrections | An open correction request | See the instructions, upload a replacement for each listed document, correct the listed fields, and resubmit. Resubmitting before everything is answered names what is missing. |
| Interview | An interview is scheduled | See the time, mode and place or link, and confirm attendance |
| Decision and offer | A decision has been made | Read the decision and the message, accept the offer, or decline it (behind a "more" toggle, with an optional reason) |
| Conditions | Conditions exist | See each condition, its deadline and feedback, and send evidence (a file, a note, or both) |
| Messages | There are messages, or the applicant can send one (any time after submission, until withdrawal or enrollment) | Read messages from admissions and send one |
| Withdraw | Withdrawal is allowed | Withdraw, behind a "more" toggle, with an optional reason |

**How the card works**

- It loads `/status` first, then only what applies: corrections, conditions, messages, documents.
- It refreshes with the page's existing status refresh, but not while the applicant is typing in the card or an action is running.
- Every command sends `If-Match` and an `Idempotency-Key`. The key is kept for each action until it succeeds.
- A confirmation or error message stays visible after its section disappears. For example, "Your corrections were sent" stays after the corrections section closes on resubmission.
- The card's form fields use their own names (`wf-…`), so they never mix with the application form's draft data.

The card is in Arabic and English, like the rest of the portal (`T.wf` in both languages).

## Example: one action from a client

```js
async function act(app, action, body) {
  // action is one item of app.availableActions: { action, method, href, targetId, options }
  const key = crypto.randomUUID();                 // keep this if you retry the same action
  const res = await fetch(action.href, {
    method: action.method,
    credentials: 'same-origin',
    headers: {
      'Content-Type': 'application/json',
      'X-Requested-With': 'fetch',
      'If-Match': `"${app.version}"`,
      'Idempotency-Key': key,
    },
    body: body ? JSON.stringify(body) : undefined,
  });
  const data = await res.json().catch(() => null);
  if (res.ok) return data;                                   // new status and version
  if (res.status === 409 && data?.error === 'staleVersion') return reloadAndExplain();
  if (res.status === 400 && data?.error === 'validation') return showFieldErrors(data.errors);
  throw new Error(data?.error ?? `HTTP ${res.status}`);      // map codes to messages
}
```

## Where things are in the code

| Need | admin.js | graduate-apply.js |
|---|---|---|
| Status labels and colours | `STATUS_LABELS`, `STATUS_TONE`, `statusPillOf` | `wfStatus.labelAr` / `labelEn` from the server |
| Sending a command | `command(method, url, body, key)` | `wfCall(name, method, url, body)` |
| Forms for actions | `actionSpec(action)`, `actionDialog(...)` | `viewWf(app)`, `wfSubmit(form)` |
| Buttons from available actions | `viewWorkflowPanel`, `targetButtons` | `wfAction(button)` |
| Timeline | `viewTimeline` | Existing Track Order history |
| Strings | `WF_STR` (Arabic and English) | `T.wf` |
