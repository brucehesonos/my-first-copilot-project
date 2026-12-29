# Identity & Roles: Business Requirements

Owner: Business Owner. Status: Approved for design and build.

## 1. Purpose
Secure the ERP so that only known users can sign in, and each user can only do what their role allows. All changes must be traceable to a named user (this replaces the temporary "system" audit user).

## 2. Process flows (end to end)

**P1. First start:** system seeds one Administrator (`admin`), flagged "must change password". Admin signs in, changes the password, creates users.

**P2. Onboarding a user:** Administrator creates user (username, full name, email, initial password, roles) → user signs in → forced to change the initial password → works within granted permissions.

**P3. Daily sign-in:** user opens any page → redirected to Login if anonymous → after login returns to the original page → sign-out available from the header.

**P4. Changing access:** Administrator edits a user's roles or deactivates the user. Deactivation takes effect on the user's next request, and the account is never hard-deleted (audit history stays).

**P5. Password lifecycle:** user changes own password; Administrator can reset a password (user must change it at next sign-in). Five failed sign-ins lock the account for 15 minutes.

**P6. Role maintenance:** Administrator edits which permissions a (non-system) role holds, and can create custom roles.

## 3. Roles (seeded) and permissions
Permissions are `Module.Action`. Actions: `View`, `Manage` (create/edit/delete). Manage implies View.

| Role | Permissions |
|---|---|
| Administrator | Everything, including `Security.Manage` |
| Purchasing | MasterData.View, Purchasing.View, Purchasing.Manage |
| Sales | MasterData.View, Sales.View, Sales.Manage |
| Warehouse | MasterData.View, Inventory.View, Inventory.Manage |
| Finance | MasterData.View, Finance.View, Finance.Manage |
| Viewer | MasterData.View |

`MasterData.Manage` (create/edit/delete master data) is granted to Administrator only by default; custom roles may be granted it. Modules that do not exist yet (Purchasing, Sales, Inventory, Finance) only have their permission names registered now so roles can be configured ahead of time.

## 4. Functional requirements

| ID | Requirement | Priority |
|---|---|---|
| ID-01 | Username + password sign-in with "remember me"; no self-registration | Must |
| ID-02 | All pages require sign-in except Login, access-denied and error pages | Must |
| ID-03 | Return to the originally requested page after login (local URLs only) | Must |
| ID-04 | Sign-out from the header; the header shows the current user's full name | Must |
| ID-05 | Administrator can list/search users, create, edit (name, email, roles), activate/deactivate | Must |
| ID-06 | Administrator can reset a user's password; user must change it at next sign-in | Must |
| ID-07 | Users can change their own password | Must |
| ID-08 | Lockout: 5 failed attempts → 15-minute lock; Administrator can unlock | Must |
| ID-09 | Password policy: min 10 chars, upper, lower, digit | Must |
| ID-10 | Seeded roles per section 3; Administrator can create custom roles and edit permissions of non-system roles | Must |
| ID-11 | Authorization is permission-based: controllers declare the permission they need; menu items are hidden when the user lacks the permission | Must |
| ID-12 | Direct URL access without permission shows an Access Denied page (HTTP 403), not an error | Must |
| ID-13 | Audit columns (CreatedBy/UpdatedBy) record the signed-in username | Must |
| ID-14 | The last active Administrator cannot be deactivated or lose the Administrator role | Must |
| ID-15 | Security events logged (sign-in success/failure, lockout, role/user changes, password reset) | Should |
| ID-16 | Master Data pages enforce `MasterData.View` for reads and `MasterData.Manage` for create/edit/delete | Must |

## 5. Acceptance criteria (used by Test Engineer)

1. **AC-1** Anonymous request to `/Items` → redirected to `/Account/Login?ReturnUrl=%2FItems`; after correct login lands on `/Items`.
2. **AC-2** `ReturnUrl=https://evil.example` is ignored (lands on Home).
3. **AC-3** Wrong password shows a generic "Invalid username or password" (never reveals whether the user exists).
4. **AC-4** 5 consecutive wrong passwords lock the account; correct password during lock is still refused with a lockout message; Admin unlock restores access.
5. **AC-5** Seeded `admin` must change the password on first sign-in before reaching any other page.
6. **AC-6** Password "short1A" (7 chars) and "alllowercase123" are rejected with specific messages; "Strong#Pass12" accepted.
7. **AC-7** A Viewer sees Master Data lists but no New/Edit/Delete buttons; POST to Create/Edit/Delete returns 403.
8. **AC-8** A user without any module permission sees no corresponding menu entries; typing the URL gives Access Denied.
9. **AC-9** A deactivated user's existing session is rejected on the next request and redirected to Login.
10. **AC-10** Deactivating or de-roling the only active Administrator is blocked with a clear message.
11. **AC-11** Creating a Customer as user `jsmith` stores `CreatedBy = jsmith`; editing as `admin` sets `UpdatedBy = admin`.
12. **AC-12** Duplicate username or email on create is rejected with a field-level message.
13. **AC-13** Admin password reset forces change at next sign-in; old password no longer works.
14. **AC-14** System roles (Administrator) cannot be deleted or have `Security.Manage` removed; a role assigned to users cannot be deleted.
15. **AC-15** Anti-forgery tokens are required on all POSTs (missing token → 400).

## 6. Out of scope (for now)
Self-registration, email confirmation / forgot-password by email, external sign-in (Azure AD), two-factor authentication, multi-company data isolation. These are revisited when the system is deployed beyond the local machine.

## 7. Business decisions
- Roles are additive: a user may hold several roles and gets the union of permissions.
- Usernames are not case-sensitive and cannot be changed after creation.
- Users are deactivated, never deleted.
