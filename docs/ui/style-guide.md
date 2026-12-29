# ERP UI Style Guide (Tabler)

Owner: UI Designer. Decision: restyle the whole app with **Tabler** (MIT, Bootstrap 5 based), **left vertical sidebar** shell, clean/simple look, all pages incl. Login. Visual change only: fields, validation text, permissions and behaviours in `docs\identity\02-ui-design.md` stay as is (its "Bootstrap defaults only / Style:" line is superseded by this guide).

Verified against npm `@tabler/core` **1.8.7** and `@tabler/icons-webfont` **3.63.0** (pin these versions). Tabler CSS variables are prefixed `--tblr-`; theme via `data-bs-theme` on `<html>`/containers.

## 1. Assets (vendored, no CDN)

Dev step (Frontend/Dev, one-off, not at runtime): `npm pack @tabler/core@1.8.7 @tabler/icons-webfont@3.63.0` in a folder outside the repo, extract, copy:

| Source (in package) | Destination in `src\Erp.Web\wwwroot\lib\tabler\` |
|---|---|
| `@tabler/core` `dist\css\tabler.min.css` | `css\tabler.min.css` |
| `@tabler/core` `dist\js\tabler.min.js` (Bootstrap 5 bundle incl. Popper — **replaces** `bootstrap.bundle.min.js`) | `js\tabler.min.js` |
| `@tabler/icons-webfont` `dist\tabler-icons.min.css` | `icons\tabler-icons.min.css` |
| `@tabler/icons-webfont` `dist\fonts\tabler-icons.*.woff2` (the 51 split files only; skip `-200/-300/-outline/-filled`, `.ttf`, `.woff`) | `icons\fonts\` (keeps the CSS-relative `./fonts/` URLs working) |
| `@tabler/core` `LICENSE`, icons `LICENSE` | `LICENSE-tabler.txt`, `LICENSE-tabler-icons.txt` |

Notes: `tabler.min.css` has no external font/URL dependencies (uses a system font stack, SVG data-URIs only). Do **not** vendor `tabler-vendors`, `tabler-flags`, `tabler-payments`, `tabler-socials`, `tabler-themes`, apexcharts/maps (unused). Add a `libman.json`/README line recording versions. Keep `lib\jquery`, `lib\jquery-validation`, `lib\jquery-validation-unobtrusive` (needed). Remove `lib\bootstrap` from the layout once Tabler is in (Tabler already contains Bootstrap 5 CSS/JS; never load both). Delete `_Layout.cshtml.css` (scoped sidebar/navbar styles) and Bootstrap-specific rules in `site.css`; keep `site.css` only for the few app tokens in section 5.

Files referenced by layouts (order matters):

```html
<link rel="stylesheet" href="~/lib/tabler/css/tabler.min.css" asp-append-version="true" />
<link rel="stylesheet" href="~/lib/tabler/icons/tabler-icons.min.css" asp-append-version="true" />
<link rel="stylesheet" href="~/css/site.css" asp-append-version="true" />
<!-- end of body -->
<script src="~/lib/jquery/dist/jquery.min.js"></script>
<script src="~/lib/tabler/js/tabler.min.js" asp-append-version="true"></script>
<script src="~/js/site.js" asp-append-version="true"></script>
@await RenderSectionAsync("Scripts", required: false)
```
`tabler.min.js` goes at end of body (it auto-inits dropdowns/collapse). Icons: `<i class="ti ti-users" aria-hidden="true"></i>`. Also keep `<script type="importmap">` removed (not needed). IIS: ensure `.woff2` MIME (`font/woff2`) is mapped (default on IIS 10; add to `web.config` `staticContent` if missing).

Icons used: `ti-home`, `ti-database`, `ti-package`, `ti-category`, `ti-ruler-measure`, `ti-users`, `ti-truck`, `ti-shield-lock`, `ti-user-cog`, `ti-key`, `ti-logout`, `ti-plus`, `ti-search`, `ti-pencil`, `ti-trash`, `ti-lock`, `ti-lock-open`, `ti-alert-triangle`, `ti-circle-check`, `ti-info-circle`, `ti-ban`, `ti-user`. (If an icon name does not exist in 3.63, use the closest in the glyph list `tabler-icons.html`.)

## 2. App shell (`_Layout.cshtml`)

Vertical sidebar (dark, `data-bs-theme="dark"`) + light content. Sidebar collapses to the top with a hamburger below `lg` (`navbar-expand-lg`). Anonymous / `MustChangePassword` users get the sidebar with brand only (no groups), as today.

```html
<body>
<div class="page">
  <aside class="navbar navbar-vertical navbar-expand-lg" data-bs-theme="dark">
    <div class="container-fluid">
      <button class="navbar-toggler" type="button" data-bs-toggle="collapse" data-bs-target="#sidebar-menu"
              aria-controls="sidebar-menu" aria-expanded="false" aria-label="Toggle navigation"><span class="navbar-toggler-icon"></span></button>
      <h1 class="navbar-brand navbar-brand-autodark">
        <a asp-controller="Home" asp-action="Index"><i class="ti ti-building-factory-2 me-2" aria-hidden="true"></i>Erp.Web</a>
      </h1>
      <div class="collapse navbar-collapse" id="sidebar-menu">
        <partial name="_NavMenu" />
      </div>
    </div>
  </aside>
  <div class="page-wrapper">
    <header class="navbar navbar-expand-md d-print-none"><div class="container-xl">
      <div class="navbar-nav flex-row ms-auto"> <!-- user menu, section below (only when Ctx.IsLoaded) --> </div>
    </div></header>
    <div class="page-body"><div class="container-xl">
      <partial name="_Flash" />
      @RenderBody()
    </div></div>
    <footer class="footer footer-transparent d-print-none"><div class="container-xl">
      <div class="text-secondary">&copy; 2026 Erp.Web · <a asp-controller="Home" asp-action="Privacy" class="link-secondary">Privacy</a></div>
    </div></footer>
  </div>
