# Order-to-Cash (Sales and Receivables): UI Design

Owner: UI Designer. Version 1.0. Inputs: `docs/sales/01-business-requirements.md` v1.0 (approved, Q1-Q14 defaults accepted), `docs/ui/style-guide.md` (Tabler, left sidebar), `docs/purchasing/02-ui-design.md` and `docs/inventory/02-ui-design.md` (format, conventions, lot/serial patterns), existing views (`Shared/_NavMenu`, `Shared/Crud/*`, `_Flash`, `_Pager`, `Home/Index`, Purchasing and Inventory screens; Customers uses the generic `Shared/Crud` views).
No custom CSS beyond `site.css` tokens; all components are stock Tabler/Bootstrap 5. Nothing here changes `src\` or `tests\`; this is a design for the developer.

## 0. Conventions (apply to every screen)

All conventions of `docs/purchasing/02-ui-design.md` section 0 and `docs/inventory/02-ui-design.md` section 0 apply unchanged (page header with `page-pretitle`, one `btn btn-primary` per page, list = card + search form + `table-responsive` + `_Pager` 25/page, forms with `form-label required`, `_Flash`, model-level `alert alert-danger role="alert"` with one `<li>` per failed line, double-submit prevention, `Post`/`Confirm` as `modal modal-blur`, History card, concurrency message pattern, per-line error `Line {n}: ...`). Additions for this module:

- **Pretitles:** "Sales" for quotations, orders, shipments, customer returns, sales reports; "Receivables" for invoices, credit notes, receipts, balances, AR reports; "Master data" for Customer prices / Revenue categories; "Inventory" for Availability.
- **Money / quantity / date formats:** identical to Purchasing 0 (money `#,##0.00` right-aligned, currency named once in the page header or column head from the single base currency, Q11; unit price up to 4 decimals shown `#,##0.00##`; quantity `0.####`; percent `0.##%`; dates `yyyy-MM-dd`).
- **Document numbers (Q14):** `QT-2026-000001`, `SO-`, `SHP-`, `RMA-`, `INV-`, `CN-`, `RCT-`. **QT and SO numbers are assigned on first save** (users quote them to customers); SHP, RMA, INV, CN and RCT are assigned on **posting**. Drafts show "Draft (number assigned on posting)". A refund (Q12) is a receipt-type document numbered `RCT-` with badge "Refund" (Open Question 3).
- **Permissions (new):** `Sales.View`, `Sales.Manage`, `Sales.Approve`, `Sales.ViewCost`, `Receivables.View`, `Receivables.Manage`, `Receivables.Collect`. (`Sales.View/Manage` already exist in `Permissions.cs`; the other five are added.) Existing: `Inventory.View/Manage/ViewCost`, `MasterData.View/Manage`, `Security.Manage`. Server enforces every GET/POST; UI hiding is cosmetic. Administrator has everything.
- **Selling-amount visibility rule (Q4, OC-36, AC-23, AC-24):** helper `CanSeeSalesAmounts` = any of `Sales.Manage`, `Sales.Approve`, `Receivables.View`, `Receivables.Manage`, `Receivables.Collect`, or Administrator. Users with only `Sales.View` (Viewer, Purchasing) or `Sales.View` + `Inventory.Manage` (Warehouse) do **not** pass. Without it, unit price, discount, tax, line total, value, totals and credit-limit columns/fields are **not rendered at all** (no empty column, no masking), layout reflows, money summary cards/footers are removed, and **CSV and PDF omit the same columns**. Quantities, dates, statuses, customer and item stay visible. Pick lists, shipment screens and delivery-note print for Warehouse therefore show quantities only.
- **Cost-visibility rule (Q4, OC-85, AC-23):** helper `CanSeeCost` = `Sales.ViewCost` or Administrator. **Only** this unlocks: COGS, unit cost, margin, margin %, the Margin report and "below cost" warnings. Everyone else gets **no cost/margin element on any screen, PDF or CSV** (not even a hidden column). `CanSeeCost` does not imply `CanSeeSalesAmounts`; margin reports need both (a ViewCost-only user sees the Margin report with revenue columns because the report is defined as revenue minus COGS; the helper for that report is `CanSeeCost`, revenue shown there is allowed).
- **Segregation of duties (SoD) display (Sales rules in section 3 of the requirements):** blocked actions are **not hidden** when the only reason is SoD; the button is rendered `disabled` with visible hint text ("You created this order, so someone else must approve it." / "You created this order, so someone else must release the credit hold." / "You entered this receipt, so someone else must void it."). Server returns the same text as a flash error. HTTP 403 is reserved for missing permission; rule failures redirect/re-render with flash, never 403.
- **Concurrency message:** "This document changed while you were working (shipped, invoiced, reserved or paid by someone else). Nothing was saved; review and try again." Top alert, page reloaded with current values (AC-25).
- **Audit strip:** every Details page ends with a collapsed card "History" (`ti-history`): Date/time, User, Event (Created, Submitted, Approved, Rejected: reason, Confirmed, Put on credit hold: reason(s), Released: reason, Revised to rev N, Reservation changed, Shipped SHP-..., Reversed SHP-..., Closed short: reason, Cancelled: reason, Invoiced INV-..., Received RCT-..., Voided RCT-...: reason, Quotation sent/accepted/rejected/expired/converted) (OC-90).
- **Base currency:** one currency, named in headers: "Amount (USD)"; no currency selector anywhere (Q11).

### 0.1 Status badges (light variants, text always shown, icon optional)

| Document | Status | Badge class | Icon |
|---|---|---|---|
| Quotation | Draft | `bg-secondary-lt` | |
| | Sent | `bg-azure-lt` | `ti-send` |
| | Accepted | `bg-success-lt` | `ti-check` |
| | Rejected | `bg-danger-lt` | `ti-x` |
| | Expired | `bg-secondary-lt` | `ti-clock-off` |
| | Converted | `bg-purple-lt` | `ti-arrow-right` |
| Sales order | Draft | `bg-secondary-lt` | |
| | Pending approval | `bg-info-lt` | `ti-hourglass` |
| | Confirmed | `bg-success-lt` | `ti-check` |
| | On credit hold | `bg-danger-lt` | `ti-hand-stop` |
| | Partially shipped | `bg-warning-lt` | `ti-truck-delivery` |
| | Shipped | `bg-teal-lt` | `ti-truck` |
| | Invoiced | `bg-azure-lt` | `ti-receipt` |
| | Closed | `bg-secondary-lt` | `ti-lock` |
| | Rejected | `bg-danger-lt` | `ti-x` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| SO flags (extra badges beside status) | Overdue (past requested date, not fully shipped) | `bg-danger-lt` | `ti-alert-triangle` |
| | Backordered | `bg-warning-lt` | `ti-clock-pause` |
| | Rev {n} (n > 1) | `bg-secondary-lt` | |
| | Closed short | `bg-warning-lt` | (beside Closed when closed with outstanding) |
| | Credit hold (manual customer flag) | `bg-danger-lt` | `ti-lock` (shown when the customer flag, not a limit breach, caused the hold) |
| Stock availability (per line / view) | Available (>= required) | `bg-success-lt` | `ti-check` |
| | Partly available (0 < avail < required) | `bg-warning-lt` | `ti-alert-triangle` |
| | Not available (avail = 0) | `bg-danger-lt` | `ti-x` |
| Reservation (per line) | Reserved | `bg-success-lt` | |
| | Backorder {n} | `bg-warning-lt` | |
| Shipment | Posted | `bg-success-lt` | |
| | Reversed | `bg-warning-lt` | |
| | Reversal | `bg-info-lt` | |
| | Invoiced (all lines) / Partly invoiced | `bg-azure-lt` / `bg-warning-lt` | |
| Customer return (RMA) | Draft | `bg-secondary-lt` | |
| | Received (posted) | `bg-success-lt` | `ti-package-import` |
| | Quarantined (extra badge, location is a quarantine location) | `bg-orange-lt` | `ti-biohazard` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| Customer invoice | Draft | `bg-secondary-lt` | |
| | Posted (open, not yet due) | `bg-azure-lt` | `ti-file-check` |
| | Partially paid | `bg-warning-lt` | |
| | Paid | `bg-success-lt` | `ti-checks` |
| | Cancelled | `bg-secondary-lt` | `ti-ban` |
| | Overdue (extra badge: due date passed and open) | `bg-danger-lt` | `ti-alert-triangle` |
| | Service (extra badge for manual non-stock invoice) | `bg-purple-lt` | `ti-tool` |
| Credit note | Open / Partly applied / Applied / Refunded | `bg-info-lt` / `bg-warning-lt` / `bg-secondary-lt` / `bg-secondary-lt` | |
| Receipt | Draft | `bg-secondary-lt` | |
| | Posted | `bg-success-lt` | |
| | Voided | `bg-danger-lt` | `ti-ban` |
| | Refund (type) | `bg-orange-lt` | `ti-arrow-back-up` |
| Customer | Active / Inactive | per style guide | |
| | On credit hold (manual flag) | `bg-danger-lt` | `ti-hand-stop` |
| | Over limit / Overdue | `bg-warning-lt` / `bg-danger-lt` | |
| Price | Current / Future / Expired | `bg-success-lt` / `bg-info-lt` / `bg-secondary-lt` | |

### 0.2 Shared validation messages

| Rule | Message |
|---|---|
| Customer missing / inactive (OC-01, OC-10, AC-1, AC-26) | "Select a customer." / "Customer {name} is inactive and cannot receive new quotations or orders." |
| Item missing / inactive / not stock-tracked | "Select an item." / "Item {code} is inactive." / "Item {code} is not stock-tracked. Use a service invoice for services." |
| Quantity | "Quantity must be greater than zero." / "Quantity allows at most 4 decimals." / "Serial items must be whole numbers." |
| Unit price | "Unit price is required." / "Unit price cannot be negative." / "Unit price allows at most 4 decimals." |
| Discount | "Discount must be between 0 and 100." |
| Tax code | "Select a tax code." / "Tax code {code} is inactive." |
| Dates | "Valid-until date cannot be before the quotation date." / "Requested date cannot be before the order date." / "Order date cannot be in the future." / "Due date cannot be before the invoice date." |
| No lines | "Add at least one line." |
| Reason (reject, cancel, release, revise, close short, void, reverse, return) | "Enter a reason." / "Reason can be at most 250 characters." |
| Creator approves own (AC-3) | "You created this order, so you cannot approve it. Ask another approver." |
| Approval limit (Q3) | "This order needs approval because {reason}: line {n} discount {pct}% is above 10%." / "...the total ({amount}) is above 10,000.00." / "This total ({amount}) is above {limit}. It needs approval by an Administrator or Finance approver." / "You can approve up to {limit}." |
| Locked order edited (OC-17, AC-7) | "Confirmed sales orders are locked. Use Revise to change them." |
| Quantity below shipped (AC-7) | "Line {n}: quantity cannot be below the shipped quantity {shipped}." |
| Price of shipped line | "Line {n}: the price cannot change after goods were shipped or invoiced." |
| Credit hold reasons (OC-15, AC-5, AC-6) | "Order total plus open balance ({amount}) exceeds the credit limit {limit} by {over}." / "Customer has invoices overdue by more than 15 days ({INV-...}, {days} days)." / "Customer is marked Credit hold." / "Customer has no credit (limit 0): payment is required before shipment." |
| Release (OC-72) | "Enter a reason to release this credit hold." / "You created this order, so someone else must release the credit hold." / "You can release holds up to {limit}. Above that, a Receivables collector or Administrator must release it." |
| Ship on hold (OC-30) | "{SO-...} is on credit hold and cannot be shipped until it is released." / "Customer {name} is marked Credit hold. Shipping is blocked." |
| Order not shippable | "{SO-...} is {status} and cannot be shipped." |
| Ship date (OC-34, AC-10) | "Ship date cannot be in the future." / "Ship date cannot be more than 30 days in the past." |
| Over-shipment (OC-33, AC-9, Q8) | "Line {n}: shipping {qty} exceeds the outstanding {outstanding} on the order. Over-shipment is not allowed." |
| Not enough reserved/available (AC-9) | "Line {n}: shipping {qty} exceeds the reserved quantity {reserved}." / "Line {n}: only {available} available at {location}." |
| Inventory side failed (OC-32, AC-11) | "Line {n}: {inventory message}. Nothing was posted." (messages reused verbatim from Inventory, e.g. "Lot {lot} is expired.", "Serial {sn} is not in stock at {wh}/{loc}.", "Lot number is required for item {code}.") |
| Shipment reversal refused (OC-35, AC-13) | "Cannot reverse: this shipment has already been invoiced ({INV-...})." / "This shipment has already been reversed." / "Cannot reverse: returns were already received against it." |
| Cancel order refused (OC-18, AC-22) | "Cannot cancel: goods have already been shipped. Close the order short instead." |
| Return qty (OC-40, AC-14) | "Return quantity {qty} exceeds the quantity shipped and not yet returned ({max})." / "Select the shipment line being returned." / "Select the lot or serials being returned." |
| Invoice qty (OC-51, AC-15) | "Line {n}: invoiced quantity {qty} is more than shipped and not yet invoiced ({avail})." / "All lines must belong to the same customer." |
| Invoice total (OC-54, AC-15, AC-16) | "Invoice total must be greater than zero." / "Invoice total {entered} does not equal lines plus tax {calculated}. Differences up to 0.05 are accepted." |
| Invoice edit / cancel refused | "Posted invoices cannot be edited. Issue a credit note instead." / "Cannot cancel: only draft invoices can be cancelled." |
| Service line (OC-56) | "Enter a description." / "Select a revenue category." |
| Receipt amount (OC-61, AC-17) | "Amount allocated to {INV-...} ({amt}) exceeds its open amount ({open})." / "Allocate the full receipt: unallocated amounts are not allowed." / "Receipt total must be greater than zero." / "{INV-...} is not posted and cannot be paid." |
| Receipt method | "Select a payment method." / "Reference is required for cheques and bank transfers." |
| Receipt post / void permission (OC-62, AC-18) | "Only a Receivables collector can post receipts." (shown instead of Post button; a POST gets 403) / "You entered this receipt, so someone else must void it." / "This receipt has already been voided." |
| Credit note application | "Applied amount exceeds the credit note's open amount ({open})." / "Applied amount to {INV-...} exceeds its open amount ({open})." / "Refund amount exceeds the credit note's open amount ({open})." / "Invoice and credit note must belong to the same customer." |
| Price maintenance (OC-12, Q5) | "Select a customer." / "Select an item." / "Effective-from date is required." / "Effective-to date cannot be before effective-from." / "This customer already has a price for {item} that overlaps {from} to {to}." |
| Customer credit fields | "Credit limit cannot be negative." / "Select payment terms." / "Tax number may contain letters, digits and - . / spaces only." |
| Code in use | "Code {x} is already in use." / "{x} is used by documents: deactivate instead." |

