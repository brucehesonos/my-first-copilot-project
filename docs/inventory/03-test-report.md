# Inventory - Test Report

Suite: `tests\Erp.Tests` (xUnit). The fixture launches the built `Erp.Web.dll` on `http://localhost:5200` in Development against a throwaway database `ErpDb_Test` (migrations, dropped at the end). The real `ErpDb` is never touched. Run with `dotnet test tests\Erp.Tests`.

Inventory tests: `InventoryAcTests.cs` (53 tests, written independently by the test engineer against requirements v1.1, AC-1..AC-27 plus Q15/Q16) and the developer's `InventoryTests.cs` (10 tests, unchanged). Tests use unique codes so they are independent of each other, and they assert on UI responses, CSV output and database state. `src\` was not modified.

**Result (last full run, `dotnet test tests\Erp.Tests`): 108 tests, 99 PASS, 9 FAIL.**
- `InventoryAcTests`: 53 tests, 47 PASS, **6 FAIL - all real defects** (reproduced in every run).
- `InventoryTests` (developer): 10 / 10 PASS. `AcceptanceTests` (identity): 20 / 20 PASS.
- `ExtraTests` (identity): 22 PASS, 3 FAIL - environmental (SQL Server timeouts / HTTP 500 during DB warm-up; the same tests passed in the previous full run). See "Flaky / environmental notes".

## Per-AC results

