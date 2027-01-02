# UAT – End-to-End User Stories: Procure-to-Pay + Order-to-Cash

Version 1.0 (draft for owner review) · Scope: Master Data, Inventory, Purchasing, Payables, Sales, Receivables, Identity & Roles.
Target: IIS site `http://localhost:8080` (or any environment with the same build).

How to use this document: do **Part 1** (users) and **Part 2** (master data) once, then walk the scenarios in **Part 3** in order. Each step names the user to log in as, the screen (left-menu path), the action and the **expected result**. Tick the box when it behaves as expected; write the document number and any deviation in the *Notes* column of the sign-off (Part 5).

---

## Part 1 – Users and roles

Create these users in **Administration → Users** (log in as `admin`). Give every user the same starting password and tick "must change password" if offered – each user will be asked to change it at first login.

Starting password for all UAT users: `Uat!Erp#2027x` (change if your password policy rejects it).

| # | User name | Full name | Role | Used for |
|---|---|---|---|---|
| 1 | `admin` | Administrator | Administrator | Master data, users, emergency overrides. **Only used for setup and for the "Administrator override" steps.** |
| 2 | `buyer` | Brian Buyer | Purchasing | Creates requisitions and purchase orders, sends POs, revises/closes POs |
| 3 | `pmgr` | Paula Purchasing-Manager | Purchasing | Approves requisitions/POs up to 10,000 (a different person from `buyer`, because creators cannot approve their own PO) |
| 4 | `recv` | Ray Receiving | Warehouse | Goods receipts, supplier returns' stock side, stock counts, adjustments |
| 5 | `ship` | Sam Shipping | Warehouse | Shipments, customer returns (stock side) – a second warehouse user to prove separation |
| 6 | `fin_ap` | Fiona Finance-AP | Finance | Supplier invoices, invoice matching, approves POs/expense invoices **above 10,000** |
| 7 | `fin_ar` | Felix Finance-AR | Finance | Customer invoices, receipts, credit notes, credit-hold release above 10,000, SO approval above 50,000 |
| 8 | `rep` | Rita Sales-Rep | Sales | Quotations, sales orders |
| 9 | `smgr` | Sandy Sales-Manager | Sales manager | Approves SOs (discount > 10 % or total > 10,000), releases credit holds up to 10,000, sees margin |
| 10 | `viewer` | Vic Viewer | Viewer | Read-only / negative tests |
| 11 | `fin_pay` | Pat Finance-Payments | Finance | **Pays** supplier invoices. Needed because of segregation of duties: the user who entered a supplier invoice (`fin_ap`) cannot pay it ("You entered this invoice; someone else must pay it."). |

### What each role can and cannot do (use for the security checks in S13)

| Area | Administrator | Purchasing | Sales | Sales manager | Warehouse | Finance | Viewer |
|---|---|---|---|---|---|---|---|
| Master data – view | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| Master data – create/edit | ✔ | ✘ | ✘ | ✘ | ✘ | ✘ | ✘ |
| Requisition / PO – create & edit | ✔ | ✔ | ✘ (view) | ✘ | ✘ (view) | ✘ (view) | ✘ (view) |
| Requisition / PO – approve | ✔ | ✔ ≤ 10,000 | ✘ | ✘ | ✘ | ✔ > 10,000 | ✘ |
| Goods receipt / shipment / stock posting | ✔ | ✘ | ✘ | ✘ | ✔ | ✘ | ✘ |
| Supplier invoice / payment | ✔ | ✘ | ✘ | ✘ | ✘ | ✔ | ✘ |
| Quotation / SO – create & edit | ✔ | ✘ | ✔ | ✔ | ✘ | ✘ | ✘ |
| SO – approve, release credit hold | ✔ | ✘ | ✘ | ✔ (release ≤ 10,000) | ✘ | ✔ (> 50,000, release above 10,000) | ✘ |
| Customer invoice / receipt / credit note | ✔ | ✘ | ✘ | ✘ | ✘ | ✔ | ✘ |
| See costs and margin | ✔ | – | ✘ | ✔ | stock cost only | ✔ | ✘ |