---

## 1. Sidebar navigation

Two new accordion groups, inserted between **Purchasing/Payables** and **Administration** (order: Master Data, Inventory, Purchasing, Payables, **Sales, Receivables**, Administration). Same `groups.Add(...)` tuple pattern as `_NavMenu.cshtml` with a new `SalesAlertService` (injected like `PAlerts`) providing the badge counts; a group heading renders only if at least one child renders. The group header shows the sum of child badges (`bg-red-lt`, existing behaviour) when collapsed.

```
SALES                  ti-shopping-bag      (group visible with Sales.View, or Sales.Manage/Approve)
  Quotations             Quotations          ti-file-description   Sales.View
  Sales orders           SalesOrders         ti-clipboard-list     Sales.View       [badge: orders pending MY approval]
  Credit holds           CreditHolds         ti-hand-stop          Sales.View       [badge: orders on credit hold]
  Shipments              Shipments           ti-truck-delivery     Sales.View
  Customer returns       CustomerReturns     ti-arrow-back-up      Sales.View
  Open orders            OpenOrders          ti-list-check         Sales.View
  Backorders             Backorders          ti-clock-pause        Sales.View
  Shipped, not invoiced  ShippedNotInvoiced  ti-receipt-off        Sales.View + CanSeeSalesAmounts
  Sales history          SalesHistory        ti-history            Sales.View
  Margin                 MarginReport        ti-chart-line         Sales.ViewCost
RECEIVABLES            ti-cash-banknote     (group visible with Receivables.View, Manage or Collect)
  Customer invoices      CustomerInvoices    ti-file-dollar        Receivables.View [badge: overdue invoices]
  Credit notes           CreditNotes         ti-file-minus         Receivables.View
  Receipts               CustomerReceipts    ti-cash              Receivables.View
  Customer balances      CustomerBalances    ti-scale              Receivables.View
  AR aging               ArAging             ti-chart-bar          Receivables.View [badge: overdue invoices]
  Customer statement     CustomerStatement   ti-file-text          Receivables.View
MASTER DATA (existing; add two links, visible with MasterData.View)
  Customer prices        CustomerPrices      ti-tag                MasterData.View
  Revenue categories     RevenueCategories   ti-category-2
INVENTORY (existing; add one link, visible with Inventory.View or Sales.View)
  Availability           StockAvailability   ti-packages           (next to Stock on hand)
```

Rules:
- **Group/item visibility:** `Sales.Manage` and `Sales.Approve` imply menu visibility (so an approver without explicit `Sales.View` is not locked out). Same for `Receivables.Manage/Collect` implying `Receivables.View`. **Shipments** items need `Sales.View` (posting needs additionally `Inventory.Manage`). **Margin** needs `Sales.ViewCost` only (AC-23). **Shipped, not invoiced** needs amount visibility because it is a value report. The **Availability** menu entry appears for `Inventory.View` or `Sales.View`.
- **Badges (`badge bg-red-lt ms-auto`, `aria-label`, hidden when 0), same numbers as Home cards (section 17) and reports:**
  - "Sales orders": orders in *Pending approval* that the current user **may approve** (has `Sales.Approve`, is not the creator, amount within their limit). `aria-label="3 sales orders pending your approval"`. Users without `Sales.Approve` see no badge.
  - "Credit holds": all orders *On credit hold* (Sales.View users see the count; approvers use it as their to-do).
  - "Customer invoices" and "AR aging": invoices that are open and past due (Receivables.View users).
- Active-link matching by controller, as today (`asp-action="Index"` for every link, so each report is its own controller with an `Index` action, like Purchasing).
- Icons are Tabler Icons names; fall back to the nearest glyph if one is missing and add it to the style-guide "icons used" list.

| Seeded role | Sees |
|---|---|
| Sales (`Sales.Manage`) | Sales group (all except Margin), amounts, Customer prices read |
| Sales manager (`Sales.Approve`, `Sales.ViewCost`) | Sales group + Approve/Release actions + Margin |
| Warehouse (`Inventory.Manage` + `Sales.View`) | Sales group read-only; can post Shipments and receive Customer returns; **no prices** |
| Finance AR clerk (`Receivables.Manage`) | Receivables group, invoice/credit note/receipt drafts; Sales amounts |
| Finance AR manager (`Receivables.Collect`, `Sales.ViewCost`) | Receivables group + post/void receipts, high-limit credit release, Margin |
| Purchasing, Viewer (`Sales.View`) | Sales group read-only, **no amounts**, no Receivables group |
| Administrator | Everything |
| None | No groups; direct URL = Access Denied |

---

## 2. Quotations
**Satisfies:** OC-01-OC-04, Q1. **AC:** AC-24 (permissions).

### 2.1 List: `GET /Quotations`
Header: `Sales` / "Quotations" `[+ New quotation]` (Sales.Manage). Filters (`card-header` form `role=search`): Search (number, customer), Status select (All, Draft, Sent, Accepted, Rejected, Expired, Converted), Date From/To, Valid-until From/To, "Expiring in 7 days" checkbox. Columns: Number (link), Date, Customer, Valid until (`text-danger` + `ti-alert-triangle` and hidden text "Expired" when expired), Lines, Total (amount rule), Status badge, Converted to (SO link), Created by. Row actions: View, Edit (Draft, Manage), Print `ti-printer`.
`Export CSV`. Empty: "No quotations yet. Quotations are optional: you can also create a sales order directly." + New (Manage). Filtered: "No quotations match your filters." + Clear. Default sort: date desc, number desc.
**Expiry:** status Sent/Draft past the valid-until date is displayed and queried as **Expired** (computed at read time plus a daily sweep so the stored status matches); nothing is deleted. An Expired quotation can be **Re-opened as Draft copy** ("Copy to new quotation", Manage) but cannot be accepted.

### 2.2 Form: `GET/POST /Quotations/Create|Edit/{id}` (Draft only)
Same two-card layout as the PO form (header card, lines card, totals card, footer actions).

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Number | read-only | - | | `QT-2026-nnnnnn`, assigned on first save |
| Customer | typeahead, active customers only | Yes | 0.2 | changing customer after lines exist: confirm "Changing customer refreshes default prices and terms." and re-prices lines still at the default price (overridden prices are kept) |
| Quotation date | date | Yes | default today | not in the future |
| Valid until | date | Yes | 0.2; default date + 30 days | `min = quotation date` |
| Payment terms | select (terms list, Purchasing 11) | Yes | "Select payment terms." | default from customer; hint "Default from customer: Net 30" |
| Delivery warehouse | select (active warehouses) | Yes | "Select a delivery warehouse." | used for availability captions |
| Ship-to address | textarea max 300 | No | | pre-filled from customer, editable |
| Notes to customer (printed) | textarea max 500 | No | | |
| Internal note | textarea max 500 | No | | not printed |

Lines grid columns (same as sales order lines, section 3.2, **without** reservation and credit columns): Item, Quantity, UoM, Unit price (defaulted per 3.2 price rules, editable), Discount %, Tax code, Line total. Availability caption under Item is shown (informational, nothing is reserved).
Buttons: `Save draft`, `Mark as sent` (`btn btn-primary`; modal "Mark {number} as sent to {customer}? It cannot be edited afterwards."), `Cancel`, `Delete draft` (never-sent drafts; otherwise Reject/Expire).

### 2.3 Details and status actions: `GET /Quotations/Details/{id}`
Read-only header, lines, linked SO card, History card.

| Status | Buttons (permission) |
|---|---|
| Draft | Edit, Mark as sent, Print preview, Delete draft (Manage) |
| Sent | **Accept** (`btn btn-success`), **Reject** (`btn btn-outline-danger`), **Withdraw to draft** (Manage; History entry), Print/PDF |
| Accepted | **Convert to sales order** (`btn btn-primary`, Manage), Print/PDF |
| Rejected | Shows reason in `alert alert-warning`; Copy to new quotation |
| Expired | `alert alert-secondary` "Expired on {date}."; Copy to new quotation |
| Converted | `alert alert-info` with link "Converted to SO-2026-000031"; Print/PDF |

- **Accept modal:** optional "Customer reference / accepted by" text (max 100), sets Accepted with date. **Reject modal:** reason required ("Reason" text 250).
- **Convert (OC-03):** `POST /Quotations/Convert/{id}` creates one SO in **Draft** with all header values, ship-to and **prices copied exactly (not re-looked-up)**; lines flagged "From quotation" and the price source caption reads "Quotation QT-... (price copied)". Both documents link to each other. The user is redirected to the SO edit form to review, add a customer PO reference and confirm. Convert is refused if the customer became inactive ("Customer {name} is inactive and cannot receive new orders.") or any item inactive (line list), nothing created. A quotation converts at most once.
- Print/PDF: `Quotations/Print/{id}` / `Pdf/{id}`, same layout family as 3.7 titled "QUOTATION", with "Valid until {date}", no stock, no credit info, signature block "Accepted by / date". Needs amount rule; a Draft prints with the "DRAFT" watermark.

---

## 3. Sales orders
**Satisfies:** OC-10-OC-20, OC-91-OC-93. **AC:** AC-1-AC-7, AC-22, AC-24.

### 3.1 List: `GET /SalesOrders`
Header: `[+ New sales order]` (Manage); an extra `btn-group` item "From quotation" opens a picker of Accepted quotations. Filters: Search (SO number, customer PO ref, customer name), Customer (typeahead), Status (multi-select chips; default "All except Cancelled and Closed"), Order date From/To, Requested date From/To, and checkboxes **Open lines only** (outstanding shipping quantity > 0 on a non-Closed, non-Cancelled order), **Backordered**, **On credit hold**, **Overdue** (requested date passed and not fully shipped), **Pending my approval** (Approve users only), Search / Clear.
Columns: Number + Rev badge, Order date, Customer, Customer PO, Requested date (`text-danger` + `ti-alert-triangle` and hidden "Overdue" text when overdue), Lines, Total (amount rule), Shipped % (`progress progress-sm` plus text "6 of 10 units"), Status badge + flag badges (Overdue, Backordered), Created by. Row actions: View, Edit (Draft, Manage), Print, `ti-truck-delivery` Ship (Confirmed/Partially shipped, not on hold, `Inventory.Manage`).
`Export CSV` (section 15). Empty: "No sales orders yet." + New (Manage); filtered: "No sales orders match your filters." + Clear. Default sort: order date desc, number desc.

### 3.2 Form: `GET/POST /SalesOrders/Create|Edit/{id}` (Draft only; Rejected re-opens as Draft; a revision is edited here too)