</div>
```
Page header goes inside each view at the top of `page-body` content (section "Page header" below). `_Flash` moves into the layout (remove per-view `<partial name="_Flash"/>`; auth layout also renders it).

**Sidebar `_NavMenu`** (same permission checks: `Ctx.Has(Permissions.MasterDataView)`, `Ctx.Has(Permissions.SecurityManage)`, `!Ctx.MustChangePassword`). Groups are always-expanded sections with a small caption (simple, no nested dropdowns). Active item = `class="nav-link active"` computed from `ViewContext.RouteData.Values["controller"]` (helper `string Active(params string[] c) => c.Contains(controller, StringComparer.OrdinalIgnoreCase) ? "active" : ""`; Home active on `Home`).

```html
<ul class="navbar-nav pt-lg-3" aria-label="Main">
  <li class="nav-item"><a class="nav-link @Active("Home")" asp-controller="Home" asp-action="Index">
      <span class="nav-link-icon d-md-none d-lg-inline-block"><i class="ti ti-home" aria-hidden="true"></i></span>
      <span class="nav-link-title">Home</span></a></li>

  @if (Ctx.Has(Permissions.MasterDataView)) {
  <li class="nav-item mt-2"><div class="nav-link text-uppercase text-secondary fs-5 fw-bold disabled" role="presentation">Master Data</div></li>
  <li class="nav-item"><a class="nav-link @Active("Items")" asp-controller="Items" asp-action="Index">
      <span class="nav-link-icon d-md-none d-lg-inline-block"><i class="ti ti-package" aria-hidden="true"></i></span><span class="nav-link-title">Items</span></a></li>
  <!-- ItemCategories ti-category · UnitsOfMeasure ti-ruler-measure · Customers ti-users · Suppliers ti-truck, same markup -->
  }
  @if (Ctx.Has(Permissions.SecurityManage)) {
  <li class="nav-item mt-2"><div class="nav-link text-uppercase text-secondary fs-5 fw-bold disabled" role="presentation">Administration</div></li>
  <!-- Users ti-user-cog · Roles ti-shield-lock -->
  }
