# Identity & Roles: UI Design

Owner: UI Designer. Inputs: `01-business-requirements.md`, `_Layout.cshtml`, `Shared/Crud/*`.
Style: Bootstrap 5 defaults only, no custom CSS beyond `site.css`. Page title `h1.h3`. Feedback via `TempData["Success"]` (`alert alert-success`) and `TempData["Error"]` (`alert alert-danger`), rendered by one partial (`_Flash`). Forms: `col-md-6` (narrow auth pages: `col-md-4`), `mb-3` groups, `form-label`, `form-control`, `text-danger` validation messages, `Save` = `btn btn-primary`, `Cancel` = `btn btn-link`. All POST forms include `@Html.AntiForgeryToken()` (implicit with `<form method="post">` tag helper) (AC-15).

## 0. Conventions

- Permission names: `MasterData.View|Manage`, `Purchasing.*`, `Sales.*`, `Inventory.*`, `Finance.*`, `Security.Manage`.
- Validation messages use the exact text given; server and client (jQuery validation via `_ValidationScriptsPartial`) must match.
- Password policy text (ID-09, reused everywhere): **"At least 10 characters, with an uppercase letter, a lowercase letter and a digit."**
- Password policy error messages (AC-6): 
  - length: "Password must be at least 10 characters."
  - upper: "Password must contain an uppercase letter."
  - lower: "Password must contain a lowercase letter."
  - digit: "Password must contain a digit."
  - Show all that apply, one `<li>` each, in the validation summary for the field.
- Anonymous layout: pages Login / AccessDenied (when anonymous) / Error render the same `_Layout` but the nav shows only the brand (no menus, no user menu).
- Boolean display: status badge `Active` = `badge text-bg-success`, `Inactive` = `badge text-bg-secondary`, `Locked` = `badge text-bg-warning`, `Must change password` = `badge text-bg-info`, `System` = `badge text-bg-dark`.

---

## 1. Login: `GET/POST /Account/Login?ReturnUrl=...`
**Satisfies:** ID-01, ID-02, ID-03, AC-1, AC-2, AC-3, AC-4. Anonymous allowed. No self-registration link (ID-01).

```
            Sign in
 +-----------------------------+
 | [alert: error/lockout]      |
 | Username   [______________] |
 | Password   [______________] |
 | [ ] Remember me             |
 | [ Sign in ]                 |
 +-----------------------------+
```
Layout: centred `row justify-content-center` > `col-md-4`, card (`card card-body`) with `h1.h4` "Sign in".

| Field | Type | Req | Validation message | Help / attrs |
|---|---|---|---|---|
| Username | text | Yes | "Username is required." | `autofocus`, `autocomplete="username"`, `autocapitalize="none"`, `spellcheck="false"`. Case-insensitive (business decision). |
| Password | password | Yes | "Password is required." | `autocomplete="current-password"`. No show/hide, no policy text. |
| Remember me | checkbox | No | | Label "Remember me". Persistent cookie when ticked. |
| ReturnUrl | hidden | No | | Only honoured when `Url.IsLocalUrl`; otherwise ignored → Home (AC-2). |

**Button:** `Sign in` (`btn btn-primary w-100`), Enter submits. 
**Behavior:** success → ReturnUrl (local) or Home; if `MustChangePassword` → `/Account/ChangePassword` (forced variant) regardless of ReturnUrl, which is carried through (AC-5). 
**States / messages (model-level validation summary, `alert alert-danger` style, `role="alert"`):**
- Wrong username OR wrong password, unknown user, or inactive user: **"Invalid username or password."** (identical text, never reveals existence, AC-3).
- Locked (during 15 min, even with correct password): **"This account is locked because of too many failed sign-in attempts. Try again in 15 minutes or contact an administrator."** (AC-4). Do not show remaining seconds or user-specific data.
- Session ended because user was deactivated (AC-9): arrives with `TempData["Error"]` = "Your session has ended. Please sign in again."
- After sign-out: `TempData["Success"]` = "You have been signed out."
- Password field is always cleared on re-render; Username retained.

