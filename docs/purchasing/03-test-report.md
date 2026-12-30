# Purchase-to-Pay - Test Report

Independent verification of the P2P module (uncommitted working tree) against `01-business-requirements.md` (AC-1..AC-25, business rules) and `02-ui-design.md`.
New tests: `tests/Erp.Tests/PurchasingAcTests.cs` (40 integration tests; same style as `InventoryAcTests`: launches the built Debug DLL on port 5200 against `ErpDb_Test`). No file under `src/` was changed; no defect was fixed.

**Result: 25 / 25 acceptance criteria PASS. 4 defects found by the extra probes (0 High, 2 Medium, 2 Low). Full suite: 157 tests, 153 passed, 4 failed (the 4 failing tests are the defect probes, kept failing on purpose), 0 skipped.**

## Test totals

| Suite | Tests | Passed | Failed |
|---|---|---|---|
| Existing (Inventory, master data, developer's 9 `PurchasingTests`) | 117 | 117 | 0 |
| New `PurchasingAcTests` (AC + probes) | 40 | 36 | 4 (DEF-PTP-01..04) |
| **Full suite, run alone** | **157** | **153** | **4** |

## AC-by-AC results

| AC | Test(s) | Result |
|---|---|---|
| AC-1 PO creation, total 130.00, sequence, inactive supplier/item | AC01 | PASS |
| AC-2 Approval limits, creator cannot approve | AC02 | PASS |
| AC-3 Lock, revise -> rev 2 pending, reject needs reason (incl. 251-char reason) | AC03 | PASS |
| AC-4 Partial then full receipt, stock, PO status | AC04 | PASS |
| AC-5 Over-receipt tolerance exactly 10 % | AC05 | PASS |
| AC-6 GRN delivery note / future / >30 days / no-PO / status | AC06 | PASS |
| AC-7 Atomicity: failed inventory receipt posts nothing | AC07 | PASS |
| AC-8 Lot + expiry and serial receipts (uniqueness) | AC08 | PASS |
| AC-9 Moving average 7.00 -> 6.00, with discount and rounding | AC09 | PASS |
| AC-10 GRN reversal refusals (invoiced, returned, stock issued, twice) and restoration | AC10 | PASS |
| AC-11 Supplier return, debit note, excess refused | AC11 | PASS |
| AC-12 Three-way match boundaries (qty, 0 %, 3 %, 5 %, 10 %) | AC12 | PASS |
| AC-13 Duplicate invoice number per supplier | AC13 | PASS |
| AC-14 Header total vs lines + tax, 0.05 tolerance | AC14 | PASS |
| AC-15 Release on-hold: permission, reason, variance recorded | AC15 | PASS |
| AC-16 Partial payment, overpayment, on-hold refused | AC16 | PASS |
| AC-17 Segregation of duties, 403 without Payables.Pay | AC17 | PASS |
| AC-18 Void reopens balance, no double void | AC18 | PASS |
| AC-19 Aging buckets and total reconcile with statement | AC19 | PASS |
| AC-20 Received-not-invoiced and Open POs reports | AC20 | PASS |
| AC-21 Close short needs reason, cancel refused after receipt | AC21 | PASS |
| AC-22 Viewer read-only, no-access denied, amounts hidden / shown (Inventory.ViewCost, approver) | AC22 | PASS |
| AC-23 Concurrency: last units received (a), payments (b), document numbers (c), invoicing same receipt qty (d) | AC23a-d | PASS |
| AC-24 Inactive supplier: new POs blocked; receive, invoice, pay continue | AC24 | PASS |
| AC-25 CSV exports honour filters and amount permissions | AC25 | PASS |

Additional business-rule tests (all PASS): debit-note application by payment and restoration by void; expense invoice approval limit, creator cannot approve, high-approver rule, reject-with-reason returns to draft, unpayable until approved, zero/negative refused; PO validation; status-transition bypass via crafted POSTs; invoice/payment IDOR across suppliers; payment validation (negative, date, reference); XSS encoding and note length; requisition flow; tax-code / expense-category / bank-detail permissions.

Notes: AC23b - when 4 payers race, the loser gets "Another payment changed these invoices. Nothing was posted." Safe (never overpaid, balance equals sum of successful payments); test accepts 1-2 successes and then retries. Not a defect.

## Defects

### DEF-PTP-01 - Generic Supplier edit lets a MasterData.Manage user overwrite bank account number - MEDIUM
- **Repro:** As a user with `MasterData.Manage` only (no Payables.Manage), POST `/Suppliers/Edit/{id}` with the normal fields plus `BankAccountNumber=99999999`. (`Probe_tax_codes_expense_categories_and_bank_details_admin_only`)
- **Expected:** Bank details change only through `/Suppliers/PaymentDetails` (gated by payables permission, validated, audited); generic edit ignores them (the field is also hidden from that user).
- **Actual:** `Suppliers.BankAccountNumber` becomes `99999999` (mass assignment / over-posting). A master-data user can redirect payments to another account, bypassing the permission and segregation intent.
- **Evidence:** test fails with `Expected: "12-34 56" Actual: "99999999"`.
- **Fix hint:** Bind a view model without bank fields (or `[BindNever]` on them / reload existing values before save).

### DEF-PTP-02 - A GRN line belonging to another PO is silently skipped - MEDIUM
- **Repro:** POST `/GoodsReceipts/Create` for PO A with lines `[PO A line, PO B line]` (`Probe_GRN_with_a_line_of_another_PO_is_not_silently_ignored`).
- **Expected:** Whole receipt rejected with a message (tampered/foreign line).
- **Actual:** The foreign line is dropped without error and the rest is posted (`pol is null -> continue`), so a receipt is created that differs from what the user submitted; the user believes goods for PO B were received.
- **Evidence:** failure message "foreign line was silently skipped while the rest was posted".

### DEF-PTP-03 - Revising a partly received PO can change the warehouse - LOW
- **Repro:** Receive 4 of 10 into warehouse W1, then POST `/PurchaseOrders/Revise/{id}` with `WarehouseId=W2` (`Probe_revise_cannot_change_received_line_economics_or_warehouse`).
- **Expected:** Refused like supplier/price/quantity-below-received changes (all of which are correctly refused).
- **Actual:** Accepted; PO now shows W2 although goods were received into W1 and receipts/reports can disagree with the PO.

### DEF-PTP-04 - Zero-value invoice ends as "Approved for payment" but can never be paid - LOW
- **Repro:** PO line price 0.00 (allowed), receive, enter supplier invoice of 0.00 (`Probe_zero_price_PO_invoice_cannot_get_stuck`).
- **Expected:** Reject zero-priced PO lines/invoices, or auto-settle a 0.00 invoice (payment total must be > 0, so it can't be paid).
- **Actual:** Invoice status `Approved (3)` forever; appears in the payable list and aging but no payment can settle it.

## Observations (not defects)
- Payment `Method` outside the enum and zero-amount allocation lines: probe passed (refused or not stored).
- Dev-notes deviations confirmed as documented: no separate reversal-GRN document, PO "PDF" is an HTML print view, aging as-of date affects bucketing only.

## Flaky / environmental
- Tests share `ErpDb_Test` and port 5200 and must run alone (one `dotnet test` at a time). Concurrency tests use real parallel requests; AC23b outcome of the second race (1 or 2 successes) varies by timing and is asserted as a range.
- Build warnings (nullability) in test code only.

## Untested areas
- Visual/UI layout, responsiveness and accessibility (keyboard, contrast); browser-side JS (line add/remove, last-price lookup display).
- PO "PDF" fidelity (HTML print only checked for permission/403), e-mail sending, attachments.
- Dashboard / sidebar counts and performance with large data volumes (>10k documents), paging beyond page 2.
- Multi-currency (out of scope per requirements), tax edge cases beyond 0 % / default tax codes.
- Authentication hardening (lockout, session expiry) - covered by earlier modules.
- Crash recovery between GRN and inventory posting beyond the transactional rollback case (AC-7).