> Note: only `admin` can create or edit master data (customers, suppliers, items…). Treat that as a deliberate control; if you want a "master data clerk" role, tell me and I will add one.

---

## Part 2 – Master data set-up (log in as `admin`, Master Data menu)

Use these values so the numbers in the scenarios reconcile. Anything that already exists can be reused.

| Entity | Values |
|---|---|
| Units of measure | `EA` (Each) |
| Tax codes | `VAT10` – 10 %; `NONE` – 0 % |
| Item categories | `GENERAL` |
| Warehouses | `MAIN` (Main warehouse) with one location `A-01`; `SEC` (Secondary warehouse) with location `B-01` |
| Suppliers | `SUP-A` "Alpha Components" (terms Net 30, active); `SUP-B` "Beta Supplies" (terms Net 30, active) |
| Customers | `CUS-A` "Acme Retail" – credit limit **50,000**, terms Net 30<br>`CUS-B` "Bright Stores" – credit limit **1,000**, terms Net 30 (for credit-hold tests)<br>`CUS-C` "Cash Customer" – credit limit **0** (pay before shipment) |
| Items (all stocked, `EA`, category GENERAL) | `ITM-100` "Widget Standard" – standard sale price **80.00**, tax VAT10<br>`ITM-200` "Gadget Premium" – standard sale price **1,500.00**, tax VAT10 (high-value item for approval tests)<br>`ITM-300` "Lot Item" – lot-tracked (if your item form offers tracking), sale price 20.00 |
| Customer price | `CUS-A` + `ITM-100` = **75.00**, effective from today (tests price-list override) |
| Expense category | `UTILITIES` |
| Revenue category | `SERVICES` |

Checklist
- [x] All master data above created without error
- [x] `viewer` can open the lists but has no Create/Edit/Delete buttons

---

## Part 3 – Scenarios

Conventions: **Menu path** is shown as *Group → Item*. "Expect" lines are pass/fail checks. Amounts are tax-exclusive unless stated; VAT10 adds 10 %.

### S1 – Procure-to-Pay, happy path (requisition → PO → receipt → invoice → payment)

*As a buyer I want to order 100 Widgets from Alpha and pay for them, so that stock is available to sell.*

| Step | User | Action | Expect |
|---|---|---|---|
| 1.1 | `buyer` | *Purchasing → Requisitions* → New. Warehouse `MAIN`, line `ITM-100` qty 100. Submit. | Requisition `PR-2027-…` status **Pending approval**. |
| 1.2 | `buyer` | Try to Approve it. | No Approve button (or Access Denied). |
| 1.3 | `pmgr` | Open the requisition → Approve. | Status **Approved**. |
| 1.4 | `buyer` | Convert to PO: supplier `SUP-A`, warehouse `MAIN`. Set unit price **50.00**, tax VAT10. Save, then Submit. | PO `PO-2027-…` total **5,000.00 + 500.00 tax = 5,500.00**, status **Pending approval** (≤ 10,000, manager level). |
| 1.5 | `buyer` | Try to approve own PO. | Refused, with a clear "creator cannot approve" message. |
| 1.6 | `pmgr` | Approve the PO. | Status **Approved**. PO is locked (no Edit; "Revise" offered). |
| 1.7 | `buyer` | Mark as **Sent**; open the **Print** view. | Status **Sent**; printable page shows supplier, lines, totals. |
| 1.8 | `recv` | *Purchasing → Goods receipts* → New → select the PO → receive **100** into `MAIN / A-01`. Reference the delivery note `DN-1001`, today's date. | GRN `GRN-2027-…` posted. PO status **Received**. |
| 1.9 | `recv` | *Inventory → Stock on hand*. | `ITM-100` on hand **100** at MAIN. Stock ledger shows a receipt line for the GRN. |
| 1.10 | `fin_ap` | *Payables → Supplier invoices* → New. Supplier `SUP-A`, invoice no. `A-INV-001`, link to the PO/GRN lines: qty 100 @ 50.00. | Match result **Matched**; status **Approved for payment**. Due date = invoice date + 30. |
| 1.11 | `fin_ap` | Enter the same supplier + invoice no. again. | Refused as a duplicate. |
| 1.12 | `fin_pay` | *Payables → Payments* → New. Supplier `SUP-A`, method Bank transfer, allocate **5,500.00** to `A-INV-001`. | Payment `PAY-2027-…` posted; invoice **Paid**. |
| 1.13 | `fin_pay` | *Payables → Supplier statement* and *AP aging* for `SUP-A`. | Statement shows invoice and payment; balance **0.00**; invoice not in aging. |

