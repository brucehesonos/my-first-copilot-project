# Inventory: UI Design

Owner: UI Designer. Version 1.0. Inputs: `01-business-requirements.md` v1.0 (approved), `docs/ui/style-guide.md` (Tabler, left sidebar), `docs/identity/02-ui-design.md` (format), existing views (`Shared/_NavMenu`, `Shared/Crud/*`, `_Flash`, `_Pager`, `_StatusBadges`, Items/Customers/Roles).
Nothing here adds custom CSS beyond `site.css` tokens; all components are stock Tabler/Bootstrap 5.

## 0. Conventions (apply to every screen)

- **Page header:** `page-header` > `page-pretitle` "Inventory" + `h1.page-title`; at most one `btn btn-primary` in `col-auto` on the right (with `ti-plus`); secondary header actions `btn btn-outline-secondary btn-sm`.
- **List pages:** `card` > `card-header` (search/filter `form method="get" role="search"`, `Search` button, `Clear` link) > `table-responsive` > `table table-vcenter card-table table-hover text-nowrap` > `card-footer` with `_Pager` (25/page, NFR 7a). Numeric columns right-aligned (`text-end`, `tabular-nums` via `font-feature-settings` is not needed; plain right-align).
- **Forms:** card per form, `col-md-8 col-lg-6` (document forms and grids use full width `col-12`); `form-label` / `form-label required` (CSS asterisk, no literal `*`), `form-hint` help, `text-danger` messages (`span asp-validation-for`), `aria-required="true"`. Footer buttons right-aligned: `Save` (`btn btn-primary`), `Cancel` (`btn btn-link`). All POST forms carry the antiforgery token.
- **Feedback:** `_Flash` (`TempData["Success"]`/`["Error"]`). Posting/validation failures that concern a document use a model-level `alert alert-danger role="alert"` list at the top of the form (one `<li>` per failed line, "Line 2: ..."), because IN-15 requires showing which line failed. Nothing is posted when any line fails.
- **Status badges** (light variants, text always shown): Draft `bg-secondary-lt`; Posted `bg-success-lt`; Reversed `bg-warning-lt`; Reversal `bg-info-lt`; In progress `bg-info-lt`; Completed `bg-success-lt`; Cancelled `bg-secondary-lt`; Available `bg-success-lt`; Blocked `bg-danger-lt` with `ti-ban`; Expired `bg-danger-lt` with `ti-alert-triangle`; Expires soon `bg-warning-lt`; In stock `bg-success-lt`; Issued out `bg-secondary-lt`; Active/Inactive per style guide.
- **Number formats:** quantities up to 4 decimals (`0.####`), unit cost/value up to 4 decimals for cost input and 2 decimals in lists (`0.00`; "4dp on hover via `title`" is optional). Serial items show whole numbers. Dates `yyyy-MM-dd` (`input type="date"`).
- **Permission model:** `Inventory.View` (read), `Inventory.Manage` (write), `Inventory.ViewCost` (cost). Server enforces every GET/POST (IN-29); UI hiding is cosmetic. A user with none gets Access Denied and no menu entry (AC-13). Viewer: no buttons, POST returns 403.
- **Cost hiding rule (IN-27, AC-26):** without `Inventory.ViewCost` the cost columns/fields are **not rendered at all** (no empty column, no masked value) on: Item list/detail (none today), document line grids (Unit cost input on Receipt/Opening), Stock on hand (Avg cost, Value), Ledger (Unit cost, Value, running value), Valuation summary (whole card/tab removed), Stock count lines, Traceability movement rows, and **CSV exports omit the same columns**. Layout must reflow (no gaps). A user with `Inventory.Manage` but not `ViewCost` therefore cannot enter a receipt cost (see open question Q1).
- **Posting date rule (IN-17):** date picker `max=today`, `min=today-30d` (client hint only; server validates).

### Validation messages (shared)

| Rule | Message |
|---|---|
| Item missing | "Select an item." |
| Non-stock item (IN-05) | "Item {code} is not stock-tracked and cannot be moved." |
| Location missing/inactive (IN-03) | "Select an active location." / "Location {wh}/{loc} is inactive." |
| Qty ≤ 0 / > 4 dp (IN-13) | "Quantity must be greater than zero." / "Quantity allows at most 4 decimals." |
| Serial qty not whole | "Serial items must be whole numbers." |
| Unit cost missing/negative (IN-08) | "Unit cost is required." / "Unit cost cannot be negative." |
| Date (IN-17) | "Posting date cannot be in the future." / "Posting date cannot be more than 30 days in the past." |
| Lot missing (IN-34) | "Lot number is required for item {code}." |
| Lot format (IN-31) | "Lot number may contain letters, digits and - _ . / only, up to 40 characters." |
| Expiry missing (IN-32) | "Expiry date is required for expiry-tracked item {code}." |
| Expiry <= manufacture | "Expiry date must be after the manufacture date." |
| Lot date conflict (IN-32, AC-17) | "Lot {lot} already exists with expiry {date}. Use the same date or leave it blank." |
| Insufficient stock (IN-09, AC-3) | "Insufficient stock: {available} available of {item} at {loc}{ / lot}, {requested} requested." |
| Expired lot (IN-36) | "Lot {lot} expired on {date} and cannot be issued or transferred out. Adjust it down or transfer it to a quarantine location." (Transfer to quarantine is a separate rule, see Q5.) |
| Blocked (IN-35) | "Lot {lot} is blocked and cannot be issued or transferred out." (serial: "Serial {sn} is blocked...") |
| Serial count (IN-40, AC-20) | "Quantity {n} does not match the {m} serial numbers entered." |
| Serial in stock (IN-41) | "Serial {sn} is already in stock." |
| Serial not in stock at location (IN-42) | "Serial {sn} is not in stock at {wh}/{loc}." |
| Duplicate serial in document | "Serial {sn} appears more than once." |
| Too many serials (7a) | "A line group can hold at most 1,000 serial numbers." |
| Reason missing (IN-11, AC-6) | "Select a reason." |
| Same from/to (IN-10) | "From and To locations must be different." |
| Reversal refused (IN-16, AC-7, AC-24) | "Cannot reverse: it would make stock negative for {item} at {loc}." / "...serial {sn} has left stock." / "...lot {lot} has already been partly issued." / "This document has already been reversed." |
| Concurrency (AC-15/27) | "Stock changed while posting. Nothing was posted; review and try again." |