</ul>
```
Use `aria-current="page"` on the active link. Anonymous/forced-change: render nothing (or only Home hidden) — same condition as today.

**Top header user menu** (replaces old right nav; show when `User.Identity.IsAuthenticated && Ctx.IsLoaded`):

```html
<div class="nav-item dropdown">
  <a href="#" class="nav-link d-flex lh-1 text-reset p-0" data-bs-toggle="dropdown" aria-label="User menu" aria-haspopup="true">
    <span class="avatar avatar-sm">@Ctx.FullName.Substring(0,1).ToUpper()</span>
    <div class="ps-2 d-none d-xl-block"><div class="text-truncate" style="max-width:14rem">@Ctx.FullName</div></div>
  </a>
  <div class="dropdown-menu dropdown-menu-end dropdown-menu-arrow">
    @if (!Ctx.MustChangePassword) { <a class="dropdown-item" asp-controller="Account" asp-action="ChangePassword"><i class="ti ti-key me-2" aria-hidden="true"></i>Change password</a><div class="dropdown-divider"></div> }
    <form asp-controller="Account" asp-action="Logout" method="post"><button class="dropdown-item"><i class="ti ti-logout me-2" aria-hidden="true"></i>Sign out</button></form>
  </div>
</div>
```
Sign out stays a POST form with antiforgery token (tag helper).

**Page header** (every index/form page; replaces `d-flex … h1.h3`):

```html
<div class="page-header d-print-none"><div class="row align-items-center">
  <div class="col"><div class="page-pretitle">Master Data</div><h2 class="page-title">@ViewData["Title"]</h2></div>
  <div class="col-auto ms-auto"><a asp-action="Create" class="btn btn-primary"><i class="ti ti-plus me-1" aria-hidden="true"></i>New</a></div>
</div></div>
```
One `h1` per page rule: the sidebar brand is a non-heading-semantic wrapper → in the layout use `<div class="navbar-brand navbar-brand-autodark">` (not h1) and keep the page title as `<h1 class="page-title">` (Tabler styles `.page-title` regardless of tag). Use `page-pretitle` only when a group name is meaningful (Master Data / Administration / Account); omit otherwise. Primary action: at most one `btn-primary`, right side. Secondary header actions (e.g. Reset password, Unlock on user edit) use `btn btn-outline-secondary btn-sm` or `btn-ghost-secondary` in `col-auto`.

## 3. Auth layout (`_AuthLayout.cshtml`)

New layout for `Account/Login`, forced `ChangePassword` (when `Model.Forced`), and anonymous `AccessDenied`. Set in the view: `Layout = "_AuthLayout";`. (Normal-variant Change Password uses the app shell.) No sidebar/header. Same asset set, `body class="d-flex flex-column"`.

```html
<body class="d-flex flex-column">
<div class="page page-center">
  <div class="container container-tight py-4">
    <div class="text-center mb-4"><a asp-controller="Home" asp-action="Index" class="navbar-brand navbar-brand-autodark">
      <i class="ti ti-building-factory-2 me-2" aria-hidden="true"></i>Erp.Web</a></div>
    <partial name="_Flash" />
    @RenderBody()
    <div class="text-center text-secondary mt-3 small">&copy; 2026 Erp.Web</div>
  </div>
</div>
<scripts as in section 1>
```
Login body:
```html
<div class="card card-md"><div class="card-body">
  <h1 class="h2 text-center mb-4">Sign in</h1>
  @* ModelState error → <div class="alert alert-danger" role="alert"> (section 4 Alerts) *@
  <form method="post" autocomplete="off" novalidate>
    <input type="hidden" asp-for="ReturnUrl" />
    <div class="mb-3"><label asp-for="UserName" class="form-label">Username</label><input asp-for="UserName" class="form-control" autofocus autocomplete="username" autocapitalize="none" spellcheck="false" /><span asp-validation-for="UserName" class="invalid-feedback d-block"></span></div>
    <div class="mb-3"><label asp-for="Password" class="form-label">Password</label><input asp-for="Password" class="form-control" autocomplete="current-password" /><span asp-validation-for="Password" class="invalid-feedback d-block"></span></div>
    <div class="mb-3"><label class="form-check"><input asp-for="RememberMe" class="form-check-input" /><span class="form-check-label">Remember me</span></label></div>
    <div class="form-footer"><button class="btn btn-primary w-100">Sign in</button></div>
  </form>