### S2 – High-value PO needs Finance approval

| Step | User | Action | Expect |
|---|---|---|---|
| 2.1 | `buyer` | New PO: `SUP-B`, `ITM-200` qty 10 @ 1,000.00 (total 10,000 + tax = **11,000.00**). Submit. | Pending approval (total above 10,000). |
| 2.2 | `pmgr` | Try to approve. | Refused – requires the higher approver (Finance/Administrator). |
| 2.3 | `fin_ap` | Approve. | Status **Approved**. |
| 2.4 | `buyer` | Revise the PO (change qty to 11) → Submit again. | Revision number increments; status back to **Pending approval**. Approve again with `fin_ap` so it is **Approved**. |

### S3 – Partial receipt, over-receipt tolerance, close short

| Step | User | Action | Expect |
|---|---|---|---|
| 3.1 | `recv` | Receive only **4** of the 11 `ITM-200` on the S2 PO. | PO **Partially received**; outstanding 7. |
| 3.2 | `recv` | Receive the remaining lines at **8** (7 outstanding + 1 over). | Accepted (over-receipt within +10 %). Note: 4 + 8 = 12 = 11 + 9 %. |
| 3.3 | `recv` | Try to receive a further **2** (total would exceed +10 %). | Rejected with an over-receipt message. |
| 3.4 | `recv` | Try a GRN dated in the future, or with no delivery-note reference. | Rejected. |
| 3.5 | `buyer` | Create another PO (`SUP-A`, `ITM-100` qty 20 @ 50, approve by `pmgr`), receive 5, then **Close short** with a reason. | PO **Closed**; outstanding quantity no longer shows in *Open POs*. |

### S4 – Supplier invoice variance (three-way match)

| Step | User | Action | Expect |
|---|---|---|---|
| 4.1 | `fin_ap` | Invoice the S2 receipt (12 × `ITM-200`) from `SUP-B`, no. `B-INV-001`, but price **1,080.00** (8 % above PO, tolerance is ±5 %). | Invoice goes **On hold** with a price-variance reason per line. Cannot be paid. |
| 4.2 | `fin_pay` | Try to pay it. | Not allowed. |
| 4.3 | `fin_ap` | Release the hold with a reason and *accept variance*. | Invoice becomes **Approved for payment**, match result **Accepted variance**. Stock value is not revalued. |
| 4.4 | `fin_pay` | Pay part: allocate half of the invoice total. | Invoice **Partially paid**; AP aging shows the remainder. |
| 4.5 | `fin_ap` | Enter a utility bill as an **Expense invoice**: category `UTILITIES`, 300.00. | Approved (under 10,000). An expense over 10,000 should require Finance/Administrator approval. |

### S5 – Supplier return and debit note

| Step | User | Action | Expect |
|---|---|---|---|
| 5.1 | `buyer` | *Purchasing → Supplier returns* → from a GRN, return **2** × `ITM-100` reason *Damaged*. | Return posted; stock on hand reduced by 2; **Debit note** created for the returned value. |
| 5.2 | `fin_ap` | *Payables → Debit notes* → open it; apply to an open supplier invoice (or leave open). | Note status **Applied / Partly applied**; supplier balance reduced accordingly. |