Messages are identical on the server and in jQuery validation where client validation exists; stock/serial rules are server-only.

---

## 1. Sidebar navigation

New group **Inventory**, inserted between Master Data and Administration in `_NavMenu`. Same markup as existing groups (`nav-link text-uppercase text-secondary fs-5 fw-bold disabled` heading, `nav-item` links, `aria-current="page"` on the active one, icon span `d-md-none d-lg-inline-block`). Group heading and every link render only when the user has the stated permission; the heading renders only if at least one child does.

```
HOME
MASTER DATA  (existing; Items stays here)
INVENTORY
  Stock on hand        ti-packages        Inventory.View
  Stock ledger         ti-list-details    Inventory.View
  Traceability         ti-route           Inventory.View
  Low stock            ti-alert-triangle  Inventory.View   [count badge]
  Expiry report        ti-calendar-time   Inventory.View   [count badge]
  Receipts             ti-arrow-down-to-arc? -> ti-download   Inventory.View (list); New = Manage
  Issues               ti-upload          Inventory.View
  Transfers            ti-arrows-exchange Inventory.View
  Adjustments          ti-adjustments     Inventory.View
  Stock counts         ti-clipboard-check Inventory.View
  Warehouses           ti-building-warehouse Inventory.View (read) / Manage (edit)
ADMINISTRATION (existing)
```

- Order: reports first (what people look at most), then documents, then setup. Two sub-headings are **not** used (keeps menu flat/simple); if 11 links feel long, the developer may collapse documents into one "Documents" link with a tab bar (see Q2).
- Count badges: `badge bg-danger-lt ms-auto` showing low-stock count / expired-lot count, `aria-label="12 items low on stock"`; hidden when 0. Same values as the Home cards (section 12).
- **Cost:** no menu item is cost-specific; "Valuation" lives as a tab inside Stock on hand (section 5) and appears only with `Inventory.ViewCost`.
- Icon names are from Tabler Icons 3.63; fall back to the closest glyph if missing (style-guide rule). Add the new icons to the "icons used" list.
- Controllers/route hints for the developer: `Warehouses`, `Receipts`, `Issues`, `Transfers`, `Adjustments`, `StockCounts`, `StockOnHand`, `StockLedger`, `Traceability`, `ExpiryReport`, `LowStock`. Active-link matching uses the controller name as today.

| Role (seeded) | Sees |
|---|---|
| Viewer, Purchasing, Sales | Inventory group, read-only, no cost |
| Warehouse | All + New/Post/Block buttons + cost |
| Finance | Read-only + cost |
| Administrator | All |
| No Inventory permission | No Inventory group; URL access = Access Denied |

---

## 2. Warehouses & locations
**Satisfies:** IN-01, IN-02, IN-03, IN-04, IN-29. **AC:** AC-1, AC-13, AC-14.

### 2.1 Warehouse list: `GET /Warehouses`
```
Inventory                                        [+ New warehouse]
Warehouses
+---------------------------------------------------------------+
| [Search code or name______] [Search] [Clear]                  |
| Code | Name        | Locations | Status   |   Actions         |
| WH1  | Main store  | 3         | Active   |  Edit  Delete     |
+---------------------------------------------------------------+
```
- Columns: Code (link to details), Name, Locations (count), Status badge, Actions (right-aligned icon buttons `ti-pencil` "Edit {code}", `ti-trash` "Delete {code}", visible only to Manage; `aria-label` includes the code).
- Delete button is shown only when the warehouse never had movements; otherwise replaced by a disabled `ti-lock` icon with `title`/visually-hidden text "Has stock history: deactivate instead" (IN-03).
- **Empty:** card body `empty` pattern: "No warehouses yet." + `New warehouse` button (Manage) or "Ask a warehouse administrator to create one." (View only). With search: "No warehouses match "{term}"."

### 2.2 Warehouse form (create/edit): `GET/POST /Warehouses/Create|Edit/{id}`
Layout: card `col-md-8 col-lg-6`, then (edit only) a second card "Locations" below. Header actions (edit): none besides Delete.

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Code | text, max 20 | Yes | "Code is required." / "Code {x} is already in use." (AC-1) | uppercase on save; `readonly` after the first movement (hint "Cannot change after the first movement") |
| Name | text, max 100 | Yes | "Name is required." | |
| Address | textarea 2 rows, max 250 | No | | |
| Active | switch (`form-check form-switch`) | | Turning off with stock: "Cannot deactivate {code}: stock on hand is not zero." (IN-04) | default on |

Create success: flash "Warehouse WH1 created with default location MAIN." (AC-1) and redirect to Edit so locations can be added.

### 2.3 Locations (on Warehouse edit page, card "Locations")
Table: Code | Name (optional description) | On hand (items count, View) | Status | Actions. Inline **Add location** form in `card-footer` (Code, Name, `Add` button) - one row, no modal.

| Field | Req | Validation |
|---|---|---|
| Location code (max 20) | Yes | "Location code is required." / "Location {code} already exists in {wh}." (unique within warehouse, IN-02) |
| Name (max 100) | No | |

- `MAIN` (default, IN-02) is created automatically, shown with badge `System`-style `bg-secondary-lt` "Default"; it can be deactivated like others only if another active location exists? (see Q3); it cannot be renamed code.
- Deactivate/Activate toggles are POST buttons with confirmation modal (Tabler `modal modal-blur`): "Deactivate location {wh}/{loc}? It will no longer accept movements." Refusal with stock: error flash "Cannot deactivate {wh}/{loc}: stock on hand is not zero." (IN-04, AC-14). Inactive locations are omitted from every document location picker and shown `text-secondary` with an `Inactive` badge here.
- Delete (only never-used): standard `Crud/Delete` confirmation. Used: refused, "Has movements: deactivate instead." (AC-14).

**States:** list empty / error flash / inactive (greyed row + badge). No draft/posted. **Actions:** New, Edit, Deactivate/Activate, Delete, Add location.

---

## 3. Item master additions (Items form + list)
**Satisfies:** IN-05, IN-06, IN-07, IN-30. **AC:** AC-8, AC-13. Edits the existing `Items` Form/Index; Master Data permissions still gate edit (`MasterData.Manage`); read access for this section follows `MasterData.View`.

