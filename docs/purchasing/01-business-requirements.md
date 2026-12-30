# Purchase-to-Pay Module â€“ Business Requirements

Author: Business Owner role Â· Version: **0.1 (DRAFT â€“ awaiting owner review)** Â· Depends on: Master Data (Suppliers, Items, UoM), Inventory (receipts, lots/serials, moving average cost), Identity & Roles

Decisions **Q1â€“Q14** at the end need your answer; each has a recommended default. Nothing goes to the UI designer until you approve.

## 1. Purpose

Give the company one controlled path for buying: **decide what to buy â†’ order it from a supplier â†’ receive it into stock â†’ check the supplier's invoice against what was ordered and received â†’ pay it.**
The module must make sure we **only pay for what we ordered and received**, at the **agreed price**, with the **right approval**, and that stock and cost in Inventory are updated automatically from the receipt.

## 2. Scope

**In scope (this release)**
- **Purchase requisition:** an internal request to buy, with approval; can be converted into a PO.
- **Purchase order (PO):** supplier, lines (item, quantity, unit price, required date), approval, status tracking.
- **Goods receipt against a PO (GRN):** full or partial; creates the Inventory receipt (including lot/serial/expiry and location) and updates the PO's received quantity.
- **Supplier return:** return received goods to a supplier (reverses stock, creates a debit note).
- **Supplier invoice (AP invoice):** entered against a PO / receipts, with **three-way match** (PO â†” receipt â†” invoice) and tolerance.
- **Supplier payment:** pay one or more approved invoices, allocate payments, track balance.
- **Supplier statement and AP aging** (what we owe, by supplier and by age).
- Reports: open POs, receipts not yet invoiced, invoices on hold, AP aging, purchase history per supplier/item.
- New permissions: `Purchasing.View`, `Purchasing.Manage`, `Purchasing.Approve`, `Payables.View`, `Payables.Manage`, `Payables.Pay`.

**Out of scope (later releases)**
- RFQ / quotation comparison, blanket or contract orders, supplier portal, e-mail/EDI sending of POs (PO is printed/exported as PDF only).
- Multi-currency, landed cost (freight, duty), withholding tax, prepayments/advances.
- Bank file generation and bank reconciliation, general ledger posting (this release produces an **AP sub-ledger** only; GL comes with Finance).
- Supplier scorecards, approval workflows beyond the amount thresholds in Q3.

## 3. Roles and who does what

| Role | Capability |
|---|---|
| Purchasing (`Purchasing.Manage`) | Create/edit requisitions and POs, submit for approval, send/cancel/close POs, create supplier returns |
| Purchasing manager (`Purchasing.Approve`) | Approve or reject requisitions and POs within their limit (Q3) |
| Warehouse (`Inventory.Manage` + `Purchasing.View`) | Post goods receipts against POs |
| Finance â€“ AP clerk (`Payables.Manage`) | Enter and match supplier invoices, release held invoices |
| Finance â€“ AP manager (`Payables.Pay`) | Post payments |
| Sales, Viewer (`Purchasing.View`) | Read-only visibility of POs and receipts (amounts per Q4) |
| Administrator | Everything |

**Segregation of duties:** the user who created a PO cannot approve it; the user who entered an invoice cannot post the payment for it.

## 4. End-to-end process

```
Requisition â”€â–º (approve) â”€â–º Purchase order â”€â–º (approve) â”€â–º Sent to supplier
                                                  â”‚
                                                  â–¼
                              Goods receipt (GRN) â”€â–º Inventory stock + moving average cost
                                                  â”‚            â”‚
                                                  â”‚            â””â”€â–º Supplier return â”€â–º Debit note
                                                  â–¼
            Supplier invoice â”€â–º THREE-WAY MATCH (PO price/qty vs received vs invoiced)
                                   â”‚ ok                      â”‚ outside tolerance
                                   â–¼                         â–¼
                               Approved for payment      On hold â”€â–º resolved by AP / buyer
                                   â”‚
                                   â–¼
                               Payment â”€â–º Supplier balance / AP aging
```

## 5. Functional requirements

### 5.1 Purchase requisition
| ID | Requirement |
|---|---|
| PO-01 | A requisition has a requester, department/cost note, required date, and lines (item, quantity, UoM, estimated price optional, note). |
| PO-02 | Status flow: Draft â†’ Submitted â†’ Approved / Rejected â†’ Converted (to PO) / Cancelled. Rejection requires a reason. |
| PO-03 | An approved requisition can be converted into one or more POs (grouped by supplier); the link is kept both ways. |
| PO-04 | Requisitions are optional: a PO can be created directly (Q1). |

