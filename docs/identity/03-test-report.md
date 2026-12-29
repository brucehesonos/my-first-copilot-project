# Identity & Roles – Test Report

Suite: `tests\Erp.Tests` (xUnit). The fixture launches the built `Erp.Web.dll` on `http://localhost:5200` in Development against a throwaway database `ErpDb_Test`, created via migrations and dropped at the end. The real `ErpDb` is never touched. Run with `dotnet test tests\Erp.Tests` (build `Erp.Web` first; the test project references it).

**Result: 45 tests, 44 PASS, 1 FAIL (AC15b – real defect DEF-01).**

## Summary

| Requirement / AC | Test | Result |
|---|---|---|
| AC-1 | AC01_* | PASS |
| AC-2 (parametrised) | AC02_* | PASS |
| AC-3 generic login failure message | AC03_Wrong_password_gives_generic_message_… | PASS |
| AC-4 lockout after 5 failures, admin unlock | AC04_* | PASS |
| AC-5 seeded admin forced to change password | AC05_* | PASS |
| AC-6 / AC-6b | AC06_*, AC06b_* | PASS |
| AC-7 Viewer read-only (403 on Create/Edit/Delete) | AC07_* | PASS |
| AC-8 | AC08_* | PASS |
| AC-9 deactivated user rejected | AC09_* | PASS |
| AC-10 | AC10_* | PASS |
| AC-11 | AC11_* | PASS |
| AC-12 | AC12_* | PASS |
| AC-13 | AC13_* | PASS |
| AC-14 | AC14_* | PASS |
| AC-15 anti-forgery token missing -> 400 | AC15_Posts_without_antiforgery_token_return_400 | PASS |
| AC-15 (POST with a `Code` field) | AC15b_DEF01_Master_data_post_with_Code_field_and_no_token_returns_400 | **FAIL (DEF-01)** |
| ID-01 no self-registration | ID01_* | PASS |
| ID-10 seeded roles/permission matrix | ID10_* | PASS |
| ID-11/ID-16 master-data matrix per role (Viewer, Purchasing, Sales, Warehouse, Finance, Administrator) | ID16_Master_data_permission_matrix_per_role (x6) | PASS |
| Admin CRUD, custom `MasterData.Manage` role, immediate role-change effect | ExtraTests | PASS |
| Manage implies View, role validation | ExtraTests | PASS |
| User-create validation, audit fields, stale concurrency stamp, search, 404 | ExtraTests | PASS |
| Reset password, lockout clear | ExtraTests | PASS |
| Header shows full name, sign-out, login validation | ExtraTests | PASS |
| Anonymous access, forced change flow, ReturnUrl local/external (no open redirect) | ExtraTests | PASS |
| Change-own-password errors | ExtraTests | PASS |
| Non-admin POST to Users/Roles -> 403; last-admin and system-role protection | ExtraTests | PASS |
| ID-15 security-event logging | ExtraTests | PASS |

Exploratory checks (HTML: no New/Edit/Delete for Viewer, menu visibility per role, 403 page content, header full name) are covered by the assertions above.

## Defects

**DEF-01 – Medium: invalid HTTP status `0` on POST with a `Code` form field and no valid anti-forgery token.**
- Steps: signed in as admin, `POST /Customers/Create` with fields `Code=X&Name=x` and no `__RequestVerificationToken`.
- Expected: 400 with the error page. Actual: the response status line is `HTTP/1.1 0`, which clients reject (`HttpRequestException: invalid status line`).
- Likely cause: `Program.cs` status-code re-execute (`/Home/StatusPage?code={0}`). The already-parsed form value `Code` is bound to `StatusPage(int code)` ahead of the query string, so `Response.StatusCode = code` becomes 0 or is garbage. It affects any master-data form with a `Code` field when a 400, 403 or 404 occurs on POST.
- Fix suggestion: rename the action parameter (e.g. `statusCode`) and bind it with `[FromQuery]`.
- Not seen with forms that have no `Code` field (Users/Roles/Account).

Observations (low or by design):
- OBS-1 (Low): `Users/Edit` binds `IsActive` to its default `true` when the field is missing. Browser forms send a hidden `false`, so only non-browser clients are affected.
- OBS-2 (Info): anonymous requests to unknown URLs get 302 to Login rather than 404 (fallback authorization policy).
- OBS-3 (Testability): `Program` is internal, so `WebApplicationFactory<Program>` is not usable. Add `public partial class Program {}` to enable in-process tests.

## Coverage gaps
- Remember-me cookie persistence and cookie expiry; real 15-minute lockout expiry (timed).
- Client-side JavaScript of the permission matrix; accessibility; responsive layout.
- Production exception handler and HTTPS redirect behaviour.
- Paging with more than 20 users; concurrency under parallel load.
- Entities beyond Customers and UnitsOfMeasure were tested only for the permission matrix via the shared controller.

## Recommendation
**Conditional GO.** All 15 acceptance criteria pass. The one failure (DEF-01) is a real defect, but it needs a missing or invalid token on a master-data POST, so it is not reachable from normal UI use. Fix it before release (a one-line change) and re-run AC15b.

## Re-test
DEF-01 fixed (HomeController.StatusPage binds code from the query string only). Full suite re-run: 45/45 pass. Final recommendation: GO.
