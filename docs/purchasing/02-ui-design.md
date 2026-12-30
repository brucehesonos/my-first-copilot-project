# Purchase-to-Pay: UI Design

Owner: UI Designer. Version 1.0. Inputs: `01-business-requirements.md` v1.0 (approved, Q1-Q14 defaults accepted), `docs/ui/style-guide.md` (Tabler, left sidebar), `docs/inventory/02-ui-design.md` (format, lot/serial patterns), existing views (`Shared/_NavMenu`, `Shared/Crud/*`, `_Flash`, `_Pager`, `_StatusBadges`, Suppliers, Home).
No custom CSS beyond `site.css` tokens; all components are stock Tabler/Bootstrap 5. Nothing here changes `src\` or `tests\`; this is a design for the developer.

## 0. Conventions (apply to every screen)

All conventions of `docs/inventory/02-ui-design.md` section 0 apply unchanged (page header with `page-pretitle`, one `btn btn-primary` per page, list = card + search form + `table-responsive` + `_Pager` 25/page, forms with `form-label required`, `_Flash`, model-level `alert alert-danger role="alert"` with one `<li>` per failed line, double-submit prevention, `Post`/`Confirm` modals `modal modal-blur`). Additions specific to this module:

- **Pretitles:** "Purchasing" for requisitions, POs, receipts, returns, purchasing reports; "Payables" for invoices, payments, AP reports; "Master data" for Tax codes / Expense categories.
- **Money format:** `#,##0.00` in lists and documents, right-aligned (`text-end`), currency shown once in the page header or column head ("Amount (USD)" uses the single base currency from configuration, Q11; never per-cell). Quantities `0.####`. Unit price accepts up to 4 decimals (`step="0.0001"`), displayed `#,##0.00##` (at least 2, at most 4). Percentages `0.##%`. Dates `yyyy-MM-dd`.
- **Document numbers:** `PR-2026-000001`, `PO-`, `GRN-`, `RTN-`, `API-` (supplier invoice and expense invoice), `PAY-` (Q14). Debit notes use `DN-2026-000001` (not defined in Q14, see Open Question 1). Drafts show "Draft (number assigned on save)": **PO and PR numbers are assigned when first saved** so users can quote them (see Open Question 2); GRN, RTN and PAY numbers are assigned on posting.
- **Permissions:** `Purchasing.View/Manage/Approve`, `Payables.View/Manage/Pay`, plus existing `Inventory.Manage`, `Inventory.ViewCost`, `MasterData.View/Manage`, `Security.Manage`. Server enforces every GET/POST; UI hiding is cosmetic. A user with none gets Access Denied (section 20).
- **Amount-visibility rule (Q4, PO-26, PO-66, AC-22):** helper `CanSeePurchaseAmounts` = any of `Purchasing.Manage`, `Purchasing.Approve`, `Payables.View`, `Payables.Manage`, `Payables.Pay`, `Inventory.ViewCost`, or Administrator. A user with only `Purchasing.View` (Viewer, Sales) or `Purchasing.View` + `Inventory.Manage` without `Inventory.ViewCost` (Warehouse default is seeded with ViewCost, so it sees amounts) does **not** pass. Without it, amount/price/value/tax/discount columns and fields are **not rendered at all** (no empty column, no masking), the layout reflows, totals/footers/summary cards with money are removed, and **CSV exports and PDF omit the same columns**. Quantities, dates, statuses, supplier and item remain visible.
- **Segregation-of-duties display (PO-14, PO-52):** blocked actions are **not hidden** when the only reason is SoD; the button is rendered `disabled` with visible hint text ("You created this PO, so someone else must approve it." / "You entered this invoice, so someone else must pay it.") so the user understands why. Server returns the same message as a flash error (HTTP 403 is reserved for missing permission, 409-style redirect with flash for rule failures).
- **Concurrency message (AC-23):** "This document changed while you were working (received, invoiced or paid by someone else). Nothing was saved; review and try again." Shown as the top alert with the document reloaded.
- **Audit strip:** every Details page ends with a collapsed card "History" (`ti-history`): table of Date/time, User, Event (Created, Submitted, Approved, Rejected: reason, Revised to rev N, Sent, Received GRN-..., Closed short: reason, Cancelled: reason, Matched, Put on hold, Released: reason, Paid PAY-..., Voided PAY-...: reason) (PO-70).

### 0.1 Status badges (light variants, text always shown, icon optional)

| Document | Status | Badge class | Icon |
|---|---|---|---|
| Requisition | Draft | `bg-secondary-lt` | |
| | Submitted | `bg-info-lt` | `ti-hourglass` |
| | Approved | `bg-success-lt` | `ti-check` |
| | Rejected | `bg-danger-lt` | `ti-x` |
| | Converted | `bg-purple-lt` | `ti-arrow-right` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| Purchase order | Draft | `bg-secondary-lt` | |
| | Pending approval | `bg-info-lt` | `ti-hourglass` |
| | Approved | `bg-success-lt` | `ti-check` |
| | Sent | `bg-azure-lt` | `ti-send` |
| | Partially received | `bg-warning-lt` | `ti-package-import` |
| | Received | `bg-success-lt` | `ti-checks` |
| | Closed | `bg-secondary-lt` | `ti-lock` |
| | Rejected | `bg-danger-lt` | `ti-x` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| PO flags (extra badges next to status) | Overdue | `bg-danger-lt` | `ti-alert-triangle` |
| | Rev {n} (shown when n > 1) | `bg-secondary-lt` | |
| | Closed short | `bg-warning-lt` | (shown beside Closed when closed with outstanding) |
| Goods receipt | Posted | `bg-success-lt` | |
| | Reversed | `bg-warning-lt` | |
| | Reversal | `bg-info-lt` | |
| Supplier return | Posted | `bg-success-lt` | |
| Supplier invoice | Draft | `bg-secondary-lt` | |
| | Matched | `bg-success-lt` | `ti-circle-check` |
| | On hold | `bg-danger-lt` | `ti-hand-stop` |
| | Pending approval (expense invoice over limit only) | `bg-info-lt` | `ti-hourglass` |
| | Approved for payment | `bg-success-lt` | `ti-check` |
| | Partially paid | `bg-warning-lt` | |
| | Paid | `bg-success-lt` | `ti-checks` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| | Released (extra badge when released from hold) | `bg-azure-lt` | `ti-lock-open` |
| | Overdue (extra badge, due date passed and open) | `bg-danger-lt` | `ti-alert-triangle` |
| Debit note | Open / Applied / Partly applied | `bg-info-lt` / `bg-secondary-lt` / `bg-warning-lt` | |
| Payment | Posted | `bg-success-lt` | |
| | Voided | `bg-danger-lt` | `ti-ban` |
| Line match | Matched | `bg-success-lt` | |
| | Price variance | `bg-danger-lt` | `ti-currency-dollar` |
| | Quantity variance | `bg-danger-lt` | `ti-scale` |
| | Within tolerance | `bg-warning-lt` | |
| | Accepted variance | `bg-azure-lt` | |
| Master | Active / Inactive | per style guide | |

### 0.2 Shared validation messages

| Rule | Message |
|---|---|
| Supplier missing / inactive (PO-10, AC-1, AC-24) | "Select a supplier." / "Supplier {name} is inactive and cannot receive new purchase orders." |
| Item missing / inactive (PO-11, AC-1) | "Select an item." / "Item {code} is inactive." |
| Item not purchasable-to-stock | "Item {code} is not stock-tracked. Use an expense invoice for services." (see Open Question 3) |
| Quantity | "Quantity must be greater than zero." / "Quantity allows at most 4 decimals." / "Serial items must be whole numbers." |
| Unit price | "Unit price is required." / "Unit price cannot be negative." / "Unit price allows at most 4 decimals." |
| Discount | "Discount must be between 0 and 100." |
| Tax code | "Select a tax code." / "Tax code {code} is inactive." |
| Required date | "Required date cannot be before the order date." |
| Order date | "Order date cannot be in the future." (see Open Question 4) |
| No lines | "Add at least one line." |
| Reason missing (reject, close short, cancel, release, void, reversal) | "Enter a reason." (max 250: "Reason can be at most 250 characters.") |
| Price above last price (PO-16, Q6) | **Warning, not an error:** "Price is {pct}% above the last price paid to this supplier ({last})." |
| Creator approves own (PO-14, AC-2) | "You created this document, so you cannot approve it. Ask another approver." |
| Not allowed at this amount (Q3) | "This PO total ({amount}) is above {limit}. It needs approval by an Administrator or Finance approver." / "You can approve up to {limit}." |
| Approved doc edited (AC-3) | "Approved purchase orders are locked. Use Revise to change them." |
| Delivery note missing (PO-24, AC-6) | "Enter the supplier's delivery note number." |
| Receipt date | "Receipt date cannot be in the future." / "Receipt date cannot be more than 30 days in the past." |
| Receipt without PO (Q2, AC-6) | "Goods can only be received against a purchase order." |
| Over-receipt (PO-23, AC-5) | "Line {n}: receiving {qty} exceeds the outstanding {outstanding} by more than the 10% tolerance (maximum {max})." |
| Inventory side failed (PO-22, AC-7) | "Line {n}: {inventory message}. Nothing was posted." (inventory messages reused verbatim from the Inventory shared table, e.g. "Lot number is required for item {code}.") |
| GRN reversal refused (PO-25, AC-10) | "Cannot reverse: this receipt has already been invoiced ({API-...})." / "Cannot reverse: stock from this receipt has already been issued." / "This receipt has already been reversed." |
| Return qty (PO-30, AC-11) | "Return quantity {qty} exceeds the quantity received ({received})." / "Return quantity exceeds the stock still available ({available})." |
| Duplicate supplier invoice (PO-40, AC-13) | "Supplier invoice number {no} already exists for {supplier} ({API-...})." |
| Invoice qty (PO-41, AC-12) | "Line {n}: invoiced quantity {qty} is more than received and not yet invoiced ({avail})." |
| Header total (PO-43, AC-14) | "Invoice total {entered} does not equal lines plus tax {calculated}. Differences up to 0.05 are accepted." |
| Due date | "Due date cannot be before the invoice date." |
| Hold reasons (PO-42) | "Price {inv} is {pct}% above PO price {po} (limit 5%)." / "Price {inv} is {pct}% below PO price {po} (limit 5%)." / "Quantity {inv} is more than received and not yet invoiced {avail}." / "Quantity {inv} differs from received {recv}." / "Goods not yet received for this line." |
| Release (PO-44, AC-15) | "Enter a reason to release this invoice." |
| Payment amount (PO-51, AC-16) | "Amount allocated to {API-...} ({amt}) exceeds its open amount ({open})." / "Payment total {total} exceeds the supplier's open balance {bal}." / "Allocate the full payment: unallocated amounts are not allowed." / "Invoice {API-...} is on hold and cannot be paid." |
| Payment SoD (PO-52, AC-17) | "You entered {API-...}, so someone else must post the payment for it." |
| Payment method | "Select a payment method." / "Reference is required for cheques and bank transfers." |
| Void (PO-53, AC-18) | "This payment has already been voided." |
| Cancel PO refused (PO-15, AC-21) | "Cannot cancel: goods have already been received. Close the PO short instead." |
| Cancel invoice refused (PO-45) | "Cannot cancel: the invoice has payments. Void the payment first." |
| Tax code / category in use | "Code {x} is already in use." / "{x} is used by documents: deactivate instead." |
| Bank details | "Bank account number may contain letters, digits, spaces and - only." |