**A11y:** labels bound with `for`; error summary `role="alert"` so screen readers announce it; tab order Username → Password → Remember → Sign in; no auto-redirect timers.

---

## 2. Change Password: `GET/POST /Account/ChangePassword`
**Satisfies:** ID-07, ID-09, AC-5, AC-6, AC-13. Requires sign-in only (no permission), and is the only page reachable while `MustChangePassword` is set (besides Sign out and static assets).

```
 Change password
 [forced banner: alert alert-warning]
 Current password   [____________]
 New password       [____________]  At least 10 characters, ...
 Confirm new pwd    [____________]
 [ Change password ] [Cancel]        (Cancel hidden when forced)
```
Layout: `col-md-6` form.

| Field | Type | Req | Validation message | Help / attrs |
|---|---|---|---|---|
| Current password | password | Yes | "Current password is required." / server: "Current password is incorrect." | `autofocus`, `autocomplete="current-password"` |
| New password | password | Yes | "New password is required." + policy messages (section 0) / "New password must be different from the current password." | help text = policy line; `autocomplete="new-password"`, `aria-describedby` → help |
| Confirm new password | password | Yes | "Confirm your new password." / "The passwords do not match." | `autocomplete="new-password"` |

**Buttons:** `Change password` (primary); `Cancel` (btn-link → Home) shown only in normal variant.
**Forced variant** (`MustChangePassword == true`: first admin sign-in, onboarding, admin reset): 
- Banner above the form: `alert alert-warning` "You must change your password before you can continue."
- No Cancel; the header shows only brand + user menu with **Sign out** (no other menus, Change password item hidden as redundant).
- Any other URL redirects here (AC-5).
**Success:** sign-in cookie refreshed (flag cleared), `TempData["Success"]` = "Your password has been changed." → ReturnUrl or Home. Old password no longer works (AC-13).
**A11y:** each input has label; the policy help text linked via `aria-describedby`; errors under fields `text-danger` and also summarised; focus first invalid field on server error (autofocus on the first field with `is-invalid`).

---

## 3. Access Denied: `GET /Account/AccessDenied` (HTTP 403)
**Satisfies:** ID-12, AC-7, AC-8. Reachable anonymously (cookie auth `AccessDeniedPath`); returns status **403**.

```
 Access denied                      (h1.h3)
 You do not have permission to view this page.
 Ask an administrator to grant you access.
 [ Go to Home ]  [ Sign out ]
```
Content: `alert alert-warning` with text above. Do NOT disclose the permission name or role names. Buttons: `Go to Home` (`btn btn-primary`), `Sign out` (`btn btn-outline-secondary`, POST form) shown only when authenticated.
POST-denied (Create/Edit/Delete POST, AC-7) uses the same page and 403.
**A11y:** `h1` receives focus semantics through page title "Access denied - Erp.Web".

---

## 4. Header (changes to `_Layout.cshtml`)
**Satisfies:** ID-04, ID-11, AC-7, AC-8. Component: `_NavMenu` partial (or view component) driven by `IPermissionChecker`/`User.HasPermission("X")` (name decided by Developer).

```
 Erp.Web | Home | Master Data v | Administration v |      Jane Smith v
                                                         ├ Change password
                                                         ├ ─────────────
                                                         └ Sign out
```
**Left nav `navbar-nav flex-grow-1`:**

| Item | Visible when | Notes |
|---|---|---|
| Home | authenticated | |
| Master Data dropdown | `MasterData.View` | Entries Items, Item Categories, Units of Measure, Customers, Suppliers (unchanged). Whole dropdown hidden without permission. |
| Administration dropdown | `Security.Manage` | Entries: **Users** (`/Users`), **Roles** (`/Roles`). |
| (future) Purchasing / Sales / Inventory / Finance | `<Module>.View` | Not rendered until modules exist; same rule. |