New **card "Inventory"** under the existing fields in `Items/Form`:

| Field | Type | Req | Rules / messages | Hint |
|---|---|---|---|---|
| Stock-tracked | switch | | Off → rest of card hidden/disabled (`d-none` toggled by tiny existing-style JS, no inline script) | "Only stock-tracked items can be received, issued or counted." |
| Tracking type | radio group (`form-selectgroup`): None / Lot / Serial | Yes when tracked (default None) | Serial + non-piece UoM: "Serial items need a unit of measure that uses whole numbers." (IN-30) | "Lot: stock kept in named batches. Serial: one unique serial number per unit." |
| Expiry tracked | checkbox | | Visible only when Tracking = Lot; unchecked and hidden otherwise | "Lots must carry an expiry date." |
| Reorder level | number, step 0.0001, min 0 | No | "Reorder level cannot be negative." / "At most 4 decimals." | "In the base unit of measure, counted across all lots and locations." |

- **Locked state (IN-07, AC-8):** once the item has any movement, Base UoM, Tracking type, Expiry tracked (and Stock-tracked turn-off) render `disabled`, with an `alert alert-info` in the card: "This item has stock movements, so its unit of measure and tracking type can no longer be changed." Server rejects tampering: "Unit of measure and tracking type cannot be changed after the first movement."
- Reorder level changes always allowed.
- **Items list:** add columns `Tracking` (badge: None hidden / `Lot` `bg-azure-lt` / `Lot · Exp` / `Serial` `bg-purple-lt`) and, if stock-tracked, `On hand` (Inventory.View only). Add filter `Stock-tracked` and `Tracking type` selects next to search. Stock tracked icon `ti-package` in the Name cell is not needed; use the Tracking column. No cost shown on Items for Inventory (cost is item average, shown only in Stock on hand).
- States: error summary at top of form; none draft/posted.

---

## 4. Document screens (Receipt, Issue, Transfer, Adjustment, Opening balance)
**Satisfies:** IN-08–IN-17, IN-31–IN-44, IN-27, IN-28. **AC:** AC-2–AC-9, AC-15–AC-21, AC-24, AC-27, AC-5, AC-16.

One shared screen pattern with a type-specific header and line grid. Opening balance reuses the Receipt screen as type "Opening balance" (`Receipts/Create?opening=true`; entry in a button group "New receipt ▾ / New opening balance") and is blocked per line when the item already has other movements: "Opening balance is only allowed while item {code} has no other movements." (IN-12).

### 4.1 Document list (per type): `GET /Receipts` (same for Issues, Transfers, Adjustments)
Header: `[+ New receipt]` (Manage). Filter row: Search (number/reference), Status select (All/Draft/Posted/Reversed), From/To date, Warehouse.
Columns: Number (link), Date, Warehouse(s) (Transfer: From → To), Reference, Lines, Total value (**ViewCost only**; Issue/Transfer/Adjustment show value at average cost), Status badge, Created by.
Empty: "No receipts yet." + New button (Manage). Filtered empty: "No receipts match your filters." + Clear.
Reversal documents show the `Reversal` badge and "Reverses GR-2026-000012" link; reversed originals show `Reversed` badge and "Reversed by ..." link.

### 4.2 Document form/detail: `GET/POST /Receipts/Create`, `/Edit/{id}`, `/Details/{id}`
Layout: header card, then a lines card, then a footer action bar (`card-footer d-flex gap-2`).

```
Inventory > Receipts                       Receipt   [Draft]
+- Header -------------------------------------------------+
| Number: (assigned on posting)   Date [2026-12-30]        |
| Warehouse [WH1 v]  Reference [____]  Note [__________]   |
+- Lines --------------------------------------------------+
| # | Item | Location | Lot / Serial | Qty | Unit cost | x |
| 1 | A-100 Milk | MAIN | LOT: [L1] exp [..] mfg [..] | 10 | 5.00 | x |
| 2 | L-200 Laptop | MAIN | Serials [Enter...] 3/3 | 3 | 900  | x |
| [+ Add line]                                             |
+----------------------------------------------------------+
[Post]  [Save draft]  [Cancel]      Lines: 2   Total: 2,750.00
```

**Header fields**

| Field | Type | Req | Rules | Notes |
|---|---|---|---|---|
| Number | read-only text | - | Generated on posting: `GR-2026-000001`, sequential per type/year (IN-14, AC-16). Drafts show "Draft (number assigned on posting)". Prefixes: GR receipt, GI issue, TR transfer, ADJ adjustment, OB opening. | |
| Posting date | date | Yes | default today; section 0 messages (AC-9) | |
| Warehouse | select (active) | Yes (not Transfer) | "Select a warehouse." | Location pickers on lines are filtered by it; changing it clears locations (confirm if lines exist) |
| From / To location (Transfer) | two selects `Warehouse / Location` | Yes | "From and To locations must be different." | Single lines-level location is replaced by header From/To; lines only hold item/lot/serial/qty. Cross-warehouse allowed (IN-10) |
| Reason (Adjustment only) | select: Count variance, Damage, Loss, Found, Expired write-off, Other | Yes | "Select a reason." (AC-6) | Count variance is pre-set and locked on count-generated adjustments |
| Reference | text, max 50 | No | | e.g. supplier delivery note |
| Note | textarea, max 500 | No | Required text hint when reason = Other: "Describe the reason." | see Q4 |

**Line grid** (a normal table in `table-responsive`; one row per line; Add line / remove `ti-x` button with `aria-label="Remove line 1"`). Inputs are bound with `lines[i].*` names; server re-renders the grid with per-row errors (`text-danger` under the cell and `is-invalid`).

| Column | Notes |
|---|---|
| Item | `select` with typeahead (Tabler `form-select` + tom-select if already vendored; else a search `input list` fed by `/Items/Lookup`). Only active, stock-tracked items. Selecting an item shows a small `text-secondary` caption: base UoM and tracking badge, and (issue) on hand. Changing item resets lot/serial cells. |
| Location | select (active locations of the header warehouse); default `MAIN`. Not shown for Transfer. |
| Lot / Serial | **Depends on item tracking** (see 4.3 and 4.4); disabled with "-" for None. |
| Qty | number step 0.0001 (step 1 for serial; read-only and auto = serial count for Serial items). Right-aligned. |
| Unit cost | Receipt/Opening only; **ViewCost only**; Adjustment up needs a cost too (see Q1). Issue/Transfer/down-adjust never ask for cost (at average cost, shown read-only as "Avg {x}" for ViewCost users). |
| Line total | read-only, ViewCost only. |