</div></div>
```
(Keep `novalidate` off if client validation script is used — unobtrusive validation works without it; remove `novalidate` from the snippet if it breaks messages. Default: omit it.) Forced Change Password: same card, `h1.h2` "Change password", `alert alert-warning` banner inside card, fields as section 4 forms, buttons: primary full width, plus a secondary "Sign out" `btn btn-link` POST form (header is absent in this layout, so Sign out must be offered on the card). AccessDenied anonymous: card with icon (see Access Denied).

## 4. Components

### Alerts / flash (`_Flash`)
Dismissible, icon, `role` set (success `status`, error `alert`):
```html
@if (TempData["Success"] is string ok) {
<div class="alert alert-success alert-dismissible" role="status"><div class="d-flex"><div><i class="ti ti-circle-check alert-icon" aria-hidden="true"></i></div><div>@ok</div></div><a class="btn-close" data-bs-dismiss="alert" aria-label="Close"></a></div> }
@if (TempData["Error"] is string err) {
<div class="alert alert-danger alert-dismissible" role="alert"><div class="d-flex"><div><i class="ti ti-alert-circle alert-icon" aria-hidden="true"></i></div><div>@err</div></div><a class="btn-close" data-bs-dismiss="alert" aria-label="Close"></a></div> }
```
Inline notices: `alert alert-warning` (forced password banner, reset-password warning), `alert alert-info` (system role), `alert alert-danger` (login/model errors). Not dismissible unless flash.

### List page (card + table)
```html
<div class="card">
  <div class="card-header">
    <form method="get" class="d-flex w-100 gap-2" role="search">
      <div class="input-icon flex-grow-1" style="max-width:24rem">
        <span class="input-icon-addon"><i class="ti ti-search" aria-hidden="true"></i></span>
        <input name="search" value="@Model.Search" class="form-control" placeholder="Search code or name" aria-label="Search code or name" />
      </div>
      <button class="btn">Search</button>
      @if (!string.IsNullOrWhiteSpace(Model.Search)) { <a asp-action="Index" class="btn btn-link">Clear</a> }
    </form>
  </div>
  <div class="table-responsive">
    <table class="table card-table table-vcenter table-hover text-nowrap">
      <caption class="visually-hidden">Users</caption>
      <thead><tr><th scope="col">…</th><th scope="col" class="w-1"><span class="visually-hidden">Actions</span></th></tr></thead>
      <tbody>…</tbody>
    </table>
  </div>
  <div class="card-footer d-flex align-items-center"> <!-- pagination --> </div>
</div>
```
Drop `table-striped`/`table-sm`; use `table-hover`. Row actions (`td class="text-end"`): ghost icon buttons with text for a11y, never `|` separators:
```html
<a asp-action="Edit" asp-route-id="@id" class="btn btn-sm btn-ghost-primary"><i class="ti ti-pencil me-1" aria-hidden="true"></i>Edit</a>
<a asp-action="Delete" asp-route-id="@id" class="btn btn-sm btn-ghost-danger"><i class="ti ti-trash me-1" aria-hidden="true"></i>Delete</a>
```
Reset password: `btn btn-sm btn-ghost-secondary`; Unlock (inline POST form, `d-inline`): `btn btn-sm btn-ghost-warning` with `ti-lock-open`. Disabled delete (role in use): `<span class="btn btn-sm disabled" aria-disabled="true" title="In use by N user(s)">Delete</span>`. Username link in Users: `<a class="fw-bold">` kept. Inactive user row: `class="text-secondary"`. Read-only notice (`!canManage`): `<div class="text-secondary small mb-3">You have read-only access.</div>`.

**Pagination** (replaces the `<nav><ul class="pagination">`, in `card-footer`):
```html
<p class="m-0 text-secondary">Page <b>@Model.Page</b> of <b>@Model.TotalPages</b></p>
<ul class="pagination m-0 ms-auto">
  <li class="page-item @(Model.Page==1?"disabled":"")"><a class="page-link" asp-action="Index" asp-route-search="@Model.Search" asp-route-page="@(Model.Page-1)" aria-label="Previous"><i class="ti ti-chevron-left" aria-hidden="true"></i></a></li>
  @for (…) { <li class="page-item @(i==Model.Page?"active":"")"><a class="page-link" … @(i==Model.Page?"aria-current=page":"")>@i</a></li> }
  <li class="page-item @(Model.Page==Model.TotalPages?"disabled":"")">…chevron-right, aria-label="Next"…</li>