Rule: hide a dropdown when none of its entries is visible; hiding menus is cosmetic only, controllers still enforce (ID-11, AC-8). While `MustChangePassword`, hide all left menus.
**Right user menu** (`navbar-nav ms-auto`, `nav-item dropdown`): toggle text = **user's FullName** (truncate `text-truncate`, `max-width: 14rem`; fallback username if FullName empty). Items:
- `Change password` → `/Account/ChangePassword` (hidden when forced).
- divider
- `Sign out` → **POST** `/Account/Logout` via `<form method="post" class="px-3">` with `<button class="dropdown-item">` (anti-forgery, AC-15). Result: redirect to Login with "You have been signed out."
Anonymous: right side empty (no "Sign in" link on Login page itself; elsewhere not applicable since all pages redirect).
**A11y:** dropdown toggles are `<a role="button" aria-expanded>` or `<button>` with `aria-haspopup="true"`; add `aria-label="User menu"` to the toggle and `aria-label="Main"` to the nav; keyboard: Enter/Space/Arrow open (Bootstrap default), Esc closes. Existing toggles add `role="button"` and `aria-expanded="false"`.

---

## 5. Users list: `GET /Users?search=&page=`
**Satisfies:** ID-05, ID-08, ID-14, AC-4, AC-9, AC-10. Permission: `Security.Manage`.
Layout mirrors `Crud/Index.cshtml`: title + `New user` button (`btn btn-primary`, → `/Users/Create`), flash alerts, GET search form, `table table-striped table-sm align-middle` in `table-responsive`, pagination as existing.

```
 Users                                              [New user]
 [Search username, name or email____] [Search]
 Username  Full name    Email          Roles            Status          Actions
 admin     Administrator admin@x       [Administrator]  Active          Edit | Reset password
 jsmith    Jane Smith   js@x           [Sales][Viewer]  Active          Edit | Reset password
 bob       Bob Lee      bob@x          [Viewer]         Locked(until 14:30) [Unlock]...
```
Columns: Username (bold link to Edit), Full name, Email, Roles (chips: `badge text-bg-primary me-1`, one per role, `Administrator` chip `text-bg-dark`; "None" muted if no roles), Status, Last sign-in (optional, `yyyy-MM-dd HH:mm`, "Never" muted), Actions (`text-end text-nowrap`).
**Status cell:** `Active`/`Inactive` badge; additionally **Locked** badge (`text-bg-warning`, with 🔒-free text "Locked until HH:mm" and `title` tooltip) when lockout end is in future; additionally `Must change password` badge (`text-bg-info`) when flagged. Inactive rows get `text-muted` on the row.
**Row actions** (text links, like existing `|` separator): `Edit` → `/Users/Edit/{id}`; `Reset password` → `/Users/ResetPassword/{id}`; `Unlock` (only when locked; POST form styled `btn btn-link p-0 align-baseline`) → `/Users/Unlock/{id}`.
**Unlock behavior:** POST, anti-forgery, no confirm dialog; clears lockout + failed count; `TempData["Success"]` = "{username} has been unlocked." ; logged (ID-15).
**Empty state:** row "No users found." (`text-muted`), with search active show "No users match '{search}'.".
**Search:** `name="search"`, placeholder "Search username, name or email", `aria-label` same, preserved in pagination links.
**A11y:** `<th scope="col">`; badges include text (no colour-only meaning); table has `<caption class="visually-hidden">Users</caption>`.

---

## 6. User create/edit: `GET/POST /Users/Create`, `/Users/Edit/{id}`
**Satisfies:** ID-05, ID-09, ID-14, AC-6, AC-10, AC-12. Permission: `Security.Manage`. Title "New user" / "Edit user". `col-md-6` form, hidden `RowVersion` (as existing Form).