---

## 1. Sidebar navigation

Two new accordion groups, inserted between **Inventory** and **Administration** (order: Master Data, Inventory, **Purchasing, Payables**, Administration). Same markup and `groups.Add(...)` list pattern as `_NavMenu.cshtml`; the group heading renders only if at least one child renders. A group-level total badge (existing behaviour: sum of child badges, `bg-red-lt`) is shown on the group header so counts are visible when collapsed.

```
PURCHASING        ti-shopping-cart
  Requisitions        ti-file-description    Purchasing.View     [badge: submitted awaiting me, if Approve]
  Purchase orders     ti-file-invoice        Purchasing.View     [badge: POs pending my approval]
  Goods receipts      ti-package-import      Purchasing.View     
  Supplier returns    ti-arrow-back-up       Purchasing.View
  Open POs            ti-list-check          Purchasing.View     
  Overdue POs         ti-alarm               Purchasing.View     [badge: overdue POs]
  Received not invoiced ti-receipt-off       Purchasing.View + CanSeePurchaseAmounts
  Purchase history    ti-history             Purchasing.View
PAYABLES          ti-cash
  Supplier invoices   ti-receipt             Payables.View       [badge: invoices on hold]
  Expense invoices    ti-receipt-2           Payables.View
  Payments            ti-credit-card         Payables.View
  Invoices on hold    ti-hand-stop           Payables.View       [badge: invoices on hold]
  AP aging            ti-chart-bar           Payables.View
  Supplier statement  ti-file-text           Payables.View
MASTER DATA (existing; add two links, visible with MasterData.View)
  Tax codes           ti-percentage
  Expense categories  ti-tags
```

Rules:
- **Visibility:** Purchasing group items need `Purchasing.View` (Manage and Approve imply View for display; the developer should treat `Purchasing.Manage`/`Approve` as also granting the menu entry so an approver without explicit View is not locked out). "Received not invoiced" also needs `Payables.View` **or** CanSeePurchaseAmounts (it is value-only). Payables group items need `Payables.View` (Manage/Pay imply it for display). `Goods receipts` is also visible to a user with `Inventory.Manage` who lacks Purchasing.View? **No**: PO-26 requires both `Inventory.Manage` and `Purchasing.View`.
- **Badges (`badge bg-red-lt ms-auto`, `aria-label`, hidden when 0):**
  - "Purchase orders": POs in *Pending approval* that the current user **may approve** (has `Purchasing.Approve`, did not create it, amount within their limit). `aria-label="3 purchase orders pending your approval"`. Users without `Purchasing.Approve` see no badge.
  - "Requisitions": requisitions in *Submitted* the user may approve (same rule; not their own).
  - "Overdue POs": POs past required date and not fully received (not Closed/Cancelled), all POs (not per user).
  - "Supplier invoices" and "Invoices on hold": invoices in On hold (Payables.View users).
  Values equal the Home cards (section 17) and the corresponding report counts (PO-67). Badge counts are cached ~60 s per user (Open Question 14).
- Active-link matching by controller as today. Routes use controllers: `Requisitions`, `PurchaseOrders`, `GoodsReceipts`, `SupplierReturns`, `PurchasingReports` (actions `OpenPos`, `OverduePos`, `ReceivedNotInvoiced`, `PurchaseHistory`), `SupplierInvoices`, `ExpenseInvoices`, `Payments`, `PayablesReports` (`OnHold`, `ApAging`, `SupplierStatement`), `TaxCodes`, `ExpenseCategories`. Because `_NavMenu` builds links with `asp-action="Index"`, the reports are entered as separate controllers `OpenPos`, `OverduePos`, `ReceivedNotInvoiced`, `PurchaseHistory`, `InvoicesOnHold`, `ApAging`, `SupplierStatement` (each with `Index`) to keep that rule (developer may instead extend the tuple with an action name).
- Icons are Tabler Icons names; fall back to the nearest glyph if missing and add to the style-guide "icons used" list.

| Seeded role | Sees |
|---|---|
| Purchasing | Purchasing group (all), Payables group read-only if given `Payables.View` (not by default) |
| Purchasing manager | Purchasing group + Approve actions |
| Warehouse (`Inventory.Manage` + `Purchasing.View`) | Purchasing group read-only except Goods receipts (post) and, with `Inventory.ViewCost`, amounts |
| Finance AP clerk (`Payables.Manage`) | Payables group, invoice entry, release; Purchasing amounts |
| Finance AP manager (`Payables.Pay`) | Payables group + Post payment/void |
| Sales, Viewer | Purchasing group read-only, no amounts, no Payables group |
| Administrator | Everything |
| None | No groups; direct URL = Access Denied |

---

## 2. Requisition screens
**Satisfies:** PO-01-PO-04, PO-71. **AC:** AC-22 (permissions); Q1.

### 2.1 List: `GET /Requisitions`
Header: `Purchasing` / "Requisitions" `[+ New requisition]` (Purchasing.Manage). Filter row: Search (number, requester), Status select (All, Draft, Submitted, Approved, Rejected, Converted, Cancelled), From/To required date, "Mine only" checkbox. Columns: Number (link), Requester, Department / cost note, Required date, Lines, Est. value (amount rule), Status badge, Converted to (PO links, comma list), Created. Row actions (icon buttons with `aria-label`): `ti-eye` View; `ti-pencil` Edit (Draft, owner or Manage); `ti-arrows-shuffle` "Convert to PO" (Approved, Manage).
Empty: "No requisitions yet. Requisitions are optional: you can also create a purchase order directly." + New button (Manage) / nothing for View-only. Filtered empty: "No requisitions match your filters." + Clear.

### 2.2 Form: `GET/POST /Requisitions/Create|Edit/{id}`
Full-width card header + lines card (document pattern).

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Number | read-only | - | | assigned on first save |
| Requester | read-only (current user); Manage users may pick another active user | Yes | "Select a requester." | |
| Department / cost note | text, max 100 | No | | label "Department / cost centre note" |
| Required date | date | Yes | "Required date is required." / "Required date cannot be in the past." | `min=today` |
| Note | textarea 3 rows, max 500 | No | | |

Lines grid: `#`, Item (typeahead, active items), UoM (read-only text from item), Quantity (`step=0.0001`), Estimated price (optional; amount rule), Suggested supplier (optional select; Open Question 5 proposes dropping it: **not** in PO-01, so **not rendered**), Line note (text max 200), remove `ti-x`. Footer: "Lines: n", "Estimated total" (amount rule). Messages: section 0.2.
Buttons: `Save draft` (`btn`), `Submit for approval` (`btn btn-primary`, modal "Submit {number}? You will not be able to edit it unless it is rejected."), `Cancel` (`btn btn-link`), `Delete draft` (`btn btn-outline-danger btn-sm`, `Crud/Delete`; only Draft never submitted, otherwise Cancel).

### 2.3 Details / approve: `GET /Requisitions/Details/{id}`
Read-only `dl` header + lines table + History card. Status-driven actions (right of the header; permission in brackets; SoD shown disabled with hint):

| Status | Buttons |
|---|---|
| Draft | Edit, Submit (Manage); Cancel (Manage); Delete draft |
| Submitted | **Approve** (`btn btn-success`), **Reject** (`btn btn-outline-danger`) for `Purchasing.Approve`; disabled with hint if requester = current user ("You requested this, so you cannot approve it." - the SoD rule is stated for POs; applied here by Open Question 6); Cancel (Manage, creator) |
| Approved | **Convert to PO** (`btn btn-primary`, Manage); Cancel (Manage) |
| Rejected | Shows reason in `alert alert-warning` "Rejected by {user} on {date}: {reason}"; `Revise and resubmit` (Manage) re-opens as Draft |
| Converted | Links to PO(s): "Converted to PO-2026-000012, PO-2026-000013" |
| Cancelled | read-only |

- **Reject modal:** required textarea "Reason for rejection" (section 0.2 "Enter a reason."). Approve modal is a plain confirm ("Approve {number}?").
- **Convert to PO (PO-03):** `GET /Requisitions/Convert/{id}`: card listing each line with a **Supplier** select (active suppliers; required for every line to convert; default empty); a live summary "Will create 2 purchase orders: Acme (3 lines), Beta (1 line)". Button `Create purchase order(s)`; result: flash "Created PO-2026-000012 and PO-2026-000013 from PR-2026-000004." and redirect to the first PO (or to the PO list filtered by requisition when several). Price defaults per PO-16 (last price, else estimated price); lines are Draft in the new POs; line quantity can be partially split: a line may be assigned to **one** supplier only (see Open Question 7). Both documents link each other (PO header "From requisition PR-...", PR "Converted to" list).
- Errors: "Line {n}: select a supplier." "Supplier {name} is inactive." The conversion is all-or-nothing.