</ul>
```
Render the footer only when `TotalPages > 1`. Extract to partial `_Pager` (model: page, total, search) to avoid triple duplication.

**Empty state** (when no rows; replace the "No records" row; render inside the card instead of the table):
```html
<div class="empty"><div class="empty-icon"><i class="ti ti-database-off" aria-hidden="true"></i></div>
  <p class="empty-title">No records</p>  <!-- Users: "No users found." / "No users match 'x'." keep existing text -->
  <p class="empty-subtitle text-secondary">Try a different search.</p>   <!-- only when searching -->
  @if (canManage) { <div class="empty-action"><a asp-action="Create" class="btn btn-primary">New</a></div> }</div>
```

### Status badges (`_StatusBadges`, `_RoleChips`, roles list)
Use Tabler "light" (`-lt`) badges (restrained, readable); text is always shown (colour never the only cue):
| State | Markup |
|---|---|
| Active | `<span class="badge bg-success-lt">Active</span>` |
| Inactive | `<span class="badge bg-secondary-lt">Inactive</span>` |
| Locked until HH:mm | `<span class="badge bg-warning-lt" title="…"><i class="ti ti-lock me-1" aria-hidden="true"></i>Locked until HH:mm</span>` (lock indicator; on forms `Locked`) |
| Must change password | `<span class="badge bg-info-lt">Must change password</span>` |
| System role | `<span class="badge bg-dark text-dark-fg">System</span>` (or `bg-secondary-lt` if contrast fails) |
| Role chip | `<span class="badge bg-primary-lt me-1">@r</span>`; Administrator chip `badge bg-dark text-dark-fg me-1`; none: `<span class="text-secondary">None</span>` |
| Permission chip (roles list) | `<span class="badge badge-outline text-secondary me-1">@p</span>`, "+N more" `text-secondary small` |
Wrap multiple badges in `<div class="d-flex flex-wrap gap-1">` instead of `me-1`.

### Forms
Card per form; width via grid column on the card (`col-md-8 col-lg-6`; roles form `col-lg-8`; login uses `container-tight`). Labels above inputs (`form-label`; required: `form-label required` — Tabler adds the red `*` itself, so **drop the literal " *" from labels** and drop the "* required" paragraph in favour of a single `text-secondary small` "Fields marked * are required." only if the CSS `*` is shown; keep `aria-required="true"` on inputs). Help text `form-hint`. Buttons footer right-aligned.

```html
<form method="post" class="card">
  <div class="card-header"><h3 class="card-title">Details</h3></div>
  <div class="card-body">
    <div asp-validation-summary="ModelOnly" class="alert alert-danger" role="alert"></div>
    <div class="mb-3"><label asp-for="FullName" class="form-label required">Full name</label>
      <input asp-for="FullName" class="form-control" aria-required="true" />
      <span asp-validation-for="FullName" class="invalid-feedback d-block"></span></div>
    <div class="mb-3"><label asp-for="Password" class="form-label required">Initial password</label>
      <input asp-for="Password" class="form-control" aria-describedby="pwd-help" />
      <div id="pwd-help" class="form-hint"><partial name="_PasswordPolicyHelp" /></div>…</div>
    <div class="mb-3"><label class="form-check form-switch"><input asp-for="IsActive" class="form-check-input" /><span class="form-check-label">Active</span></label>
      <div class="form-hint">Inactive users cannot sign in…</div></div>
    <div class="mb-3"><div class="form-label required">Roles</div> <!-- fieldset/legend kept for a11y -->
      <label class="form-check"><input type="checkbox" class="form-check-input" name="SelectedRoleIds" value="@r.Id" …/><span class="form-check-label">@r.Name <span class="text-secondary small">@r.Description</span></span></label></div>
  </div>
  <div class="card-footer text-end"><a asp-action="Index" class="btn btn-link">Cancel</a><button class="btn btn-primary">Save</button></div>