| AC / Requirement | Test(s) | Result |
|---|---|---|
| AC-1 warehouse gets MAIN, duplicate code (case-insens.) rejected | AC01_Warehouse_gets_MAIN..., IN02_Location_code_unique... | PASS |
| AC-2 moving average, value | AC02_AC03_Moving_average_value_and_insufficient_stock | PASS |
| AC-3 issue more than on hand refused, nothing posted | AC02_AC03_... | PASS |
| AC-4 transfer keeps total and cost | AC04_Transfer_between_warehouses... | PASS |
| AC-5 failing 2nd line posts nothing, names the line | AC05_Failing_second_line... | PASS |
| AC-6 adjustment needs reason; down cannot exceed stock | AC06_Adjustment_needs_reason... | PASS |
| AC-7 posted document immutable; reverse once; negative-stock reversal refused | AC07_Posted_document_immutable..., IN16_* (3) | PASS |
| AC-8 non-stock item cannot move; UoM/tracking locked after first movement | AC08_Non_stock_item..., IN30_Serial_item_needs_whole_number_uom | PASS |
| AC-9 posting date window (back-dating limit, no future) | AC09_Posting_date_window | PASS |
| AC-10 ledger running balance reconciles with stock on hand | AC10_*, Zzz_Invariants_* | PASS |
| AC-11 count: one adjustment for variances; cancel changes nothing | AC11_Count_variances_post_one_adjustment... | PASS |
| AC-12 low stock view + Home count; disappears after receipt | AC12_Low_stock_view_and_home_count, IN22_* | PASS |
| AC-13 permissions: Viewer read-only, no-permission user denied, no menu entry | AC13_Viewer_..., AC13_User_without_inventory_permission... | PASS |
| AC-14 deactivate/delete rules for warehouses and locations | AC14_Deactivation_deletion_and_inactive_locations | PASS |
| AC-15 two users issue last 10 units of a lot - exactly one succeeds | AC15_Two_users..., AC15b_Concurrent_plain_issues_never_overdraw | PASS |
| AC-16 document numbers sequential, no gaps/duplicates under concurrency | AC16_Document_numbers... | PASS |
| AC-17 lot receipts, merge by lot number, expiry conflicts | AC17_Lot_item_receipts_lots_and_expiry_conflicts | PASS |
| AC-18 FEFO suggestion splits across lots, overridable; skips blocked/expired | AC18_FEFO..., AC18b_Suggestion_skips... | PASS |
| AC-19 expired/blocked lots cannot be issued/transferred; adjust-down allowed; unblock works (Q16 quarantine) | AC19_Expired_and_blocked_lots... | PASS |
| AC-20 serial receipt rules, range (hyphen and en dash), issue location check | AC20_Serial_receipt_rules..., AC20b_Serial_range_with_en_dash... | PASS |
| AC-21 serial return accepted; traceability history in order | AC21_Serial_return_is_accepted... | PASS |
| AC-22 lot traceability lists all documents and quantity by location | AC22_Lot_traceability... | PASS |
| AC-23 expiry report and Home count | AC23_Expiry_report_and_home_count | PASS |
| AC-24 reversal refused when lot partly issued / serial left stock | AC24_Reversal_refused... | PASS |
| AC-25 serial count: missing -1, unexpected found +1 | AC25_Serial_count_missing_and_unexpected_found... | PASS |
| AC-26 cost hidden in UI and CSV without ViewCost; visible for Finance | AC26_Cost_hidden_everywhere... | PASS |
| AC-27 same serial issued simultaneously - exactly once | AC27_Same_serial_issued_concurrently_exactly_once | PASS |
| Q15 receipt / opening need ViewCost, message text; adjust-up cost defaults to current average | Q15_Posting_receipt_opening_and_adjustment_up_requires_ViewCost, Q15_Adjustment_up_without_cost_defaults... | PASS |
| **Q15 adjustment-up needs ViewCost** | Q15_Adjustment_up_is_refused_without_ViewCost | **FAIL (DEF-INV-02)** |
| Q16 quarantine locations | AC19_* | PASS |
| IN-12 opening balance once / only before other movements | IN12_Opening_balance_only_while_... | PASS |
| IN-13 quantity / cost validation | IN13_Quantity_and_cost_validation | PASS |
| IN-16 reversal restores lots/serials, restores previous average cost, linked docs | IN16_Reversal_... (2), IN16_Reversing_a_receipt_restores_previous_average_cost | PASS |
| **IN-18 stock-on-hand search by lot/serial** | IN18_Stock_on_hand_filters_search_by_lot_and_serial... | **FAIL (DEF-INV-03)** |
| **IN-18 category and tracking-type filters** | IN18_Stock_on_hand_has_category_and_tracking_filters | **FAIL (DEF-INV-03)** |
| IN-20 average unchanged by issue/transfer/down-adjust; 4 dp rounding | IN20_Average_unchanged... | PASS |
| **IN-21 valuation summary by warehouse and category** | IN21_Valuation_summary_by_warehouse_and_category | **FAIL (DEF-INV-04)** |
| IN-22 low stock shortfall, blocked/expired excluded from usable | IN22_Low_stock_shows_shortfall... | PASS |
| IN-24 negative counted quantity rejected; unexpected lot found posts upward adjustment | IN24_* (2) | PASS |
| IN-25 count variance applied to current quantity; warning shown | IN25_Count_applies_variance... | PASS |
| IN-28 audit: who/when, nothing physically deleted | IN28_Documents_and_ledger_record_who_and_when... | PASS |
| IN-31 lot number max 40 chars | IN31_Lot_number_longer_than_40_characters_is_rejected | **FAIL (DEF-INV-05)** |
| Draft documents do not affect stock; post / delete draft | Draft_documents_do_not_affect_stock... | PASS |
| Count sheet save (UI contract) | INV_D01_Count_sheet_save_with_only_quantity_fields_does_not_crash | **FAIL (DEF-INV-01)** |

## Defects

### DEF-INV-01 - Saving a stock count sheet crashes (HTTP 500) - HIGH (AC-11 / IN-24)
- Repro: create a count for a warehouse that contains only non-serial items, enter a counted quantity and press Save (POST `/StockCounts/Save/{id}` with `counted[lineId]=12` and no `result[...]` field, which is what the sheet posts when there are no serial lines). A count with only serial lines (only `result[...]`) fails the same way.
- Expected: 302 back to the sheet, "Count saved.", counted quantity stored.
- Actual: 500 `NullReferenceException` at `StockCountsController.Save` (lines ~113/119) because the `counted` / `result` dictionaries are null when absent from the form.
- Fix hint: default both parameters to empty dictionaries (`= null` then `?? []`). Other count tests (AC-11, AC-25, IN-25) post both dictionaries via a helper so they are not blocked by this.