### 5.2 Purchase order
| ID | Requirement |
|---|---|
| PO-10 | A PO has: number, supplier (active only), order date, payment terms (default from supplier, editable), delivery warehouse, required date, notes, and lines. Single base currency (Q11). |
| PO-11 | A line has: item (active), quantity in the item's base UoM, unit price, tax code, discount %, required date, and calculated line total. |
| PO-12 | Document numbers are sequential per type/year with no duplicates under concurrent use (same rule as Inventory; formats in Q14). |
| PO-13 | Status flow: Draft â†’ Pending approval â†’ Approved â†’ Sent â†’ Partially received â†’ Received â†’ Closed; also Rejected, Cancelled. |
| PO-14 | Approval depends on the PO total (Q3). The creator cannot approve their own PO. Approved POs are **locked**; a change requires "Revise", which returns it to Pending approval and increments the revision number. |
| PO-15 | A PO can be cancelled only if nothing has been received; if partly received, the remainder can be **closed short** with a reason. |
| PO-16 | The unit price defaults from the last purchase price for that supplier and item (editable); a warning is shown if the price is >10 % above it (Q6). |
| PO-17 | A PO can be printed / exported as PDF. |
| PO-18 | PO list filters: status, supplier, date range, "open lines only", "overdue" (past required date and not fully received). |