</form>
```
- Placement: Cancel (`btn btn-link`) left of Save, both right-aligned in `card-footer text-end`; Save is the only `btn-primary`. Login/forced password: full-width primary.
- Readonly (Username on edit): `form-control` + `readonly` (Tabler styles readonly grey; remove `bg-light`). Disabled fields keep `disabled`.
- Boolean fields: single checkbox `form-check`; **settings-like flags (Active) use `form-switch`**. Selects `form-select`. Use `fieldset`+`legend class="form-label"` for checkbox groups (Roles, Permissions).
- Crud Form: same card; keep `Html.CheckBox(... "form-check-input")` inside `<label class="form-check">`; `Html.ValidationMessage(name, "", new { @class = "invalid-feedback d-block" })`.
- Edit user header: title row with page-header actions; badges + audit line under the title as `<div class="text-secondary mb-3">` badges then `@Model.AuditLine`.

### Delete confirmation (`Crud/Delete`, `Roles/Delete`)
Centred small card, danger accent, POST form kept:
```html
<div class="card col-md-6 col-lg-5"><div class="card-status-top bg-danger"></div>
  <div class="card-body"><h2 class="card-title">Delete role 'X'?</h2><p class="text-secondary mb-0">This cannot be undone.</p></div>
  <div class="card-footer text-end"><form method="post"><a asp-action="Index" class="btn btn-link">Cancel</a><button type="submit" class="btn btn-danger">Delete</button></form></div></div>
```
Crud: text "Are you sure you want to delete **Code - Name**?". Danger button only here; Cancel first/left of it.

### Permission matrix (`_PermissionMatrix`)
Keep `data-permission-matrix`, `data-view`, `data-manage` attributes and `permission-matrix.js` unchanged (behaviour). Visual: inside `div class="card"` → `card-header` (legend) → `table-responsive` → `table table-vcenter card-table text-center`; header row `Module | View | Manage`; checkboxes `form-check-input m-0` (centred cell); `<th scope="row" class="text-start fw-normal">`; `-` cells `text-secondary`. Read-only (system role): same, all checked + `disabled` (Tabler renders them dimmed); add `<div class="card-footer text-secondary small">` for both existing help lines (`form-hint`). Keep `<fieldset>` wrapper and visible legend (`legend class="form-label"` outside card).

### Access Denied / Error / Not found / Privacy / Home
Use the `empty` component centred (inside app shell, or `_AuthLayout` if anonymous):
```html
<div class="empty"><div class="empty-icon"><i class="ti ti-lock" aria-hidden="true"></i></div>
 <p class="empty-title">Access denied</p><p class="empty-subtitle text-secondary">You do not have permission to view this page. Ask an administrator to grant you access.</p>
 <div class="empty-action d-flex gap-2 justify-content-center"><a asp-controller="Home" asp-action="Index" class="btn btn-primary">Go to Home</a><form asp-controller="Account" asp-action="Logout" method="post"><button class="btn">Sign out</button></form></div></div>