```
 New user
 Username *        [____________]
 Full name *       [____________]
 Email *           [____________]
 Initial password *[____________]   (create only; policy help)
 Confirm password *[____________]   (create only)
 Roles *
   [x] Sales   [ ] Viewer ...      (checkbox per role, role description muted)
 [x] Active                         (edit only; create defaults active, hidden)
 [ Save ] [Cancel]
```
| Field | Type | Req | Validation messages | Help / attrs |
|---|---|---|---|---|
| Username | text, max 50 | Yes (create) | "Username is required." / "Username may contain letters, digits, '.', '_' and '-' only." / "This username is already taken." (AC-12, field-level) | Help: "Cannot be changed after the user is created." `autofocus` on create, `autocomplete="off"`. **Edit: `readonly` + `form-control-plaintext`-style (`form-control` with `readonly`, bg-light), not posted as editable (ignore server-side).** |
| Full name | text, max 100 | Yes | "Full name is required." | `autocomplete="off"`; autofocus on edit |
| Email | email, max 256 | Yes | "Email is required." / "Enter a valid email address." / "This email is already in use." (AC-12) | `autocomplete="off"` |
| Initial password (create) | password | Yes | policy messages (section 0) / "Initial password is required." | Help: policy line + "The user must change it at first sign-in." `autocomplete="new-password"` |
| Confirm password (create) | password | Yes | "The passwords do not match." | `autocomplete="new-password"` |
| Roles | checkbox group (`fieldset` + `legend`) | At least 1 | "Select at least one role." | One `form-check` per role (name + muted description). Administrator role listed too. Posts `SelectedRoleIds`. |
| Active (edit) | switch (`form-check form-switch`) | No | | Label "Active". Help: "Inactive users cannot sign in; their current session ends on the next request. Users are never deleted." |

**Buttons:** `Save` (primary), `Cancel` (→ `/Users`). Edit page extra links (right of title, `btn btn-outline-secondary btn-sm`): `Reset password` and, when locked, `Unlock`. Edit also shows read-only status line under title: badges (Locked/Must change password), "Created {date} by {user}, updated {date} by {user}" (ID-13), muted `small`.
**Behaviors / errors:**
- Create success → `/Users`, flash "User '{username}' created. They must change the initial password at first sign-in."
- Edit success → `/Users`, flash "User '{username}' updated."
- Last active Administrator (ID-14, AC-10): unticking Administrator or switching Active off on the only active admin → page re-renders with model-level `alert alert-danger`: "The last active Administrator cannot be deactivated or lose the Administrator role." Additionally, UI pre-empts: in that case the Active switch and the Administrator checkbox are rendered `disabled` with help "This is the only active Administrator." (server still enforces; disabled inputs need hidden fields to preserve values).
- Editing yourself: allowed; deactivating self allowed only if not last admin; if you remove your own `Security.Manage`, redirect to Access Denied after save (accept).
- Concurrency (RowVersion mismatch): `alert alert-danger` "This user was changed by someone else. Reload and try again."
**A11y:** roles in `<fieldset><legend>`; each checkbox has label; required fields marked with `*` and `aria-required="true"` + legend "* required"; readonly username has `aria-readonly`; validation summary at top `role="alert"`.

---

## 7. Admin reset password: `GET/POST /Users/ResetPassword/{id}`
**Satisfies:** ID-06, ID-09, AC-6, AC-13. Permission: `Security.Manage`.

```
 Reset password for jsmith (Jane Smith)
 [alert-warning: The user must change this password at next sign-in.]
 New password *      [____________]  policy help
 Confirm password *  [____________]
 [ Reset password ] [Cancel]
```
Fields: New password (required "New password is required." + policy messages, `autofocus`, `autocomplete="new-password"`), Confirm password ("The passwords do not match."). Username shown as plain text heading (not an input).
**Behavior:** success → `/Users`, flash "Password for '{username}' has been reset. They must change it at next sign-in." Sets `MustChangePassword`, ends the user's existing sessions (best effort), clears lockout. Event logged (ID-15). Cancel → `/Users`.
**A11y:** as Change Password; the warning alert linked by `aria-describedby`.

---

## 8. Roles list: `GET /Roles`
**Satisfies:** ID-10, AC-14. Permission: `Security.Manage`. Layout: title, `New role` button (→ `/Roles/Create`), flash alerts, table (no search/paging; few rows).

