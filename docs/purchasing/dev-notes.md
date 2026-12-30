# Purchase-to-Pay: developer notes

Implements `01-business-requirements.md` v1.1 and `02-ui-design.md` (open questions accepted as proposed).

## What was built
- **Domain** (`Erp.Domain\Purchasing\PurchasingEntities.cs`): TaxCode, ExpenseCategory, DocumentEvent, Requisition, PurchaseOrder, GoodsReceipt, SupplierReturn, DebitNote, SupplierInvoice, Payment (+ lines/allocations). Supplier gained payment term, default tax code, tax number and bank details.
- **Persistence**: one migration `20261230085559_AddPurchaseToPay` (also seeds default tax code `NONE`, 0%, default).
- **Services** (`Erp.Infrastructure\Purchasing`): `PurchasingService` (PR/PO/GRN/returns), `PayablesService` (invoices, 3-way match, hold/release, expense approval, payments, void), `PurchasingReports` (7 reports), `PurchasingAlertService` (badge/dashboard counts). `StockService.ReverseAsync` added so GRN reversal reuses the inventory posting engine.
- **Web**: controllers/views for Requisitions, PurchaseOrders (incl. print view), GoodsReceipts, SupplierReturns, DebitNotes, SupplierInvoices, ExpenseInvoices, Payments, TaxCodes, ExpenseCategories, Suppliers/PaymentDetails, and 7 report controllers (all with CSV export). Accordion sidebar has PURCHASING and PAYABLES groups with badges; Home dashboard counts added.
- **Permissions**: Purchasing.View/Manage/Approve, Payables.View/Manage/Pay. Seeding: Administrator = all; Purchasing = View/Manage/Approve; Finance = Purchasing.View/Approve + Payables.*; Warehouse, Sales, Viewer = Purchasing.View. Existing databases get the new claims once (marker claim `erp-seed/purchasing-v1`). Approve implies View, Pay implies Payables.View. GRN posting needs Inventory.Manage.
- **Rules**: creator/submitter cannot approve; PO total above `Purchasing:HighApprovalLimit` (default 10000) needs a role in `Purchasing:HighApprovalRoles` (default Administrator,Finance); 10% receipt tolerance; moving-average cost from PO net price; reversal blocked once invoiced/returned; ±0.05 total and ±5% price match tolerance; duplicate supplier invoice numbers rejected; payer cannot pay an invoice they entered; payment date not future and ≤30 days back.

## Deviations
- No separate reversal-GRN document (status flips to Reversed, stock reversed via StockService).
- Plain selects instead of typeahead; "Load received goods" on supplier invoice is a GET submit.
- Document events are saved just after the business transaction commits.
- AP-aging "as-of" date affects bucketing only.
- PO "PDF" is a print-friendly HTML page (`Pdf` redirects to `Print`).
- Sidebar/Home counts are computed per request (no 60 s cache).
- A rejected revised PO returns to Rejected.
- Supplier "Payment details" link shows in the Supplier list only for users who also have MasterData.Manage.

## Known gaps
- Tests cover key rules (permissions, approval, receiving/average cost/tolerance, reversal, match/hold/release/duplicates, payment SoD/allocation/void, page smoke, exports); not every AC-1..AC-25 edge case (lot/serial receipts, debit-note application, expense approval, aging-vs-statement reconciliation, CSV amount hiding) is automated.
- No real PDF engine, no email sending, no multi-currency.

## Run / migrate
- Dev auto-migrates and seeds on start. Elsewhere: `dotnet ef database update --project src\Erp.Infrastructure --startup-project src\Erp.Web`.
- Config keys: `Purchasing:HighApprovalLimit`, `Purchasing:HighApprovalRoles`.
- Tests: `dotnet test --nologo` (single run; shares `ErpDb_Test` and port 5200). Current: 117 passing (108 existing + 9 purchasing).

## Defect resolution (DEF-PTP-01..04)
- **DEF-PTP-01**: `MasterController` gained `ExtraProtectedProperties` (excluded from generic create/edit binding); `SuppliersController` excludes all `Bank*` fields, so existing values are preserved and bank details change only via `/Suppliers/PaymentDetails` (Payables.Manage, audited).
- **DEF-PTP-02**: `PostGrnAsync` now rejects a receipt containing a line not belonging to the PO ("Line n: This line does not belong to purchase order ..."); nothing is posted.
- **DEF-PTP-03**: `SavePoAsync` refuses a warehouse change once any line has received quantity.
- **DEF-PTP-04**: submitting a supplier invoice with a total <= 0 is rejected with a clear message (drafts can still be saved); zero-priced POs remain allowed.
- Full suite: 157/157 passing; Release build 0 warnings/0 errors. No tests were modified.