---

## 3. Purchase orders
**Satisfies:** PO-10-PO-18, PO-70-PO-72. **AC:** AC-1, AC-2, AC-3, AC-21, AC-22, AC-24.

### 3.1 List: `GET /PurchaseOrders`
Header: `[+ New purchase order]` (Manage). Filters in `card-header` (form `method=get role=search`): Search (PO number, supplier PO ref), Supplier (typeahead), Status (multi-select chips; default "All except Cancelled"), Order date From/To, Required date From/To, checkboxes **Open lines only** (outstanding quantity > 0 on a non-Closed, non-Cancelled PO) and **Overdue** (past required date and not fully received), "Pending my approval" (Approve users only), Search / Clear.
Columns: Number + revision badge (`PO-2026-000012` `Rev 2`), Order date, Supplier, Required date (`text-danger` + `ti-alert-triangle` and visually-hidden "Overdue" when overdue), Lines, Total (amount rule), Received % (progress `progress progress-sm` + text "6 / 10 units"? use `% value`; text always shown), Status badge (+ Overdue badge), Created by. Actions: View, Edit (Draft, Manage), Print `ti-printer`, `ti-package-import` Receive (Approved/Sent/Partially received, Inventory.Manage).
`Export CSV` button (section 15). Empty: "No purchase orders yet." + New (Manage); filtered: "No purchase orders match your filters." + Clear. Default sort: order date desc, then number desc.

### 3.2 Form: `GET/POST /PurchaseOrders/Create|Edit/{id}` (Draft only; Rejected re-opens as Draft)
Layout (full width):

```
Purchasing > Purchase orders              PO (Draft)         Rev 1
+- Header ----------------------------------------------------------+
| Number: PO-2026-000012   Order date [2026-12-30]   Source: PR-...  |
| Supplier [Acme v]  Terms [Net 30 v]  Deliver to [WH1 v]            |
| Required date [2027-01-15]   Supplier ref [____]   Note [______]   |
+- Lines -----------------------------------------------------------+
| # |Item          |Qty |UoM |Unit price |Disc%|Tax     |Req.date|Total |x|
| 1 |A-100 Milk    | 10 | EA |   5.00    | 0   |VAT 10% |2027-01-15|55.00|x|
|   ! Price is 12% above the last price paid (4.46).               |
| [+ Add line]                                                       |
+- Totals ----------------------+ Subtotal 130.00 Tax 13.00 Total 143.00|
[Save draft] [Submit for approval] [Cancel]  [Delete draft]
```

Header fields:

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Number | read-only | - | | `PO-2026-nnnnnn`, assigned on first save; revision shown as `Rev n` |
| Supplier | typeahead select, active suppliers only | Yes | inactive/missing per 0.2 | changing supplier after lines exist: confirm "Changing supplier will refresh default prices and terms." and re-fetches last prices |
| Order date | date | Yes | default today | |
| Payment terms | select (terms master from supplier; see 11) | Yes | "Select payment terms." | defaults from supplier, editable (PO-10), hint "Default from supplier: Net 30" |
| Delivery warehouse | select (active warehouses) | Yes | "Select a delivery warehouse." | default location chosen at receipt |
| Required date (header) | date | Yes | before order date message | default for new lines |
| Supplier reference | text, max 50 | No | | their quote/order ref |
| Note (printed on PO) | textarea max 500 | No | | label "Notes to supplier (printed)" |
| Internal note | textarea max 500 | No | | not printed |
| Requisition | read-only link | | | when converted |

Lines grid (columns; amount rule N/A on the PO form: **PO form requires `Purchasing.Manage`, which always sees amounts**):

| Column | Rules |
|---|---|
| Item | typeahead of active items; shows caption "UoM: EA · Last price 4.46 (2026-11-02)" |
| Quantity | in item base UoM (PO-11); > 0, 4 dp; Serial items whole numbers |
| UoM | read-only |
| Unit price | defaults from last purchase price for this supplier+item (blank when none, "No previous price"), editable; **warning** under the row `text-warning` (`ti-alert-triangle`, `aria-live="polite"`) when > 10% above (PO-16); the warning is non-blocking |
| Discount % | 0-100, default 0 |
| Tax code | select active tax codes (section 12), default from item if set else the default tax code |
| Required date | default header date; must be ≥ order date |
| Line total | read-only: `qty x price x (1 - disc%)` rounded to 2 dp, tax excluded (Q10) |

Totals card: Subtotal (net), Tax (grouped by tax code rows when more than one code, else single line), **Total**. Also shows "Approval needed: Purchasing manager" or "Approval needed: Administrator / Finance (total above 10,000.00)" live, so the creator knows who will approve (Q3).
Buttons: `Save draft`, `Submit for approval` (`btn btn-primary`; modal "Submit {number} ({total}) to {Purchasing manager}?"), `Cancel`, `Delete draft` (Draft never submitted; otherwise use PO Cancel). Submit requires ≥ 1 line; errors list per line (`Line 2: ...`). AC-1 example (10 @ 5.00 + 4 @ 20.00 = 130.00 before tax) renders Subtotal 130.00.
Empty lines: "No lines yet. Add a line to begin." Item/supplier inactivity is re-validated on submit.

### 3.3 Details and status actions: `GET /PurchaseOrders/Details/{id}`
Header summary (`dl`, badges Status + Rev + Overdue), lines table with **Ordered / Received / Outstanding / Invoiced** quantity columns and amounts (amount rule), a "Receipts" card (GRN links with date, delivery note, status), "Invoices" card (Payables.View only; API links), History card. A `d-print-none` toolbar on the right.

Buttons per status and permission:

| Status | Buttons (permission) |
|---|---|
| Draft | Edit, Submit for approval, Delete draft, Print preview (Manage) |
| Pending approval | **Approve**, **Reject** (`Purchasing.Approve`, within limit, not creator); Edit disabled; Recall to draft (Manage, creator: returns to Draft; see Open Question 8); Cancel (Manage) |
| Approved | **Send** (`btn btn-primary`, Manage: "Mark as sent to supplier", modal collects optional "Sent to / reference" note; sets Sent date), **Revise** (Manage), Receive goods (Inventory.Manage + Purchasing.View), Print/PDF, Cancel (Manage, only if nothing received) |
| Sent | Receive goods, **Revise**, Print/PDF, Cancel (nothing received), Resend/Mark sent again not provided |
| Partially received | Receive goods, **Close short** (Manage), Revise (see Open Question 9), Print/PDF |
| Received | Close (Manage, `btn`: manual close; no reason needed), Print/PDF |
| Closed | Print/PDF; badge shows "Closed short" with reason and outstanding quantity when applicable |
| Rejected | `alert alert-warning` with reason; **Revise and resubmit** (Manage; returns to Draft, keeps Rev) |
| Cancelled | read-only, reason shown |

Modals (all `modal-blur`, focus to the reason field, `Esc` closes):
- **Approve:** "Approve {number} for {total}?" + `Approve`. If the user cannot approve due to SoD, the button is disabled with the 0.2 hint; if the total exceeds their limit, the button is replaced by text "Needs {Administrator / Finance} approval (above {limit})" (Q3).
- **Reject:** required "Reason for rejection" (AC-3); result flash "PO-... rejected."
- **Revise (PO-14, AC-3):** confirm "Revising returns {number} to Pending approval as revision {n+1} and it must be approved again. You can edit it now." then opens the editable form; **PO is locked for receiving and sending while Pending approval** (receipt screens refuse with "PO-... is awaiting approval after a revision."; see Open Question 9). On submit of the revised PO the number stays, Rev = n+1; the prior revision lines are kept in History (View "Rev 1" read-only snapshot link). Lines already received cannot be removed and quantity cannot go below received quantity: "Line {n}: quantity cannot be below the received quantity {recv}."; the price of received lines cannot change ("Line {n}: the price cannot change after goods were received.", Open Question 10).
- **Close short (PO-15, AC-21):** required reason, shows "Outstanding 4 of 10 on line 1 will be cancelled." and resulting status Closed.
- **Cancel (PO-15, AC-21):** required reason; refused when received (message in 0.2). Button hidden when anything was received (replaced by Close short).
- **Send:** optional note; sets status Sent, records user/time.

Print/PDF: section 3.4.

### 3.4 Print / PDF layout: `GET /PurchaseOrders/Print/{id}` (HTML, `d-print-none` chrome hidden) and `GET /PurchaseOrders/Pdf/{id}` (`application/pdf`, filename `PO-2026-000012-rev2.pdf`)
Available to Approved/Sent/Partially received/Received/Closed (also a "DRAFT - not approved" diagonal watermark for Draft/Pending preview via Print preview). A4 portrait, 12 mm margins, black on white, base 10 pt:

```
[Company logo/name]                       PURCHASE ORDER
Company address / tax no.                 No: PO-2026-000012   Rev 2
                                          Date: 2026-12-30    Page 1 of 2
Supplier                      Deliver to                 Terms
Acme Ltd, address, tax no.    Main store (WH1), address  Net 30
                              Required by 2027-01-15     Ref: Q-789
-----------------------------------------------------------------------
# | Item code / description | Qty UoM | Unit price | Disc% | Tax | Net amount
1 | A-100 Milk              | 10 EA   | 5.00       | 0     | 10% | 50.00
...
-----------------------------------------------------------------------
Notes to supplier: ...                 Subtotal 130.00
                                       Tax (VAT 10%) 13.00
                                       TOTAL (USD) 143.00
Approved by: {name}, {date}        Prepared by: {name}
Terms footer text (configurable)       Please quote the PO number on delivery notes and invoices.
```
Repeat table header per page, "Continued" label, totals only on the last page, amounts right-aligned, revision and "Supersedes Rev 1" line when Rev > 1. The printable version needs `CanSeePurchaseAmounts` (Purchasing.Manage/Approve); otherwise Print is not shown (quantity-only print for Warehouse is out of scope; Open Question 11).

---

## 4. Goods receipt (from PO)
**Satisfies:** PO-20-PO-26, PO-22 atomic with Inventory. **AC:** AC-4-AC-10.