### 5.3 Goods receipt (GRN)
| ID | Requirement |
|---|---|
| PO-20 | A goods receipt is created **from an approved/sent PO** (Q2). Lines default to the outstanding quantity. |
| PO-21 | The receipt records warehouse/location and, per line, **lot number + expiry** (Lot items) or **serial numbers** (Serial items), using the existing Inventory entry rules. |
| PO-22 | Posting a GRN creates the Inventory **Receipt** in the same transaction: stock increases and the item's **moving average cost** updates using the **PO unit price** (net of discount). If either side fails, neither is posted. |
| PO-23 | Over-receipt is allowed only up to the tolerance (Q5); beyond it, it is rejected. Under-receipt leaves the PO "Partially received". |
| PO-24 | A GRN requires a supplier delivery-note reference and a receipt date (not in the future, not older than 30 days â€“ same as Inventory). |
| PO-25 | Posted GRNs are immutable. A mistake is fixed by reversal (reverses the stock via Inventory reversal rules and restores the PO's outstanding quantity); refused if already invoiced or if the stock has since been issued. |
| PO-26 | Receiving requires `Inventory.Manage` and `Purchasing.View`; prices are shown only to users allowed to see them (Q4). |

### 5.4 Supplier return
| ID | Requirement |
|---|---|
| PO-30 | A return references a posted GRN line (and lot/serial) and a reason. Quantity cannot exceed what was received and is still in stock. |
| PO-31 | Posting a return issues the stock out (Inventory rules) and creates a **debit note** at the original receipt price, reducing what we owe (or creating a supplier credit). |
| PO-32 | Returns of already-invoiced goods are allowed; the debit note offsets the balance at payment time. |

### 5.5 Supplier invoice and three-way match
| ID | Requirement |
|---|---|
| PO-40 | An invoice has: supplier, supplier invoice number, invoice date, due date (from terms), lines linked to PO/GRN lines, tax, total. Supplier + invoice number must be **unique** (Q7). |
| PO-41 | Invoice lines can only be matched to **received** quantity not yet invoiced. Invoicing more than received is not allowed. |
| PO-42 | For each line compare invoiced price vs PO price and invoiced quantity vs received-and-not-yet-invoiced quantity. Within tolerance (Q5) â†’ **Matched**; outside â†’ **On hold** with the reason shown per line. |
| PO-43 | Invoice header total must equal the sum of lines + tax (rounding difference up to 0.05 allowed). |
| PO-44 | On-hold invoices can be released by a user with `Payables.Manage` plus a reason, or corrected / rejected. An accepted price variance is recorded on the invoice (no stock revaluation, Q8). |
| PO-45 | Status flow: Draft â†’ Matched / On hold â†’ Approved for payment â†’ Partially paid â†’ Paid; also Cancelled (only if unpaid). |
| PO-46 | Non-PO invoices (utilities, services) can be entered as **expense invoices** with description, amount and expense category (Q13); over the Q3 limit they need approval. |
| PO-47 | Posted invoices are immutable; corrections are made with a credit note / debit note. |

### 5.6 Payment
| ID | Requirement |
|---|---|
| PO-50 | A payment is made to one supplier, with date, method (bank transfer / cheque / cash), reference, and allocation to one or more **Approved** invoices (full or partial) and open debit notes. |
| PO-51 | A payment cannot exceed the supplier's open balance; allocation cannot exceed an invoice's open amount. No unallocated amounts (no prepayments). |
| PO-52 | Payments are **posted only by a user with `Payables.Pay`** who did not enter the invoices being paid. |
| PO-53 | Posted payments are immutable; a mistake is fixed by **void** (with reason), which reopens the invoices. |
| PO-54 | Early-payment discount terms (e.g. 2/10 net 30) are shown but not applied automatically (Q9). |

### 5.7 Reports and views
| ID | Requirement |
|---|---|
| PO-60 | **Open POs** (outstanding quantity and value) and **Overdue POs**. |
| PO-61 | **Received not invoiced** (accrual view): value of goods received but not invoiced, by supplier. |
| PO-62 | **Invoices on hold** with reason and age. |
| PO-63 | **AP aging** by supplier: Current, 1â€“30, 31â€“60, 61â€“90, 90+ days overdue; drill down to invoices. |
| PO-64 | **Supplier statement:** invoices, debit notes and payments with running balance. |
| PO-65 | **Purchase history** by supplier / item (quantity, average price, last price). |
| PO-66 | CSV export for lists and reports (same pattern as Inventory); amounts visible only to permitted users (Q4). |
| PO-67 | Home dashboard counts: POs pending my approval, overdue POs, invoices on hold. |

### 5.8 Cross-cutting
| ID | Requirement |
|---|---|
| PO-70 | All documents and status changes record who and when. Posted data is never physically deleted. |
| PO-71 | All pages and actions are permission-checked on the server; the sidebar shows **Purchasing** and **Payables** groups only to permitted users. |
| PO-72 | Deactivating a supplier blocks new POs but not receiving or paying existing ones. |
| PO-73 | Supplier master data gets payment terms, tax number and bank details (bank details visible only with `Payables.Manage`). |

## 6. Business rules summary
1. **Three-way match:** we pay only for goods **ordered, received and invoiced**, at the agreed price within tolerance.
2. Approved POs are locked; changes need a revision and re-approval.
3. The creator of a PO cannot approve it; the person who entered an invoice cannot pay it.
4. Goods receipt and Inventory receipt are one atomic action; Inventory and the PO's received quantity can never disagree.
5. Posted documents are immutable; fix by reversal, return, credit/debit note or void.
6. Stock cost comes from the PO price (net of discount); no landed cost yet.
7. Supplier + supplier invoice number is unique.
8. Payments cannot exceed what is owed; no prepayments.

## 7. Acceptance criteria (the tester will verify these)

| AC | Scenario |
|---|---|
| AC-1 | Create a PO for supplier S: item A qty 10 @ 5.00 and item B qty 4 @ 20.00 gives total 130.00 and a sequential number; an inactive supplier or item is rejected. |
| AC-2 | A PO of 130.00 needs the manager approver; one of 60,000 needs the higher approver (Q3). The creator cannot approve their own PO (clear message). |
| AC-3 | An approved PO cannot be edited; "Revise" returns it to Pending approval as revision 2; a rejection requires a reason. |
| AC-4 | Receive 6 of 10 of item A: stock +6 at cost 5.00, PO is Partially received, outstanding 4. Receive the remaining 4: PO is Received. |
| AC-5 | Over-receipt of 10 % is allowed (Q5) and rejected beyond it. |
| AC-6 | A GRN without a delivery-note reference, with a future date, or older than 30 days is rejected. Receipt without a PO is refused (Q2). |
| AC-7 | If the Inventory receipt fails (e.g. lot item without lot number), nothing is posted: PO received quantity and stock are unchanged. |
| AC-8 | Lot item: receiving with lot and expiry creates the lot; Serial item: serial numbers are required and unique (existing Inventory rules). |
| AC-9 | Moving average was 7.00 on 10 units; receiving 10 at PO price 5.00 gives a new average of 6.00. |
| AC-10 | Reversing a GRN is refused if invoiced or if its stock was already issued; otherwise stock and the PO outstanding quantity are restored. Reversing twice is refused. |
| AC-11 | Supplier return of 2: stock âˆ’2 and a debit note at the receipt price; returning more than received or more than in stock is refused. |
| AC-12 | An invoice for exactly the received quantity at PO price is **Matched**; invoicing more than received is rejected; a price 3 % above PO matches, 10 % above goes **On hold** with the reason shown. |
| AC-13 | A duplicate invoice number for the same supplier is rejected; the same number for another supplier is accepted. |
| AC-14 | A header total not equal to lines + tax is rejected (rounding â‰¤ 0.05 tolerated). |
| AC-15 | Releasing an on-hold invoice requires `Payables.Manage` and a reason; the variance is recorded. |
| AC-16 | Allocating 100 to an invoice of 130 leaves it Partially paid with 30 open; allocating more than open is refused; paying an On-hold invoice is refused. |
| AC-17 | The user who entered an invoice cannot post a payment for it; a user without `Payables.Pay` cannot post any payment (403). |
| AC-18 | Voiding a payment (with reason) reopens the invoice balance; voiding twice is refused. |
| AC-19 | AP aging puts invoices into the right buckets by due date; its total equals open invoices minus debit notes and equals the supplier statement balance. |
| AC-20 | "Received not invoiced" shows uninvoiced GRN lines and drops them once invoiced; "Open POs" excludes Closed and Cancelled. |
| AC-21 | Closing a partly received PO short requires a reason and removes it from Open POs; cancelling a PO with receipts is refused. |
| AC-22 | Viewer sees POs read-only (403 on POST, no buttons); users with no Purchasing permission get Access Denied and no menu entry; amounts are hidden without the permission in Q4. |
| AC-23 | Concurrency: two users receiving the last 4 outstanding units at once â€“ exactly one succeeds; document numbers stay unique; two payments cannot together exceed an invoice's open amount. |
| AC-24 | Deactivating a supplier blocks new POs, while receiving and paying existing ones still work. |
| AC-25 | CSV exports respect the same filters and permissions as the screens. |

## 7a. Non-functional
- Lists paginate (25/page) and stay responsive with 50k POs, 200k PO lines and 100k invoices (indexed by supplier, status, date, number).
- Posting a GRN, invoice or payment runs in one database transaction with concurrency protection (rowversion) on PO lines and invoices.
- UI follows `docs/ui/style-guide.md` (Tabler shell, same list/form patterns, accordion sidebar groups).
- The module adds a database migration.

## 8. Decisions (all defaults confirmed by owner)

| # | Question | Recommended default | Alternative |
|---|---|---|---|
| Q1 | Are requisitions required before a PO? | **Optional** â€“ a PO can be created directly | Always require a requisition |
| Q2 | Receipts without a PO (urgent/sample goods)? | **Not allowed** â€“ every receipt references a PO | Allow with special permission and reason |
| Q3 | Approval thresholds (PO total) | **â‰¤ 10,000** Purchasing manager; **> 10,000** Administrator/Finance (one approver each; amounts configurable later) | One approver for all / more levels |
| Q4 | Who sees prices and amounts? | Purchasing, Finance, Administrator see all; **Warehouse only with `Inventory.ViewCost`**; Viewer sees no amounts | Everyone with `Purchasing.View` sees amounts |
| Q5 | Tolerances | **Price Â±5 %**, **quantity +10 % over-receipt**, invoice rounding â‰¤ 0.05 | Exact match only |
| Q6 | Warn when PO price is above the last supplier price | **Yes, at > 10 %** | No check |
| Q7 | Duplicate invoice rule | Supplier + invoice number must be unique | Allow with a warning |
| Q8 | Price variance on invoices | Record on the invoice only; **no stock revaluation** | Revalue inventory / variance account (needs GL) |
| Q9 | Early-payment discounts | **Shown only**, not applied automatically | Apply automatically within the window |
| Q10 | Tax | **Tax codes with a percentage** on lines, tax-exclusive prices | Tax-inclusive prices / no tax |
| Q11 | Currency | **Single base currency** | Multi-currency with exchange rates |
| Q12 | Payment methods | Bank transfer, cheque, cash â€“ recorded only | Add bank-file CSV export |
| Q13 | Non-PO (expense) invoices | **Yes**, with expense category and approval over the Q3 limit | Not in this release |
| Q14 | Document numbering | `PR-2026-000001`, `PO-â€¦`, `GRN-â€¦`, `RTN-â€¦`, `API-â€¦`, `PAY-â€¦` | Your own format |

## 9. Delivery plan (after your approval)
1. **UI designer** â€“ `02-ui-design.md`: requisition, PO (approval, revisions), goods receipt, supplier return, invoice with match view, payment allocation, reports, sidebar groups.
2. **Developer** â€“ entities, migration, posting services (atomic with Inventory), controllers and views.
3. **Test engineer** â€“ `03-test-report.md` covering AC-1â€¦AC-25, including concurrency.
4. I review, commit and open the PR.


### Raised by UI design review – confirmed by owner (v1.1)
| # | Decision |
|---|---|
| Q15 | All 25 open questions in `02-ui-design.md` (section 21) are accepted as the designer proposed, including: approval above 10,000 needs `Purchasing.Approve` plus Administrator/Finance role (configurable role list; also expense invoices); partial invoicing of a receipt is allowed. |

