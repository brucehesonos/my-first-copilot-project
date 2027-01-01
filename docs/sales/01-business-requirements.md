# Order-to-Cash Module â€“ Business Requirements

Author: Business Owner role Â· Version: **0.1 (DRAFT â€“ awaiting owner review)** Â· Depends on: Master Data (Customers, Items, UoM, tax codes), Inventory (issues, lots/serials, reservations, moving average cost), Purchase-to-Pay (patterns), Identity & Roles

Decisions **Q1â€“Q14** at the end need your answer; each has a recommended default. Nothing goes to the UI designer until you approve.

## 1. Purpose

Give the company one controlled path for selling: **quote â†’ customer order â†’ reserve and ship stock â†’ invoice â†’ collect cash.**
The module must make sure we **only ship what is available**, **bill what we shipped at the agreed price**, **limit the risk of selling to customers who don't pay**, and know **who owes us what** at any time. Shipping updates Inventory automatically and gives us the **cost of goods sold** and margin.

## 2. Scope

**In scope (this release)**
- **Sales quotation:** a priced offer to a customer, with validity date; can be converted into a sales order.
- **Sales order (SO):** customer, lines (item, quantity, unit price, discount, tax), approval rules (discount / credit), status tracking.
- **Stock reservation (allocation):** confirming an order reserves available stock; reserved stock cannot be issued to anything else.
- **Shipment (delivery) against an SO:** full or partial; creates the Inventory **issue** (lot FEFO suggestion, serials, location), releases the reservation, records cost of goods sold at moving average cost.
- **Customer return (RMA) and credit note:** receive returned goods back into stock (or quarantine) and credit the customer.
- **Customer invoice (AR invoice):** created from shipments (full or partial), tax, due date from terms; **invoice-and-ship match** (can only bill what was shipped).
- **Customer receipt (cash application):** record money received and allocate to one or more invoices / credit notes.
- **Credit control:** customer credit limit and payment terms; orders that exceed the limit or have overdue invoices are put **On credit hold** and need release.
- **Customer statement and AR aging** (what customers owe us, by age).
- **Pricing:** customer-specific or default price list per item, with effective dates (see Q5).
- Reports: open sales orders, backorders, shipped-not-invoiced, AR aging, customer statement, sales history by customer/item, margin by order/item.
- New permissions: `Sales.View`, `Sales.Manage`, `Sales.Approve`, `Receivables.View`, `Receivables.Manage`, `Receivables.Collect`, plus `Sales.ViewCost` (margin and cost, see Q4).

**Out of scope (later releases)**
- E-commerce / customer portal, EDI, sales commissions, promotions and bundles, sales returns to a different warehouse than the original, shipping carrier integration and labels.
- Multi-currency, withholding tax, deposits/prepayments, write-offs and dunning letters (reminders are shown on screen only).
- Bank statement import and reconciliation, general ledger posting (this release produces an **AR sub-ledger** only; GL comes with Finance).
- Drop-shipping, make-to-order, kitting.

## 3. Roles and who does what

| Role | Capability |
|---|---|
| Sales (`Sales.Manage`) | Create/edit quotations and orders, submit for approval, cancel, close short, raise customer returns |
| Sales manager (`Sales.Approve`) | Approve orders over the discount/amount limit, release credit holds within their limit (Q3, Q6) |
| Warehouse (`Inventory.Manage` + `Sales.View`) | Pick and post shipments, receive customer returns |
| Finance â€“ AR clerk (`Receivables.Manage`) | Create invoices and credit notes, record receipts |
| Finance â€“ AR manager (`Receivables.Collect`) | Post receipts, void receipts, release credit holds above Sales manager's limit |
| Purchasing, Viewer (`Sales.View`) | Read-only visibility (amounts per Q4) |
| Administrator | Everything |

**Segregation of duties:** the user who created an order cannot approve their own discount or release their own credit hold; the user who entered a receipt cannot void it.

## 4. End-to-end process

```
Quotation â”€â–º (accept) â”€â–º Sales order â”€â–º credit check / approval â”€â–º Confirmed
                                              â”‚                      â”‚
                                       On credit hold â—„â”€ over limit  â–¼
                                       (release by manager)   Stock reserved (allocation)
                                                                      â”‚
                                                                      â–¼
                          Shipment (pick/ship) â”€â–º Inventory issue (lot FEFO / serial) + COGS
                                      â”‚                    â”‚
                                      â”‚                    â””â”€â–º Customer return (RMA) â”€â–º stock back â”€â–º Credit note
                                      â–¼
                          Customer invoice (only shipped qty) â”€â–º AR sub-ledger
                                      â”‚
                                      â–¼
                          Customer receipt (allocation) â”€â–º balance / AR aging / statement
```