### 4.1 List: `GET /GoodsReceipts`
Filters: Search (GRN number, delivery note, PO number), Supplier, Warehouse, Status (All/Posted/Reversed/Reversal), From/To date. Columns: Number, Date, PO (link), Supplier, Warehouse, Delivery note, Lines, Value (amount rule; Warehouse needs `Inventory.ViewCost`), Status, Created by. `[+ New goods receipt]` shows a PO picker (see 4.2) for `Inventory.Manage` + Purchasing.View. Empty: "No goods receipts yet. Open an approved purchase order and choose Receive goods." Export CSV (section 15).

### 4.2 Create: start from a PO
Entry points: PO Details `Receive goods`, or `New goods receipt` > page "Select purchase order" (search by PO number/supplier; lists only Approved, Sent, Partially received POs with outstanding quantity; an empty list shows "No purchase orders are waiting to be received."). A receipt without a PO is impossible: `GET /GoodsReceipts/Create` without `poId` redirects to the picker; a crafted POST gives the Q2 message (AC-6).
`GET/POST /GoodsReceipts/Create?poId={id}`.

```
Purchasing > Goods receipts                 Receive against PO-2026-000012   (Acme Ltd)
+- Header ------------------------------------------------------------+
| Receipt date [2026-12-30]   Delivery note no. [____]  Warehouse WH1  |
| Note [____________]          (PO required date 2027-01-15)           |
+- Lines (outstanding by default) --------------------------------------+
|#|Item|Ordered|Previously received|Outstanding|Receive now|Location|Lot / Serial|Price|
|1|A-100|10|0|10|[ 6 ]|[MAIN v]|LOT [L1] exp [..]|5.00|
|2|L-200|3|0|3|[ 3 ]|[MAIN v]|Serials: 3 entered|900.00|
|   ! Line 1: ...|
+-----------------------------------------------------------------------+
[Post receipt] [Cancel]            Lines: 2   Value: 2,780.00
```

Header fields:

| Field | Type | Req | Rules |
|---|---|---|---|
| Number | read-only | - | `GRN-2026-nnnnnn` on posting |
| Purchase order | read-only link + supplier | - | |
| Receipt date | date, default today, `max=today`, `min=today-30d` | Yes | section 0.2 (PO-24, AC-6) |
| Delivery note no. | text, max 50 | Yes | "Enter the supplier's delivery note number." |
| Warehouse | select; default PO delivery warehouse | Yes | active warehouses; changing resets line locations |
| Note | textarea max 500 | No | |

Line grid columns: **Item** (+ caption UoM and tracking badge `Lot`/`Lot · Exp`/`Serial` from Inventory), **Ordered**, **Previously received**, **Outstanding** (read-only), **Receive now** (number, default = outstanding, may be 0 to skip a line; at least one line > 0: "Enter a quantity on at least one line."), **Location** (active locations of the warehouse, default `MAIN`), **Lot / Serial** (see below), **PO price** (net of discount, read-only; amount rule; shown only to users who see amounts), **Line value** (same rule). Qty edits update the "Value" footer and, for Serial items, are read-only and equal the serial count (as Inventory 4.5).

**Lot/serial entry reuses the Inventory components verbatim** (partial views `_LotCell`, `_SerialModal` from Inventory 4.3 / 4.5): lot number combo with existing-lot datalist, "New lot / Adds to lot" badge, manufacture date, expiry date (required if item expiry-tracked), serial modal with Paste list / Range / One by one, chips, duplicate removal, no-JS textarea fallback. The same validation messages (Inventory section 0) apply; serial and lot stock rules are server-side at posting. The unit cost is **not entered**: it is the PO unit price net of discount (PO-22), so the Inventory "Unit cost" input is absent and is not subject to `Inventory.ViewCost` for entry (the Warehouse user without ViewCost can receive, and sees no prices).

**Over-receipt tolerance (PO-23, AC-5):** tolerance is +10% of ordered quantity per line (Q5). Under **Receive now** a hint "Max {max} (10% over-receipt tolerance)". Client check: when `previously received + receive now > ordered x 1.10`, the cell shows `is-invalid` with the 0.2 over-receipt message; between 100% and 110% shows an `info` text under the row "Over-receipt: {over} more than ordered (within tolerance)" with `ti-info-circle`, not blocking. Server is authoritative; a rejected post keeps entries.

Buttons: `Post receipt` (`btn btn-primary`; modal "Post goods receipt? Stock and average cost will be updated. Posted receipts cannot be edited; mistakes are fixed by reversal."), `Cancel` (`btn btn-link`). There is **no draft** for GRNs (posted atomically). On success flash "GRN-2026-000031 posted. PO-2026-000012 is now Partially received." and redirect to GRN Details; if the PO becomes Received: "... is now Received."
Errors: model-level alert listing per-line failures (inventory lot/serial messages included), nothing posted (AC-7); concurrency message (AC-23): "Another user received against this PO at the same time. Nothing was posted. Review the outstanding quantities and try again." (the PO Outstanding column is reloaded).
Preconditions shown on the page instead of the form: PO not receivable ("PO-... is {status} and cannot be received.", e.g. Pending approval after revision, Draft, Closed, Cancelled); supplier inactive does **not** block (PO-72), shown as a neutral info `alert alert-info`.

### 4.3 Details: `GET /GoodsReceipts/Details/{id}`
Read-only: header, lines (Item, Location, Lot/Expiry or serials (collapsed `accordion` when > 20), Qty, PO price, Value, **Invoiced qty** per line), link to the Inventory Receipt ("Inventory receipt GR-2026-000044"), link to PO, returns made against it, History. Buttons: `Reverse` (`btn btn-outline-danger`, Inventory.Manage; modal with required reason; refusals per 0.2; replaced by "Reversed by GRN-...-R" link when reversed; the reversal is a Posted document with `Reversal` badge and "Reverses GRN-..." link), `Return to supplier` (Purchasing.Manage, Posted only, opens 5.2 prefilled), `Print` (browser print, no prices unless amounts allowed). Reverse refused when invoiced or issued (AC-10); the button remains visible but disabled with hint "Invoiced on API-...: cannot reverse" when already invoiced (known upfront).

---

## 5. Supplier returns
**Satisfies:** PO-30-PO-32. **AC:** AC-11.

### 5.1 List: `GET /SupplierReturns`
Filters: Search (RTN number, GRN), Supplier, From/To date. Columns: Number, Date, Supplier, GRN (link), Lines, Debit note (link `DN-...`), Debit amount (amount rule), Status (Posted), Created by. `[+ New return]` (Purchasing.Manage). Empty: "No supplier returns yet."

### 5.2 Form: `GET/POST /SupplierReturns/Create?grnId={id}`
Start from a GRN (Details button) or a picker "Find receipt" (search by GRN number, PO, supplier). Header: Return date (default today, `max=today`, not before the GRN date: "Return date cannot be before the receipt date."), Supplier (read-only from GRN), Reason (select: Damaged, Wrong item, Quality, Over-delivery, Other; "Select a reason."), Reference/RMA (text, max 50), Note (required text when reason = Other: "Describe the reason."). Lines grid shows only GRN lines with returnable quantity: Item, Lot / Serial, Received, Already returned, **In stock now** (from Inventory at that location/lot), Return qty (default 0), Price (original receipt price, read-only; amount rule), Credit value. For Lot items the return is against that lot only; for Serial items an `Enter serials` modal offers **Pick from received serials still in stock** (checklist; returned serials left stock are disabled with "Not in stock"). Messages: 0.2 return quantity rules (AC-11). At least one line > 0.
Post: modal "Post return? Stock will be reduced and a debit note of {value} will be created for {supplier}." Result flash "RTN-2026-000005 posted. Debit note DN-2026-000003 created." Post is atomic with the Inventory issue (rollback message as in 0.2).
Details: header, lines, link to Inventory issue, debit note link, History. No edit, no reversal (Open Question 12: voiding a return is not in the requirements). Debit note appears in Supplier statement and is offered for allocation in Payment (section 9).

---

## 6. Supplier invoice with three-way match
**Satisfies:** PO-40-PO-45, PO-47. **AC:** AC-12-AC-15.

### 6.1 List: `GET /SupplierInvoices`
Header: `[+ New supplier invoice]` (Payables.Manage). Filters: Search (invoice no., our API number, PO number), Supplier, Status (All, Draft, Matched, On hold, Approved for payment, Partially paid, Paid, Cancelled), Invoice date From/To, Due date From/To, checkbox Overdue, checkbox "On hold only". Columns: Our no. (`API-2026-000001`), Supplier invoice no., Supplier, Invoice date, Due date (red `ti-alert-triangle` when overdue), Total, Open amount, Status badge (+ Overdue, + Released), POs (links), Entered by. Totals row in `card-footer`: "Open total {sum} for current filter". `Export CSV`. Empty: "No supplier invoices yet." + New (Manage); with Payables.View only: no button. The expense invoices have their own list (section 7) and are excluded here (Type filter not needed).

### 6.2 Entry form: `GET/POST /SupplierInvoices/Create|Edit/{id}`
Two-step entry to keep three-way matching manageable:

**Step 1 - Header + choose receipts** (`Create`):

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Supplier | typeahead (active **and** inactive suppliers allowed, PO-72) | Yes | "Select a supplier." | loads uninvoiced receipts |
| Supplier invoice number | text, max 50 | Yes | "Enter the supplier's invoice number." / duplicate message (AC-13) | uniqueness checked via `GET /SupplierInvoices/CheckNumber` on blur (shows `text-danger` immediately) and again on save; trimmed, case-insensitive |
| Invoice date | date | Yes | "Invoice date cannot be in the future." | |
| Payment terms | select | Yes | | default from supplier (or PO terms of first matched PO) |
| Due date | date | Yes | "Due date cannot be before the invoice date." | computed from terms (`invoice date + days`), editable; hint "Calculated from terms: Net 30" with `Reset` link; early-payment terms shown as `text-secondary` "2% discount if paid within 10 days (not applied automatically)" (PO-54, Q9) |
| Tax total (invoice) | number | Yes | | as printed on the supplier's invoice, compared with calculated tax |
| Invoice total | number | Yes | header total rule (PO-43, AC-14) | |
| Note | textarea max 500 | No | | |
| Attachment (scan) | not in this release | | | out of scope |