```
Sales > Sales orders                       SO (Draft)            Rev 1
+- Header ----------------------------------------------------------+
| Number: SO-2026-000031  Order date [2026-12-30]  Source: QT-...     |
| Customer [Beta Ltd v]  Credit: limit 20,000 / available 6,200       |
| Customer PO [____]  Terms [Net 30 v]  Deliver from [WH1 v]          |
| Requested date [2027-01-15]  Ship-to [textarea]  Notes [______]     |
+- Lines -------------------------------------------------------------+
| # |Item         |Qty|UoM|Unit price|Disc%|Tax    |Req.date|Avail.      |Total|x|
| 1 |A-100 Milk   | 10|EA |  8.00    | 0   |VAT 10%|2027-01-15|Available 20|80.00|x|
|   Price: customer price (2026-01-01 to 2027-12-31)  [Reset to default]|
| 2 |B-200 Cheese |  4|EA | 25.00    | 0   |VAT 10%|2027-01-15|Avail. 2 (2 backordered)|100.00|x|
| [+ Add line]                                                        |
+- Totals -------------------+ Subtotal 180.00  Tax 18.00  Total 198.00|
| Approval needed: none / Sales manager / Administrator or Finance     |
[Save draft] [Submit / Confirm order] [Cancel]  [Delete draft]
```

Header fields:

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Number | read-only | - | | `SO-2026-nnnnnn`, assigned on first save; revision shown `Rev n` |
| Order date | date | Yes | default today; "Order date cannot be in the future." | |
| Customer | typeahead, active customers only | Yes | 0.2 (AC-1) | selecting loads terms, ship-to, default price list, credit summary; changing customer with lines: confirm + re-price non-overridden lines |
| Customer PO reference | text max 50 | No | | printed on confirmation and invoice |
| Payment terms | select | Yes | "Select payment terms." | default from customer, editable (OC-10) |
| Delivery warehouse | select, active | Yes | "Select a delivery warehouse." | availability and reservations are computed for this warehouse; changing it with lines present re-checks availability |
| Requested delivery date | date | Yes | before order date message | default for new lines |
| Ship-to address | textarea max 300 | Yes | "Enter a ship-to address." | prefilled from the customer's default ship-to, editable per order; customer with several ship-tos shows a select above the textarea ("Ship-to: Head office / Warehouse 2 / Other"; Open Question 4) |
| Notes to customer (printed) | textarea max 500 | No | | |
| Internal note | textarea max 500 | No | | |
| Quotation | read-only link | | | when converted |
| Credit summary | read-only strip under Customer | | | "Credit limit 20,000.00 · Balance 8,300.00 · Open orders 5,500.00 · Available 6,200.00" with link "Customer balance"; amber `alert alert-warning` "This order (7,000.00) would exceed the available credit by 800.00. It will be put on credit hold when confirmed." when exceeded; red banner for manual Credit hold flag or overdue invoices. Informational: the real check runs on confirm. Shown only to users who see amounts. |

**Lines grid:**

| Column | Rules |
|---|---|
| Item | typeahead of active, stock-tracked items; caption "UoM EA · Tracking: Lot (expiry) · Standard price 8.50" |
| Quantity | in item base UoM (OC-11); > 0, 4 dp; Serial items whole numbers |
| UoM | read-only |
| Unit price | see price rules below; `step=0.0001`; required, >= 0 |
| Discount % | 0-100, default 0; > 10 shows inline `text-warning` "Needs Sales manager approval" (Q3) |
| Tax code | select active tax codes; default from item, else customer's default, else default tax code |
| Requested date | default header date; must be >= order date |
| Availability | read-only, `aria-live="polite"`; see 3.3 |
| Line total | read-only `qty x price x (1 - disc%)`, 2 dp, tax excluded |
| Remove `ti-x` | `aria-label="Remove line 1"`; shipped lines cannot be removed (revision) |

**Price defaulting and override (OC-12, Q5, AC-2):**
1. When an item is picked (or the customer changes), the server (`GET /SalesOrders/PriceFor?customerId&itemId&date&qty`) returns the price: the **customer-specific price effective on the order date**, else the **item's standard selling price**; none at all returns blank with caption "No selling price set for this item" and a link (Master data permitted) to maintain it.
2. A caption under the row states the source: "Customer price (effective 2026-01-01 to 2027-12-31)" / "Standard price" / "Overridden (default was 8.50)" / "Quotation QT-... (price copied)". Expired or future customer prices are ignored; the standard price is used and the caption adds "(customer price expired 2026-06-30)" when an expired one exists.
3. Editing the unit price marks the line **Overridden** (`badge bg-azure-lt`); `Reset to default` (`btn btn-link btn-sm`) re-fetches. Overriding needs `Sales.Manage`, which the form already requires, so no extra control; no reason is asked (Open Question 5). The original default and the override are logged in History.
4. Users with `Sales.ViewCost` additionally see under the price "Avg cost 5.00 · margin 37.5%" and a `text-warning` "Price is below cost." (non-blocking); other users see none of this (AC-23).
5. The price is **fixed at confirmation** (stored on the line); later list changes do not alter confirmed orders.

**Approval preview:** the Totals card shows live "Approval needed: Sales manager (line 1 discount 12% is above 10%)", "...(total above 10,000.00)", or "Administrator / Finance (total above 50,000.00)", or "None: confirms immediately" (Q3). It also warns "Credit check will run when you confirm."

**Buttons:**
- `Save draft` (`btn`).
- Primary button text depends on the preview: `Confirm order` (no approval needed; modal "Confirm {number} for {total}? Stock will be reserved for each line and credit will be checked.") or `Submit for approval` (modal "Submit {number} ({total}) to {Sales manager}?").
- `Cancel` (`btn btn-link`), `Delete draft` (never-saved-after-submit drafts; otherwise Cancel).
- Errors: model-level alert listing `Line 2: ...`; entries preserved. Customer/item inactivity is re-validated on submit.
- Empty lines row: "No lines yet. Add a line to begin."
- Result flashes: "SO-2026-000031 confirmed. Stock reserved for 1 of 2 lines; line 2 has 2 backordered." / "SO-... confirmed but put On credit hold: {reason}." / "SO-... submitted for approval."
- Totals AC-1 example: 10 @ 8.00 + 4 @ 25.00 renders Subtotal 180.00.

### 3.3 Stock availability in order lines (OC-16, OC-93)
- Each line shows a compact **Availability** cell (not an input): badge (0.1) + text "On hand 20 · Reserved 10 · **Available 10**" in the delivery warehouse (all locations except Quarantine, Blocked and expired lots, which are excluded from available). Under 576 px the text collapses to the badge plus `Available 10` and the rest moves to a `title`/popover with the full breakdown. Updates when item, quantity or warehouse changes (`GET /StockAvailability/Lookup?itemId&warehouseId` JSON; debounced 300 ms; `aria-live="polite"`; failure shows "Availability unavailable" `text-secondary` without blocking).
- When quantity > available the cell shows `bg-warning-lt` "Partly available: {available} now, {short} will be backordered" (does **not** block, Q7). Not available at all: `bg-danger-lt` "Not available: whole line will be backordered". Expected stock is added from open POs: "Next expected: 20 on PO-2026-000009 (2027-01-10)" (Purchasing.View users only; otherwise omitted).
- On a **confirmed** order's Details, the line columns become **Ordered / Reserved / Backordered / Shipped / Invoiced** (quantities; badge Reserved / Backorder n per 0.1), plus a link "Availability" opening the Inventory availability view (3.8) for the item.
- The availability shown on a Draft is a snapshot; the actual reservation happens only on confirm.

### 3.4 Details and status actions: `GET /SalesOrders/Details/{id}`
Header summary (`dl`; badges Status, Rev, Overdue, Backordered), credit-hold banner (3.5), lines table (Ordered / Reserved / Backordered / Shipped / Invoiced + Price, Disc, Total per amount rule), cards: "Shipments" (SHP links with date, status), "Invoices" (Receivables.View only; INV links, otherwise plain text), "Customer returns", "Quotation", History. `d-print-none` toolbar on the right.

Buttons per status and permission:

| Status | Buttons (permission) |
|---|---|
| Draft | Edit, Confirm / Submit for approval, Delete draft, Print preview (Manage) |
| Pending approval | **Approve**, **Reject** (`Sales.Approve`, not creator, within limit); Edit disabled; **Recall to draft** (Manage, creator, before any decision); Cancel (Manage) |
| Confirmed | **Ship** (`btn btn-primary`, `Inventory.Manage` + `Sales.View`), **Revise** (Manage), Print/PDF, Cancel (Manage, nothing shipped), Create invoice (Receivables.Manage, if there is shipped-uninvoiced quantity) |
| On credit hold | **Release hold** (`Sales.Approve` / `Receivables.Collect` per limit; SoD hint if creator), Revise, Cancel (Manage), **Ship disabled** with hint "On credit hold: release first." |
| Partially shipped | Ship, **Close short** (Manage), Revise (see Open Question 8), Create invoice, Print/PDF; Cancel not shown |
| Shipped | **Create invoice** (Receivables.Manage), Close (Manage, manual), Print/PDF |
| Invoiced | Print/PDF, Close (Manage) |
| Closed | Print/PDF; badge "Closed short" with reason and outstanding quantity when applicable |
| Rejected | `alert alert-warning` with reason; **Revise and resubmit** (Manage; returns to Draft) |
| Cancelled | read-only, reason shown |

Modals (`modal-blur`, focus to reason field, `Esc` closes, focus returns to opener):
- **Approve:** "Approve {number} for {total}?"; then the credit check runs: result Confirmed or On credit hold (flash tells which). SoD: disabled with hint; if total exceeds the user's limit the button is replaced by text "Needs {Administrator / Finance} approval (above {limit})" (Q3).
- **Reject:** required reason; flash "SO-... rejected."
- **Revise (OC-17, AC-7):** confirm "Revising releases the stock reserved for {number}, re-checks credit and may require approval again. You can edit it now." Opens the editable form (Rev n+1) with lines already shipped locked as below. While a revision is Pending approval or On credit hold the order cannot be shipped. On submit the system re-reserves and re-checks credit exactly as on first confirmation; it requires approval only if the revised order meets the Q3 rules. Rules: quantity cannot go below shipped ("Line {n}: quantity cannot be below the shipped quantity {shipped}."); price/discount of shipped or invoiced lines is locked; new lines allowed; lines without shipments editable. A reason is required ("Reason for revision", logged in History; Open Question 7).
- **Close short (OC-18, AC-22):** required reason; shows "Outstanding 4 of 10 on line 1 will be cancelled and their reservation released." Result status Closed (+ "Closed short" badge). Invoices for already-shipped goods remain possible afterwards.
- **Cancel (OC-18, AC-22):** required reason; releases reservations; refused after shipping with the 0.2 message; the button is hidden once anything shipped (replaced by Close short).
- **Release hold:** section 3.5.
- **Close:** plain confirm.

### 3.5 Credit hold banner and release dialog (OC-15, OC-70, OC-72, AC-5, AC-6)
When status is On credit hold, a full-width `alert alert-danger` with `ti-hand-stop` and `role="alert"` sits at the top of Details (and of the shipment screen for that SO), reading e.g.:

> **On credit hold.** {Reason list: one bullet per reason, from the 0.2 table.} Credit limit 20,000.00 · balance 8,300.00 · open orders 5,500.00 · this order 7,000.00. [Release hold] [View customer balance]

- Amounts in the banner are omitted for users without `CanSeeSalesAmounts` (they see reasons without numbers: "Over credit limit"); the Warehouse user sees "On credit hold: do not ship" and **the Ship button is absent**.
- **Release dialog** (`modal modal-blur`, `Release hold on {number}`): lists the reasons again, a required **Reason** textarea (max 250, "Enter a reason to release this credit hold."), a read-only line "Order value {total}; your release limit 10,000.00" and `Release hold` (`btn btn-warning`) / `Cancel`. Rules:
  - Not the creator (SoD): button disabled with the 0.2 hint, text "You created this order...".
  - `Sales.Approve` may release up to the **10,000.00** order value (Q6); above that only `Receivables.Collect` or Administrator; a Sales manager sees the replacement text "Needs a Receivables collector or Administrator (order above 10,000.00)" instead of the button.
  - A customer with the **manual Credit hold flag** shows "Customer is marked Credit hold. Remove the flag on the customer first (Receivables.Manage or MasterData.Manage)." and Release is disabled; the flag is not overridden by an order release.
  - Customers with limit 0 ("payment before shipment"): reason text "Customer has no credit (limit 0): payment is required before shipment." Release works as normal (the manager accepts the risk).
- Release result: status returns to Confirmed (or Partially shipped), flash "SO-... released from credit hold." History: user, time, reason (OC-72). The released order shows a small `badge bg-azure-lt` "Released" with tooltip of the reason.
- The order is **re-checked** only on confirm/revise, not automatically afterwards (Open Question 9).

### 3.6 Reservation and backorder display
- Confirm reserves from the delivery warehouse (available = on hand - other reservations - blocked/expired). Details lines show **Reserved** and **Backordered** columns; a line with Backordered > 0 gets the `Backorder n` badge and the order gets the `Backordered` flag (list filter "Backordered").
- Backorders are filled **in order-date order** when stock arrives (Q7); filling is automatic and logged in History as "Reservation changed: line 2 reserved +2 from GRN-2026-000031". The order list filter and the **Backorders** report (10.2) show them.
- Reservations are **not** a user-editable field; to un-reserve, cancel/close short/revise.
- On the shipment screen the **Ship now** default = Reserved quantity (OC-30); the shippable total never exceeds it (AC-9).

