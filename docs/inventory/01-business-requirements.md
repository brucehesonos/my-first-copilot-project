# Inventory Module – Business Requirements

Author: Business Owner role · Version: **1.0 (APPROVED by owner)** · Depends on: Master Data (Items, UoM), Identity & Roles

**Change from v0.1:** lot and serial tracking is now **in scope** (owner decision Q8). Decisions Q1–Q7 use the recommended defaults.
New or changed content is marked **[v0.2]**.

## 1. Purpose

Give the company one trustworthy answer to **"what do we have, where is it, which batch or serial number is it, and how did it get there?"**
Inventory is the foundation for Purchase-to-Pay (goods receipt) and Order-to-Cash (shipment), so this module
must be correct and traceable before those are built.

## 2. Scope

**In scope (this release)**
- Warehouses and storage locations (one level below the warehouse).
- Stock movements: receipt, issue, transfer, adjustment, opening balance.
- **[v0.2] Lot (batch) tracking** with optional expiry, and **serial-number tracking**, chosen per item.
- Stock on hand per item / warehouse / location (/ lot / serial), with a full movement history (stock ledger).
- **[v0.2] Traceability:** for any lot or serial, show where it came from and where it went; and an expiry report.
- Stock counts (cycle count) that produce adjustments.
- Reorder level per item and a low-stock view.
- Inventory valuation using **moving average cost** (per item).
- Permissions: `Inventory.View`, `Inventory.Manage` (seeded), plus new `Inventory.ViewCost` (Q3).

**Out of scope (later releases)**
- Bin-level putaway rules, picking waves, barcode scanning.
- Reservations / allocations against sales orders (comes with Order-to-Cash).
- FIFO / standard costing, landed cost, multi-currency. **[v0.2]** Cost is per item, not per lot.
- Links to purchase orders and sales orders (receipts and issues are manual documents for now; later modules will create them).
- **[v0.2]** Supplier lot numbers and certificates of analysis, lot attributes beyond dates, recall/quarantine workflows beyond a simple Blocked status, serial warranty tracking.

## 3. Roles and who does what

| Role | Capability |
|---|---|
| Warehouse (`Inventory.Manage`) | Create/edit warehouses & locations, post movements, run counts, block/unblock lots |
| Purchasing, Sales, Finance, Viewer (`Inventory.View`) | Read-only: stock on hand, ledger, traceability, expiry report |
| Finance, Warehouse, Administrator (`Inventory.ViewCost`) | Additionally see unit costs and valuation |
| Administrator | Everything |

## 3a. Tracking types **[v0.2]**

Every stock-tracked item has exactly one **tracking type**:

| Type | Meaning | Example |
|---|---|---|
| **None** | Stock is just a quantity | Screws, packaging |
| **Lot** | Stock is held in named batches (lot number, optional expiry date); quantities can be any amount | Food, chemicals, paint |
| **Serial** | Each unit has its own unique serial number; quantity is always 1 per serial | Laptops, machines |

## 4. End-to-end process

```
Opening balance ─┐
Goods receipt ───┼─► STOCK LEDGER ─► Stock on hand ─► Low-stock / expiry alert / valuation
Goods issue ─────┤   (lot/serial on   │
Transfer ────────┤    every line)     └─► Traceability (lot/serial history)
Adjustment ◄── Stock count (variance)
```

1. **Set up:** create warehouses and locations once; set each item's tracking type.
2. **Load opening balances:** one-time per item/location (with lot or serials where tracked), quantity and unit cost.
3. **Day to day:** warehouse staff post receipts, issues and transfers as documents. For a lot item they enter/select the lot; for a serial item they enter/select each serial.
4. **Control:** periodic stock count; variances post as an adjustment with a mandatory reason.
5. **Report:** stock on hand, history, valuation, low-stock, expiring lots, and lot/serial traceability.

## 5. Functional requirements