Below the header, card **"Receipts and PO lines available to invoice"**: table of GRN lines of that supplier with `Received - already invoiced > 0` (checkbox per line, "Select all for PO-...", columns: GRN, PO, Item, Received, Already invoiced, **Available**, PO price). `Add selected lines` copies them into the Lines grid. Empty: "No received goods are waiting to be invoiced for this supplier." (Invoicing goods that were not received is not allowed, PO-41.)

**Step 2 - Lines grid (same page, edit)**

| Column | Rules |
|---|---|
| Ref | GRN no. / PO no. (links) |
| Item | read-only |
| Invoiced qty | default = available; ≤ received and not yet invoiced (PO-41, message per line) |
| Invoiced unit price | default = PO price; editable (net of discount; hint) |
| Line amount | read-only `qty x price` (tax excluded) |
| Tax code | default from PO line; editable |
| **Match** (live) | badge: `Matched` / `Price variance +x%` / `Quantity variance`, computed client-side for feedback only; server decides (tolerances Q5: price ±5%, qty not above received-not-invoiced; see Open Question 13 for under-invoicing) |
| remove `ti-x` | |

Footer: Subtotal, Calculated tax (by tax code), Calculated total vs **Entered total**, "Difference 0.03 (within rounding 0.05)" `text-success` / `text-danger` "Difference 12.00" (PO-43).
Buttons: `Save draft`, `Save and match` (`btn btn-primary`: runs the match, then redirects to Details), `Cancel`. Draft invoices can be edited and deleted by the entering user or any Payables.Manage; Draft is optional (a "Save and match" that fails validation stays on the form).

### 6.3 Match result & Details: `GET /SupplierInvoices/Details/{id}`
Header summary (`dl` with supplier, numbers, dates, terms, totals, entered by) with big status badge, then the **three-way match card** (the core screen), then lines, payments, History.

```
Match - API-2026-000007  [On hold]              Entered by: A. Clerk
+--+-----------+-----------------+----------------+----------------+-------------+-----------+
|# | Item      | PO  (qty/price) | Received       | Invoiced       | Difference  | Result    |
+--+-----------+-----------------+----------------+----------------+-------------+-----------+
|1 | A-100     | 10  @ 5.00      | 6 (GRN-..31)   | 6   @ 5.15     | price +3.0% | Matched*  |
|2 | B-200     | 4   @ 20.00     | 4 (GRN-..31)   | 4   @ 22.00    | price +10%  | ON HOLD   |
|  |           |                 |                |                | Price 22.00 is 10.0% above PO price 20.00 (limit 5%). |
+--+-----------+-----------------+----------------+----------------+-------------+-----------+
Totals: PO value / Received value / Invoiced value / Variance 8.00
```
- Columns: Item, **PO** (ordered qty and price, PO link), **Received** (cumulative received and GRN links, plus "previously invoiced"), **Invoiced** (qty and price on this invoice), **Difference** (price % and qty), **Result** badge per line (Matched, Within tolerance, Price variance, Quantity variance, Accepted variance). A failed line gets a second row (`colspan`) with the human-readable hold reason from 0.2 (PO-42, AC-12). Amount columns need Payables.View (page itself requires Payables.View so always visible).
- Summary banner (`alert`): Matched: `alert-success` "All lines matched. This invoice is approved for payment." (see Open Question 15: Matched auto-advances to Approved for payment). On hold: `alert-danger` "On hold: 1 of 2 lines outside tolerance. It cannot be paid until released, corrected or rejected." Example thresholds from AC-12: 3% above PO matches; 10% above goes On hold.
- Variance totals: "Price variance accepted: +8.00" appear after release (PO-44, no stock revaluation, Q8; text "Stock cost is not changed.").

Buttons per status and permission:

| Status | Buttons |
|---|---|
| Draft | Edit, Save and match, Delete draft (`Payables.Manage`) |
| Matched / Approved for payment | `Record payment` (`btn btn-primary`, `Payables.Pay`; goes to 8.2 prefilled; disabled with SoD hint if current user entered it), Create credit/debit note not in this release, Cancel invoice (Manage; only unpaid; modal with reason) |
| On hold | **Release** (`btn btn-warning`, Payables.Manage; modal below), **Correct** (Edit lines/prices: only on a held invoice, re-runs match, Manage), **Reject / Cancel** (Manage; modal with required reason), link to buyer note |
| Pending approval (expense only) | see section 7 |
| Partially paid / Paid | View payments (links), no edit; Cancel hidden |
| Cancelled | read-only, reason shown |

- **Release modal (PO-44, AC-15):** title "Release invoice on hold"; shows the list of hold reasons; required textarea "Reason for releasing" (max 250); checkbox "I accept the price/quantity variance of {amount}" (required to enable `Release`); on success the variance and reason are stored on the invoice, status becomes **Approved for payment**, flash "API-... released and approved for payment." and badge `Released` + History entry. Visible to `Payables.Manage` only (a user without it: no button, POST 403).
- Posted invoices are immutable (PO-47): there is no Edit once Matched/Approved; corrections use debit notes (returns) or cancellation (unpaid). A "Correct" link exists only for Draft and On hold.
- Invoice header total check, duplicate check, qty rule messages: section 0.2 (AC-12-AC-14).
- Concurrency: if another user invoiced the same GRN quantity meanwhile, the page reloads with the 0.2 invoice-qty message.

---

## 7. Expense invoice (non-PO)
**Satisfies:** PO-46, Q13. **AC:** (covered by AC-13/14 rules; approval per Q3).

### 7.1 List: `GET /ExpenseInvoices` - same as 6.1 without PO columns, plus Category column; filters add Category. `[+ New expense invoice]` (Payables.Manage).

### 7.2 Form: `GET/POST /ExpenseInvoices/Create|Edit/{id}`
Header = same fields as 6.2 (Supplier, Supplier invoice no. with uniqueness, Invoice date, Terms, Due date, Invoice total, Note). Lines grid (no PO matching): `#`, **Description** (text, max 200, required "Enter a description."), **Expense category** (select active categories, required "Select an expense category."), **Amount** (net, > 0), **Tax code**, line total. Footer: Subtotal, Tax, Calculated total vs entered total (PO-43 rule applies).
Buttons: `Save draft`, `Submit` (`btn btn-primary`). Submit behaviour: total ≤ 10,000 → status **Approved for payment** directly; total > 10,000 (Q3) → **Pending approval** (`alert alert-info` "Above 10,000.00: needs approval by an Administrator or Finance approver"), then Details shows `Approve` / `Reject` (reason required) to the approver (not the person who entered it; same SoD hint). Rejected → returns to Draft with reason shown. An approver is determined as for POs (Open Question 16). There is **no three-way match view**; Details shows a lines table and History.
Details buttons: as 6.3 minus Release/match; plus `Approve`/`Reject` while Pending approval; `Record payment` when Approved for payment.
Empty: "No expense invoices yet." Expense invoices appear in AP aging, statements and payment allocation alongside supplier invoices.

---

## 8. Payments
**Satisfies:** PO-50-PO-54. **AC:** AC-16, AC-17, AC-18, AC-23.

### 8.1 List: `GET /Payments`
Filters: Search (PAY number, reference), Supplier, Method, Status (All/Posted/Voided), From/To date. Columns: Number, Date, Supplier, Method, Reference, Amount, Allocated to (count/invoice links), Status badge, Posted by. `[+ New payment]` (Payables.Pay). `Export CSV`. Empty: "No payments yet." Viewer of Payables.View sees list read-only.

### 8.2 Payment with allocation: `GET/POST /Payments/Create?supplierId={id}&invoiceId={id}`
Requires `Payables.Pay`. Start by choosing a supplier (typeahead; required) then the allocation grid loads.

```
Payables > Payments                     New payment
+- Header -----------------------------------------------------------+
| Supplier [Acme v]   Date [2026-12-30]   Method [Bank transfer v]   |
| Reference [____]     Note [____]                                    |
| Supplier open balance: 3,540.00  (invoices 3,900.00 - debit notes 360.00) |
+- Allocation --------------------------------------------------------+
| [ ] | Document   | Type    | Due        | Total | Open  | Pay now  | Note        |
| [x] | API-..07   | Invoice | 2027-01-02 | 130.00| 130.00| [100.00] | Partial     |
| [x] | DN-..03    | Debit n.| -          | -30.00| -30.00| [-30.00] | applied     |
| [ ] | API-..09   | Invoice | 2027-01-10 | 500.00| 500.00| [     ]  | On hold: not payable |
+----------------------------------------------------------------------+
Payment amount = sum of allocations: 70.00        [Post payment] [Cancel]
```
Fields:

| Field | Type | Req | Rules |
|---|---|---|---|
| Supplier | typeahead | Yes | any supplier with open items (inactive allowed, PO-72) |
| Payment date | date | Yes | `max=today`; "Payment date cannot be in the future." (see Open Question 17 for back-dating) |
| Method | select Bank transfer / Cheque / Cash | Yes | "Select a payment method." |
| Reference | text max 50 | Yes for Bank transfer and Cheque (transfer ref / cheque no.), optional for Cash | 0.2 message |
| Note | textarea max 250 | No | |
| Payment amount | read-only calculated = sum of allocations | | must be > 0 |