```
- Error: icon `ti-alert-triangle` (text-danger), title "Something went wrong", subtitle "An error occurred while processing your request.", Request ID as `<code>`; the Development-mode explanatory block becomes `alert alert-info` shown only in Development (`@if (hostEnv.IsDevelopment())` fallback: keep text but in `text-secondary small`). Button "Go to Home".
- Not found: icon `ti-error-404`, "Page not found", button Go to Home.
- Privacy: `card` > `card-body` with existing text. Home/Index: replace template text with `card` welcome ("Welcome, @Ctx.FullName" + short hint); optional `row row-cards` shortcut cards linking to the user's permitted modules (same permission checks). No dashboards/charts yet.

## 5. Design tokens

Restrained: one primary, neutrals, semantic colours only for state. Override in `site.css` (loaded after Tabler):
```css
:root, [data-bs-theme=light] {
  --tblr-primary: #206bc4;         /* Tabler default blue; single brand colour */
  --tblr-primary-rgb: 32,107,196;
  --tblr-font-sans-serif: "Segoe UI", system-ui, -apple-system, Roboto, "Helvetica Neue", Arial, sans-serif; /* offline-safe, no webfont */
  --tblr-body-font-size: .875rem;   /* Tabler default 14px */
  --tblr-border-radius: 4px;
}
```
| Token | Value / class |
|---|---|
| Sidebar | dark (`data-bs-theme="dark"`), width Tabler default (15rem) |
| Page bg | Tabler default light grey (`--tblr-body-bg`); cards white |
| Success / Warning / Danger / Info | Tabler defaults (`success`, `warning`, `danger`, `info`); used only for state |
| Neutral text | `text-secondary` (muted), body default for content |
| Typography | system sans stack; `page-title` (h1) ~1.25rem/600; card titles `card-title`; body 14px; no custom webfonts |
| Spacing | Tabler/Bootstrap scale: form groups `mb-3`; section gaps `mb-3`/`my-3`; card padding default; inline button gaps `gap-2`; page-body padding via `page-body` |
| Radius/shadow | Tabler defaults (small radius, subtle card shadow); no gradients, no custom shadows |
| Density | default table rows (not `table-sm`) for touch-friendliness |
Dark mode: not offered (do not vendor `tabler-themes`/theme toggle).

## 6. Accessibility and responsive rules
- WCAG 2.1 AA: contrast ≥ 4.5:1; `-lt` badges and `text-secondary` on white pass; never rely on colour alone (badges have text, lock icon has text).
- Icons are decorative: `aria-hidden="true"`; icon-only buttons need `aria-label`. All row actions carry visible text.
- Landmarks: `<aside>` nav (`aria-label="Main"` on the `ul`), `<header>`, `<main>` wrapping `@RenderBody()` (`<div class="page-body"><main class="container-xl" id="main">`), `<footer>`. Add a "Skip to content" link first in body: `<a class="visually-hidden-focusable" href="#main">Skip to content</a>`.
- Exactly one `h1` per page (`.page-title`). Tables keep `caption.visually-hidden` and `th scope`.
- Visible focus: do not remove Tabler's focus ring. Tab order = DOM order; sidebar toggler has `aria-expanded`.
- Validation: keep `aria-required`, `aria-describedby` for hints; error summaries `role="alert"`; flash errors `role="alert"`.
- Responsive: sidebar becomes top bar + hamburger `< lg` (992px); tables inside `.table-responsive` (horizontal scroll, `text-nowrap`); forms use `col-md-8 col-lg-6` (full width on phones); page-header action stays on the same row (`col-auto`); pagination may wrap (`flex-wrap`). Test at 360, 768, 1280 px and 200% zoom. Print: `d-print-none` on sidebar/header/actions.
- No inline scripts/styles beyond the single `max-width` snippets noted; JS only `tabler.min.js`, jQuery, validation, `permission-matrix.js`.

## 7. Validation styling (jquery-unobtrusive-validation + Tabler)

Problem: unobtrusive validation toggles `input-validation-error` / `field-validation-error` / `validation-summary-errors`, not Bootstrap's `is-invalid`. Solution: `site.css` mappings + a tiny `site.js` hook.

Server-side (no JS needed) — the tag helpers emit `input-validation-error` on invalid inputs and `field-validation-error` on message spans. Map in `site.css`:
```css
.input-validation-error { border-color: var(--tblr-form-invalid-color, var(--tblr-danger)); }
.input-validation-error:focus { box-shadow: 0 0 0 .25rem rgba(var(--tblr-danger-rgb), .25); }
.form-check-input.input-validation-error { border-color: var(--tblr-danger); }
span.field-validation-error, .invalid-feedback.field-validation-error { display:block; color: var(--tblr-danger); font-size: .875em; margin-top: .25rem; }
.field-validation-valid:empty { display:none; }
.validation-summary-errors ul { margin:0; padding-left:1.25rem; }
.validation-summary-valid { display:none; }
```
Client-side: in `site.js`, after validation scripts load, make the plugin also toggle Bootstrap classes:
```js
(function ($) {
  $(function () {
    var v = $.validator; if (!v) return;
    v.setDefaults({
      errorClass: "input-validation-error is-invalid",
      validClass: "valid",
      highlight: function (el, err) { $(el).addClass(err).removeClass("valid"); },
      unhighlight: function (el, err) { $(el).removeClass(err); }
    });
    // unobtrusive builds its own settings: re-apply highlight classes on existing forms
    $("form").each(function () { var s = $(this).data("validator"); if (s) { s.settings.errorClass = "input-validation-error is-invalid"; } });
  });
})(jQuery);
```
(If the dev finds unobtrusive overrides `errorClass`, fall back to the CSS-only mapping above, which is sufficient; `is-invalid` is optional polish.) Messages: always `<span asp-validation-for class="invalid-feedback d-block">` (or `text-danger` is acceptable but use one convention: `invalid-feedback d-block`). Validation summary: `ModelOnly` summaries render as `<div asp-validation-summary="ModelOnly" class="alert alert-danger" role="alert">`; when empty it gets `validation-summary-valid` (hidden by CSS above, so no empty red box). Policy errors (one `<li>` per rule) fit in `.validation-summary-errors ul`. Server-rendered invalid inputs may additionally carry `class="form-control @(ViewData.ModelState[nameof(Model.X)]?.Errors.Count > 0 ? "is-invalid" : "")"` — not required.

## 8. Page-by-page checklist

Global: replace layout/assets; delete `_Layout.cshtml.css`; move `_Flash` to layouts; remove literal `*` from labels (use `required`); icon use; extract `_Pager`.

| View | Changes |
|---|---|
| `Shared\_Layout.cshtml` | Section 2 shell; Tabler assets; skip link; footer; remove Bootstrap CDN/lib and importmap; `main` landmark |
| `Shared\_AuthLayout.cshtml` (new) | Section 3 |
| `Shared\_NavMenu.cshtml` | Sidebar groups Home / Master Data / Administration with icons, `Active()`; same permission/MustChangePassword logic; user dropdown moves to header (split into `_UserMenu.cshtml` partial) |
| `Shared\_Flash.cshtml` | Dismissible icon alerts (section 4) |
| `Shared\_StatusBadges.cshtml` | `bg-*-lt` badges + lock icon, wrapped in flex gap |
| `Shared\_RoleChips.cshtml` | `badge bg-primary-lt` / Administrator `bg-dark`; "None" `text-secondary` |
| `Shared\_PermissionMatrix.cshtml` | Card + `table-vcenter card-table`; same data attributes |
| `Shared\_PasswordPolicyHelp.cshtml` | Unchanged text (rendered inside `form-hint`) |
| `Shared\_ValidationScriptsPartial.cshtml` | Unchanged; `site.js` adds section 7 hook; `site.css` adds mappings |
| `Shared\Crud\Index.cshtml` | Page header (+New), card with search (`input-icon`), `card-table`, row action ghost buttons, `_Pager`, empty state; Yes/No booleans as `badge bg-success-lt`/`bg-secondary-lt` |
| `Shared\Crud\Form.cshtml` | Card form, `required` labels, `form-check`/`form-switch`, `invalid-feedback d-block`, footer buttons |
| `Shared\Crud\Delete.cshtml` | Danger status card (section 4) |
| `Shared\Error.cshtml` | Empty-state error page; dev note only in Development |
| `Account\Login.cshtml` | `_AuthLayout`, `card card-md`, `container-tight`, alerts for model/flash errors |
| `Account\ChangePassword.cshtml` | Forced → `_AuthLayout` card + Sign out link; normal → app shell card form (`col-md-8 col-lg-6`), Cancel link only when not forced |
| `Account\AccessDenied.cshtml` | Empty-state; layout = `_AuthLayout` when anonymous else app shell |
| `Home\Index.cshtml` | Welcome card replacing template text; permitted-module shortcuts (optional) |
| `Home\Privacy.cshtml` | Card with existing text |
| `Home\NotFound.cshtml` | Empty-state 404 |
| `Users\Index.cshtml` | Page header (New user), card + search, columns unchanged, badge partials, ghost action buttons (Edit/Reset password/Unlock POST), pager, empty-state messages unchanged |
| `Users\Form.cshtml` | Page header with Reset password/Unlock actions; badges + audit line; card form; roles checkbox group; Active as `form-switch`; "only active Administrator" hints as `form-hint`; hidden inputs unchanged |
| `Users\ResetPassword.cshtml` | Title "Reset password" + user subtitle (`page-pretitle` = username/full name), `alert-warning` banner, card form |
| `Roles\Index.cshtml` | Page header (New role), card table, System badge, permission outline chips, View/Edit/Delete ghost buttons (Delete disabled when in use), empty state not needed |
| `Roles\Form.cshtml` | Card form, `alert-info` for system role, permission-matrix card, footer buttons (system: single `Back` primary) |
| `Roles\Delete.cshtml` | Danger status card |
| `_ViewImports`, `_ViewStart` | No visual change (default layout stays `_Layout`) |

Out of scope: any controller/model/permission/validation-text change, new pages, charts, dark mode, CDN usage.