### DEF-INV-02 - Adjustment-up is not blocked without ViewCost - HIGH (Q15)
- Repro: log in as a user with `Inventory.View` + `Inventory.Manage` but no `Inventory.ViewCost`; post an Adjustment with an increase line (e.g. reason Found, +2).
- Expected: refused with "You need cost permission to post receipts." and nothing posted (Q15: Receipt, Opening balance **and Adjustment-up** need ViewCost).
- Actual: the adjustment posts (302); stock increases.
- Cause: controller check covers only Receipt/Opening types.

### DEF-INV-03 - Stock-on-hand search/filters incomplete - MEDIUM (IN-18)
- Expected: search matches item code/name **and lot / serial number**; category and tracking-type filters are available.
- Actual: search covers only item code/name (searching a lot number returns nothing); there is no category filter or tracking-type filter. (Already listed as a deviation in dev-notes.)

### DEF-INV-04 - Valuation tab lacks the by-category breakdown - LOW/MEDIUM (IN-21)
- Expected: valuation summary by warehouse and by item category.
- Actual: no category breakdown is shown.

### DEF-INV-05 - Lot number longer than 40 chars is silently truncated, not rejected - LOW (IN-31)
- Repro: post a receipt for a lot-tracked item with a 41-character lot number.
- Expected: validation error ("up to 40 characters"); nothing posted.
- Actual: 302 - `StockDocumentsController` trims the value to 40 characters (`Trim(f.LotNumber, 40)`) before the service regex check, so a different lot number than the user typed is stored.

### Not defects (checked)
- En-dash serial range (`SN100-SN104` with U+2013) is supported (AC20b passes).
- Reversing a receipt restores the previous average cost; opening balance allowed only once (both pass).
- Low-stock test treats an item as low when usable quantity (on hand minus blocked/expired) is at or below reorder level - consistent with IN-22 ("blocked and expired excluded from usable").

## Flaky / environmental notes
- The local SQL Server instance repeatedly became unresponsive for several minutes (pre-login handshake / execution timeouts, `CREATE DATABASE [ErpDb_Test]` taking > 60 s) at the start or end of test runs - often right after a previous run dropped `ErpDb_Test`. Four consecutive runs were entirely lost (every test, including identity tests, failed with "Test Collection Cleanup Failure" / "Server exited early"); after waiting until SQL answered several probes in a row the suite ran normally. Free RAM on the machine was low (~1.1 GB of 15 GB) and an AV service (cyserver) is running; the cause was not diagnosed and could not be fixed without admin rights.
- In the passing-environment runs, isolated tests still hit single timeouts that passed on rerun: AC-22 (HttpClient 60 s timeout), AC-26 and AC-02 (admin login timeout / 500 on `/Items/Create`) in one run, and `ExtraTests.ID16_Master_data_permission_matrix_per_role` (2x timeout, 1x 500) in the final run. None of these assertions reproduced on another run.
- A suite run takes about 1 minute when SQL is healthy (3.5 - 4.5 min with timeouts).
- Tests were run one at a time, never concurrently. Test output is not interleaved with the real `ErpDb`.

## Final counts
| Suite | Total | Pass | Fail |
|---|---|---|---|
| InventoryAcTests (new, independent) | 53 | 47 | 6 (defects DEF-INV-01..05) |
| InventoryTests (developer) | 10 | 10 | 0 |
| AcceptanceTests (identity) | 20 | 20 | 0 |
| ExtraTests (identity) | 25 | 22 | 3 (environmental) |
| **All** | **108** | **99** | **9** |