Allocation grid (PO-50, PO-51): lists only **Approved for payment / Partially paid** invoices and **open debit notes** of that supplier (On hold, Draft, Pending approval, Cancelled are not listed; a collapsed note "2 invoices on hold are not shown" links to the hold list). Checkbox selects a row and prefills **Pay now** with the open amount (editable down, 2 dp, > 0, ≤ open: 0.2 messages). Debit notes are entered as negative allocations (prefilled to their full open amount, partial allowed) and reduce the payment amount. Quick actions: `Pay all due` (selects items due on/before the date), `Clear`. Live total with `aria-live="polite"`; the post is refused when total ≤ 0 ("Payment total must be greater than zero.") or exceeds the supplier's open balance (not possible by construction, still validated) and when allocation is incomplete (no prepayments: the amount is always the sum of allocations, so no free amount field).
SoD: rows for invoices entered by the current user are shown **disabled** with `ti-lock` and hint "You entered this invoice, so someone else must pay it." (AC-17); if every payable row is locked, the page shows an info alert. Early-payment discount info column "2/10 net 30: discount {amount} until {date} (not applied)" `text-secondary` (Q9) for invoices with such terms.
Buttons: `Post payment` (`btn btn-primary`; modal "Post payment of {amount} to {supplier}? Posted payments cannot be edited; use Void to correct."), `Cancel`. There is no draft. On success flash "PAY-2026-000012 posted. API-2026-000007 is now Partially paid (30.00 open)." Redirect to Payment Details.
Concurrency (AC-23): "Another payment changed these invoices. Nothing was posted. Review the open amounts and try again." with grid reloaded.
Errors: model-level list per allocation ("API-...: ..."); `Payables.Pay` missing: 403 Access Denied (AC-17).

### 8.3 Details and Void: `GET /Payments/Details/{id}`
Read-only header, allocations table (document, allocated amount, open after), History, links. Status Posted: `Void payment` (`btn btn-outline-danger`, `Payables.Pay`; modal with required reason "Reason for voiding", warning "Voiding reopens the invoices and debit notes it paid."); Voided: `alert alert-danger` "Voided by {user} on {date}: {reason}", no buttons (voiding twice refused: 0.2, AC-18); allocations show strikethrough text plus the word "Voided". Void of a payment whose invoice was since cancelled is impossible (cancel requires unpaid). Print: `Print remittance` (browser print; shows allocations; no bank details).

---

## 9. Debit notes (view only)
Debit notes are produced by supplier returns (5.2). `GET /DebitNotes` is **not** a separate menu item; they appear in: Return Details, Supplier statement, Supplier invoice list's "Open credits" chip, and Payment allocation. Details page `GET /DebitNotes/Details/{id}` (read-only: number, supplier, RTN link, value, open amount, status, applied-to payments) is reachable from those links with `Payables.View` (or Purchasing.Manage via the return).

---

## 10. Reports
All reports: `card` with a filter row (`form method=get role=search`), results table, totals row, `Export CSV` button (section 15), print styles. All respect the amount rule; value columns/totals are omitted when not permitted. Reports use pagination 25/page except aging (one row per supplier, paged 25).

### 10.1 Open POs: `GET /OpenPos` (`Purchasing.View`) (PO-60, AC-20)
Filters: Supplier, Warehouse, Required date From/To, Overdue only. One row per PO line with outstanding > 0 on POs that are Approved/Sent/Partially received (excludes Closed, Cancelled, Draft, Pending approval, Rejected): PO, Supplier, Item, Ordered, Received, **Outstanding qty**, Unit price, **Outstanding value**, Required date, Days overdue, Status. Group toggle "By PO" (default) / "By line". Totals: outstanding value (amount rule). Empty: "Nothing is waiting to be received."

### 10.2 Overdue POs: `GET /OverduePos` (`Purchasing.View`)
Same as 10.1 preset "Overdue only" with an additional **Days late** column and sort by days late desc; row link to PO; header chip "{n} overdue". Overdue = required date < today and not fully received and not Closed/Cancelled. Empty: "No purchase orders are overdue."

### 10.3 Received not invoiced: `GET /ReceivedNotInvoiced` (amount rule + Payables.View or Purchasing amount permission) (PO-61, AC-20)
Filters: Supplier, Receipt date To (as-of date, default today). Default view **By supplier** (Supplier, GRN lines count, Value not invoiced) with expandable detail rows; toggle "By receipt line": GRN, Date, PO, Item, Received qty, Invoiced qty, Uninvoiced qty, Price, **Value**. Value = uninvoiced qty x PO price net of discount. Totals row. Lines drop out when invoiced (AC-20). Returned quantities are deducted (Open Question 18). Empty: "All received goods have been invoiced."

### 10.4 Invoices on hold: `GET /InvoicesOnHold` (`Payables.View`) (PO-62)
Columns: Our no., Supplier invoice no., Supplier, Invoice date, Amount, **Hold reason(s)** (first reason + "+1 more"), **Age (days on hold)** (days since put on hold, `badge` red when > 7, see Open Question 19), POs, Entered by, action `Open` (and `Release` for Payables.Manage, goes to Details). Sorted by age desc. Empty: "No invoices are on hold."

### 10.5 AP aging: `GET /ApAging` (`Payables.View`) (PO-63, AC-19)
Filters: As-of date (default today), Supplier (optional), "Hide zero balances" (default on). One row per supplier: Supplier, **Current** (not yet due), **1-30**, **31-60**, **61-90**, **90+** (days overdue by due date), **Total**; total row. Debit notes are shown as negative amounts in Current (or the bucket of their date; Open Question 20) so the total = open invoices minus debit notes = Supplier statement balance (AC-19). On-hold invoices are included (they are owed). Each supplier name and **each bucket amount** is a link (`ti-zoom-in`, `aria-label="Acme Ltd, 31-60 days, 1,200.00: show invoices"`) to **drill-down** `GET /ApAging/Detail?supplierId=&bucket=&asOf=` listing the invoices/debit notes in that bucket: Our no., Supplier invoice no., Invoice date, Due date, Days overdue, Total, Open, Status, link to invoice; with breadcrumb "AP aging > Acme Ltd > 31-60" and `Export CSV` of that view. Bucket column headers show the age definition in `title`. Empty: "No open invoices."

### 10.6 Supplier statement: `GET /SupplierStatement` (`Payables.View`) (PO-64)
Filters: **Supplier (required)**, From date, To date (default current year start to today). Header block: supplier, terms, opening balance. Table: Date, Document (link), Type (Invoice, Debit note, Payment, Void), Reference, **Debit/Charge** (increase owed), **Credit** (decrease owed), **Running balance**. Opening balance row at top; closing balance at bottom equal to AP aging total for that supplier as of To date (AC-19). Voided payments show both the payment and the void line. Print-friendly (`Print` button, supplier address block, "Statement as of {date}"). Empty before supplier selection: "Select a supplier to see the statement."; no movements: "No transactions in this period. Balance {x}."

### 10.7 Purchase history: `GET /PurchaseHistory` (`Purchasing.View`) (PO-65)
Filters: Mode toggle **By supplier** / **By item**, Supplier, Item (typeahead), Date From/To (default last 12 months). Columns (by supplier mode): Supplier, Items count, Ordered qty, Received qty, Purchase value (amount rule). By item mode: Item, Supplier, Quantity received, **Average price**, **Last price** (value and date), Last PO. Row drill-down to the PO lines. Prices omitted without the amount permission (quantity-only view). Empty: "No purchases in this period."

---

## 11. Supplier master data additions
**Satisfies:** PO-73, PO-10 (default terms), PO-72. Edits existing `Suppliers` Form/Index/Details (view requires `MasterData.View`, edit `MasterData.Manage`).

Form: add two new cards below the existing fields.

**Card "Purchasing & payment terms"** (visible to `MasterData.Manage`; read-only on Details for `MasterData.View`):

| Field | Type | Req | Validation / message |
|---|---|---|---|
| Payment terms | select from the terms list below | No (default "Net 30" when blank? see Open Question 21) | "Select payment terms." if provided invalid |
| Tax number | text, max 30 | No | "Tax number may contain letters, digits and - . / spaces only." |
| Default tax code | select active tax codes | No | |
| Early-payment discount | read-only text derived from the terms | - | |

Payment terms are a small fixed list in this release (Open Question 21): `Immediate` (0 days), `Net 7`, `Net 14`, `Net 30`, `Net 45`, `Net 60`, `2/10 Net 30` (2% discount if paid within 10 days; shown only, Q9), `End of month + 30`; stored as code + days + optional discount % + discount days. A maintenance screen is not in scope.

**Card "Bank details"** - rendered **only for users with `Payables.Manage`** (other users, including `MasterData.Manage`, see neither the card nor values; on Details the card is replaced by nothing, no placeholder; CSV and list never include them). Fields: Bank name (max 100), Account name (max 100), Account number / IBAN (max 34; "Bank account number may contain letters, digits, spaces and - only."), SWIFT/BIC (max 11, "Enter an 8 or 11 character SWIFT/BIC code."), Branch/routing (max 20). All optional. Hint: "Only Payables managers can see and change bank details." Changing any bank field writes an audit History entry "Bank details changed by {user}" (value not recorded; Open Question 22) and the POST is checked server side so a MasterData.Manage-only user cannot tamper (field ignored/403 not applicable: unchanged values preserved).
Suppliers list: add column **Terms** (text). Supplier Details: new card "Purchasing" with open POs count, open balance (Payables.View), last purchase date, and links "Purchase orders", "Statement". **Deactivation (PO-72, AC-24):** Inactive suppliers are omitted from the PO/requisition-convert pickers, but remain selectable for invoices, payments and statements; the deactivate confirmation modal adds text "Inactive suppliers cannot receive new purchase orders. Existing orders can still be received and paid." Inactive badge on supplier shown on existing PO Details.

---

## 12. Tax codes and expense categories (small master screens)
**Satisfies:** Q10, Q13, PO-11, PO-46. Placed under Master Data group. Same pattern as existing simple master screens (`Shared/Crud/*`): list + modal-less create/edit form + delete/deactivate. View requires `MasterData.View`, edit `MasterData.Manage`.

### 12.1 Tax codes: `GET /TaxCodes`, `Create`, `Edit/{id}`
List columns: Code, Name, Rate (%), Default (badge `bg-azure-lt`), Status, Actions (Edit, Delete only if never used else disabled `ti-lock` "Used on documents: deactivate instead"). Search by code/name. Empty: "No tax codes yet. Create at least one (for example 0% and 10%) before entering purchase orders." (blocking dependency, shown also as `alert alert-warning` on PO form when no active tax code exists).