### S6 – Inventory checks after procurement

| Step | User | Action | Expect |
|---|---|---|---|
| 6.1 | `recv` | *Inventory → Stock on hand*, *Stock ledger*, *Low stock*. | Quantities equal receipts minus returns; ledger shows every movement with its document number. |
| 6.2 | `recv` | *Inventory → Transfers*: move 10 × `ITM-100` from MAIN to SEC. | MAIN −10, SEC +10; total unchanged. |
| 6.3 | `recv` | *Inventory → Stock counts*: count MAIN for `ITM-100`, enter one less than system, complete. | Variance adjustment posted and visible in the ledger. |
| 6.4 | `viewer` | Open Stock on hand. | Visible, **no costs**, no Post/Create actions. |

### S7 – Order-to-Cash, happy path (quotation → order → shipment → invoice → receipt)

*As a sales rep I want to quote and sell 40 Widgets to Acme, ship them and get paid.*

| Step | User | Action | Expect |
|---|---|---|---|
| 7.1 | `rep` | *Sales → Quotations* → New for `CUS-A`: `ITM-100` qty 40. | Unit price defaults to **75.00** (customer price overrides 80.00). Total 3,000 + 10 % = **3,300.00**. |
| 7.2 | `rep` | Send → Accept → **Convert to order** (choose warehouse `MAIN`). | Quotation **Converted**; SO `SO-2027-…` created. |
| 7.3 | `rep` | Submit the order. | Within limits → goes to **Confirmed** (stock **reserved**). If it shows Pending approval, note why. |
| 7.4 | `rep` | *Sales → Stock availability* for `ITM-100`. | On hand minus reserved 40 = available shown correctly. |
| 7.5 | `ship` | *Sales → Shipments* → New → select the SO → ship **40** from `MAIN / A-01`. | Shipment `SHP-2027-…` posted; SO **Shipped**; stock on hand −40. |
| 7.6 | `fin_ar` | *Receivables → Customer invoices* → New from shipment(s): select the shipment. Post. | Invoice `INV-2027-…` **Posted**, total 3,300.00, due in 30 days. |
| 7.7 | `fin_ar` | *Receivables → Customer receipts* → New: `CUS-A`, bank transfer, 3,300.00, allocate to the invoice; Post. | Receipt `RCT-2027-…` posted; invoice **Paid**; SO **Invoiced/Closed**. |
| 7.8 | `fin_ar` | Try to allocate more than the invoice open amount on another receipt. | Refused (no deposits). |
| 7.9 | `fin_ar` | *Customer statement* and *AR aging* for `CUS-A`. | Balance **0.00**; invoice and receipt listed. |
| 7.10 | `smgr` | *Reports → Margin report*. | Shows revenue 3,000 and cost at moving-average cost (50.00 × 40 = 2,000) → margin **1,000**. `rep` cannot see cost or margin. |

### S8 – Discount / amount approval

| Step | User | Action | Expect |
|---|---|---|---|
| 8.1 | `rep` | SO for `CUS-A`: `ITM-100` qty 10 with a **15 % discount**. Submit. | **Pending approval** (discount above 10 %). |
| 8.2 | `rep` | Try to approve. | Not allowed. |
| 8.3 | `smgr` | Approve. | Moves to **Confirmed** (or **On credit hold** if credit check fails). |
| 8.4 | `rep` | SO for `CUS-A`: `ITM-200` qty 40 @ 1,500 = 60,000 + tax. Submit. | Needs approval above 50,000: `smgr` cannot approve, `fin_ar` (or `admin`) can. |
| 8.5 | `rep` | Try overriding the unit price. | `rep` has Sales.Manage so the override is allowed; it is recorded on the order. |

### S9 – Credit control