```
 Roles                                              [New role]
 Name           Description          Users  Permissions   Actions
 Administrator  [System] Full access   1    All           View
 Purchasing     ...                    3    MasterData.View, Purchasing.View, Purchasing.Manage  Edit | Delete
```
Columns: Name (+ `System` badge `text-bg-dark`), Description, Users (count), Permissions (summary: chips `badge text-bg-light border`, collapse to first 4 + "+N more" with full list in `title`; "All" for Administrator), Actions.
**Actions:** System role: `View` (→ read-only Edit page). Custom role: `Edit` (→ `/Roles/Edit/{id}`) | `Delete` (→ `/Roles/Delete/{id}` confirmation page, same pattern/markup as `Crud/Delete.cshtml`). `Delete` is disabled (rendered as muted text with `title`, `aria-disabled="true"`) when the role has users or is system: "In use by {n} user(s)" (AC-14).
**Delete confirm page:** "Delete role '{name}'?" + `Delete` (`btn btn-danger`) / Cancel. Success flash "Role '{name}' deleted." Failure (assigned, direct POST) flash Error "Role '{name}' cannot be deleted because it is assigned to {n} user(s)." System: "System roles cannot be deleted."
**Empty state:** "No roles." (only possible if all custom roles gone? seeded roles always exist, so n/a).

---

## 9. Role create/edit: `GET/POST /Roles/Create`, `/Roles/Edit/{id}`
**Satisfies:** ID-10, ID-11, AC-14. Permission: `Security.Manage`. Form `col-lg-8` (matrix needs width).

```
 Edit role: Purchasing
 Name *         [____________]
 Description    [____________]
 Permissions
 Module        View    Manage
 Master Data   [x]     [ ]
 Purchasing    [x]     [x]
 Sales         [ ]     [ ]
 Inventory     [ ]     [ ]
 Finance       [ ]     [ ]
 Administration (Security)   -     [ ]      (Security.Manage only; no View column)
 [ Save ] [Cancel]
```
| Field | Type | Req | Validation messages | Help |
|---|---|---|---|---|
| Name | text, max 50 | Yes | "Role name is required." / "A role with this name already exists." | `autofocus` on create; **readonly on edit of any role** (rename not supported; keep simple) |
| Description | text, max 200 | No | | "Shown on the Roles and Users pages." |
| Permission matrix | table of checkboxes | No (empty role allowed) | | Help: "Manage includes View: ticking Manage also ticks View." |

**Matrix rules:** rows = modules (Master Data, Purchasing, Sales, Inventory, Finance) × columns View / Manage; one extra row **Security** with only a Manage checkbox labelled "Manage users & roles" (View column shows `-`). Checkbox `name="Permissions"` value `Module.Action`.
- **Manage implies View (JS, `site.js` or `@section Scripts`):** ticking Manage auto-ticks and disables-while-checked the View in same row (`disabled` + hidden mirror, or keep enabled and re-tick on uncheck attempt); unticking View while Manage ticked is prevented. Server enforces the same (normalises View on when Manage posted), so no-JS works.
- Row header cell is `<th scope="row">`; column headers `<th scope="col">`; each checkbox has `aria-label="{Module} {Action}"`.
- Header checkboxes "select all" not provided (keep minimal).
- Modules not yet built (Purchasing, Sales, Inventory, Finance) show a muted note under the table: "Purchasing, Sales, Inventory and Finance screens are not available yet; permissions can be configured ahead of time."
**System role (Administrator), read-only variant (AC-14):** title "Role: Administrator", `alert alert-info` "System role. It cannot be changed or deleted." All inputs `disabled`, matrix all ticked/disabled, **no Save button**, only `Back` (btn btn-primary → `/Roles`). Server rejects POST anyway ("System roles cannot be modified." as Error flash).
**Create:** same form, all unticked; success → `/Roles`, flash "Role '{name}' created."; edit success: "Role '{name}' updated." Changing permissions affects users on their next request.
**Safety:** attempt to remove `Security.Manage` on a system role → blocked server-side (AC-14) with "The Security.Manage permission cannot be removed from the Administrator role."
**A11y:** matrix wrapped in `<fieldset><legend>Permissions</legend>`; table `table table-sm w-auto align-middle text-center` with first column left-aligned; keyboard: Tab/Space on checkboxes only; disabled state conveyed by `disabled` attribute plus the info alert.

---

## 10. Master Data pages: permission-aware behavior
**Satisfies:** ID-16, ID-11, AC-7, AC-8. Applies to shared `Crud/Index.cshtml`, `Crud/Form.cshtml`, `Crud/Delete.cshtml` (Items, ItemCategories, UnitsOfMeasure, Customers, Suppliers). Controllers: `[RequirePermission("MasterData.View")]` class-level, `[RequirePermission("MasterData.Manage")]` on Create/Edit/Delete GET+POST.