| Field | Type | Req | Validation |
|---|---|---|---|
| Code | text, max 10, upper-cased | Yes | "Code is required." / "Code {x} is already in use." |
| Name | text, max 60 | Yes | "Name is required." |
| Rate (%) | number `step=0.01` 0-100 | Yes | "Rate must be between 0 and 100." / at most 2 decimals; **rate locked after first use** (hint "Cannot change the rate after use: create a new code.") |
| Default for purchases | switch | | only one default; turning on clears others; "Exactly one default is required while active codes exist." |
| Active | switch | | cannot deactivate the default: "Choose another default tax code first." |

### 12.2 Expense categories: `GET /ExpenseCategories`, `Create`, `Edit/{id}`
List: Code, Name, Description, Status, Actions. Fields: Code (max 20, unique), Name (max 80), Description (max 250, optional), Active. In-use categories cannot be deleted, only deactivated. Empty: "No expense categories yet. Add one before entering expense invoices." Expense invoice form shows only active categories and the same dependency warning when none exist.

---

## 13. Document list/detail summary: per-status action matrix (developer checklist)

| Document | Create / Edit | Approve / Reject | Post / Pay | Reverse / Void / Cancel |
|---|---|---|---|---|
| Requisition | Purchasing.Manage | Purchasing.Approve (not requester) | - | Cancel: Manage |
| PO | Purchasing.Manage | Purchasing.Approve (not creator, within limit; above 10,000: Administrator/Finance) | Send/Close/Revise: Manage | Cancel (no receipts) / Close short: Manage |
| GRN | Inventory.Manage + Purchasing.View | - | Inventory.Manage + Purchasing.View | Reverse: Inventory.Manage |
| Supplier return | Purchasing.Manage (also Inventory.Manage? see Open Question 12) | - | same | - |
| Supplier invoice | Payables.Manage | - | match automatic | Cancel (unpaid): Payables.Manage; Release: Payables.Manage |
| Expense invoice | Payables.Manage | Approve > 10,000: Administrator/Finance approver, not enterer | - | Cancel (unpaid): Payables.Manage |
| Payment | - | - | Payables.Pay (not enterer of any allocated invoice) | Void: Payables.Pay |

---

## 14. Screen / route / permission table

| # | Screen | Route (controller/action) | Method | Permission |
|---|---|---|---|---|
| 1 | Requisition list | `Requisitions/Index` | GET | Purchasing.View |
| 2 | Requisition create/edit | `Requisitions/Create`, `Edit/{id}` | GET/POST | Purchasing.Manage |
| 3 | Requisition details | `Requisitions/Details/{id}` | GET | Purchasing.View |
| 4 | Submit / Cancel | `Requisitions/Submit`, `Cancel` | POST | Purchasing.Manage |
| 5 | Approve / Reject | `Requisitions/Approve`, `Reject` | POST | Purchasing.Approve |
| 6 | Convert to PO | `Requisitions/Convert/{id}` | GET/POST | Purchasing.Manage |
| 7 | PO list | `PurchaseOrders/Index` | GET | Purchasing.View |
| 8 | PO create/edit | `PurchaseOrders/Create`, `Edit/{id}` | GET/POST | Purchasing.Manage |
| 9 | PO details | `PurchaseOrders/Details/{id}` | GET | Purchasing.View (amounts per rule) |
| 10 | PO submit / recall / send / close / close short / cancel / revise | `PurchaseOrders/Submit`, `Recall`, `Send`, `Close`, `CloseShort`, `Cancel`, `Revise` | POST | Purchasing.Manage |
| 11 | PO approve / reject | `PurchaseOrders/Approve`, `Reject` | POST | Purchasing.Approve (+ limit, not creator) |
| 12 | PO print / PDF | `PurchaseOrders/Print/{id}`, `Pdf/{id}` | GET | Purchasing.Manage or Purchasing.Approve |
| 13 | Last price lookup | `PurchaseOrders/LastPrice?supplierId&itemId` | GET (JSON) | Purchasing.Manage |
| 14 | GRN list | `GoodsReceipts/Index` | GET | Purchasing.View |
| 15 | PO picker | `GoodsReceipts/SelectPo` | GET | Inventory.Manage + Purchasing.View |
| 16 | GRN create/post | `GoodsReceipts/Create?poId` | GET/POST | Inventory.Manage + Purchasing.View |
| 17 | GRN details | `GoodsReceipts/Details/{id}` | GET | Purchasing.View |
| 18 | GRN reverse | `GoodsReceipts/Reverse/{id}` | POST | Inventory.Manage + Purchasing.View |
| 19 | Return list / details | `SupplierReturns/Index`, `Details/{id}` | GET | Purchasing.View |
| 20 | Return create/post | `SupplierReturns/Create?grnId` | GET/POST | Purchasing.Manage |
| 21 | Supplier invoice list | `SupplierInvoices/Index` | GET | Payables.View |
| 22 | Invoice create/edit/match | `SupplierInvoices/Create`, `Edit/{id}` | GET/POST | Payables.Manage |
| 23 | Invoice duplicate check | `SupplierInvoices/CheckNumber` | GET (JSON) | Payables.Manage |
| 24 | Invoice details + match | `SupplierInvoices/Details/{id}` | GET | Payables.View |
| 25 | Release / Reject-cancel | `SupplierInvoices/Release`, `Cancel` | POST | Payables.Manage |
| 26 | Expense invoice list / details | `ExpenseInvoices/Index`, `Details/{id}` | GET | Payables.View |
| 27 | Expense invoice create/edit/submit | `ExpenseInvoices/Create`, `Edit/{id}`, `Submit` | GET/POST | Payables.Manage |
| 28 | Expense invoice approve / reject | `ExpenseInvoices/Approve`, `Reject` | POST | Purchasing.Approve (high approver, not enterer) (Open Question 16) |
| 29 | Payment list / details | `Payments/Index`, `Details/{id}` | GET | Payables.View |
| 30 | Payment create/post | `Payments/Create` | GET/POST | Payables.Pay |
| 31 | Payment void | `Payments/Void/{id}` | POST | Payables.Pay |
| 32 | Debit note details | `DebitNotes/Details/{id}` | GET | Payables.View or Purchasing.Manage |
| 33 | Open POs / Overdue POs | `OpenPos/Index`, `OverduePos/Index` | GET | Purchasing.View |
| 34 | Received not invoiced | `ReceivedNotInvoiced/Index` | GET | Purchasing.View + amount rule |
| 35 | Purchase history | `PurchaseHistory/Index` | GET | Purchasing.View |
| 36 | Invoices on hold | `InvoicesOnHold/Index` | GET | Payables.View |
| 37 | AP aging + drill-down | `ApAging/Index`, `Detail` | GET | Payables.View |
| 38 | Supplier statement | `SupplierStatement/Index` | GET | Payables.View |
| 39 | CSV exports | `{Controller}/Export` (same filters) | GET | same as the screen |
| 40 | Supplier master (terms, tax no.) | `Suppliers/Create`, `Edit` | GET/POST | MasterData.Manage |
| 41 | Supplier bank details | same form, card rendered/accepted only if | POST | Payables.Manage (additionally) |
| 42 | Tax codes | `TaxCodes/Index`, `Create`, `Edit/{id}`, `Delete` | GET/POST | MasterData.View / Manage |
| 43 | Expense categories | `ExpenseCategories/Index`, `Create`, `Edit/{id}`, `Delete` | GET/POST | MasterData.View / Manage |
| 44 | Home cards | `Home/Index` | GET | per card (section 17) |

All POST actions require antiforgery and are authorized on the server (PO-71). Missing permission = 403/Access Denied page; business-rule failures = redirect/re-render with flash or alert, never 403.

### Screen to requirement / acceptance map

| Screen | Requirements | AC |
|---|---|---|
| 1 Sidebar | PO-71, PO-67 | AC-22 |
| 2 Requisition | PO-01-PO-04 | AC-22 |
| 3 PO | PO-10-PO-18 | AC-1, AC-2, AC-3, AC-21, AC-24 |
| 4 GRN | PO-20-PO-26 | AC-4-AC-10, AC-23 |
| 5 Return | PO-30-PO-32 | AC-11 |
| 6 Supplier invoice / match | PO-40-PO-45, PO-47 | AC-12-AC-15, AC-23 |
| 7 Expense invoice | PO-46 | AC-13, AC-14 |
| 8 Payment / Void | PO-50-PO-54 | AC-16-AC-18, AC-23 |
| 10 Reports | PO-60-PO-66 | AC-19, AC-20, AC-25 |
| 11 Supplier master | PO-72, PO-73 | AC-24 |
| 12 Tax / categories | Q10, Q13 | - |
| 15 CSV export | PO-66 | AC-25 |
| 17 Home | PO-67 | AC-22 |

---

## 15. CSV export
Same pattern as Inventory section 13: `btn btn-outline-secondary` `ti-download` `Export CSV`, `<a>` GET with the current filter query string, `aria-label` e.g. "Export purchase orders to CSV", exports all matching rows (not only the page), UTF-8 with BOM, header row, `yyyy-MM-dd` dates, `.` decimal, no thousands separators, quoted text, formula-injection prefix `'` for values starting `=`, `+`, `-`, `@`. Requires the same permission as the screen; **omits the same columns as the screen when the amount rule hides them** (AC-22, AC-25); zero rows returns headers only. Filenames: `purchase-orders-{yyyyMMdd}.csv`, `goods-receipts-`, `supplier-invoices-`, `payments-`, `open-pos-`, `overdue-pos-`, `received-not-invoiced-`, `invoices-on-hold-`, `ap-aging-{asOf}.csv`, `ap-aging-detail-{supplier}-{bucket}-{asOf}.csv`, `supplier-statement-{supplier}-{from}-{to}.csv`, `purchase-history-{yyyyMMdd}.csv`. Statement export includes opening and closing rows. Failure: redirect back with flash "Export failed. Try again."

---

## 16. Empty, error and permission states (summary)
- **Empty lists:** centred `empty` block with an icon, one-sentence explanation (texts above) and the primary action only when permitted.
- **Not found:** existing `Home/NotFound`; deleted/unknown id returns it.
- **Business-rule errors:** top `alert alert-danger role="alert"` summary with `<li>` per line and inline `text-danger` per field; entries preserved; focus moves to the alert.
- **Conflicting state (stale page):** if the document status changed since the page loaded (e.g. someone approved it), the action returns the 0.2 concurrency message and reloads; buttons are always computed from the current status.
- **Load failures on cards/reports:** card shows "Unavailable" in `text-secondary`; the rest of the page renders.

