# Order-to-Cash - Test Report

Independent verification of the OTC module (uncommitted working tree) against `01-business-requirements.md` (AC-1..AC-27, business rules). New tests: `tests/Erp.Tests/SalesIndependentTests.cs` (73 integration tests, same style as the existing suites: built Debug DLL on port 5200 against `ErpDb_Test`). No file under `src/` was changed; no defect was fixed.

**Result: 26 / 27 acceptance criteria PASS, 1 FAIL (AC-16: a posted invoice can be cancelled). 5 defects (0 High, 3 Medium, 2 Low). Full suite run alone: 242 tests, 237 passed, 5 failed (the 5 failing tests are the defect probes, kept failing on purpose), 0 skipped.**

## Test totals

| Suite | Tests | Passed | Failed |
|---|---|---|---|
| Existing (Inventory, Purchasing, master data, developer's 12 `SalesAcTests`) | 169 | 169 | 0 |
| New `SalesIndependentTests` | 73 | 68 | 5 (DEF-OTC-01..05) |
| **Full suite, run alone** | **242** | **237** | **5** |

## AC-by-AC results

| AC | Test(s) | Result |
|---|---|---|
| AC-1 Total 180.00, sequence, inactive customer/item, validation | AC01 x2 | PASS |
| AC-2 List price, customer price, expired/future ignored | AC02 | PASS |
| AC-3 Discount limit/total thresholds, creator cannot approve, reject/recall | AC03 x3 | PASS |
| AC-4 Reserve 10 of 20, second order 10 reserved + 5 backordered, FIFO fill | AC04 x2 | PASS (see DEF-OTC-02, DEF-OTC-03) |
| AC-5 Credit limit boundary, open orders count, hold blocks shipping, release rules | AC05 x2 | PASS (see DEF-OTC-04) |
| AC-6 Overdue > 15 days boundary, manual hold flag | AC06 x3 | PASS |
| AC-7 Locked after confirm, revise re-checks credit, qty >= shipped | AC07 x2 | PASS |
| AC-8 Partial/complete shipment, COGS at average, reservation | AC08 | PASS |
| AC-9 Over-shipment / over-reserved refused, nothing posted | AC09 | PASS |
| AC-10 Ship date boundaries | AC10 | PASS |
| AC-11 Atomicity with the Inventory issue (lot and serial failures) | AC11 x2 | PASS |
| AC-12 FEFO, override, expired/blocked lots and serials | AC12 x3 | PASS |
| AC-13 Reversal restores stock/reservation; refused twice/invoiced/returned | AC13 x2 | PASS |
| AC-14 Return at original cost, credit note incl. tax, quarantine, foreign lines | AC14 x3 | PASS |
| AC-15 Invoice shipped qty only, consolidated, zero-total, over-invoicing | AC15 x3 | PASS |
| AC-16 Tolerance 0.05, per-line rounding, no edit of posted, Cancel only Drafts | AC16 x2 + Def | **FAIL** (DEF-OTC-01) |
| AC-17 Partial payment, over-allocation, unallocated remainder | AC17 x2 | PASS |
| AC-18 Collect permission, enterer cannot void, void reopens invoice, double void | AC18 x3 | PASS |
| AC-19 Credit note applied; balance and statement | AC19, CreditNote refund | PASS |
| AC-20 Aging buckets = open invoices - credits = statement | AC20 x2 | PASS |
| AC-21 Shipped-not-invoiced, open orders, backorders | AC21 x2 | PASS |
| AC-22 Cancel releases, refused after shipping, close short needs reason | AC22 x2 | PASS |
| AC-23 Cost/margin hidden without Sales.ViewCost (screens and CSV) | AC23 x2 | PASS |
| AC-24 Viewer read-only, no permission denied, anonymous redirected | AC24 x2 | PASS |
| AC-25 Concurrency: last units, shipments, numbers, receipts vs invoice, invoicing, ship vs reverse/cancel | AC25 x7 | PASS (see DEF-OTC-04) |
| AC-26 Deactivated customer: no new orders, existing flow continues | AC26 | PASS |
| AC-27 CSV exports respect filters and permissions | AC27 | PASS |

Extra coverage: quotation conversion, crafted-POST status-machine bypass, cross-order line injection, IDOR (404 not 500), over-posting of credit limit/credit hold via generic Customer edit/create (blocked), price maintenance permission, receivables permission matrix, refund rules, customer balances vs credit check.

## Defects (probes kept failing on purpose)

| ID | Sev | Summary |
|---|---|---|
| DEF-OTC-01 | Medium | A **posted** invoice (no payments/credits) can be cancelled; AC-16 allows Cancel only for Drafts. Repro: post invoice, POST `/CustomerInvoices/Cancel/{id}` with reason. Expected status stays Posted (1); actual 4 (Cancelled). Test `Def_posted_invoice_cannot_be_cancelled_only_drafts`. Already admitted in dev-notes; `CancelInvoiceAsync`. |
| DEF-OTC-02 | Medium | Reserved stock is not protected from a direct Inventory issue (breaks "Inventory, reservations and shipped quantity never disagree"). Repro: confirm SO reserving 5, `POST /Issues/Create` for 5 of the same item/warehouse succeeds; the shipment can then no longer be fulfilled. Test `Def_reserved_stock_is_protected_from_a_direct_inventory_issue`. |
| DEF-OTC-03 | Medium | Backorder reservation is only backfilled when someone opens the Backorders report (`FillAllAsync`) or an order is cancelled/closed short. Receiving goods, SO Details and Shipments/Create do not. Repro: no stock, confirm order of 5, receive 5, try to ship 5 -> "only 0 is reserved for this line". Test `Def_new_stock_receipt_backfills_backordered_reservations_without_opening_the_backorder_report`. |
| DEF-OTC-04 | Low | Credit-limit race: two simultaneous Submits for one customer can both confirm although together they exceed the limit (credit check runs before per-item locks). Stock over-reservation itself is safe (AC-25 passes). Test `Def_simultaneous_orders_can_both_pass_the_credit_limit`. |
| DEF-OTC-05 | Low | Quote conversion silently uses the first active warehouse instead of asking/using the quote's. Test `Def_converted_order_uses_the_warehouse_of_the_quote_or_asks_for_one` (known in dev-notes). |

## Observations (no defect raised)

- Dead code: `&& false` conditions in `SalesService` (~197, ~356); the revise-reason probe passes, so the reason is enforced in practice.
- Receipts and refunds have no reference requirement (AC-17 does not demand one); zero-amount allocation lines may be tolerated.
- The user who posted (but did not enter) a receipt may void it - consistent with AC-18.
- SalesHistory CSV for Sales.View-only users returns 200 with amounts stripped (by design).
- Margin does not net returns; SO list filters incomplete; RMA has no draft stage; stock-on-hand screen shows no Reserved/Available columns (per dev-notes).
- AC-14 wording "average cost unchanged" holds only when the average equals the original cost; otherwise the moving average moves (e.g. 7.857 -> 7.50 after returning 2 at 5.00). Behaviour is correct accounting; the AC wording is loose.
- Shipping for a customer with an overdue invoice is blocked ("on credit hold") even for orders confirmed earlier - consistent with AC-6.

## Flakiness investigation (developer's "failed once then passed")

`SalesAcTests` (12 tests, including the shipment, invoice/receipt/void, return and concurrent-orders tests) was run 8 times alone: **8/8 green** (10-14 s each). The full suite and the 73 new tests, which include heavy parallel-request races, were also stable after test fixes. No race in the product was reproduced: the concurrent shipment/invoice/receipt tests consistently end with exactly one winner and consistent quantities.
Most likely root cause: **test-environment interference, not a product race.** All test classes share one `ErpDb_Test` database and port 5200 (single `server` collection), and a second `dotnet test` (or the app still running from a prior run / a build replacing the DLL) started concurrently makes shared-DB state or the port collide, so tests fail once and pass on rerun. Concurrent runs must be avoided; this cannot be fully proven because the failures did not recur. The app's designed retry path (`ConcurrencyMsg` / `StockBusyException`) returns a friendly error, not corruption, when contention is hit.

## Untested areas

- No manual/visual UI pass; `02-ui-design.md` layout, wording, and menu details were not verified beyond menu presence/403 checks.
- Email/print/PDF output, browser-side behaviour, very large data volumes and performance.
- Multi-currency (not in scope), tax edge cases beyond the configured rates.
- The credit-limit race (DEF-OTC-04) is probabilistic; a single run may not always reproduce it.


**Addendum (developer):** DEF-OTC-01..05 resolved. No assertions changed; the two quotation-creation POSTs in SalesIndependentTests (lifecycle test and Def_05) now also send WarehouseId, since a delivery warehouse is now required (DEF-OTC-05). Full suite 242/242 passing.