Footer totals (ViewCost only): Lines count, Total value.

**Buttons**
- `Post` (`btn btn-primary`): confirms via modal "Post {type}? Posted documents cannot be edited or deleted. Mistakes are fixed by reversal." with `Post` / `Cancel`. Disabled while submitting (prevents double post). All-or-nothing (IN-15, AC-5).
- `Save draft` (`btn`), `Cancel` (`btn btn-link`), draft-only `Delete draft` (`btn btn-outline-danger btn-sm`, uses `Crud/Delete`).
- Posted detail: header badge Posted, **all inputs read-only** (plain `dl`/table, no form), actions: `Reverse` (Manage; `btn btn-outline-danger`, modal with required Note "Reason for reversal", opens as a new Posted reversal document and flashes "Reversal GR-2026-000031 posted."), `Print` (browser print, `d-print-none` on chrome), links to ledger entries. If already reversed, Reverse is replaced by "Reversed by {number}" link (AC-7). Refusal messages in section 0 (AC-7, AC-24).

**States**
- Empty lines: single row "No lines yet. Add a line to begin." Post disabled; server: "Add at least one line."
- Draft: editable, badge Draft, drafts visible to all with Inventory.View, editable by Manage.
- Posted / Reversed / Reversal: read-only as above.
- Error: model-level alert listing failed lines + per-row `is-invalid` on the line(s) that failed; the user's entries, including pasted serial lists, are preserved on re-render. Concurrency message (AC-15, AC-27) shows the same way.
- Viewer: Create/Edit/Post/Reverse absent; POST 403 (AC-13).

### 4.3 Lot entry (item tracking = Lot) - Receipt / Opening / Adjustment up
Lot cell expands to a compact two-row cell (`input-group` + below it a `row g-1`):

| Field | Req | Rules / messages |
|---|---|---|
| Lot number | Yes | Combo: type a number or pick an existing lot of that item from a datalist (existing lots show "L1 · exp 2027-06-30"). Format message in section 0 (IN-31). Case-insensitive match: typing `l1` selects `L1`. |
| Manufacture date | No | Date; must be ≤ posting date. |
| Expiry date | Yes if item "Expiry tracked", else hidden | "Expiry date is required for expiry-tracked item {code}." (AC-17); must be after manufacture date. |

- When an existing lot is picked, Manufacture/Expiry are filled and **read-only** with hint "Lot dates are fixed at the first receipt." Typing a new lot number unlocks them. A conflicting typed date triggers the IN-32 message (AC-17). A new lot shows a `badge bg-info-lt` "New lot"; an existing one "Adds to lot".
- Two lines for the same lot in one document are merged on post (server) or shown together without error.

### 4.4 Lot selection - Issue / Transfer / Adjustment down, with FEFO suggestion
**Satisfies:** IN-34–IN-38. **AC:** AC-18, AC-19.

For a Lot item the Lot cell is a **select of existing lots at that location** (Available and Blocked and expired shown but disabled with reason text: "L3 · exp 2026-11-30 · Expired", "L4 · Blocked"); available quantity is shown ("L2 · exp 2027-03-31 · 5 available").

**Suggest by FEFO** (IN-37): next to Qty on Issue/Transfer lines, a link button `Suggest lots` (`ti-wand`, `btn btn-sm btn-outline-secondary`). When the user enters item + location + total quantity and clicks it (or leaves the Qty field, optional behaviour per Q6), the grid **replaces that line by one line per lot** (IN-38), ordered by earliest expiry, then oldest receipt for lots without expiry; only Available, non-expired lots:

```
Request: A-100 / MAIN / 8
 1 | A-100 | MAIN | L2 (exp 2027-03-31, 5 avail) [change v] | 5 |  suggested
 2 | A-100 | MAIN | L1 (exp 2027-06-30, 10 avail) [change v]| 3 |  suggested
```
(AC-18: 5 from L2 and 3 from L1.)

- Each suggested line is a normal editable line with `badge bg-azure-lt` "Suggested"; changing the lot select or quantity removes the badge (override, no confirmation). Sum of the group is shown under the lines as `text-secondary small` "Requested 8, allocated 8" (turns `text-danger` "Allocated 5 of 8: only 5 usable" when stock is insufficient; Post then blocked by the server with the insufficient-stock message).
- Suggestion is server-computed (`POST /Issues/SuggestLots` returning the line fragment, or computed in the page model) so FEFO logic lives in one place; client JS only swaps rows.
- Expired/blocked lots can be **manually picked** only on Adjustment-down (write-off) and Transfer is refused for expired/blocked (IN-35/36; see Q5 for quarantine moves). Issue and Transfer selects disable them.
- Posting messages per section 0 (AC-19).

### 4.5 Serial entry (item tracking = Serial)
**Satisfies:** IN-39–IN-44. **AC:** AC-20, AC-21, AC-25, AC-27.

The Lot/Serial cell for a Serial item shows a summary button instead of inputs, to keep the grid compact: `Serials: 3 entered` / `Enter serials` (`btn btn-sm btn-outline-primary`), plus a `badge` count. Qty is read-only and equals the serial count (IN-40). Clicking opens a **Tabler modal** (`modal-lg`, `aria-labelledby`) "Serial numbers - {item}":