## 5. Functional requirements

### 5.1 Quotation
| ID | Requirement |
|---|---|
| OC-01 | A quotation has customer (active only), date, valid-until date, payment terms (default from customer), delivery warehouse, notes, and lines (item, quantity, unit price, discount %, tax code). |
| OC-02 | Status: Draft â†’ Sent â†’ Accepted / Rejected / Expired â†’ Converted. Expired automatically after the valid-until date (shown, not deleted). |
| OC-03 | An accepted quotation converts into one sales order; the link is kept both ways; prices are copied, not re-looked-up. |
| OC-04 | Quotations are optional (Q1): an order can be created directly. |

### 5.2 Sales order
| ID | Requirement |
|---|---|
| OC-10 | An SO has: number, customer (active), order date, customer PO reference (optional), payment terms, delivery warehouse, requested delivery date, ship-to address (from the customer, editable), notes, lines. Single base currency (Q11). |
| OC-11 | A line has: item (active, stock-tracked), quantity in the item's base UoM, unit price, discount %, tax code, requested date, and calculated line total. |
| OC-12 | Unit price defaults from the price list (Q5): customer-specific price if one is effective, else the item's standard selling price. The user may override it only if they have `Sales.Manage`; a discount above the limit in Q3 needs approval. |
| OC-13 | Document numbers are sequential per type/year with no duplicates under concurrent use (formats in Q14). |
| OC-14 | Status: Draft â†’ Pending approval â†’ Confirmed â†’ Partially shipped â†’ Shipped â†’ Invoiced â†’ Closed; also On credit hold, Rejected, Cancelled. |
| OC-15 | **Credit check on confirm:** the order is put **On credit hold** if (a) customer balance + open orders + this order exceeds the customer's credit limit, or (b) the customer has invoices overdue by more than the grace days (Q6). A manager must release it with a reason. Customers with limit 0 are treated as "no credit â€“ payment before shipment" (Q6). |
| OC-16 | **Reservation:** confirming an order reserves stock for each line from the delivery warehouse (available = on hand âˆ’ other reservations âˆ’ blocked/expired). If there is not enough, the line is **backordered**: the order is confirmed anyway and the shortfall is reserved when stock arrives (Q7). |
| OC-17 | A confirmed order is **locked**; changes need "Revise", which releases and re-checks reservations/credit and re-approves if needed. Quantity cannot go below what was shipped; price of shipped/invoiced lines is locked. |
| OC-18 | An order can be cancelled only if nothing has been shipped; if partly shipped the remainder can be **closed short** with a reason. Cancelling or closing short releases reservations. |
| OC-19 | Order list filters: status, customer, date range, "open lines only", "backordered", "on credit hold", "overdue" (past requested date and not fully shipped). |
| OC-20 | Order confirmation can be printed / exported as PDF (print-friendly page, as in Purchasing). |

### 5.3 Shipment (delivery)
| ID | Requirement |
|---|---|
| OC-30 | A shipment is created **from a confirmed SO** that is not on credit hold. Lines default to the quantity reserved (shippable). |
| OC-31 | The shipment records location and, per line, **lot** (suggested first-expiry-first-out, overridable) or **serial numbers** (must be in stock), using existing Inventory entry rules. Expired or Blocked stock is not shippable. |
| OC-32 | Posting a shipment creates the Inventory **Issue** in the same transaction: stock decreases, the reservation is consumed, and the **cost of goods sold** is recorded at the item's moving average cost. If either side fails, neither is posted. |
| OC-33 | Shipping more than ordered is not allowed (no over-shipment in this release, Q8). Under-shipment leaves the SO "Partially shipped" with a backorder. |
| OC-34 | A shipment requires a delivery-note number (system-generated), a ship date (not in the future, â‰¤30 days old â€“ same rule as Inventory) and optional carrier / tracking reference (text only). |
| OC-35 | Posted shipments are immutable. A mistake is fixed by reversal (stock returns via the Inventory reversal rules and the reservation is re-established); refused if the shipment is already invoiced. |
| OC-36 | Shipping needs `Inventory.Manage` and `Sales.View`; selling prices and costs are shown only to users permitted by Q4. |