### Warehouses & locations
| ID | Requirement |
|---|---|
| IN-01 | A warehouse has a unique **Code**, **Name**, optional address, and Active flag (same pattern as other master data). |
| IN-02 | A warehouse has one or more **locations** (e.g. "A-01"), with a code unique *within* the warehouse. Every warehouse automatically gets a default location `MAIN`. |
| IN-03 | A warehouse or location that has ever had stock movements cannot be deleted, only deactivated. Inactive ones cannot receive new movements. |
| IN-04 | A warehouse or location can be deactivated only when its stock on hand is zero. |

### Items (extensions to Master Data)
| ID | Requirement |
|---|---|
| IN-05 | An item can be flagged **Stock-tracked**. Only stock-tracked items can be moved; services/non-stock items are rejected. |
| IN-06 | A stock-tracked item has an optional **Reorder level** (quantity, in the item's base UoM; counted across all lots and locations). |
| IN-07 | An item's base UoM **and its tracking type** cannot be changed after its first movement. |
| IN-30 | **[v0.2]** A stock-tracked item has a **tracking type**: None, Lot or Serial (default None). For Lot items an **Expiry tracked** flag says whether lots carry an expiry date. A Serial item's base UoM must be a "piece"-type unit (whole numbers only). |

### Lots **[v0.2]**
| ID | Requirement |
|---|---|
| IN-31 | A lot is identified by **item + lot number** (case-insensitive, max 40 chars, letters/digits/`-_./`). The same lot number may exist for different items. |
| IN-32 | A lot has an optional **manufacture date** and, for expiry-tracked items, a mandatory **expiry date** (must be after the manufacture date if both given). A lot's dates are fixed at its first receipt; later receipts into the same lot must carry the same dates or leave them blank. |
| IN-33 | Receipts into an existing lot number **add** to that lot; a new lot number creates the lot automatically. |
| IN-34 | Every line of a receipt, issue, transfer, adjustment, opening balance and count for a Lot item **must** name a lot. Lots are never mixed: stock on hand is kept per item × location × lot. |
| IN-35 | A lot has a status: **Available** or **Blocked** (e.g. quality hold). Blocked lots cannot be issued or transferred out; they still show in stock on hand and can be adjusted. Warehouse users can block/unblock with a mandatory note; the change is logged. |
| IN-36 | **Expired lots cannot be issued** (expiry date before the posting date). They can still be adjusted (write-off) or transferred to a quarantine location. |
| IN-37 | When issuing a Lot item the system **suggests lots in first-expiry-first-out order** (then oldest receipt first for lots without expiry); the user may change the choice. Available, non-expired lots only. |
| IN-38 | One issue/transfer line can be split across several lots; the document shows one line per lot. |

### Serial numbers **[v0.2]**
| ID | Requirement |
|---|---|
| IN-39 | A serial number is identified by **item + serial** (case-insensitive, max 60 chars). It always represents quantity **1**. |
| IN-40 | A receipt or opening balance for a Serial item needs one unique serial per unit: quantity must equal the number of serials entered (entered one by one, pasted as a list, or as a numeric range such as `SN1000–SN1010`). |
| IN-41 | A serial can be received only if it is **not currently in stock**. A serial that was previously issued out may be received again (e.g. a customer return); the history keeps all its movements. Receiving a serial that is already in stock is rejected, naming the serial. |
| IN-42 | An issue, transfer or adjustment-out for a Serial item must name the exact serials; each must currently be in stock at the stated location. |
| IN-43 | A serial's **current state** is always known: *In stock* (with warehouse/location) or *Issued out*. Serials can also be blocked (same rule as lot status, IN-35). |
| IN-44 | Cost: each serial carries the item's average cost at the moment it is issued (moving average per item, Q1); costs are not tracked per serial. |

### Stock movements (documents)
Every movement is a **document** with a number, date, type, optional reference and note, and one or more lines
(item, location, **lot/serial where tracked**, quantity, and unit cost where relevant). Documents are **Draft → Posted**; only posted documents
affect stock. A posted document can **not** be edited or deleted; it is corrected by a **reversal** document (IN-16).

| ID | Requirement |
|---|---|
| IN-08 | **Receipt:** increases stock at a location. Unit cost is mandatory (≥ 0). Updates the item's moving average cost. |
| IN-09 | **Issue:** decreases stock at a location at the current average cost. Cannot exceed stock on hand of that lot/serial (no negative stock). |
| IN-10 | **Transfer:** moves quantity (same lot/serials) between two different locations (same or different warehouse) at the current average cost; posted atomically as one out and one in. |
| IN-11 | **Adjustment:** corrects stock up or down; a **reason** is mandatory (Count variance, Damage, Loss, Found, Expired write-off, Other). Downward adjustments cannot exceed stock on hand. |
| IN-12 | **Opening balance:** allowed per item/location (and lot/serial) with quantity and unit cost, only while the item has no other movements. |
| IN-13 | Quantities must be greater than zero and are limited to 4 decimals; unit costs to 4 decimals. Serial items are whole numbers. |
| IN-14 | Document numbers are generated sequentially per type and year (e.g. `GR-2026-000001`), without gaps for posted documents. |
| IN-15 | Posting is all-or-nothing: if any line is invalid (e.g. insufficient stock, duplicate serial) nothing is posted and the user sees which line failed. |
| IN-16 | **Reversal:** a posted document can be reversed once, creating a new posted document that exactly undoes it (same lines, lots and serials, opposite effect, linked to the original). A reversal is refused if it would make stock negative, if a received serial has since left stock, or if a reversed receipt would leave a lot negative. |
| IN-17 | Posting date cannot be in the future and cannot be more than 30 days in the past (Q7). |

### Stock on hand, ledger, valuation, traceability
| ID | Requirement |
|---|---|
| IN-18 | **Stock on hand** screen: item × warehouse × location (× lot / serial) with quantity, average cost and value; filter by item, category, warehouse, tracking type; search by code/name/lot/serial. Lot items can be shown collapsed (per item) or expanded (per lot). |
| IN-19 | **Stock ledger** per item (filterable by lot or serial): every posted movement with date, document, in/out quantity, running balance and cost; it must always reconcile to stock on hand. |
| IN-20 | **Moving average cost** is recalculated per item on each receipt: `(existing value + receipt value) / (existing qty + receipt qty)`. Issues, transfers and downward adjustments do not change the average. Value = qty × average cost. |
| IN-21 | **Valuation** summary by warehouse and by item category. |
| IN-22 | **Low-stock view:** items whose total on-hand (all lots/locations; blocked and expired lots excluded from "usable" quantity and shown separately) is at or below their reorder level, with the shortfall. Also shown as a count on the Home page for users with Inventory.View. |
| IN-45 | **[v0.2] Traceability:** searching a lot or serial shows its details (item, dates, status, current location and quantity) and every document that touched it in date order – forward (where did it go) and backward (where did it come from). |
| IN-46 | **[v0.2] Expiry report:** lots with stock that are expired or expire within N days (default 30, user-adjustable), with quantity and location, sorted by expiry date. The count of expired lots with stock is shown on the Home page for users with Inventory.View. |

### Stock count
| ID | Requirement |
|---|---|
| IN-23 | A stock count is created for a warehouse (optionally a single location); the system snapshots current quantities (the "system qty") **per item/location/lot/serial**. |
| IN-24 | Counters enter the **counted qty** per line; variance = counted − system. Lines left blank are "not counted" and cause no adjustment. For Serial items counters mark each serial as *found* or *missing*; **[v0.2]** they may also add an unexpected lot or serial that was found. |
| IN-25 | Completing the count posts **one adjustment** document for all non-zero variances with reason *Count variance*. If movements were posted after the snapshot, the variance is applied to the current quantity and the user is warned. |
| IN-26 | A count can be cancelled while Draft/In progress, with no stock effect. |

### Security & audit
| ID | Requirement |
|---|---|
| IN-27 | Unit cost and valuation are sensitive. Users without the new `Inventory.ViewCost` permission see quantities but no costs anywhere (lists, documents, ledger, valuation, exports). Seeded roles: Finance, Warehouse, Administrator get it. |
| IN-28 | All documents and ledger entries record who and when (existing audit fields). Posted data is never physically deleted. Lot status changes are logged with user, time and note. |
| IN-29 | All pages and actions are permission-checked on the server, not just hidden in the menu. |

## 6. Business rules summary
1. Stock can **never go negative** – per item, location, lot and serial.
2. Posted documents are **immutable**; mistakes are fixed by reversal or adjustment.
3. Every quantity change has a **document** behind it; the ledger always equals stock on hand.
4. Cost is **moving average per item**; only receipts change it.
5. **[v0.2]** Lot items always carry a lot; Serial items always carry unique serials; stock of different lots is never mixed.
6. **[v0.2]** Expired or Blocked stock cannot be issued.
7. Master data (items, UoM) used by movements follows the existing deactivate/soft-delete rules.

## 7. Acceptance criteria (the tester will verify these)

| AC | Scenario |
|---|---|
| AC-1 | Create warehouse `WH1`: it gets default location `MAIN`; a duplicate code is rejected. |
| AC-2 | Receive 10 × item A (no tracking) at cost 5.00: on hand 10, avg 5.00, value 50.00. Receive 10 more at 7.00: on hand 20, avg 6.00, value 120.00. |
| AC-3 | Issue 5: on hand 15, avg stays 6.00, value 90.00. Issue 20: rejected with a clear message, nothing posted. |
| AC-4 | Transfer 5 from `WH1/MAIN` to `WH2/MAIN`: source −5, destination +5 at avg cost; total unchanged. |
| AC-5 | A multi-line document where line 2 fails posts nothing, including line 1. |
| AC-6 | Adjustment without a reason is rejected; a downward adjustment beyond on hand is rejected. |
| AC-7 | A posted document cannot be edited or deleted; reversing restores quantities; reversing twice is refused; a reversal that would cause negative stock is refused. |
| AC-8 | A non-stock item cannot be received or issued. An item's base UoM and tracking type cannot change after its first movement. |
| AC-9 | A future-dated or >30-day-old posting date is rejected. |
| AC-10 | The stock ledger running balance for an item equals stock on hand after a mixed sequence of movements. |
| AC-11 | Stock count with variances (+2, −1, blank): completing posts one adjustment with only the two variances; a cancelled count changes nothing. |
| AC-12 | An item at/below its reorder level appears in the low-stock view and the Home count; after a receipt above the level it disappears. |
| AC-13 | A `Viewer` can see stock but not create documents (403 on POST, no buttons); `Warehouse` can; users without any Inventory permission get Access Denied and no menu entry. |
| AC-14 | Deactivating a location with stock is refused; a deactivated location rejects new movements; a warehouse with history cannot be deleted. |
| AC-15 | Concurrency: two users issuing the last 10 units (of the same lot) at the same time – exactly one succeeds, stock never goes negative. |
| AC-16 | Document numbers are sequential per type/year with no duplicates under concurrent posting. |
| AC-17 | **[v0.2]** Lot item: receiving without a lot is rejected; receiving `L1` (exp 2027-06-30) 10 and `L2` (exp 2027-03-31) 5 shows two separate stock lines; a second receipt into `L1` adds to it; a conflicting expiry date for `L1` is rejected. |
| AC-18 | **[v0.2]** Issue of 8 for that item is suggested from `L2` first (earliest expiry): 5 from `L2` and 3 from `L1`, shown as two lines; the user can override the lots. |
| AC-19 | **[v0.2]** An expired lot and a Blocked lot cannot be issued or transferred out (clear message), but both can be adjusted down; unblocking makes it issuable again; the block/unblock note is logged. |
| AC-20 | **[v0.2]** Serial item: receiving 3 units with only 2 serials is rejected; receiving a serial already in stock is rejected naming it; a range `SN100–SN104` creates 5 serials; issuing a serial that is not in stock at that location is rejected. |
| AC-21 | **[v0.2]** A serial issued and then received again (return) is accepted; traceability for it shows receipt → issue → receipt in order and its current state "In stock". |
| AC-22 | **[v0.2]** Traceability search for a lot shows its receipt document, all issues/transfers/adjustments, and the current quantity by location; the sum of movements equals the current quantity. |
| AC-23 | **[v0.2]** The expiry report lists the expired lot and the lot expiring within 30 days, not a lot expiring later or with zero stock; changing N to 400 days includes the later lot. The Home count of expired lots matches. |
| AC-24 | **[v0.2]** Reversing a receipt of a lot is refused if part of it has already been issued; reversing a serial receipt is refused if the serial has left stock. |
| AC-25 | **[v0.2]** Stock count of a Serial item: marking one serial *missing* and adding one unexpected serial *found* posts a −1 and a +1 adjustment with reason Count variance. |
| AC-26 | **[v0.2]** A user without `Inventory.ViewCost` sees no cost, value or valuation on any screen or export; Finance sees them. |
| AC-27 | **[v0.2]** Concurrency: two users issuing the same serial at the same time – exactly one succeeds. |

## 7a. Non-functional
- Lists paginate (25/page) and stay responsive with 100k ledger rows, 10k items and 200k serials (indexed by item, lot, serial, location, date).
- All stock-changing operations run in one database transaction with concurrency protection.
- Serial lists can be pasted (one per line, comma-separated) and ranges are expanded on the server; at most 1,000 serials per document line group.
- UI follows `docs/ui/style-guide.md` (Tabler shell, same list/form patterns).
- CSV export of stock on hand, ledger and expiry report (see Q6).

## 8. Decisions

### Confirmed by owner
| # | Question | Decision |
|---|---|---|
| Q1 | Costing method | Moving average (per item) |
| Q2 | Negative stock | Not allowed |
| Q3 | Who sees costs | Finance, Warehouse, Administrator via new permission `Inventory.ViewCost` |
| Q4 | Locations | Warehouse → location (two levels) |
| Q5 | Posting workflow | Draft → Posted, no approval step |
| Q6 | CSV export | Yes (stock on hand, ledger, expiry report) |
| Q7 | Back-dating limit | 30 days |
| **Q8** | **Lot / serial tracking** | **Required in this release (None / Lot / Serial per item)** |

### Raised by Q8 – defaults confirmed by owner
| # | Question | Decision (default accepted) | Alternative not chosen |
|---|---|---|---|
| Q9 | Expired stock | Cannot be issued; can be written off or moved to a quarantine location | Allow issue with a warning |
| Q10 | Lot suggestion on issue | First-expiry-first-out, user can override | Force FEFO / pure user choice |
| Q11 | Lot/serial number uniqueness | Per item (same number may exist for different items) | Globally unique across items |
| Q12 | Same serial returning | A serial that left stock may be received again (returns) | A serial can only ever be received once |
| Q13 | Cost granularity | Per item (moving average), not per lot or serial | Per-lot cost (needs FIFO/specific identification – much bigger) |
| Q14 | Mixed tracking | An item can't change tracking type after its first movement | Allow conversion with an adjustment wizard (later) |

### Raised by UI design review – confirmed by owner (v1.1)
| # | Decision |
|---|---|
| Q15 | Receipt, Opening balance and Adjustment-up require `Inventory.ViewCost` to post (message: "You need cost permission to post receipts."). Adjustment-up cost defaults to the current average cost. |
| Q16 | Locations get a **Quarantine** flag (amends IN-02). An expired lot may be transferred only into a Quarantine location; a Blocked lot can never be transferred (amends IN-36 / AC-19). |
| Q17 | All other open questions in `02-ui-design.md` §16 (items 2–14) are accepted as the designer proposed/assumed. |

## 9. Delivery plan (document approved)
1. **UI designer** – `02-ui-design.md`: screens for warehouses, documents (with lot/serial entry), stock on hand, ledger, traceability, expiry report, counts, low-stock.
2. **Developer** – entities (including lots and serials), migration, posting service, controllers and views.
3. **Test engineer** – `03-test-report.md` covering AC-1…AC-27, including concurrency.
4. I review, commit and open the PR. Deploy note: this release **has a database migration** (`dotnet ef database update`).