```
+--- Serial numbers - L-200 Laptop ----------------------[x]+
| Tab: [Paste list] [Range] [One by one]                      |
| Paste list: one per line or comma-separated                 |
| [ SN100                                  ]                  |
| [ SN101, SN102                           ]                  |
| Range: From [SN100]  To [SN104]   [Add range]               |
|                                                             |
| Entered (5)                         [Clear all]             |
| SN100  [x]  SN101 [x]  SN102 [x]  SN103 [x]  SN104 [x]      |
| ! Serial SN102 appears more than once.                      |
|                                      [Cancel]  [Use 5 serials]
+-------------------------------------------------------------+
```
- **Paste list:** `textarea rows=6`, label "Paste serial numbers", hint "One per line, or separated by commas. Up to 1,000 per line." Button `Add to list` parses (split on newline/comma/semicolon, trim, drop blanks) and appends to the **Entered** list (shown as removable chips `badge bg-secondary-lt` with `ti-x` buttons, `aria-label="Remove SN102"`).
- **Range:** From and To (e.g. `SN100` - `SN104`; en-dash `SN100–SN104` pasted into either box is also accepted by a "Range expression" shorthand input). Rule: same non-numeric prefix, trailing numeric part, same digit width (zero-padding kept: `SN0098`-`SN0102`), To ≥ From, max 1,000. Errors: "Range must use the same prefix and end with a number (for example SN100 to SN104)." / "Range end must not be before the start." / "A range can hold at most 1,000 serial numbers." Preview line "5 serials: SN100 ... SN104" before `Add range` (AC-20). The server expands again authoritatively (NFR 7a).
- **One by one:** single input + `Add` (Enter adds).
- Client checks: max 60 chars, no duplicates within the entry ("Serial {sn} appears more than once." offering **Remove duplicates**), blank dropped. Server checks (on post): already in stock (IN-41), not at location (IN-42), blocked, with line-qualified messages (AC-20).
- `Use N serials` closes the modal, writes the list into a hidden field (`lines[i].SerialsText`, newline separated) and sets Qty = N. If the list is large (>20) the cell shows "1,000 serials" without rendering chips on the grid; the Details page shows serials in a collapsed `accordion`/paged list.
- **Issue/Transfer/Adjust-down for serials:** same modal but with the tabs **Pick from stock** (default; searchable checklist of serials in stock at the location, with State badges; blocked ones disabled) and **Paste list** (validated against stock; a not-in-stock serial is listed as an error "Serial {sn} is not in stock at {wh}/{loc}." and not added). Range is also available. Quantity = serials selected.
- No-JS fallback: a plain `textarea` (`SerialsText`) per line, parsed on the server; ranges accepted as `SN100-SN104` or `SN100–SN104` on their own line.

**Accessibility notes for the modal:** focus moves to the first tab/textarea on open and returns to the opener on close; `Esc` closes; tabs are `role="tablist"`; count is announced via `aria-live="polite"`.

### 4.6 Per-type specifics (summary)

| Type | Header | Lines | Posting effect |
|---|---|---|---|
| Receipt (IN-08) | Date, Warehouse, Ref, Note | Item, Location, Lot or Serials, Qty, Unit cost | + stock, recalculates average (AC-2 example 10 @5 + 10 @7 → avg 6.00) |
| Opening balance (IN-12) | as Receipt, banner "Opening balance: only for items with no other movements" | as Receipt | + stock |
| Issue (IN-09) | Date, Warehouse, Ref, Note | Item, Location, Lot/Serial (FEFO suggest), Qty | - stock at average (AC-3 example: avg stays 6.00) |
| Transfer (IN-10) | Date, From wh/loc, To wh/loc, Ref, Note | Item, Lot/Serial, Qty | one out + one in atomically (AC-4) |
| Adjustment (IN-11) | Date, Warehouse, **Reason**, Note | Item, Location, Lot/Serial, **Direction (Increase/Decrease)** + Qty, Unit cost when increasing (ViewCost; see Q1) | ± stock; decrease ≤ on hand (AC-6) |

---

## 5. Stock on hand
**Satisfies:** IN-18, IN-20, IN-21, IN-27. **AC:** AC-2, AC-3, AC-4, AC-10, AC-26.
`GET /StockOnHand` (View). Header actions: `Export CSV` (`btn btn-outline-secondary`, `ti-download`; uses current filters; section 13).

Filter bar (one `row g-2` in `card-header`): Search (code, name, lot, serial), Category select, Warehouse select, Tracking type select (All/None/Lot/Serial), **View** toggle `btn-group`: `Per item` | `Per lot / serial` (default Per item for lot items = collapsed, IN-18), `Search`, `Clear`.

Tabs under the header (`nav nav-tabs`): **Stock** (default) and **Valuation** (ViewCost only; absent otherwise, IN-21).

Stock table columns:

| Column | Notes |
|---|---|
| Item | code + name, link to item ledger |
| Tracking | badge |
| Warehouse / Location | in expanded view one row per item × location; collapsed = "n locations" |
| Lot / Serial | expanded only; lot shows `L1`, expiry (`bg-warning-lt` when ≤ 30 d, `bg-danger-lt` Expired), status badge Blocked; serial lists "{n} serials" with chevron `ti-chevron-down` row expand loading serial list (paged 25) |
| Quantity | right-aligned, base UoM suffix `text-secondary` |
| Avg cost | **ViewCost only** |
| Value | **ViewCost only** |

Footer row: totals (quantity not summed across different UoMs; only Value total, ViewCost). Pager 25/page.

**Valuation tab (ViewCost only):** two cards side by side (`row row-cards`): "By warehouse" and "By item category" (table: name, quantity-not-shown, Value; footer Total). Plus a `text-secondary small` line "Value = quantity × moving average cost per item." (IN-20, IN-21).

**States:** empty "No stock on hand." (with filters: "No stock matches your filters." + Clear); error flash; blocked/expired rows tinted via badges (never colour alone). Zero-quantity rows are not listed.
**Actions:** Export CSV; row link "Ledger" (`StockLedger?itemId=..&lotId/serial=..`), "Trace" (for lot/serial); no write actions here.

---

## 6. Stock ledger
**Satisfies:** IN-19, IN-27, IN-28, IN-45(link). **AC:** AC-10, AC-26.
`GET /StockLedger?itemId=...` (View). Header: `Export CSV`.

Filter card: **Item** (required, typeahead), Warehouse, Location, Lot (select, lot items only) **or** Serial (text, serial items only), From date, To date, `Show`, `Clear`.