### 5.4 Customer return and credit note
| ID | Requirement |
|---|---|
| OC-40 | A return (RMA) references a posted shipment line (and lot/serial), a reason, and the quantity; it cannot exceed what was shipped and not already returned. |
| OC-41 | Receiving the return posts an Inventory **Receipt** back into the chosen location (use the Quarantine location for goods to inspect) at the **original cost**, so average cost is not distorted. |
| OC-42 | A **credit note** is created for the returned quantity at the original selling price (including tax); it reduces the customer's balance and can be applied to open invoices or refunded (refund = receipt with negative direction, recorded only, Q12). |
| OC-43 | Returns of un-invoiced goods simply reduce the shipped-not-invoiced quantity and need no credit note. |

### 5.5 Customer invoice
| ID | Requirement |
|---|---|
| OC-50 | An invoice has: customer, invoice number (system, sequential), invoice date, due date (from terms), lines linked to shipment lines, tax, total. |
| OC-51 | Invoice lines can only be created for **shipped** quantity not yet invoiced; invoicing more than shipped is not allowed. Prices come from the order, not re-looked-up. |
| OC-52 | An invoice can cover one or several shipments for the same customer (consolidated invoicing). |
| OC-53 | Status: Draft â†’ Posted â†’ Partially paid â†’ Paid; also Cancelled (only while Draft). A posted invoice is immutable; corrections are made with a credit note. |
| OC-54 | Header total must equal sum of lines + tax (rounding difference up to 0.05). A zero-total invoice is rejected. |
| OC-55 | Invoices can be printed / exported as PDF (print-friendly). |
| OC-56 | **Manual (non-stock) invoices** for services/fees are allowed with a description, revenue category and amount (Q13). |

### 5.6 Customer receipt
| ID | Requirement |
|---|---|
| OC-60 | A receipt records money received from one customer: date, method (bank transfer / cheque / cash), reference, amount, allocation to one or more posted invoices (full or partial) and open credit notes. |
| OC-61 | A receipt cannot be allocated beyond an invoice's open amount; any unallocated remainder is refused (no deposits, Q9). |
| OC-62 | Receipts are **posted by `Receivables.Collect`**; the AR clerk can create drafts. The user who entered the receipt cannot void it. |
| OC-63 | Posted receipts are immutable; a mistake is fixed by **void** (with reason), which reopens the invoices. |
| OC-64 | Payment-discount terms (e.g. 2/10 net 30) are shown but not applied automatically (Q10). |