| Step | User | Action | Expect |
|---|---|---|---|
| 9.1 | `rep` | SO for `CUS-B` (limit 1,000): `ITM-100` qty 20 @ 80 = 1,600+. Submit (and approve if asked). | Order goes **On credit hold**. Appears in *Sales → Credit holds*. |
| 9.2 | `rep` | Try to release the hold. | Not allowed. |
| 9.3 | `smgr` | Release with a reason (amount ≤ 10,000). | Order **Confirmed**; release logged with user and time. |
| 9.4 | `rep` | SO for `CUS-C` (limit 0). | Put on hold ("pay before shipment"). `fin_ar` records a receipt / releases per policy, then order can ship. |
| 9.5 | `fin_ar` | Leave an invoice for `CUS-A` overdue more than 15 days (change the invoice date back at creation) and create a new SO. | New SO goes on credit hold because of the overdue invoice. |

### S10 – Insufficient stock, backorder and automatic fill

| Step | User | Action | Expect |
|---|---|---|---|
| 10.1 | `rep` | Check available `ITM-100` at MAIN (say N). Create an SO for `CUS-A` for N + 15 units and confirm. | Order is **Confirmed**, N reserved, **15 backordered**. Shown in *Sales → Backorders*. |
| 10.2 | `buyer` → `pmgr` → `recv` | Purchase and receive 30 more `ITM-100` (S1 process). | Receiving triggers allocation: backorder becomes reserved without opening the report. |
| 10.3 | `rep` | Check Backorders and SO. | Backorder cleared; SO fully reserved. |
| 10.4 | `recv` | Try to **issue** more stock than *available* (on hand minus reserved) via *Inventory → Issues*. | Refused – reserved stock is protected. |

### S11 – Partial shipment, customer return and credit note

| Step | User | Action | Expect |
|---|---|---|---|
| 11.1 | `ship` | Ship only **part** of the S10 order. | SO **Partially shipped**; remaining quantity stays reserved / open. |
| 11.2 | `ship` | Try to ship more than ordered. | Refused (no over-shipment). |
| 11.3 | `fin_ar` | Invoice the partial shipment and post. | Invoice for shipped quantity only; SO stays open for the rest. |
| 11.4 | `ship` | *Sales → Customer returns*: from the shipment return **2** units. | Stock +2; **Credit note** created at the original selling price incl. tax. |
| 11.5 | `fin_ar` | *Receivables → Credit notes*: apply to the open invoice (or Refund). | Invoice open amount reduced / refund recorded; customer balance correct. |
| 11.6 | `fin_ar` | Try to cancel a **posted** invoice. | Refused – use a credit note instead. |
| 11.7 | `fin_ar` | Service invoice: *Customer invoices → New service invoice*, `CUS-A`, revenue category `SERVICES`, 500.00. | Posted without stock movement. |

### S12 – Reversals and corrections

| Step | User | Action | Expect |
|---|---|---|---|
| 12.1 | `recv` | Reverse a goods receipt that has **not** been invoiced. | Stock reduced; PO returns to *Sent/Partially received*. |
| 12.2 | `recv` | Try to reverse a receipt already invoiced. | Refused or blocked with a clear reason. |
| 12.3 | `ship` | Reverse a shipment that has **not** been invoiced. | Stock restored; reservation restored; SO status returns to *Confirmed/Partially shipped*. |
| 12.4 | `fin_pay` / `fin_ar` | Void a payment / receipt with a reason. | Invoice returns to *Approved for payment / Posted*; balances restored. |

### S13 – Security and access (negative tests)

| Step | User | Action | Expect |
|---|---|---|---|
| 13.1 | `viewer` | Browse POs, SOs, stock, customers, suppliers. | Read-only; no Create/Edit/Approve buttons; amounts hidden where the role has no permission. |
| 13.2 | `viewer` | Open `/PurchaseOrders/Create` and `/Payments/Create` directly in the address bar. | **Access denied** (not an error page). |
| 13.3 | `rep` | Left menu. | No Payables, no Receivables, no Administration groups. |
| 13.4 | `recv` | Try to create a PO and a customer invoice. | Not available / Access denied. |
| 13.5 | `admin` | *Administration → Roles*: view Sales role permissions; remove **Sales.Manage** from it; log in as `rep` again. | `rep` loses Create buttons. Restore the permission afterwards. |
| 13.6 | `rep` | Enter a wrong password 5 times. | Account temporarily locked with a message; `admin` can unlock. |
| 13.7 | `rep` | Log out; press Back. | Login page, no data. |