Table (one row per movement, date ascending by default, `Sort` toggle on Date):
Date | Document (link, e.g. GR-2026-000001, with `Reversal` badge) | Type | Warehouse/Location | Lot / Serial | In | Out | **Running balance** | Unit cost (ViewCost) | Value (ViewCost) | By (user).
- Running balance reflects the filter scope (per item overall, or per lot/serial/location when filtered); header shows "Opening balance {x} at {from date}" row when a From date is set, and the footer "Closing balance {x} - Stock on hand {y}" with a `badge bg-success-lt` "Reconciled" when equal (AC-10; should always be equal, a mismatch shows `alert alert-danger` "Ledger does not reconcile with stock on hand" for the developer to notice).
- Transfers show two rows (out and in), grouped by same document number.

**States:** before selecting an item: `empty` "Select an item to see its movements."; no movements: "No movements for this selection."; error. **Actions:** Export CSV, link to document, link to Traceability for lot/serial rows.

---

## 7. Lot / serial status (Block / Unblock)
**Satisfies:** IN-35, IN-28, IN-43, IN-36. **AC:** AC-19.
No separate list; lives on the **Lot/Serial details** page `GET /Traceability/Lot/{id}` or `/Serial/{id}` (section 8) and as quick actions in Stock on hand expanded rows.

- Status shown as badge: `Available` / `Blocked`; plus computed `Expired` badge for lots (date-based, not a status value).
- Action button (Manage): **Block** (`btn btn-outline-danger btn-sm`, `ti-ban`) when Available; **Unblock** (`btn btn-outline-success btn-sm`, `ti-circle-check`) when Blocked.
- Modal "Block lot L1 of item A-100?" with **Note** textarea (required, max 250): "A note is required." Unblock modal same: "Unblock lot ...?" Confirm buttons `Block` (`btn-danger`) / `Unblock` (`btn-primary`) and `Cancel`.
- Success flash: "Lot L1 blocked." / "Lot L1 is available again." The change is appended to the **Status history** table on the details page: Date/time, User, Change (Blocked → Available), Note (IN-28). 
- Blocked consequences are shown at the point of use: lot/serial pickers disable blocked entries with the label "Blocked" (section 4.4), and posting messages follow section 0. Blocked stock stays visible in Stock on hand and can be adjusted (AC-19).

States: Viewer sees badge and history but no buttons; 403 on POST.

---

## 8. Traceability search
**Satisfies:** IN-45, IN-19, IN-43. **AC:** AC-21, AC-22, AC-20(ser), AC-24.
`GET /Traceability?q=...&itemId=...` (View).

```
Traceability
[Search lot or serial number____] [Item (optional) v] [Search]
 Results (when more than one match: choose)
 +- Lot L1 - A-100 Milk -------------------------- [Available] ----+
 | Item A-100  Manufactured 2026-05-01  Expires 2027-06-30         |
 | Received 10 / Issued 3 / On hand 7                              |
 | Current location: WH1/MAIN 7                                    |
 | [Block] [Ledger] [Export]?                                      |
 +-----------------------------------------------------------------+
 Movements (oldest first)
 Date | Document | Type | From -> To | Qty | Balance  (Cost: ViewCost)
```
- Search box accepts a lot or serial number (case-insensitive, partial allowed with min 2 characters: "Enter at least 2 characters."). Same number on several items → result list of cards/rows (Item, Type, Number, State) to choose from (IN-31 allows duplicates across items); the optional Item filter narrows it.
- **Detail card:** Lot: item, manufacture date, expiry date (+ Expired/Expires soon badge), status badge, totals received/issued, on-hand total, and **current quantity by location** table (Warehouse/Location, Quantity) (AC-22). Serial: item, **current state** badge `In stock` (+ WH/Location) or `Issued out` (IN-43), status Available/Blocked, times received/issued.
- **Movement timeline** (table in date order, oldest first, tabs or toggle `Where did it come from` (backward: receipts/opening) / `Where did it go` (forward: issues/transfers out/adjustments) / `All`, default All). Each row: Date, Document link, Type, From → To (location), Qty (± for lots, `1` for serials), Running quantity (lots; AC-22 "sum equals current quantity"; check badge "Reconciles"), User, Cost (ViewCost). Serial example AC-21: Receipt → Issue → Receipt in order; state "In stock".
- Reversals are marked with the `Reversal` badge and link to original (AC-24).

States: initial (no query): hint "Search for a lot or serial number to see where it came from and where it went."; no result: "No lot or serial number matches "{q}"."; many results: result list; error. Actions: Block/Unblock (Manage), links to Ledger/Document, no export (not required; see Q7).

---

## 9. Expiry report
**Satisfies:** IN-46, IN-27, Q6. **AC:** AC-23.
`GET /ExpiryReport?days=30` (View). Header: `Export CSV`.

Filter form (inline, `role="search"`): **Expiring within [30] days** (number, min 0, max 3650; label "Expiring within (days)"), Warehouse, Category, `Show`. Validation: "Days must be a whole number between 0 and 3650." Default 30; the choice is carried in the query string (so Home card link and bookmarks work) (AC-23: 400 includes the later lot).

Summary strip (`row row-cards`, two Tabler `card`s): **Expired** count (`text-danger`) and **Expiring within N days** count. Both announce text, not only colour.

Table sorted by expiry date ascending: Item | Lot | Expiry date | Days left (`-12` shown as "Expired 12 days ago" with `badge bg-danger-lt`; otherwise "in 18 days" `bg-warning-lt`) | Warehouse/Location | Quantity (UoM) | Status (Available/Blocked) | Actions (link "Trace", and Manage: `Adjust (write-off)` → new Adjustment prefilled with reason "Expired write-off", and `Transfer` → new Transfer prefilled).
Only lots **with stock > 0** and an expiry date (zero-stock lots excluded, AC-23). Split rows per location.

**States:** empty "No lots are expired or expiring within {N} days." (`ti-circle-check` success style); error; blocked lots shown with Blocked badge. **Actions:** Export CSV (section 13), Trace, prefilled Adjustment/Transfer.

---

## 10. Stock counts
**Satisfies:** IN-23, IN-24, IN-25, IN-26, IN-11, IN-27. **AC:** AC-11, AC-25, AC-13.

### 10.1 Count list: `GET /StockCounts`
Header `[+ New count]` (Manage). Columns: Number (`SC-2026-000001`), Created, Warehouse / Location (or "All locations"), Lines, Counted, Status badge (Draft, In progress, Completed, Cancelled), Adjustment doc link (when completed), Created by. Filter by Status/Warehouse. Empty: "No stock counts yet."