### 3.7 Print / PDF layout: `GET /SalesOrders/Print/{id}` (HTML, chrome hidden with `d-print-none`) and `GET /SalesOrders/Pdf/{id}` (`application/pdf`, filename `SO-2026-000031-rev2.pdf`)
Order confirmation for Confirmed, On credit hold (watermark "ON HOLD"), Partially shipped, Shipped, Invoiced, Closed; Draft/Pending print as preview with a diagonal "DRAFT - not confirmed" watermark. A4 portrait, 12 mm margins, black on white, base 10 pt. Requires `CanSeeSalesAmounts`; others get no Print button (a pick-list/delivery-note print without prices is on the Shipment, 5.4).

```
[Company logo/name]                       ORDER CONFIRMATION
Company address / tax no.                 No: SO-2026-000031   Rev 2
                                          Date: 2026-12-30    Page 1 of 2
Customer                      Ship to                    Terms
Beta Ltd, address, tax no.    Warehouse 2, address       Net 30
Customer PO: PO-778           Requested by 2027-01-15    Deliver from: WH1
-----------------------------------------------------------------------
# | Item code / description | Qty UoM | Unit price | Disc% | Tax | Net amount
1 | A-100 Milk              | 10 EA   | 8.00       | 0     | 10% | 80.00
...
-----------------------------------------------------------------------
Notes: ...                              Subtotal 180.00
                                        Tax (VAT 10%) 18.00
                                        TOTAL (USD) 198.00
Prepared by: {name}   Approved by: {name}, {date} (when approval applied)
Footer terms text (configurable)       Supersedes Rev 1 (when Rev > 1)
```
Repeat table header per page with "Continued", totals only on the last page, amounts right-aligned. Margin, cost, stock and credit data are **never** printed. PDF title metadata "Sales order SO-...".

### 3.8 Inventory availability view: `GET /StockAvailability` (OC-93)
Pretitle "Inventory"; permission `Inventory.View` **or** `Sales.View` (a Sales-only user sees quantities, no costs). Header action `Export CSV`.
Filters: Search (item code/name), Category, Warehouse (default: all), "Only items with reservations", "Only items that are short" (reserved > on hand or backorders > 0), Search / Clear.
Columns: Item (link to ledger), Warehouse, **On hand**, **Reserved** (link to the reservation drawer), **Available** (= on hand - reserved; `text-danger` when <= 0, badge per 0.1), **Backordered** (sum of backorder qty on open SOs), **On order** (open PO outstanding; Purchasing.View users only; hidden otherwise), UoM. One row per item x warehouse (collapsed over locations; Quarantine, Blocked and expired excluded from On hand shown, with an info line "Excludes quarantined, blocked and expired stock" and a toggle "Include them" that changes only the On hand display for Inventory.View users). Footer: no totals across UoMs.
**Reservation drawer** (`offcanvas`, from the Reserved number): table SO (link, Sales.View), Customer, Order date, Reserved qty, Backordered qty, Requested date; sorted by order date (the fill order); `aria-label="Reservations for {item} in {warehouse}"`.
Empty: "No stock matches your filters." Error: flash. Stock on hand (Inventory) also gains a **Reserved** and **Available** column pair (no costs involved) for users with Sales.View or Inventory.View; values equal this view.

---

## 4. Shipment (from sales order)
**Satisfies:** OC-30-OC-36. **AC:** AC-8-AC-13, AC-25.

### 4.1 List: `GET /Shipments`
Filters: Search (SHP number, SO number, customer, tracking), Customer, Warehouse, Status (All/Posted/Reversed/Reversal), Invoiced (All / Not invoiced / Partly / Invoiced), From/To date. Columns: Number, Date, SO (link), Customer, Warehouse, Lines, Carrier / tracking, **Value at selling price** (amount rule), **Invoiced** badge, Status, Posted by. `[+ New shipment]` opens the SO picker (`Inventory.Manage` + `Sales.View`). `Export CSV`. Empty: "No shipments yet. Open a confirmed sales order and choose Ship." Picker empty: "No sales orders are waiting to be shipped." (lists Confirmed and Partially shipped orders, not on credit hold; a collapsed note "2 orders on credit hold are not shown" links to the Credit holds list).

### 4.2 Create: start from an SO
Entry points: SO Details `Ship`, or `New shipment` > "Select sales order". A shipment without an SO is impossible (Q2): `GET /Shipments/Create` without `soId` redirects to the picker; a crafted POST gets "Goods can only be shipped against a sales order." `GET/POST /Shipments/Create?soId={id}`. No draft: posted atomically (OC-32), same as Purchasing GRN.

```
Sales > Shipments                       Ship SO-2026-000031  (Beta Ltd)
+- Header ------------------------------------------------------------+
| Ship date [2026-12-30]  Delivery note: SHP-... (on posting)  WH1     |
| Carrier [____]  Tracking ref [____]  Ship-to: Warehouse 2   Note [__]|
+- Lines (reserved qty by default) -------------------------------------+
|#|Item|Ordered|Shipped before|Outstanding|Reserved|Ship now|Location|Lot / Serial|
|1|A-100|10|0|10|10|[ 6 ]|MAIN|L2 (exp 2027-03-31) 5 | L1 1 [Suggested]|
|2|L-200|3|0|3|3|[ 3 ]|MAIN|Serials: 3 entered|
+-----------------------------------------------------------------------+
[Post shipment] [Cancel]                    Lines: 2   Units: 9
```

Header fields:

| Field | Type | Req | Rules |
|---|---|---|---|
| Number | read-only | - | `SHP-2026-nnnnnn` on posting (also printed as the delivery-note number, OC-34) |
| Sales order | read-only link + customer | - | |
| Ship date | date, default today, `max=today`, `min=today-30d` | Yes | 0.2 (OC-34, AC-10) |
| Warehouse | read-only (= SO delivery warehouse) | - | changing warehouse is done by revising the SO (reservations are per warehouse) |
| Carrier | text max 50 | No | text only |
| Tracking reference | text max 50 | No | text only |
| Ship-to address | read-only text from the SO | - | |
| Note | textarea max 500 | No | |

Line columns: **Item** (+ caption UoM and tracking badge `Lot`/`Lot . Exp`/`Serial`), **Ordered**, **Shipped before**, **Outstanding**, **Reserved**, **Ship now** (default = Reserved; may be 0 to skip; at least one > 0: "Enter a quantity on at least one line."), **Location** (active locations of the warehouse excluding Quarantine; default `MAIN`), **Lot / Serial** (below), **Price** and **Line value** (amount rule; absent for Warehouse). No cost or COGS is shown (the COGS at moving average is calculated on posting and visible only on Details to `Sales.ViewCost`).