In `Crud/Index.cshtml`, with `canManage = User.HasPermission("MasterData.Manage")`:
- **New** button (header): render only if `canManage` (title row keeps `justify-content-between`; without button heading remains left).
- Row actions cell: if `canManage` show `Edit | Delete` as today; else render nothing (keep empty `<td></td>` so column count is stable; optionally drop the actions `<th>` entirely and reduce `colspan` by 1 when `!canManage`; preferred: drop the column).
- Search form, table, pagination unchanged for View-only users (a Viewer sees lists but no buttons, AC-7).
- Empty state text "No records." unchanged.
- Direct URL `/Items/Create`, `/Items/Edit/5`, `/Items/Delete/5` or the matching POST without `MasterData.Manage` → 403 Access Denied page (section 3).
- No visual "read-only" banner required; optional muted line under the title for View-only users: "You have read-only access." (`text-muted small`), recommended for clarity.
- Audit info (ID-13) is not shown on lists; no change.
- Users with neither View nor Manage never see the menu (section 4) and get Access Denied by URL (AC-8).

---

## 11. Requirement / AC coverage matrix

| Req | Screens | AC | Screens |
|---|---|---|---|
| ID-01 | 1 | AC-1,2,3,4 | 1 (+ middleware redirect) |
| ID-02,03 | 1 | AC-5 | 1, 2 forced |
| ID-04 | 4 | AC-6 | 2, 6, 7 |
| ID-05 | 5, 6 | AC-7 | 10, 3 |
| ID-06 | 5, 7 | AC-8 | 4, 3 |
| ID-07,09 | 2 (+6,7) | AC-9 | 1 message |
| ID-08 | 1, 5, 6 | AC-10 | 6 |
| ID-10 | 8, 9 | AC-11 | no UI (data) |
| ID-11,12 | 3, 4, 10 | AC-12 | 6 |
| ID-13 | 6 (audit line) | AC-13 | 2, 7 |
| ID-14 | 6 | AC-14 | 8, 9 |
| ID-15 | no UI (logging) | AC-15 | all POST forms |
| ID-16 | 10 | | |

## 12. Reusable partials / components for the developer

| Name | Purpose |
|---|---|
| `Shared/_Flash.cshtml` | Renders `TempData["Success"]` / `["Error"]` alerts (reuse in all Identity pages and optionally Crud views). Add `role="alert"` to the error one. |
| `Shared/_NavMenu.cshtml` (or `NavMenuViewComponent`) | Left menus with permission checks, plus user dropdown; replaces the hard-coded `<ul>` in `_Layout`. |
| `Shared/_UserMenu.cshtml` | Full name dropdown with Change password and POST Sign out form. |
| `Shared/_PasswordFields.cshtml` | Password + Confirm pair with policy help text, `autocomplete="new-password"`, shared by Create user, Reset password, Change password. |
| `Shared/_PasswordPolicyHelp.cshtml` | The one-line policy text (single source). |
| `Shared/_StatusBadges.cshtml` | Active/Inactive/Locked/Must change password/System badges from a small model. |
| `Shared/_RoleChips.cshtml` | Role chips list (`badge text-bg-primary`) for Users list. |
| `Shared/_PermissionMatrix.cshtml` | Module x View/Manage table, with `readOnly` flag, plus `wwwroot/js/permission-matrix.js` for the Manage→View rule. |
| `Shared/_AuthLayout` (optional) | Centred narrow card layout for Login. |
| `HasPermission` helper / tag helper `asp-permission="X"` | Show/hide markup (New/Edit/Delete buttons, menus) based on the permission, one implementation shared by views. |
| `Views/Account/{Login,ChangePassword,AccessDenied}.cshtml`, `Views/Users/{Index,Form,ResetPassword}.cshtml`, `Views/Roles/{Index,Form,Delete}.cshtml` | Screens above. Reuse `_ValidationScriptsPartial` in all forms. |