### 10.2 New count: `GET/POST /StockCounts/Create`
Card `col-md-6`: Warehouse (required: "Select a warehouse."), Location (optional select "All locations"), Note. Button `Start count` (snapshots quantities, IN-23) → redirects to the count sheet, status In progress. Warning if there is already an open count for the same warehouse/location: `alert alert-warning` "Another count is open for this location." (not blocking; see Q8).

### 10.3 Count sheet: `GET/POST /StockCounts/Sheet/{id}`
```
Stock count SC-2026-000004  [In progress]   WH1 / All locations   snapshot 2026-12-30 10:30
Filter: [Search item/lot/serial] [Location v] [Show: all | uncounted | variances]   [Save progress] [Complete count] [Cancel count]
Quantity lines (item, lot)
Item | Location | Lot | System qty | Counted qty | Variance
A-100 | MAIN | L1 | 7 | [   ] | 
Serial lines (grouped per item/location in an accordion)
L-200 Laptop · MAIN · 5 system serials     [Mark all found]
 SN100  (o) Found  ( ) Missing  ( ) Not counted
 ...
 + Add unexpected lot/serial found
```
- **Quantity lines** (None and Lot items): System qty (read-only), **Counted qty** number input (blank = Not counted, no adjustment, IN-24), Variance = counted − system (live, `text-success` for +, `text-danger` for −, with sign and text, never colour alone). Validation: "Counted quantity cannot be negative." / "At most 4 decimals."
- **Serial lines:** per serial a `form-selectgroup` of **Found / Missing / Not counted** (default Not counted); bulk `Mark all found`, `Mark remaining missing`; group header shows "3 found · 1 missing · 1 not counted". Variance per item = −missing count (+ unexpected found).
- **Add unexpected** (IN-24, AC-25): button `Add unexpected` opens a modal: Item (stock-tracked), Location, then for Lot items: Lot number (+ expiry if expiry-tracked, same rules as 4.3) and Counted qty; for Serial items: serial list (paste/range/one-by-one component from 4.5; validated "Serial {sn} is already in stock at {wh}/{loc}" when the system already has it elsewhere → see Q9). Added rows appear in an "Unexpected (found)" section marked `badge bg-info-lt` "Unexpected", system qty 0, removable until completion.
- Counts sheet is persisted with `Save progress` (flash "Count saved."); the page is paged (50 lines) or grouped to stay responsive; blank lines are preserved.
- **Cost:** none shown without ViewCost; with ViewCost a **Variance value** column and a footer total.

**Complete count** (`btn btn-primary`): modal summary "Post adjustment: 2 variances (+2, −1), 1 line not counted ignored. Reason: Count variance." Confirm `Complete`. If movements posted since the snapshot, `alert alert-warning` shown above the sheet and in the modal: "Stock changed since this count started. Variances will be applied to current quantities (n lines affected)." (IN-25). Success flash: "Count completed. Adjustment ADJ-2026-000012 posted." and link. If posting fails (e.g. a down variance would exceed current stock): model-level error listing lines; nothing posted, count stays In progress.
If there are no variances: "No variances to post. Count completed." (no adjustment document).
**Cancel count** (`btn btn-outline-danger`, modal "Cancel this count? No stock will change."): status Cancelled, read-only (IN-26, AC-11).

**States:** Draft (just created/empty, can start), In progress (editable), Completed (read-only, shows variances and link to adjustment), Cancelled (read-only). Viewer: sheet read-only, no inputs/buttons.
Empty snapshot: "There is no stock in this location to count. Use Add unexpected to record found stock." 

---

## 11. Low-stock view
**Satisfies:** IN-06, IN-22. **AC:** AC-12.
`GET /LowStock` (View). Header: `Export CSV` is **not** required (only 3 exports in Q6); none shown.

Table: Item (code, name, link) | Category | Reorder level | **Usable qty** (excludes blocked and expired) | Blocked qty | Expired qty | **Shortfall** (= reorder − usable, `text-danger fw-bold`) | Actions (Manage: `Receive` → New receipt prefilled with item). Sorted by shortfall desc. Includes only items with a reorder level where usable (on-hand total, blocked/expired excluded per IN-22) ≤ reorder level.
- Page header shows the same count as the Home card/menu badge (AC-12).
- **States:** empty `ti-circle-check` "All items are above their reorder level."; no filter hits "No low-stock items match." (filters: Search, Category, Warehouse).
- After a receipt above the level, the item disappears (no manual refresh action).

---

## 12. Home additions
**Satisfies:** IN-22, IN-46. **AC:** AC-12, AC-23, AC-13.
On `Home/Index` for users with `Inventory.View`, a row of two Tabler `card`s (`col-sm-6 col-lg-3`, existing Home pattern):
- **Low stock items**: big number (`h1`), label "items at or below reorder level", whole card is a link to `LowStock`; `ti-alert-triangle`; `text-danger` when > 0, `text-secondary` and "None" when 0.
- **Expired lots**: big number of lots with stock that have expired, label "expired lots with stock", link to `ExpiryReport?days=0`; same colouring (AC-23: matches report Expired count).
Users without the permission see neither card (and no counts are computed for them). Counts update on page load; no polling. Error loading counts: card shows "Unavailable" in `text-secondary` and the rest of Home still renders.

---

## 13. CSV export
**Satisfies:** Q6, NFR 7a, IN-27. **AC:** AC-26.
Buttons on Stock on hand, Stock ledger, Expiry report: `btn btn-outline-secondary` with `ti-download` and text `Export CSV` (`<a>` GET link carrying the current filter query string; `aria-label` e.g. "Export stock on hand to CSV"). Requires `Inventory.View`.
- Exports **all matching rows** (not just the current page) with the same filters; UTF-8 with BOM (Excel), header row, `yyyy-MM-dd` dates, `.` decimal, no thousand separators, text fields quoted; values beginning with `=`, `+`, `-`, `@` are prefixed with `'` to prevent CSV formula injection (serials/lots are user input).
- Cost/value columns are omitted for users without `Inventory.ViewCost` (AC-26).
- Filenames: `stock-on-hand-{yyyyMMdd}.csv`, `stock-ledger-{item}-{yyyyMMdd}.csv`, `expiry-report-{days}d-{yyyyMMdd}.csv`.
- Ledger export requires an item selected; otherwise the button is disabled with `title`/`aria-disabled` "Select an item first". Very large exports stream (no page).
- Error: redirect back with flash "Export failed. Try again." States: button disabled while the report has no rows? No - export still allowed and returns headers only (see Q10).