### S14 – The "golden thread": full cycle with reconciliation

Run once on a clean item (`ITM-300`) to prove the numbers tie out across modules.

| Step | User | Action | Expect |
|---|---|---|---|
| 14.1 | `buyer`/`pmgr` | PO to `SUP-A`: `ITM-300` 100 @ **10.00**, VAT10; approve, send. | Total 1,100.00. |
| 14.2 | `recv` | Receive 100. | On hand 100. |
| 14.3 | `fin_ap` / `fin_pay` | `fin_ap` enters the invoice for 1,100.00; `fin_pay` pays it. | AP balance 0. |
| 14.4 | `rep`/`smgr` | SO to `CUS-A`: 60 @ 20.00 = 1,200 + 120 tax = 1,320.00. Confirm. | Reserved 60; available 40. |
| 14.5 | `ship` | Ship 60. | On hand **40**. |
| 14.6 | `fin_ar` | Invoice, post, receive 1,320.00. | AR balance 0. |
| 14.7 | `smgr` | Margin report for `ITM-300`. | Revenue 1,200, cost 600 (60 × 10), margin **600**. |
| 14.8 | `fin_ar` | Check: Stock on hand value = 40 × 10.00 = **400.00**; *Purchase history* and *Sales history* show the documents; *AP aging* and *AR aging* show nothing open for these documents. | All figures agree. |

---

## Part 4 – Reports and screens checklist

Open each once with the suggested user and confirm it loads, filters work, and CSV export (where offered) downloads.

| Area | Screens |
|---|---|
| Inventory | Stock on hand, Stock ledger, Low stock, Expiry report, Traceability, Adjustments, Issues, Receipts, Transfers, Stock counts |
| Purchasing | Requisitions, Purchase orders, Open POs, Overdue POs, Received-not-invoiced, Purchase history, Goods receipts, Supplier returns |
| Payables | Supplier invoices, Expense invoices, Invoices on hold, Payments, Debit notes, Supplier statement, AP aging |
| Sales | Quotations, Sales orders, Open orders, Credit holds, Backorders, Stock availability, Shipments, Customer returns, Shipped-not-invoiced, Sales history, Margin report, Customer prices |
| Receivables | Customer invoices, Customer receipts, Credit notes, Customer balances, Customer statement, AR aging |
| Administration | Users, Roles |
| General | Home dashboard counters and sidebar badges agree with the lists; sidebar accordion opens one group at a time; print pages (PO, SO, shipment, invoice) render cleanly |

## Part 5 – Sign-off

| Scenario | Tester | Date | Pass / Fail | Document numbers / Notes |
|---|---|---|---|---|
| S1 Procure-to-Pay | | | | |
| S2 High-value PO | | | | |
| S3 Partial / over-receipt | | | | |
| S4 Invoice variance | | | | |
| S5 Supplier return | | | | |
| S6 Inventory checks | | | | |
| S7 Order-to-Cash | | | | |
| S8 Approvals | | | | |
| S9 Credit control | | | | |
| S10 Backorder | | | | |
| S11 Partial ship / returns | | | | |
| S12 Reversals | | | | |
| S13 Security | | | | |
| S14 Golden thread | | | | |
| Part 4 checklist | | | | |

Defect log: number each issue `UAT-nn` with scenario/step, user, what you expected, what happened, and a screenshot. I will triage and fix them before the next module.

## Known limits (not defects)

- One currency; no multi-currency, no general ledger postings yet (Finance module comes later).
- Early-payment discounts are displayed but not applied; customer deposits/prepayments are not supported.
- "PDF" output is a print-friendly HTML page.
- Selects are plain drop-downs (no type-ahead search).
- The margin report does not net out returns.