### 5.7 Credit control
| ID | Requirement |
|---|---|
| OC-70 | Customer master gets: credit limit, payment terms, tax number, ship-to address, default price list, and a **Credit hold** manual flag (blocks confirming and shipping). |
| OC-71 | A **customer balance** screen shows: open invoices, open credit notes, open orders (not yet invoiced), available credit. |
| OC-72 | Releasing a credit hold requires `Sales.Approve` (or `Receivables.Collect` above the Sales manager's limit, Q6) and a reason; it is logged with user and time. |

### 5.8 Reports and views
| ID | Requirement |
|---|---|
| OC-80 | **Open sales orders** and **Backorders** (outstanding quantity and value; what is short and when stock is expected from open POs). |
| OC-81 | **Shipped not invoiced** (unbilled revenue): value of shipped goods not yet invoiced, by customer. |
| OC-82 | **AR aging** by customer: Current, 1â€“30, 31â€“60, 61â€“90, 90+ days overdue; drill down to invoices. |
| OC-83 | **Customer statement:** invoices, credit notes and receipts with running balance. |
| OC-84 | **Sales history** by customer / item (quantity, revenue, average price). |
| OC-85 | **Margin** by order, item, customer (revenue âˆ’ COGS), visible only with `Sales.ViewCost`. |
| OC-86 | CSV export for lists and reports (same pattern as Inventory/Purchasing); amount and cost columns visible only to permitted users. |
| OC-87 | Home dashboard counts: orders pending my approval, orders on credit hold, overdue orders, invoices overdue. |

### 5.9 Cross-cutting
| ID | Requirement |
|---|---|
| OC-90 | All documents and status changes record who and when. Posted data is never physically deleted. |
| OC-91 | All pages and actions are permission-checked on the server; the sidebar shows **Sales** and **Receivables** groups only to permitted users. |
| OC-92 | Deactivating a customer blocks new quotations/orders but not shipping, invoicing or collecting existing ones. |
| OC-93 | Inventory **availability** screens show on hand, reserved and available per item/warehouse (extends the Inventory module). |

## 6. Business rules summary
1. We **only ship what is reserved/available**; stock is never negative and reserved stock cannot be issued elsewhere.
2. We **only invoice what was shipped**, at the order price.
3. Confirmed orders are locked; changes need a revision and re-check of credit and reservations.
4. Credit limit and overdue invoices put orders on hold; a manager must release with a reason; you cannot release your own order.
5. Shipment and Inventory issue are one atomic action; Inventory, reservations and the order's shipped quantity can never disagree.
6. Posted documents are immutable; fix by reversal, return, credit note or void.
7. Cost of goods sold is the moving average cost at the time of shipment; customer returns come back at the original cost.
8. Receipts cannot exceed what is owed; no deposits.

## 7. Acceptance criteria (the tester will verify these)

| AC | Scenario |
|---|---|
| AC-1 | Create an SO for customer C: item A qty 10 @ 8.00 and item B qty 4 @ 25.00 gives total 180.00 (excl. tax) and a sequential number; an inactive customer or item is rejected. |
| AC-2 | The standard price is used when no customer price exists; a customer-specific effective price overrides it; an expired customer price is ignored (Q5). |
| AC-3 | A discount above the limit puts the order on Pending approval; the creator cannot approve their own order; a manager can. |
| AC-4 | Confirming the order reserves stock: on hand 20, reserved 10, available 10 for item A; a second order for 15 is confirmed with 10 reserved and 5 backordered (Q7). |
| AC-5 | A customer whose balance + open orders would exceed the credit limit has the order put On credit hold; it cannot be shipped until released with a reason by a manager who is not the creator. |
| AC-6 | A customer with an invoice overdue beyond the grace days puts new orders on credit hold; the manual Credit hold flag blocks confirming and shipping. |
| AC-7 | A confirmed order cannot be edited; "Revise" re-checks credit and reservations; quantity below the shipped quantity is refused. |
| AC-8 | Ship 6 of 10 of item A: stock âˆ’6, reservation reduced, SO Partially shipped, backorder 4; COGS recorded at the moving average cost (e.g. 5.00 â†’ 30.00). Ship the remaining 4: SO is Shipped. |
| AC-9 | Shipping more than ordered, or more than reserved/available, is rejected; nothing is posted. |
| AC-10 | A shipment with a future date or older than 30 days is rejected. |
| AC-11 | If the Inventory issue fails (e.g. lot item with an expired lot, serial not in stock), nothing is posted: order shipped quantity, reservations and stock are unchanged (atomic). |
| AC-12 | Lot item: shipping suggests the earliest-expiry lot first and the user may override; expired and Blocked lots are not shippable; serial item: serials must be in stock at that location. |
| AC-13 | Reversing a shipment restores stock and the reservation; refused if invoiced; reversing twice is refused. |
| AC-14 | Customer return of 2 of 6 shipped: stock +2 at the original cost (average cost unchanged), credit note created at the original price incl. tax; returning more than shipped is refused; return into a Quarantine location works. |
| AC-15 | An invoice for exactly the shipped quantity is posted at order prices; invoicing more than shipped or a quantity already invoiced is rejected; one invoice can cover two shipments of the same customer; a zero-total invoice is rejected. |
| AC-16 | Header total not equal to lines + tax is rejected (rounding â‰¤ 0.05 tolerated). Posted invoices cannot be edited; Cancel works only for Drafts. |
| AC-17 | Receipt: allocate 100 to an invoice of 180 â†’ invoice Partially paid with 80 open; allocating more than open is refused; unallocated remainder is refused. |
| AC-18 | A user without `Receivables.Collect` cannot post a receipt (403); the user who entered a receipt cannot void it; voiding (with reason) reopens the invoice; voiding twice is refused. |
| AC-19 | A credit note can be applied to an open invoice; the customer balance and statement reflect it. |
| AC-20 | AR aging puts invoices into the right buckets by due date; its total equals open invoices minus open credit notes and equals the customer statement balance. |
| AC-21 | "Shipped not invoiced" shows uninvoiced shipment lines and drops them once invoiced; "Open sales orders" excludes Closed/Cancelled; "Backorders" shows the 4 outstanding units. |
| AC-22 | Cancelling an order releases its reservations; cancelling after shipping is refused; closing short requires a reason and releases the reservation. |
| AC-23 | Margin report shows revenue âˆ’ COGS only for users with `Sales.ViewCost`; without it no cost or margin appears on any screen or CSV. |
| AC-24 | Viewer sees orders read-only (403 on POST, no buttons); users with no Sales permission get Access Denied and no menu entry. |
| AC-25 | Concurrency: two users shipping the last 4 reserved units at once â€“ exactly one succeeds; two orders competing for the last 10 units cannot both reserve them; document numbers stay unique; two receipts cannot together exceed an invoice's open amount. |
| AC-26 | Deactivating a customer blocks new orders while shipping, invoicing and collecting existing ones still work. |
| AC-27 | CSV exports respect the same filters and permissions as the screens. |

## 7a. Non-functional
- Lists paginate (25/page) and stay responsive with 100k orders, 500k order lines and 200k invoices (indexed by customer, status, date, number).
- Posting a shipment, invoice or receipt runs in one database transaction with concurrency protection (rowversion) on order lines, reservations and invoices.
- UI follows `docs/ui/style-guide.md` (Tabler shell, same list/form patterns, accordion sidebar groups).
- The module adds a database migration.

## 8. Decisions (all defaults confirmed by owner)

| # | Question | Recommended default | Alternative |
|---|---|---|---|
| Q1 | Are quotations required before an order? | **Optional** | Always require a quotation |
| Q2 | Shipments without an order? | **Not allowed** â€“ every shipment references an SO | Allow with permission and reason |
| Q3 | Approval rules | Discount **> 10 %** on any line or order total **> 10,000** needs Sales manager; **> 50,000** needs Administrator/Finance (configurable later) | Approve all orders / no approval |
| Q4 | Who sees costs and margin? | New permission `Sales.ViewCost` for Finance, Sales manager, Administrator; Warehouse sees no selling prices unless `Sales.Manage`; Viewer sees no amounts | Everyone with `Sales.View` sees amounts |
| Q5 | Pricing | **Standard selling price per item + optional customer-specific price with effective dates**; no volume/promotion pricing | Standard price only / full price-list engine |
| Q6 | Credit control | Credit limit per customer (0 = pay before shipment); hold if over limit or any invoice **overdue > 15 days**; release by Sales manager up to 10,000, above by Receivables.Collect/Administrator | No credit control / hard block without release |
| Q7 | Insufficient stock on confirm | **Confirm with backorder**; shortfall is reserved when stock arrives (receipts, returns) in order-date order | Refuse to confirm / partial confirm only |
| Q8 | Over-shipment | **Not allowed** | Allow within 5 % tolerance |
| Q9 | Customer deposits / prepayments | **Not in this release** (receipts must be allocated) | Allow unallocated receipts as customer credit |
| Q10 | Early-payment discounts | **Shown only**, not applied automatically | Apply automatically within the window |
| Q11 | Currency | **Single base currency** | Multi-currency |
| Q12 | Refunds | Credit note can be applied to invoices or **recorded as refunded** (no bank file) | Credit-note application only |
| Q13 | Non-stock (service/fee) invoices | **Yes**, with revenue category | Not in this release |
| Q14 | Document numbering | `QT-2026-000001`, `SO-â€¦`, `SHP-â€¦`, `RMA-â€¦`, `INV-â€¦`, `CN-â€¦`, `RCT-â€¦` | Your own format |

## 9. Delivery plan (after your approval)
1. **UI designer** â€“ `02-ui-design.md`: quotation, order (approval, credit hold, revise), shipment (lot/serial pick), customer return, invoice, receipt allocation, customer balance, reports, sidebar groups, availability view.
2. **Developer** â€“ entities, migration, reservation engine and posting services (atomic with Inventory), controllers and views.
3. **Test engineer** â€“ `03-test-report.md` covering AC-1â€¦AC-27, including concurrency.
4. I review, commit and open the PR. This release adds a database migration.


### Raised by UI design review – confirmed by owner (v1.1)
| # | Decision |
|---|---|
| Q15 | All 30 open questions in `02-ui-design.md` are accepted as the designer proposed, including: approval above 50,000 needs `Sales.Approve` plus Administrator/Finance role (configurable role list); approval first, then credit check on Confirm/Revise only. |