---

## 14. Screen to requirement / acceptance map

| Screen | Requirements | Acceptance criteria |
|---|---|---|
| 1 Sidebar / permissions | IN-27, IN-29 | AC-13, AC-26 |
| 2 Warehouses & locations | IN-01, IN-02, IN-03, IN-04 | AC-1, AC-14, AC-13 |
| 3 Item master additions | IN-05, IN-06, IN-07, IN-30 | AC-8 |
| 4 Document list/form (all types) | IN-08–IN-17, IN-14, IN-27, IN-28 | AC-2–AC-9, AC-5, AC-16, AC-15 |
| 4.3 Lot entry | IN-31–IN-34 | AC-17 |
| 4.4 FEFO suggestion & override | IN-35–IN-38 | AC-18, AC-19 |
| 4.5 Serial entry (list, range) | IN-39–IN-44 | AC-20, AC-21, AC-27 |
| 4.2 Reverse | IN-16 | AC-7, AC-24 |
| 5 Stock on hand / valuation | IN-18, IN-20, IN-21, IN-27 | AC-2, AC-3, AC-4, AC-26 |
| 6 Stock ledger | IN-19, IN-28 | AC-10 |
| 7 Lot/serial status | IN-35, IN-36, IN-43, IN-28 | AC-19 |
| 8 Traceability | IN-45 | AC-21, AC-22 |
| 9 Expiry report | IN-46 | AC-23 |
| 10 Stock counts | IN-23–IN-26 | AC-11, AC-25 |
| 11 Low stock | IN-06, IN-22 | AC-12 |
| 12 Home cards | IN-22, IN-46 | AC-12, AC-23 |
| 13 CSV export | Q6, IN-27 | AC-26 |

---

## 15. Accessibility notes
- One `h1.page-title` per page; cards use `h2.card-title`; modals have `aria-labelledby`, focus trap (Bootstrap), focus returned to the trigger, `Esc` closes.
- Every input has a visible `<label for>`; grid cells carry `aria-label` with the row, e.g. "Quantity, line 2"; column headers `scope="col"`; line numbers in the first column; Add/Remove line buttons announce the action and line.
- Colour is never the only cue: badges, signs (+/−), and text ("Expired", "Blocked", "Suggested") accompany colour. Contrast follows the Tabler light badges already approved in the style guide.
- Validation: error summary `role="alert"` at the top of the document form; each failed line row has `aria-invalid="true"` on its input and `aria-describedby` to the message; focus moves to the summary on failed post.
- Dynamic updates (FEFO lines added, serial count, allocated/requested, variance) are announced with `aria-live="polite"` regions.
- Serial modal and chips are keyboard operable (Enter adds, Delete/Backspace on a focused chip removes); no drag-and-drop.
- Tables: inside `.table-responsive`, caption (`visually-hidden`) per table; sortable headers are buttons with `aria-sort`; icons `aria-hidden="true"` with text or `aria-label` alternatives; disabled controls keep their reason in visible text or `title` plus hint.
- Responsive: test at 360/768/1280 px and 200% zoom; the line grid scrolls horizontally on phones, with Item and Qty columns first; sidebar collapses below `lg`.
- Prevent double submit: buttons disabled after the first click with `aria-busy`; posting spinner `spinner-border spinner-border-sm` with visually-hidden "Posting".
- Print: `d-print-none` on sidebar, header actions and buttons; posted document and expiry report print cleanly.

## 16. Open questions for the developer / business owner
> **Resolved by owner (requirements v1.1, Q15–Q17):** #1 → ViewCost required to post cost-bearing documents, adjustment-up cost defaults to average cost; #5 → Quarantine flag on locations; all others accepted as proposed.

1. **Cost entry without ViewCost:** `Inventory.Manage` without `Inventory.ViewCost` cannot see or type unit cost, yet receipts require it (IN-08). Proposal: Warehouse role has both (as seeded), so no change; for a Manage-only custom role, show the cost field but block the page? Needs a decision (recommend: Receipt/Opening/Adjustment-up screens require ViewCost to post, otherwise message "You need cost permission to post receipts."). Adjustment-up cost source (average cost default?) also undefined.
2. **Menu length:** 11 Inventory links; accept flat list, or group documents under one "Documents" entry with tabs?
3. **Default location `MAIN`:** may it be deactivated/renamed? Proposed: code fixed, can be deactivated only if another active location exists and has no stock.
4. **Adjustment reason "Other":** make Note mandatory? (UI assumes yes; not stated in IN-11.)
5. **Moving expired/blocked stock to a quarantine location (IN-36):** Q9 allows transfer of expired lots to quarantine, but IN-36/AC-19 say expired and blocked cannot be "transferred out". Proposed: an expired lot may be transferred only into a location flagged "Quarantine"; blocked lots never. Needs a "Quarantine" flag on locations (not in IN-02) or drop that clause.
6. **FEFO trigger:** explicit `Suggest lots` button (proposed) vs automatic on quantity change; and whether the suggestion honours the chosen location only (assumed yes).
7. **Traceability export / print:** not in Q6; UI offers print only.
8. **Multiple open counts** for the same location: warn only (proposed) or block?
9. **Count "add unexpected" when the serial exists elsewhere in stock:** reject (assumed, consistent with IN-41) or treat as a move?
10. **CSV with zero rows:** allowed with headers only (assumed).
11. **Item lookup control:** reuse existing select, or add typeahead (tom-select) to Tabler vendoring? The line grid needs fast search over 10k items.
12. **Serial list size:** hidden-field posting of 1,000 serials per line is fine, but a document with many such lines may hit MVC `MaxModelBindingCollectionSize` (default 1024) and form value limits; developer to raise limits or post serials as one text field per line (UI assumes the latter).
13. **Draft concurrency:** who can edit someone else's draft (any Manage user assumed) and whether Draft numbers appear (UI: none until posting, IN-14 "no gaps").
14. **Home/menu counts:** computed on every page load for the badge; cache briefly (e.g. 60 s) if costly.