**Quantity rules (OC-33, AC-9, Q8):** hint under Ship now "Max {min(outstanding, reserved + available)}". Client check: `ship now > outstanding` shows `is-invalid` with the over-shipment message (no tolerance); `ship now > reserved` for lines with backorder shows "Only {reserved} is reserved; {short} is backordered." and caps at reserved + any freely available stock (rule: you may ship beyond reserved only from stock that is **available** i.e. not reserved by other orders, never from other orders' reservations; Open Question 10). Server authoritative; entries are preserved on rejection.

**Lot/serial entry reuses the Inventory components verbatim** (`_LotCell` lot select, `Suggest lots`/FEFO, `_SerialModal`, from Inventory 4.4 and 4.5), with these specifics:
- **Lot items:** the Lot cell is a select of lots at the chosen location (shown with expiry and available quantity). Expired lots ("L3 . exp 2026-11-30 . Expired") and Blocked lots are shown **disabled** with the reason (OC-31, AC-12). Lots reserved to other orders show reduced availability ("L2 . 5 available (3 reserved elsewhere)").
- **FEFO suggestion:** on page load the server pre-splits each lot line using FEFO (earliest expiry first, then oldest receipt for non-expiring lots), each split line with `badge bg-azure-lt` "Suggested"; `Suggest lots` (`ti-wand`) re-runs it after quantity/location changes (`POST /Shipments/SuggestLots`). Changing the lot or quantity removes the badge (override, no confirmation). Group caption "Ship 8, allocated 8" or `text-danger` "Allocated 5 of 8: only 5 usable".
- **Serial items:** Qty is read-only and equals the serial count; the cell shows `Serials: 3 entered` / `Enter serials` and opens the Inventory serial modal with tabs **Pick from stock** (default; only serials in stock at the location, Blocked ones disabled), Paste list, Range. Serial not in stock: "Serial {sn} is not in stock at {wh}/{loc}." No-JS fallback `SerialsText` textarea. If the SO line already has reserved specific serials (not in this release), none are pre-picked (Open Question 11).
- Unit cost is **never entered**; the Inventory issue is posted at moving average cost (OC-32).

**Buttons:** `Post shipment` (`btn btn-primary`; modal "Post shipment? Stock will be issued and the order updated. Posted shipments cannot be edited; mistakes are fixed by reversal."), `Cancel`. Disabled while submitting. Success flash "SHP-2026-000044 posted. SO-2026-000031 is now Partially shipped (4 backordered)." (or "... is now Shipped."), then redirect to Shipment Details with a `Print delivery note` prompt (not automatic).
**Errors:** model-level alert listing failures per line, including Inventory messages, "Nothing was posted." (AC-11); concurrency (AC-25): "Another user shipped against this order at the same time, or the stock was taken. Nothing was posted. Review the reserved quantities and try again." with Reserved/Outstanding reloaded.
**Preconditions rendered instead of the form:** SO on credit hold (0.2, with link to the SO and, for approvers, a Release button), customer Credit hold flag, SO not shippable by status, SO revision Pending approval. A deactivated customer does **not** block (OC-92): shown as `alert alert-info` "Customer {name} is inactive; existing orders can still be shipped."

### 4.3 Details: `GET /Shipments/Details/{id}`
Read-only header; lines (Item, Location, Lot/Expiry or serials in a collapsed accordion when > 20, Shipped qty, Price and Value per amount rule, **Invoiced qty**, and for `Sales.ViewCost` users **Unit cost (moving average)** and **COGS**), link to the Inventory issue ("Inventory issue GI-2026-000051"), links to SO, Invoices, Returns, History.
Buttons: `Reverse` (`btn btn-outline-danger`, `Inventory.Manage` + `Sales.View`; modal with required reason; restores stock and re-establishes the reservation, OC-35), disabled with hint "Invoiced on INV-...: cannot reverse" when invoiced; `Create invoice` (Receivables.Manage, uninvoiced lines); `Create return` (Sales.Manage, Posted only); `Print delivery note` (4.4). When reversed the Reverse button is replaced by "Reversed by SHP-...-R"; a reversal is a Posted document with the `Reversal` badge and "Reverses SHP-..." link.

### 4.4 Delivery note print: `GET /Shipments/Print/{id}`
A4 packing/delivery note: company block, "DELIVERY NOTE SHP-2026-000044", SO reference, customer PO, ship-to, carrier/tracking, table (Item code/description, Qty, UoM, Lot/Expiry or serial list (more than 20 serials printed as a range or "see list" in a second page), Location is omitted), "Received by / signature / date" block. **No prices** and no cost for anyone (a delivery note is a quantity document; users without amounts see the identical print). Prices on the printed order confirmation and invoice only.

---

## 5. Customer returns (RMA) and credit notes
**Satisfies:** OC-40-OC-43, OC-42 (Q12). **AC:** AC-14, AC-19.

### 5.1 List: `GET /CustomerReturns`
Filters: Search (RMA number, SO, SHP, customer), Customer, Status (All/Draft/Received/Cancelled), Warehouse, From/To date. Columns: Number, Date, Customer, Shipment (link), Items count, **Return location** (Quarantine badge), Credit note (link or "-"), Status, Created by. `[+ New customer return]` (Sales.Manage). `Export CSV`. Empty: "No customer returns yet. Open a posted shipment and choose Create return."

### 5.2 Form: `GET/POST /CustomerReturns/Create?shipmentId={id}` (and `Edit/{id}` while Draft)
Requires `Sales.Manage` to raise/edit; **receiving** (posting) needs `Inventory.Manage` + `Sales.View` (warehouse). Both buttons appear on the same screen for users who hold them (one with both permissions can do both).

| Field | Type | Req | Rules / message |
|---|---|---|---|
| Number | read-only | - | `RMA-2026-nnnnnn` on posting (Receive) |
| Customer / Shipment | read-only after picking the shipment | Yes | picker lists posted, non-reversed shipments of one customer; "Select the shipment line being returned." |
| Return date | date | Yes | `max=today`, `min=today-30d`; "Return date cannot be in the future." |
| Reason | select: Damaged, Wrong item, Not ordered, Quality, Expired, Other | Yes | "Select a reason." (Other requires note: "Describe the reason.") |
| Return to location | select of active locations of the shipment warehouse, **including** Quarantine locations (OC-41); default = location the goods were shipped from; a `badge bg-orange-lt` "Quarantine" appears on the option | Yes | "Select a location." Different-warehouse returns are not supported (out of scope); the select is limited to the original warehouse |
| Note | textarea 500 | No | |

Lines grid (pre-filled from the shipment, user picks which to return): **Shipment line** (item, shipped, previously returned, **returnable** = shipped - returned), **Return qty** (0 skips; <= returnable; "Return quantity {qty} exceeds the quantity shipped and not yet returned ({max})."), **Lot / serial being returned** (lot lines: the lot(s) shipped, locked to those lots; serial lines: multi-select of the serials shipped on that line, qty = count; messages as 0.2), **Original price** (amount rule) and **Original unit cost** (hint only for `Sales.ViewCost`: "Returned at original cost 5.00; average cost is not changed").
Info panel: "Posting receives the goods back into {location} at the original cost. {n} lines were invoiced: a credit note of {amount} incl. tax will be created. Un-invoiced lines need no credit note." (credit amount visible to amount users; others see the text without numbers).

Buttons: `Save draft` (Sales.Manage), `Receive return` (`btn btn-primary`; modal "Receive {n} units back into {location}? Stock increases and a credit note is created for invoiced goods. Posted returns cannot be edited."), `Cancel`, `Delete draft`. Posting is atomic with the Inventory receipt and credit note (OC-41/42). On success flash "RMA-2026-000007 received. CN-2026-000003 created for 22.00 (open)."; with un-invoiced goods: "RMA-... received. No credit note needed: goods were not yet invoiced (OC-43)."
Errors: model alert per line (0.2); concurrency message.

### 5.3 Return details: `GET /CustomerReturns/Details/{id}`
Read-only header, lines, linked Inventory receipt, shipment, credit note(s), History. Buttons: `Print` (browser print). No reversal of a received return in this release (Open Question 12). Quarantined goods are moved to sellable stock later by an Inventory **Transfer** (existing screen), shown as a hint "To release quarantined stock, transfer it with Inventory > Transfers."

### 5.4 Credit notes: `GET /CreditNotes` and `/CreditNotes/Details/{id}` (Receivables.View)
List filters: Search (CN number, customer, INV), Customer, Status (All/Open/Partly applied/Applied/Refunded), From/To date. Columns: Number, Date, Customer, Source (RMA link / Manual), Invoice (original), Total, **Open amount**, Status, Created by. `Export CSV`. Empty: "No credit notes yet. Credit notes are created automatically when invoiced goods are returned."
A credit note is system-created from an RMA (OC-42); **manual credit notes** for price/service corrections are also allowed (`Receivables.Manage`, button `New credit note`: customer, invoice reference, reason, lines of description/revenue category/qty/price/tax, or items for price correction without stock; Open Question 13).
Details: header (customer, original invoice, RMA, date, reason), lines (Item/description, Qty, Original price, Tax, Total), totals, **Applications** table (Date, Applied to INV-..., Amount, by) and **Refunds** table (RCT-... refund, amount), History. Buttons (Receivables.Manage unless noted):
- **Apply to invoices** (`btn btn-primary`, when open amount > 0): `GET/POST /CreditNotes/Apply/{id}` page with the open invoices of that customer: grid (Document, Invoice date, Due, Open, **Apply now**, checkbox), prefilled sum <= credit open amount; messages 0.2; confirm modal "Apply {amount} of {CN} to {n} invoices?"; effect immediate (applications are posted documents). Success flash "CN-... applied: INV-... now has 80.00 open."
- **Record refund** (`btn btn-outline-secondary`, `Receivables.Collect`): modal with Date (`max=today`), Method (Bank transfer / Cheque / Cash), Reference (required for transfer/cheque), Amount (<= open, default open), Note. Creates a refund `RCT-` document ("recorded only", no bank file, Q12; hint text "This only records the refund. Pay the customer through your bank.") and reduces the credit note open amount. Void of a refund follows 6.3.
- Posted credit notes cannot be edited; **Unapply** is not offered in this release (Open Question 13).
Customer balance and statement reflect applications and refunds immediately (AC-19).

---

## 6. Customer invoices
**Satisfies:** OC-50-OC-56. **AC:** AC-15, AC-16, AC-26.

### 6.1 List: `GET /CustomerInvoices`
Header: split `btn-group` `[+ New invoice]` (Receivables.Manage): items "From shipments", "Service invoice". Filters: Search (INV number, customer, SO, customer PO), Customer, Status (All/Draft/Posted/Partially paid/Paid/Cancelled), **Overdue only**, **Open only**, Invoice date From/To, Due date From/To. Columns: Number, Invoice date, Customer, Source (SO links; "Consolidated (3 SO)" for several; "Service"), Due date (`text-danger` + `ti-alert-triangle` and hidden "Overdue" when overdue), Total, **Open** , Status + Overdue/Service badges, Posted by. Row actions: View, Edit (Draft), Print. `Export CSV`. Empty: "No invoices yet." + New. Filtered: "No invoices match your filters." Overdue count chip "{n} overdue" beside the title (matches badge).

### 6.2 Create from shipments: `GET/POST /CustomerInvoices/Create?customerId={id}&shipmentId={id}`
Step 1 **"Select customer and shipments"** (`GET /CustomerInvoices/SelectShipments`): customer typeahead (required; inactive customers allowed, OC-92); then a table of that customer's Posted shipment lines with **uninvoiced** quantity > 0: checkbox, SHP, Date, SO, Item, Shipped, Invoiced, **To invoice** (= uninvoiced), Price (from the order). "Select all". Empty: "Nothing is waiting to be invoiced for this customer." Entry also from SO/Shipment Details ("Create invoice") preselecting those lines. Consolidation (OC-52): any mix of shipments of the **same customer**; mixing customers is impossible by construction (message 0.2 on crafted input). Payment terms differing between SOs: the invoice uses the customer's terms with a warning "Orders use different terms (Net 30, Net 15); the customer's terms are applied." (Open Question 14).
Step 2 **Draft invoice form**:

```
Receivables > Customer invoices                      INV (Draft)
+- Header ------------------------------------------------------------+
| Number: (on posting)  Customer: Beta Ltd  Invoice date [2026-12-30]  |
| Terms [Net 30 v]  Due date [2027-01-29]  Customer PO(s): PO-778      |
| Bill-to / Ship-to (read-only)  Note [____]  Entered total [198.00]   |
+- Lines ---------------------------------------------------------------+
|#|SHP|SO|Item|Qty to invoice|Unit price|Disc%|Tax|Net|Line total|x|
+- Totals: Subtotal 180.00  Tax 18.00  Total 198.00  (entered 198.00 OK) |
[Post invoice] [Save draft] [Cancel] [Cancel draft]
```

| Field | Type | Req | Rules |
|---|---|---|---|
| Number | read-only | - | `INV-2026-nnnnnn` on posting |
| Customer | read-only | - | |
| Invoice date | date | Yes | default today; not in the future |
| Payment terms | select | Yes | default customer terms; recalculates Due date |
| Due date | date | Yes | = invoice date + terms (editable? **no**, read-only unless "Immediate"; hint "From terms: Net 30"; Open Question 15) |
| Customer PO | read-only | - | from SO(s) |
| Note | textarea max 500 | No | printed |
| Entered total (control total) | number, optional-looking but **required** | Yes | compared with calculated total (OC-54, AC-16); message 0.2; live indicator "Matches" (`text-success`) / "Difference 0.20" (`text-danger`) with `aria-live="polite"`; tolerance 0.05. Prefilled with the calculated total because the document is system-built, so users only change it when comparing with a paper copy (Open Question 16) |

Lines: columns above. **Qty to invoice** editable down from uninvoiced (> 0, <= uninvoiced; message 0.2), price/discount/tax **read-only** (from the order, OC-51: "Prices come from the order."), line removable (`ti-x`) = not invoiced now. Zero lines: "Add at least one line." / zero-total: "Invoice total must be greater than zero." Lines on a shipment that was reversed are not offered.
Buttons: `Post invoice` (`btn btn-primary`; modal "Post invoice {total} for {customer}? Posted invoices cannot be edited; corrections are made with a credit note. Due {date}."), `Save draft`, `Cancel` (`btn btn-link`), `Cancel draft` (`btn btn-outline-danger btn-sm`, modal asks reason; "Cancelled" Draft frees its shipment lines for invoicing again). Success flash "INV-2026-000012 posted for 198.00. SO-2026-000031 is now Invoiced." Concurrency: "Another invoice used these shipment lines. Nothing was posted. Refresh the quantities and try again." (AC-15).
Preconditions: if a line was invoiced elsewhere meanwhile: "Line {n}: invoiced quantity {qty} is more than shipped and not yet invoiced ({avail})."

### 6.3 Manual service invoice: `GET/POST /CustomerInvoices/CreateService` (OC-56, Q13)
Same header as 6.2 but customer is chosen (active or inactive); lines have no shipment link:

| Column | Rules |
|---|---|
| Description | text max 200, required ("Enter a description.") |
| Revenue category | select of active revenue categories (section 12.2), required ("Select a revenue category.") |
| Quantity | > 0, default 1, 4 dp |
| Unit price | >= 0, 4 dp |
| Tax code | active tax code |
| Line total | read-only |

No Item column (non-stock), `Service` badge, no effect on stock or shipped-quantity matching; terms, control total and Post/Cancel as 6.2. Empty revenue category master: `alert alert-warning` "Create at least one revenue category before entering service invoices." + link (Master data permitted).

### 6.4 Details: `GET /CustomerInvoices/Details/{id}`
Header (customer, dates, terms, status badges), lines (SHP and SO links; Item or Description + Revenue category), totals, **Payments** card (RCT/CN applications: date, document, amount, voided shown struck through with the word "Voided"), **Credit notes** card, History. Toolbar:

| Status | Buttons (permission) |
|---|---|
| Draft | Edit, Post invoice, Cancel draft (Receivables.Manage); Print preview |
| Posted / Partially paid | **Record receipt** (`btn btn-primary`, `Receivables.Manage`, opens 7.2 preselecting this invoice), **Create credit note** (Receivables.Manage; opens a manual credit note for price/quantity correction), **Apply credit note** (when the customer has an open one), Print/PDF; no Edit |
| Paid | Print/PDF, Create credit note |
| Cancelled | read-only, reason |

Early-payment terms (Q10): info line "2/10 net 30: discount {amount} if paid by {date} (not applied automatically)" `text-secondary`.
Cost and margin: a "Margin" card (revenue - COGS) appears only for `Sales.ViewCost` (AC-23).

### 6.5 Print / PDF: `GET /CustomerInvoices/Print/{id}` and `Pdf/{id}` (filename `INV-2026-000012.pdf`)
Posted/Partially paid/Paid (Draft prints with "DRAFT" watermark; Cancelled with "CANCELLED"). A4 portrait, 12 mm margins, 10 pt. Needs `CanSeeSalesAmounts`.

```
[Company name/logo]                       TAX INVOICE
Company address, tax no.                  No: INV-2026-000012
                                          Date: 2026-12-30   Due: 2027-01-29
Bill to                       Ship to                     Terms
Beta Ltd, tax no.             Warehouse 2                 Net 30
Customer PO: PO-778  Our order: SO-2026-000031  Delivery: SHP-2026-000044
-----------------------------------------------------------------------
# | Description (code) | Delivery | Qty UoM | Unit price | Disc% | Tax | Net
-----------------------------------------------------------------------
Notes ...                              Subtotal 180.00
Bank details for payment (company)     Tax (VAT 10%) 18.00
                                       TOTAL DUE (USD) 198.00
                                       Paid to date 0.00 / Balance due 198.00
Payment terms text; early-payment discount line; Page 1 of 1
```
Group lines by shipment with a sub-heading "Delivery SHP-... {date}" for consolidated invoices; tax breakdown by code; the printed "Paid to date/Balance due" reflects the state at print time; **Credit note print** (`CN-...`, title "CREDIT NOTE", "Against INV-...") uses the same layout. No cost data.

---

## 7. Customer receipts (cash application)
**Satisfies:** OC-60-OC-64, Q9, Q10. **AC:** AC-17, AC-18, AC-19, AC-25.

### 7.1 List: `GET /CustomerReceipts`
Filters: Search (RCT number, reference, customer), Customer, Method, Type (Receipt/Refund), Status (All/Draft/Posted/Voided), From/To date. Columns: Number (draft shows "Draft"), Date, Customer, Method, Reference, Amount, Allocated to (count/links), Type, Status badge, Entered by, Posted by. `[+ New receipt]` (Receivables.Manage). `Export CSV`. Empty: "No receipts yet." Read-only for Receivables.View.

### 7.2 Receipt with allocation: `GET/POST /CustomerReceipts/Create?customerId={id}&invoiceId={id}` and `Edit/{id}` (Draft)
Requires `Receivables.Manage` to create/save drafts; **posting needs `Receivables.Collect`** (OC-62, AC-18). A clerk without Collect sees `Save draft` only; the **Post** button is absent and the footer text reads "Only a Receivables collector can post receipts." A user with both can post directly.

```
Receivables > Receipts                    New receipt
+- Header -----------------------------------------------------------+
| Customer [Beta Ltd v]  Date [2026-12-30]  Method [Bank transfer v]  |
| Reference [____]  Note [____]                                       |
| Customer open balance: 3,540.00 (invoices 3,900.00 - credit notes 360.00)|
+- Allocation --------------------------------------------------------+
|[ ]|Document |Type   |Due       |Total |Open  |Apply now |Note        |
|[x]|INV-..07 |Invoice|2027-01-02|180.00|180.00|[100.00]  |Partial     |
|[x]|CN-..03  |Credit |-         |-30.00|-30.00|[-30.00]  |applied     |
|[ ]|INV-..09 |Invoice|2027-01-10|500.00|500.00|[      ]  |            |
+----------------------------------------------------------------------+
Receipt amount = sum of allocations: 70.00        [Post receipt] [Save draft] [Cancel]
```

| Field | Type | Req | Rules |
|---|---|---|---|
| Number | read-only | - | `RCT-2026-nnnnnn` on posting (drafts "Draft") |
| Customer | typeahead (any customer with open items; inactive allowed, OC-92) | Yes | grid loads after selection |
| Receipt date | date, `max=today`, `min=today-30d` | Yes | "Receipt date cannot be in the future." |
| Method | select Bank transfer / Cheque / Cash | Yes | "Select a payment method." |
| Reference | text max 50 | Yes for Bank transfer and Cheque, optional for Cash | 0.2 |
| Note | textarea max 250 | No | |
| Receipt amount | read-only = sum of allocations | | must be > 0 |

Allocation grid (OC-60, OC-61): rows are **Posted / Partially paid invoices** and **open credit notes** of the customer; Draft and Cancelled invoices are not listed. Checkbox selects a row and prefills **Apply now** with the open amount (editable down, 2 dp, > 0, <= open; 0.2 messages). Credit notes are negative allocations. Quick actions: `Allocate to all due` (items due on/before the receipt date, oldest first), `Clear`. Running total with `aria-live="polite"`. There is **no free amount field**: the receipt amount is always the sum of allocations (no deposits, Q9); the server also rejects any unallocated remainder: "Allocate the full receipt: unallocated amounts are not allowed." Early-payment information column "2/10 net 30: discount {amount} until {date} (not applied)" (Q10).
Buttons: `Post receipt` (Collect; modal "Post receipt of {amount} from {customer}? Posted receipts cannot be edited; use Void to correct."), `Save draft`, `Cancel`. Success flash "RCT-2026-000012 posted. INV-2026-000007 is now Partially paid (80.00 open)." (AC-17). Concurrency (AC-25): "Another receipt changed these invoices. Nothing was posted. Review the open amounts and try again." Missing Collect on POST: 403 Access Denied (AC-18).
Draft stays editable by its creator and Manage; drafts do not reduce invoice open amounts.

### 7.3 Details and Void: `GET /CustomerReceipts/Details/{id}`
Header, allocations table (Document, Allocated, Open after), History. Status Posted: `Void receipt` (`btn btn-outline-danger`, `Receivables.Collect`; modal with required "Reason for voiding" and warning "Voiding reopens the invoices and credit notes it paid."); **SoD:** disabled with hint "You entered this receipt, so someone else must void it." for the user who entered it (OC-62, AC-18). Voided: `alert alert-danger` "Voided by {user} on {date}: {reason}", allocations struck through with the word "Voided", no buttons (voiding twice refused: "This receipt has already been voided."). Draft: Edit, Post (Collect), Delete draft. Print: `Print receipt` (browser print, no bank details). Refund documents show Type "Refund" and the credit note link.

---

## 8. Customer balance
**Satisfies:** OC-71, OC-15. **AC:** AC-5, AC-6, AC-19, AC-20.
`GET /CustomerBalances` (list) and `GET /CustomerBalances/Details/{customerId}` (Receivables.View; Sales.Approve users also may open it from the credit-hold banner via link, permitted for `Sales.Approve` too).

**List:** filters Search (customer), "Over limit", "With overdue", "On credit hold", "Hide zero balances" (default on). Columns: Customer, Credit limit, **Balance** (open invoices - open credit notes), **Open orders** (confirmed not yet invoiced), **Available credit** (limit - balance - open orders; `text-danger` when < 0), Overdue amount, Flags (Credit hold / Over limit / Overdue badges), link "Statement". Totals row. `Export CSV`. Empty: "No customers with a balance."

**Details:** header card with customer, terms, tax number, status flags, `Edit customer` (MasterData.Manage). Summary strip (`row row-cards`, four cards): **Credit limit**, **Open invoices (net of credit notes)**, **Open orders**, **Available credit** with the formula caption "Available = limit - balance - open orders" and `text-danger` + text "Over limit by 800.00". Limit 0 shows "No credit: payment before shipment". Cards below: **Open invoices** (Number, Date, Due, Total, Open, Days overdue, Status), **Open credit notes**, **Open orders** (SO link, status, Open value = ordered unshipped + shipped-uninvoiced), **Orders on credit hold** with link to release, "Recent receipts". Buttons: `Record receipt` (Manage), `New order` (Sales.Manage), `Statement`, `Set / clear credit hold` (see 11.2). Without amount rights, the screen is not reachable (permission is Receivables.View; Sales.Approve sees it too).

---

## 9. Customer master additions (OC-70)
**Satisfies:** OC-70, OC-12 (default price list), OC-92. Edits the existing Customers Index/Form/Details (generic `Shared/Crud`; view `MasterData.View`, edit `MasterData.Manage`).

### 9.1 Form: new card "Sales and credit" below existing fields (read-only on Details for View)

| Field | Type | Req | Validation / message | Notes |
|---|---|---|---|---|
| Payment terms | select (fixed terms list, Purchasing 11; default "Net 30") | No | "Select payment terms." | used as default on quotation/order/invoice |
| Credit limit | number `step=0.01` >= 0 | Yes (default 0) | "Credit limit cannot be negative." | **0 = no credit, payment before shipment** (Q6); hint shown under the field; editable only with `Receivables.Manage` additionally (field read-only otherwise, Open Question 17) |
| Tax number | text max 30 | No | "Tax number may contain letters, digits and - . / spaces only." | printed on invoices |
| Default tax code | select active tax codes | No | | default on new lines |
| Default price list | select: "Standard prices" (default) / "Customer-specific prices" | Yes | | "Customer-specific prices" is explanatory only: customer prices are always looked up first, then standard (Q5); the control exists to let a customer be restricted to standard prices ("Standard only"). Open Question 18 |
| Ship-to addresses | repeatable group (Label max 40, Address textarea max 300, Default radio) | At least one default if any | "Mark one ship-to as default." | 0..n; the default fills new orders; shown in a table card "Ship-to addresses" with add/remove |
| Credit hold (manual) | switch | No | | when on: customer cannot get orders confirmed or shipments posted; requires reason text (max 250) in modal; shows badge; setting/clearing is logged in History; set with `Receivables.Manage` or `Sales.Approve`; clearing with `Receivables.Manage`/`Collect`/Administrator |
| Credit hold reason | read-only text | | shown on Details when set | |

**Customers list:** add columns **Terms**, **Credit limit** (amount rule: shown to `Receivables.View`/`Sales.Manage`; otherwise absent) and a **Credit hold** badge. Filter "On credit hold".
**Customer Details:** new card "Sales" with open orders count, open balance (Receivables.View), available credit, last order date, links "Sales orders", "Statement", "Balance", "Prices". **Deactivation (OC-92, AC-26):** confirm modal adds "Inactive customers cannot receive new quotations or orders. Existing orders can still be shipped, invoiced and collected."

---

## 10. Customer-specific prices and revenue categories (master screens)

### 10.1 Customer prices: `GET /CustomerPrices`, `Create`, `Edit/{id}` (view `MasterData.View`, edit `MasterData.Manage` or `Sales.Manage`; Open Question 19)
**Satisfies:** OC-12, Q5, AC-2. Master Data group.
Also shown on Item Details (card "Selling prices": standard selling price and customer prices) and Customer Details.
List filters: Customer (typeahead), Item (typeahead), Status (All / Current / Future / Expired; default Current + Future), Search. Columns: Customer, Item, Unit price (4 dp), **Effective from**, **Effective to** ("Open-ended" when empty), Status badge (Current: today within range; Future; Expired), Created by, Actions (Edit; Expire now `ti-calendar-off` sets effective-to to yesterday... **today**, Delete only if never used on a document else disabled `ti-lock` "Used on orders: expire it instead"). Empty: "No customer-specific prices yet. Orders use the item's standard selling price." `Export CSV`.

Form fields:

| Field | Type | Req | Validation |
|---|---|---|---|
| Customer | typeahead, active | Yes | "Select a customer." |
| Item | typeahead, active stock-tracked | Yes | "Select an item." |
| Unit price | number `step=0.0001` >= 0 | Yes | 0.2 |
| Effective from | date | Yes | "Effective-from date is required." |
| Effective to | date | No | "Effective-to date cannot be before effective-from." |
| Note | text max 250 | No | |

Overlap rule: one customer + item cannot have two prices whose date ranges overlap (0.2 message with the conflicting row's dates and a link). Editing a price already **used on a confirmed order** changes nothing on that order (prices are fixed at confirmation). An optional "Add similar" button duplicates a row to start the next period. A bulk CSV import is out of scope (Open Question 20).
The **standard selling price** lives on the Item form as before (field "Selling price (standard)"; the Item form is outside this document; if missing it is added there per Open Question 21).

### 10.2 Revenue categories: `GET /RevenueCategories`, `Create`, `Edit/{id}` (view `MasterData.View`, edit `MasterData.Manage`)
Same pattern as Expense categories in Purchasing 12.2. List: Code, Name, Description, Status, Actions (Delete only if never used). Fields: Code (max 20, unique, upper-cased; "Code {x} is already in use."), Name (max 80, required), Description (max 250), Active. Used categories can only be deactivated. Empty: "No revenue categories yet. Add one before entering service invoices."

---

## 11. Credit-hold overview (list) and flag handling

### 11.1 Credit holds: `GET /CreditHolds` (`Sales.View`)
A filtered view of orders On credit hold (same table as the order list, preset filter) plus customers with the manual flag. Columns: Order (link), Customer, Order date, Total, **Hold reason(s)** (first + "+n more"), **Days on hold**, Created by, action `Open` and `Release` (button opens the dialog 3.5 for permitted users; SoD hint). Tabs: "Orders" and "Customers with Credit hold flag". Sorted by days on hold desc. Empty: "No orders are on credit hold." Export CSV.

### 11.2 Manual Credit-hold flag (customer)
Set/clear from Customer Details and Balance with a modal (reason required to set; reason required to clear, max 250). While set: banner on the SO form "Customer {name} is marked Credit hold. Confirming or shipping is blocked." and confirm/ship routes refuse with the 0.2 text.

---

## 12. Reports
All reports: `card` with a filter row (`form method=get role=search`), results table, totals row, `Export CSV` (section 15), print styles, pagination 25/page (aging: one row per customer). All respect the amount rule: value columns/totals are omitted when not permitted; cost/margin only with `Sales.ViewCost`.

### 12.1 Open sales orders: `GET /OpenOrders` (`Sales.View`) (OC-80, AC-21)
Filters: Customer, Warehouse, Requested date From/To, Overdue only, On credit hold, Group toggle "By order" (default) / "By line". One row per line with outstanding (ordered - shipped) > 0 on orders in Confirmed/On credit hold/Partially shipped/Pending approval is **excluded** (not yet a commitment); excludes Closed, Cancelled, Draft, Rejected (AC-21): SO, Customer, Item, Ordered, Shipped, **Outstanding qty**, Reserved, Unit price, **Outstanding value**, Requested date, Days overdue, Status. Totals: outstanding value. Empty: "Nothing is waiting to be shipped."

### 12.2 Backorders: `GET /Backorders` (`Sales.View`) (OC-80, AC-21)
Lines with Backordered qty > 0: SO, Customer, Item, Order date, Requested date, **Backordered qty** (= outstanding - reserved), Available now, **Expected from open POs** (PO link + date + qty, Purchasing.View users; else column absent), Backorder value (amount rule), Days waiting. Group toggle "By item" (total short per item and expected supply) / "By order". AC-21 example: 4 outstanding units shown. Empty: "No backorders."

### 12.3 Shipped, not invoiced: `GET /ShippedNotInvoiced` (needs amount rule) (OC-81, AC-21)
Filters: Customer, As-of date (default today). Default **By customer** (Customer, Shipment lines, Value not invoiced) with expandable detail; toggle "By shipment line": SHP, Date, SO, Item, Shipped, Invoiced, Returned, Uninvoiced qty, Price, **Value**. Value = (shipped - invoiced - returned) x order price net of discount, tax excluded. Lines drop out when invoiced (AC-21). Totals row. Empty: "All shipped goods have been invoiced."

### 12.4 AR aging: `GET /ArAging` (`Receivables.View`) (OC-82, AC-20)
Filters: As-of date (default today), Customer (optional), "Hide zero balances" (default on). One row per customer: **Current** (not yet due), **1-30**, **31-60**, **61-90**, **90+** (days overdue by due date), **Total**; total row. Open credit notes are shown as negative amounts in Current so the total = open invoices - open credit notes = Customer statement balance (AC-20). Each customer name and **each bucket amount** is a link (`aria-label="Beta Ltd, 31-60 days, 1,200.00: show invoices"`) to the **drill-down** `GET /ArAging/Detail?customerId=&bucket=&asOf=`: invoices/credit notes in that bucket: Number, Invoice date, Due date, Days overdue, Total, Open, Status, link; breadcrumb "AR aging > Beta Ltd > 31-60" and its own `Export CSV`. Bucket header `title` states the age definition. Empty: "No open invoices."

### 12.5 Customer statement: `GET /CustomerStatement` (`Receivables.View`) (OC-83, AC-19, AC-20)
Filters: **Customer (required)**, From date, To date (default start of current year to today). Header block: customer, terms, credit limit (amount rule), opening balance. Table: Date, Document (link), Type (Invoice, Credit note, Receipt, Refund, Void), Reference, **Charge** (increases owed), **Credit** (decreases owed), **Running balance**. Opening row at top, closing at bottom = AR aging total as of To date. Voided receipts show both the receipt and the void line. `Print` (customer address block, "Statement as of {date}", aging summary footer "Current / 1-30 / 31-60 / 61-90 / 90+"; reminder wording is shown on screen only, no dunning, out of scope), `Export CSV`. Empty before selecting: "Select a customer to see the statement."; none: "No transactions in this period. Balance {x}."

### 12.6 Sales history: `GET /SalesHistory` (`Sales.View`) (OC-84)
Filters: Mode toggle **By customer** / **By item**, Customer, Item, Category, Date From/To (default last 12 months; based on posted invoice lines **and** service invoices? **Invoice date** basis with a toggle "Shipped basis" (default Invoiced); Open Question 22). By customer: Customer, Orders, Quantity, **Revenue**, Average price (amount rule). By item: Item, Quantity, Revenue, **Average price**, Last price (value/date), Last SO. Drill-down to lines. Without amount rights: quantity-only. Empty: "No sales in this period."

### 12.7 Margin: `GET /MarginReport` (`Sales.ViewCost`) (OC-85, AC-23)
Filters: Mode **By order** / **By item** / **By customer**, Customer, Item, Date From/To (default last 12 months), "Shipped basis" (revenue recognized at shipment value, default) vs "Invoiced". Columns: Group, Quantity, **Revenue**, **COGS** (moving average at shipment), **Margin**, **Margin %** (`text-danger` negative). Returns reduce revenue and COGS at original cost. Totals row. Service invoices contribute revenue with zero COGS in the By customer mode (Open Question 23). Without `Sales.ViewCost`: 403 and no menu entry; no cost/margin anywhere (AC-23). Empty: "No sales in this period."

---

## 13. Per-status action matrix (developer checklist)

| Document | Create / Edit | Approve / Release | Post | Reverse / Void / Cancel |
|---|---|---|---|---|
| Quotation | Sales.Manage | - | Mark sent / Accept / Convert: Sales.Manage | Reject, Withdraw: Sales.Manage |
| Sales order | Sales.Manage | Approve: Sales.Approve (not creator, within limit; above 50,000 Administrator/Finance); Release hold: Sales.Approve to 10,000 else Receivables.Collect/Admin (not creator) | Confirm / Revise / Close short: Sales.Manage | Cancel (nothing shipped): Sales.Manage |
| Shipment | Inventory.Manage + Sales.View | - | Inventory.Manage + Sales.View | Reverse: Inventory.Manage + Sales.View (not if invoiced) |
| Customer return | Sales.Manage (raise) | - | Receive: Inventory.Manage + Sales.View | none |
| Credit note | system / Receivables.Manage (manual) | - | Apply: Receivables.Manage; Refund: Receivables.Collect | none |
| Customer invoice | Receivables.Manage | - | Post: Receivables.Manage | Cancel (Draft only): Receivables.Manage |
| Customer receipt | Receivables.Manage (draft) | - | Post: Receivables.Collect | Void: Receivables.Collect (not enterer) |
| Customer master credit fields | MasterData.Manage (+ Receivables.Manage for limit/flag) | - | - | - |
| Customer prices / revenue categories | MasterData.Manage (prices also Sales.Manage) | - | - | - |

---

## 14. Screen / route / permission table

| # | Screen | Route (controller/action) | Method | Permission |
|---|---|---|---|---|
| 1 | Quotation list | `Quotations/Index` | GET | Sales.View |
| 2 | Quotation create/edit | `Quotations/Create`, `Edit/{id}` | GET/POST | Sales.Manage |
| 3 | Quotation details | `Quotations/Details/{id}` | GET | Sales.View (amounts per rule) |
| 4 | Quotation send / accept / reject / withdraw / delete | `Quotations/Send`, `Accept`, `Reject`, `Withdraw`, `Delete` | POST | Sales.Manage |
| 5 | Quotation convert | `Quotations/Convert/{id}` | POST | Sales.Manage |
| 6 | Quotation print / PDF | `Quotations/Print/{id}`, `Pdf/{id}` | GET | Sales.Manage or Sales.Approve (amount rule) |
| 7 | SO list | `SalesOrders/Index` | GET | Sales.View |
| 8 | SO create/edit | `SalesOrders/Create`, `Edit/{id}` | GET/POST | Sales.Manage |
| 9 | SO details | `SalesOrders/Details/{id}` | GET | Sales.View (amounts per rule) |
| 10 | SO submit / confirm / recall / revise / close / close short / cancel | `SalesOrders/Submit`, `Confirm`, `Recall`, `Revise`, `Close`, `CloseShort`, `Cancel` | POST | Sales.Manage |
| 11 | SO approve / reject | `SalesOrders/Approve`, `Reject` | POST | Sales.Approve (+ limit, not creator) |
| 12 | SO release credit hold | `SalesOrders/ReleaseHold` | POST | Sales.Approve (<= 10,000) or Receivables.Collect/Administrator (+ not creator) |
| 13 | SO print / PDF | `SalesOrders/Print/{id}`, `Pdf/{id}` | GET | amount rule (Sales.Manage/Approve, Receivables.*) |
| 14 | Price lookup | `SalesOrders/PriceFor?customerId&itemId&date&qty` | GET (JSON) | Sales.Manage |
| 15 | Availability lookup | `StockAvailability/Lookup?itemId&warehouseId` | GET (JSON) | Sales.View or Inventory.View |
| 16 | Availability view + reservations drawer | `StockAvailability/Index`, `Reservations` | GET | Inventory.View or Sales.View |
| 17 | Credit holds list | `CreditHolds/Index` | GET | Sales.View |
| 18 | Shipment list / details | `Shipments/Index`, `Details/{id}` | GET | Sales.View |
| 19 | SO picker | `Shipments/SelectSo` | GET | Inventory.Manage + Sales.View |
| 20 | Shipment create/post | `Shipments/Create?soId` | GET/POST | Inventory.Manage + Sales.View |
| 21 | Suggest lots | `Shipments/SuggestLots` | POST | Inventory.Manage + Sales.View |
| 22 | Shipment reverse | `Shipments/Reverse/{id}` | POST | Inventory.Manage + Sales.View |
| 23 | Delivery note print | `Shipments/Print/{id}` | GET | Sales.View |
| 24 | Customer return list / details | `CustomerReturns/Index`, `Details/{id}` | GET | Sales.View |
| 25 | Customer return create/edit | `CustomerReturns/Create?shipmentId`, `Edit/{id}` | GET/POST | Sales.Manage |
| 26 | Customer return receive (post) | `CustomerReturns/Receive/{id}` | POST | Inventory.Manage + Sales.View |
| 27 | Credit note list / details | `CreditNotes/Index`, `Details/{id}` | GET | Receivables.View |
| 28 | Credit note manual create | `CreditNotes/Create` | GET/POST | Receivables.Manage |
| 29 | Credit note apply | `CreditNotes/Apply/{id}` | GET/POST | Receivables.Manage |
| 30 | Credit note refund | `CreditNotes/Refund/{id}` | POST | Receivables.Collect |
| 31 | Invoice list / details | `CustomerInvoices/Index`, `Details/{id}` | GET | Receivables.View |
| 32 | Invoice select shipments | `CustomerInvoices/SelectShipments` | GET | Receivables.Manage |
| 33 | Invoice create/edit (from shipments) | `CustomerInvoices/Create`, `Edit/{id}` | GET/POST | Receivables.Manage |
| 34 | Service invoice create/edit | `CustomerInvoices/CreateService` | GET/POST | Receivables.Manage |
| 35 | Invoice post / cancel draft | `CustomerInvoices/Post`, `Cancel` | POST | Receivables.Manage |
| 36 | Invoice print / PDF | `CustomerInvoices/Print/{id}`, `Pdf/{id}` | GET | Receivables.View (amount rule) |
| 37 | Receipt list / details | `CustomerReceipts/Index`, `Details/{id}` | GET | Receivables.View |
| 38 | Receipt create/edit draft | `CustomerReceipts/Create`, `Edit/{id}` | GET/POST | Receivables.Manage |
| 39 | Receipt post | `CustomerReceipts/Post/{id}` | POST | Receivables.Collect |
| 40 | Receipt void | `CustomerReceipts/Void/{id}` | POST | Receivables.Collect (not enterer) |
| 41 | Customer balances list / details | `CustomerBalances/Index`, `Details/{id}` | GET | Receivables.View (Details also Sales.Approve) |
| 42 | Customer credit-hold flag | `Customers/SetCreditHold`, `ClearCreditHold` | POST | Receivables.Manage / Sales.Approve (set) |
| 43 | Customer master (credit fields) | `Customers/Create`, `Edit/{id}` | GET/POST | MasterData.Manage (+ Receivables.Manage for limit) |
| 44 | Customer prices | `CustomerPrices/Index`, `Create`, `Edit/{id}`, `Delete`, `Expire` | GET/POST | MasterData.View / Manage or Sales.Manage |
| 45 | Revenue categories | `RevenueCategories/Index`, `Create`, `Edit/{id}`, `Delete` | GET/POST | MasterData.View / Manage |
| 46 | Open orders | `OpenOrders/Index` | GET | Sales.View |
| 47 | Backorders | `Backorders/Index` | GET | Sales.View |
| 48 | Shipped not invoiced | `ShippedNotInvoiced/Index` | GET | Sales.View + amount rule |
| 49 | AR aging + drill-down | `ArAging/Index`, `Detail` | GET | Receivables.View |
| 50 | Customer statement | `CustomerStatement/Index` | GET | Receivables.View |
| 51 | Sales history | `SalesHistory/Index` | GET | Sales.View |
| 52 | Margin | `MarginReport/Index` | GET | Sales.ViewCost |
| 53 | CSV exports | `{Controller}/Export` (same filters) | GET | same as the screen |
| 54 | Home cards | `Home/Index` | GET | per card (section 17) |

All POST actions require antiforgery and are authorized on the server (OC-91). Missing permission = 403/Access Denied page; business-rule failures = redirect/re-render with flash or alert, never 403.

### Screen to requirement / acceptance map

| Screen | Requirements | AC |
|---|---|---|
| 1 Sidebar | OC-91, OC-87 | AC-24 |
| 2 Quotations | OC-01-OC-04 | AC-24 |
| 3 Sales orders (form, availability, approval, credit hold, revise, cancel, print) | OC-10-OC-20 | AC-1-AC-7, AC-22 |
| 3.8 Availability | OC-16, OC-93 | AC-4 |
| 4 Shipments | OC-30-OC-36 | AC-8-AC-13, AC-25 |
| 5 Returns / credit notes | OC-40-OC-43 | AC-14, AC-19 |
| 6 Invoices | OC-50-OC-56 | AC-15, AC-16, AC-26 |
| 7 Receipts | OC-60-OC-64 | AC-17, AC-18, AC-25 |
| 8 Customer balance | OC-71 | AC-5, AC-20 |
| 9-11 Customer master, prices, categories, credit holds | OC-70, OC-72, OC-12 | AC-2, AC-5, AC-6, AC-26 |
| 12 Reports | OC-80-OC-86 | AC-20, AC-21, AC-23, AC-27 |
| 17 Home | OC-87 | AC-24 |

---

## 15. CSV export
Same pattern as Purchasing 15 / Inventory 13: `btn btn-outline-secondary` `ti-download` `Export CSV`, `<a>` GET with the current filter query string, `aria-label` e.g. "Export sales orders to CSV", exports **all** matching rows (not only the page), UTF-8 with BOM, header row, `yyyy-MM-dd` dates, `.` decimal, no thousands separators, quoted text, formula-injection prefix `'` for values starting `=`, `+`, `-`, `@`. Requires the same permission as the screen and **omits the same columns as the screen when the amount rule hides them**; **cost, COGS, margin and margin % columns exist only for `Sales.ViewCost`** (AC-23, AC-27); zero rows returns headers only. Filenames: `quotations-{yyyyMMdd}.csv`, `sales-orders-`, `shipments-`, `customer-returns-`, `credit-notes-`, `customer-invoices-`, `customer-receipts-`, `customer-balances-`, `credit-holds-`, `stock-availability-`, `customer-prices-`, `open-orders-`, `backorders-`, `shipped-not-invoiced-`, `ar-aging-{asOf}.csv`, `ar-aging-detail-{customer}-{bucket}-{asOf}.csv`, `customer-statement-{customer}-{from}-{to}.csv`, `sales-history-`, `margin-`. Statement export includes opening and closing rows. Failure: redirect back with flash "Export failed. Try again."

---

## 16. Empty, error and permission states (summary)
- **Empty lists:** centred `empty` block with an icon, one-sentence explanation (texts above) and the primary action only when permitted.
- **Not found:** existing `Home/NotFound`; deleted/unknown id returns it.
- **Business-rule errors:** top `alert alert-danger role="alert"` summary with `<li>` per line, inline `text-danger` per field; entries preserved; focus moves to the alert.
- **Stale page:** if the document status or quantities changed since the page loaded (approved, shipped, reserved, paid), the action returns the concurrency message and reloads; buttons are always computed from the current status.
- **Load failures on cards/reports/availability cells:** shows "Unavailable" in `text-secondary`; the rest renders.
- **Dependencies missing:** no tax codes, no active warehouse, no revenue categories (service invoice), no payment terms: `alert alert-warning` at the top of the form with a link when the user may fix it.

---

## 17. Home dashboard additions
**Satisfies:** OC-87. A row of Tabler `card`s on `Home/Index` (`col-sm-6 col-lg-3`, existing markup, `id="home-..."` like the others):
- **Orders awaiting my approval** (`Sales.Approve`): number of orders the user can approve (not own, within limit); link `SalesOrders?status=PendingApproval&mine=approvable`; `text-danger` when > 0, else `text-secondary` "None".
- **Orders on credit hold** (`Sales.View`): number On credit hold; link `CreditHolds`; `ti-hand-stop`.
- **Overdue orders** (`Sales.View`): past requested date, not fully shipped, not Closed/Cancelled; link `SalesOrders?overdue=true`; `ti-alarm`.
- **Overdue invoices** (`Receivables.View`): open invoices past due; link `CustomerInvoices?overdue=true`; `ti-alert-triangle`.
Users without the permission see no card and no count query runs. Counts match the sidebar badges and report counts. No amounts appear on the cards (works without amount permission). Error: "Unavailable". Counts load per page view (cache <= 60 s per user, Open Question 24).

---

## 18. Access Denied behaviour (OC-91, AC-24)
- No Sales/Receivables permission: no menu groups; opening any URL shows the existing **Access Denied** page (403, same view as Inventory/Purchasing, link back to Home), not a redirect to login for signed-in users.
- Read-only users (Viewer, Purchasing: `Sales.View`): lists/details/reports render; **no** Create/Edit/Submit/Approve/Ship/Return/Cancel buttons; **no amounts**; Print/PDF and amount/cost CSV columns absent; every POST returns 403 (AC-24).
- Warehouse (`Inventory.Manage` + `Sales.View`): can ship and receive returns, sees quantities only; selling price and cost never rendered; Ship button absent on On credit hold orders.
- Partial permission: the menu shows only permitted items; a link to a forbidden target on an allowed page (e.g. invoice link from an SO for a user without Receivables.View) renders as plain text.
- Action-level: unauthorised buttons are hidden (not disabled), except SoD blocks, which are disabled with the hint (section 0).
- `Sales.ViewCost` missing: no cost/margin UI element on any page, PDF or CSV (AC-23); `MarginReport` direct URL = Access Denied.
- Direct approve/release POST by a creator or over-limit approver: refused with the 0.2 messages (flash), not 403. Direct POST of the Post action for receipts without `Receivables.Collect`: 403 (AC-18).

---

## 19. Accessibility notes
All Inventory and Purchasing accessibility rules apply. Additionally:
- Order and invoice line grids are real `<table>`s with `caption` ("Lines of {SO-...}"), `scope="col"` headers; per-row errors have `aria-describedby` linking the input to its message; row labels use "Line {n}" in every control `aria-label` (e.g. `aria-label="Quantity, line 2"`).
- Availability cell and price-source captions are in an `aria-live="polite"` region; badges always carry text ("Partly available"), colour is never the only cue.
- Credit-hold banner uses `role="alert"`; release dialog `aria-labelledby`, required reason `textarea` with `aria-describedby` error, initial focus on the reason, focus returns to the opener; same for approve/reject/revise/close short/cancel/void/refund modals.
- Allocation grids (receipt, credit note apply): each checkbox labelled "Allocate to {document}, open {amount}"; disabled/SoD rows expose the reason as visible text; running total in `aria-live="polite"`.
- Lot/serial controls reuse the Inventory modal accessibility (tablist, focus management, chip remove buttons labelled "Remove SN102"); FEFO "Suggested" badge has text.
- Progress bars (shipped %) carry text and `role="progressbar"` with `aria-valuenow`.
- Overdue, below-cost and variance cues use icon + text + colour.
- Typeahead (customer/item) uses `role="combobox"`, `aria-expanded`, arrow/Enter/Esc; no-JS fallback is a plain `select` limited to 200 options plus a search box.
- Dates are native `type="date"`; amounts `inputmode="decimal"`.
- Reports: sortable headers are buttons with `aria-sort`; AR aging bucket amounts are real links with descriptive `aria-label`; the offcanvas reservation drawer traps focus and returns it on close.
- PDF: tagged text, document title metadata ("Invoice INV-...", "Sales order SO-...").

## 20. Responsive notes
- Test at 360 / 768 / 1280 px and 200% zoom. Sidebar collapses below `lg`; groups remain accordion.
- Line grids and aging/match tables sit in `table-responsive`; keep Item and Quantity first, action column last; horizontal scroll is acceptable on phones for v1 (Open Question 25). The availability cell collapses to badge + "Available n" below 576 px.
- Filters wrap (`row g-2`); the primary action stays in the page header; Export button sits above report tables.
- Shipping on a handheld: Ship-now and Lot inputs use `inputmode="numeric"`/`decimal`, min 44 px touch targets (Tabler defaults); the Ship page keeps `Post shipment` sticky at the bottom (`position-sticky bottom-0 bg-body py-2`) when the grid is long.
- Customer balance cards stack (`col-sm-6 col-lg-3`).
- Print: `d-print-none` on sidebar, header actions and buttons; order confirmation, delivery note, invoice, credit note, receipt and statement print cleanly on A4.

---

## 21. OPEN QUESTIONS (with proposed answers)

1. **Who counts as "high" approver above 50,000 (Q3: Administrator/Finance)?** No permission exists for it. *Proposal:* `Sales.Approve` plus membership of Administrator or Finance (configurable role list `Sales:HighApprovalRoles`); 10,000-50,000 needs `Sales.Approve`; discount > 10% or total > 10,000 needs `Sales.Approve`; creator never approves own.
2. **Order of approval and credit check.** *Proposal:* approval first (Pending approval), then the credit check runs when the order is approved/confirmed, so an approved order may land On credit hold; a no-approval order checks credit immediately on Confirm.
3. **Refund document numbering.** Q14 has no refund prefix. *Proposal:* use `RCT-` with Type "Refund" (negative direction) as Q12 says; no extra prefix.
4. **Several ship-to addresses.** OC-70 says "ship-to address". *Proposal:* the customer holds 0..n named ship-to addresses with one default; the order copies the chosen one into an editable text.
5. **Price override reason.** OC-12 only says override requires Sales.Manage. *Proposal:* no reason required; override is badged and logged in History with default vs new price; discounts above 10% trigger approval.
6. **Is Warehouse allowed to see the order's customer name and ship-to?** Needed for shipping. *Proposal:* yes (no amounts).
7. **Reason on Revise.** Not stated. *Proposal:* required (max 250) and logged.
8. **Can a Partially shipped order be revised?** OC-17 allows revising confirmed orders. *Proposal:* yes: quantity cannot go below shipped, shipped/invoiced line prices are locked, remaining quantity and new lines can change; reservations re-made; re-approval only if Q3 triggers apply to the revised total.
9. **When is credit re-checked?** *Proposal:* on Confirm and Revise (and on release a manager accepts the risk); not continuously. Shipping re-checks only the manual Credit hold flag and On-hold status (a customer who later goes overdue does not block already-confirmed orders until the next revise). Alternative: also re-check overdue invoices on each shipment.
10. **Shipping beyond the reserved quantity.** *Proposal:* allowed only from stock that is available (not reserved by others), never beyond outstanding (no over-shipment, Q8); shipping the reserved quantity is the default.
11. **Reserving specific lots/serials at confirmation.** *Proposal:* no: reservation is quantity-only per item/warehouse; lot/serial is chosen at shipment (FEFO suggested).
12. **Reversing a received customer return.** Not in the requirements. *Proposal:* not in this release; correct by a manual Inventory adjustment/credit note adjustment.
13. **Manual credit notes and un-applying.** OC-42 only covers returns. *Proposal:* allow manual credit notes (price/service corrections, Receivables.Manage, linked to an invoice); applications and refunds cannot be undone except refund Void (Collect, not enterer); un-apply is a later release.
14. **Consolidated invoice for orders with different terms.** *Proposal:* use the customer's master terms and show a warning; due date comes from the invoice terms.
15. **Due date editability.** *Proposal:* derived from the terms and read-only, except for terms "Immediate" where invoice date = due date.
16. **Header "Entered total" on system-built invoices.** *Proposal:* keep the control-total field prefilled with the calculated total (so OC-54 is testable) and editable; mismatch > 0.05 blocks posting.
17. **Who edits the credit limit?** *Proposal:* `Receivables.Manage` (and Administrator) only; `MasterData.Manage` can edit all other customer fields but sees the limit read-only.
18. **"Default price list" semantics.** Q5 has one standard price plus customer-specific prices. *Proposal:* the control is "Pricing: Customer-specific then standard (default) / Standard only", stored on the customer; no named price lists this release.
19. **Who maintains customer-specific prices?** *Proposal:* `MasterData.Manage` or `Sales.Manage` (both can add/expire), view with `MasterData.View`/`Sales.View` (amount rule); price changes are logged.
20. **Bulk import of customer prices.** *Proposal:* out of scope; CSV import is a later release.
21. **Where is the item's standard selling price edited?** The requirements assume it exists. *Proposal:* a "Selling price (standard)" field on the Item form (MasterData.Manage), a prerequisite change by the developer; an item without a price blocks no order but shows "No selling price set".
22. **Sales history basis.** *Proposal:* default basis is **invoiced** (posted invoice lines and service invoices); a "Shipped basis" toggle shows shipped value.
23. **Margin for service invoices.** *Proposal:* revenue counted, COGS zero, shown in By customer mode and flagged "includes services"; By item mode excludes services.
24. **Counts caching (badges, Home).** *Proposal:* computed per request with a 60-second per-user cache, same query for sidebar, Home and report counts.
25. **Phone layout of line grids.** *Proposal:* accept horizontal scrolling in v1 (consistent with Purchasing/Inventory); revisit if warehouse staff use phones.
26. **Auto-close of orders.** OC-14 lists Closed but no trigger. *Proposal:* manual `Close` (Sales.Manage) plus automatic close when the order is Invoiced and every invoice is Paid; Close short also closes.
27. **Quotation numbers and expiry sweep.** *Proposal:* number on first save; status Expired is computed at read time and a nightly job persists it.
28. **Quarantine location definition.** OC-41 refers to "the Quarantine location". *Proposal:* a location flagged "Quarantine" in the Inventory warehouse screen (existing locations screen gets one checkbox "Quarantine location: excluded from available stock"); returns offer all locations of the shipment warehouse including those.
29. **Delivery note prices.** *Proposal:* never printed on the delivery note (quantity document), for all users.
30. **Credit note application when an invoice is on a Draft receipt.** *Proposal:* drafts do not reserve open amounts; posting rechecks and the concurrency message applies.