---

## 17. Home dashboard additions
**Satisfies:** PO-67. Row of Tabler `card`s on `Home/Index` (same `col-sm-6 col-lg-3` pattern as Inventory cards, existing Home markup):
- **POs pending my approval** (`Purchasing.Approve`): big number, label "purchase orders waiting for your approval", link to `PurchaseOrders?status=PendingApproval&mine=approvable`; counts only POs the user can approve (not own, within limit). `text-danger` when > 0, else `text-secondary` "None".
- **Overdue POs** (`Purchasing.View`): number of overdue POs, link to `OverduePos`; `ti-alarm`.
- **Invoices on hold** (`Payables.View`): number on hold, link to `InvoicesOnHold`; `ti-hand-stop`.
Users without the permission see no card and no count query is run. Counts match the sidebar badges and the report counts. Error: "Unavailable". Counts load on page view (cache ≤ 60 s). No amounts appear on the cards (works for users without the amount permission).

---

## 18. Access Denied behaviour (PO-71, AC-22)
- No Purchasing/Payables permission: no menu groups; opening any URL shows the existing **Access Denied** page (403, same view as Inventory/Identity, with link back to Home). Not a redirect to login for signed-in users.
- Read-only users (Viewer, Sales: `Purchasing.View`): list/details/reports render; **no** Create/Edit/Submit/Approve/Send/Receive/Return/Cancel buttons; **no amounts**; Print/PDF and amount CSV columns absent; every POST returns 403 (AC-22).
- Partial permission: the menu shows only permitted items; a link to a forbidden target on an allowed page (e.g. invoice link from a PO for a user without Payables.View) renders as plain text, not a link.
- Action-level: unauthorised buttons are hidden (not disabled), except SoD blocks which are disabled with the hint (section 0).
- Supplier bank details: users without `Payables.Manage` get no bank card; a direct POST of bank fields by them is ignored.
- Direct approve POST by a creator or over-limit approver: refused with the 0.2 messages (flash), not 403.

---

## 19. Accessibility notes
All Inventory accessibility rules (section 15 there) apply. Additionally:
- Three-way match table: a real `<table>` with `caption` "Three-way match for {invoice}", `scope="col"` headers grouped by `colgroup`; each result badge has text; variance rows use `aria-describedby` linking the Result cell to the reason row; status changes announced via `aria-live="polite"`.
- Allocation grid: each checkbox labelled "Pay {document}, open {amount}"; disabled rows expose the SoD/on-hold reason in visible text (not title only); running total in `aria-live="polite"`.
- Approval/reject/release/void/close-short modals: `aria-labelledby`, required reason `textarea` with `aria-describedby` error, initial focus on the reason field, focus returns to the opener.
- Progress bars (received %) carry text values and `role="progressbar"` with `aria-valuenow`.
- Overdue and variance cues use icon + text + colour, never colour alone; red/green badges keep the approved Tabler light variants for contrast.
- Typeahead (supplier/item) uses `role="combobox"` with `aria-expanded` and keyboard selection (arrow, Enter, Esc); no-JS fallback is a plain `select` limited to 200 options with search.
- Date inputs are native `type="date"`; amounts use `inputmode="decimal"`.
- Reports: sortable headers are buttons with `aria-sort`; drill-down links include a full descriptive `aria-label`; the AP aging bucket amounts are real links (keyboard reachable).
- PDF: tagged text, document title metadata "Purchase order PO-...".

## 20. Responsive notes
- Test at 360 / 768 / 1280 px and 200% zoom. Sidebar collapses below `lg`; groups remain accordion.
- Document line grids and the match table are inside `table-responsive`; first columns sticky-left are not used; keep Item and Quantity first, action column last. On phones (< 576 px) the PO/GRN/invoice line grids switch to a stacked "card per line" layout (`d-sm-none` alternative markup is **not** required: horizontal scroll is acceptable for v1, see Open Question 23).
- Filters wrap (`row g-2`), the primary action stays in the header; reports show the Export button above the table.
- Receiving on a handheld: Receive-now and Lot inputs use `inputmode="numeric"` / `decimal`, large touch targets (`btn-lg` not needed; min 44 px height inputs per Tabler defaults); the Receive page keeps Post button sticky at the bottom (`position-sticky bottom-0 bg-body py-2`) when the line grid is long.
- Print: `d-print-none` on sidebar, header actions and buttons; PO print, GRN details, payment remittance and statement print cleanly on A4.

---

## 21. OPEN QUESTIONS (with proposed answers)

1. **Debit note numbering.** Q14 lists no prefix for debit notes. *Proposal:* `DN-2026-000001`, sequential per year like the others, assigned on posting the return.
2. **When are PR/PO numbers assigned?** Inventory assigns numbers only on posting ("no gaps"). PO-12 only requires sequential and unique. *Proposal:* PR and PO numbers are assigned on first save of the draft (users need to quote them; gaps from deleted drafts are acceptable and drafts can only be cancelled, not deleted, once numbered); GRN/RTN/PAY/API numbers are assigned on posting/saving of the matched invoice. (Alternative: assign PO number on submit.)
3. **Can non-stock items (services) be on a PO?** Requirements say "item (active)" and receipts create Inventory receipts, which require stock-tracked items (IN-05). *Proposal:* a PO line item must be stock-tracked; services go through expense invoices (Q13). The picker lists only active, stock-tracked items.
4. **PO order date.** *Proposal:* default today, may be back-dated up to 30 days but not future (same as Inventory posting date rule, Q "date window").
5. **Requisition suggested supplier.** Not in PO-01. *Proposal:* not captured; supplier is chosen at conversion.
6. **Can a requester approve their own requisition?** Segregation is stated for POs only. *Proposal:* same rule: the requester cannot approve their own requisition (consistent with PO-14).
7. **Converting a requisition line to several suppliers / partial quantities.** *Proposal:* each line goes to one supplier for the full quantity; to split between suppliers, create a PO manually. A requisition becomes Converted once all lines are on POs.
8. **Recall a Pending-approval PO to Draft.** Not in PO-13. *Proposal:* the creator may recall it to Draft before anyone has approved/rejected it (History records it); otherwise only the approver can reject.
9. **PO behaviour while a revision is Pending approval.** *Proposal:* receiving, sending and invoicing against the PO are blocked until the revision is re-approved (message in 4.2); closing short is also blocked; cancelling is allowed only if nothing was received. Revise is allowed on Approved, Sent and Partially received POs; the previous revision is kept as a read-only snapshot.
10. **Revising lines that are already received.** *Proposal:* quantity cannot be reduced below the received quantity and the price of a line with receipts or invoices cannot change (it would change stock cost/matching); new lines can be added; lines with no receipts can be changed freely.
11. **Who can print the PO and is a quantity-only (no prices) version needed?** *Proposal:* print/PDF is for users who see amounts (Purchasing.Manage/Approve and Finance); no quantity-only version this release.
12. **Supplier return permissions and voiding.** PO-30 gives returns to Purchasing.Manage, but posting issues stock out (Inventory). *Proposal:* require `Purchasing.Manage` only (the return posting is a system action), warehouse staff cannot start returns; no void/reversal of a posted return in this release (corrections via a new receipt).
13. **Under-invoicing and partial invoicing.** PO-42 says quantity is checked against "received and not yet invoiced". *Proposal:* invoicing less than received is allowed (partial invoice, remainder stays "received not invoiced") and matches; more than available is blocked at entry (PO-41), so a Quantity variance on-hold reason can only arise from receipt reversals or returns after entry; price variance is the usual cause of hold. Tolerance is ±5% for both over and under price.
14. **Badge/card count caching.** *Proposal:* compute per request with a 60-second per-user cache; counts on Home, sidebar and reports use the same query.
15. **Does Matched auto-advance to Approved for payment?** PO-45 lists both. *Proposal:* yes, a fully Matched invoice becomes **Approved for payment** immediately (no separate approval step); "Matched" is shown as the result badge in the match card and History, and in lists the status is "Approved for payment". Draft Matched is therefore transient.
16. **Who approves PO / expense invoices above 10,000 (Q3: "Administrator/Finance")?** There is no permission for this. *Proposal:* use `Purchasing.Approve` plus membership of the seeded role Administrator or Finance (configurable list of role names `Purchasing:HighApprovalRoles`); ≤ 10,000 needs `Purchasing.Approve`. Expense invoices over the limit use the same approver rule and the enterer cannot approve.
17. **Payment date window.** *Proposal:* default today, may be back-dated up to 30 days, never in the future.
18. **Received-not-invoiced and returns.** *Proposal:* uninvoiced quantity = received - invoiced - returned (returns reduce accrual); reversed GRNs are excluded.
19. **"Age" on the on-hold report.** *Proposal:* days since the invoice was put on hold; rows older than 7 days get a red badge (informational).
20. **Debit notes in AP aging buckets.** *Proposal:* an open debit note is placed in the Current bucket as a negative amount (not aged) so the total equals the statement balance (AC-19).
21. **Payment terms master.** Requirements add terms to suppliers but no terms maintenance. *Proposal:* a fixed seeded list (Immediate, Net 7/14/30/45/60, 2/10 Net 30, End of month + 30) held in code/config; default "Net 30" when a supplier has none; a maintenance screen is a later release.
22. **Audit of bank detail changes.** *Proposal:* record who/when changed bank details in the supplier History (not the values).
23. **Phone layout of line grids.** *Proposal:* accept horizontal scrolling in v1 for PO/GRN/invoice line grids (consistent with Inventory); revisit with a card layout if warehouse staff use phones.
24. **Early-payment discount (Q9) display.** *Proposal:* shown only as informational text on invoice Details/payment grid; no field to record taken discount (any short payment is a partial payment).
25. **Home "POs pending my approval" for non-approvers.** *Proposal:* not shown (no count query), as in section 17; Purchasing.Manage users instead see their own "Pending approval" POs by filtering the list.
