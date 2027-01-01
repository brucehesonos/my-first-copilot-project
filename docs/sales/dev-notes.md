# Order-to-Cash – developer notes

Implements `01-business-requirements.md` v1.1 and `02-ui-design.md`.

## What was built
- **Domain/EF**: `Erp.Domain\Sales\SalesEntities.cs`; one migration `AddOrderToCash`.
- **Services** (`Erp.Infrastructure\Sales`): `ReservationService` (on hand − reserved − blocked/expired, backorder, concurrency-safe), `SalesService` (quotes, SO, price defaulting, approval thresholds, credit check/hold/release, revise, close short, cancel), `ShippingService` (shipment creates the Inventory issue through `StockService` in one transaction – FEFO lots, serials, COGS at moving average, no tolerance, reversal; customer returns to quarantine + credit note), `ReceivablesService` (invoices from shipments/consolidated/service, credit notes apply/refund, receipts allocate/post/void), `SalesReports`, `SalesAlertService`.
- **Web**: Quotations, SalesOrders, CreditHolds, Shipments, CustomerReturns, CustomerInvoices, CreditNotes, CustomerReceipts, CustomerBalances, CustomerPrices, RevenueCategories, StockAvailability, and reports (OpenOrders, Backorders, ShippedNotInvoiced, ArAging, CustomerStatement, SalesHistory, MarginReport) with CSV export. SALES and RECEIVABLES sidebar groups with badges; Home dashboard counts.
- **Permissions**: added `Sales.Approve`, `Sales.ViewCost`, `Receivables.View/Manage/Collect`.
- **Security fixes carried over**: gated Customer fields are excluded from the generic edit (DEF-PTP-01); foreign lines are rejected (DEF-PTP-02); warehouse locks after a shipment (DEF-PTP-03).

## Configuration (`Sales:*`, defaults)
DiscountApprovalPct 10, ApprovalLimit 10000, HighApprovalLimit 50000, CreditReleaseLimit 10000, OverdueDaysForHold 15, InvoiceRoundingTolerance 0.05, HighApprovalRoles "Administrator,Finance".

## Migration / run notes
- Apply `AddOrderToCash` (`dotnet ef database update` or the app's startup migrate).
- `IdentitySeeder` does a one-time role-claim sync (marker `sales-v1`) for existing databases and adds a "Sales manager" role. Seeded changes: Purchasing, Warehouse, Viewer gain Sales.View; Finance gains Sales.Approve, Sales.ViewCost, Receivables.*; Administrator gets all (21 permissions).
- Creator cannot approve an order, release a credit hold, or void a receipt.

## Deviations / known gaps
- Reservation backfill for old orders is lazy (SO details, ship page, backorders, availability).
- Plain selects instead of typeahead; invoice PDF redirects to the print view.
- RMA has no draft stage: posted directly, and a credit note is created only for the invoiced part of the returned quantity.
- Invoices are not editable as drafts (cancel and recreate); INV number is assigned at Post; posted invoices with payments/credits cannot be cancelled.
- Margin report does not net out returns; returned goods do not reopen SO outstanding quantity; shipment reversal refused on Closed/Cancelled orders.
- `CreditLimit` is no longer on the generic Customer form; set through the Credit terms screen.
- Stock-on-hand screen has no Reserved/Available columns; use the StockAvailability view.
- Runtime view rendering is covered only by the integration tests listed below; no manual UI pass.

## Tests
`tests\Erp.Tests\SalesAcTests.cs` (12 tests): reservation/backorder, concurrent over-reservation, ship/COGS/reverse/over-ship, invoice→receipt→void segregation, zero-total service invoice, credit hold release, approval threshold, DEF-PTP-01/02/03, returns/credit note/refund, permission/cost gating. Two existing permission-count assertions adjusted (ID10 in ExtraTests, AC14 in AcceptanceTests). Full suite: 169 passed, 0 failed.

## Defect resolution
- **DEF-OTC-01:** `CancelInvoiceAsync` only cancels Drafts; the Cancel button shows only for Drafts. Posted invoices are corrected by credit note.
- **DEF-OTC-02:** `StockService.PostAsync`/`ReverseAsync` abort (with a clear message) when an Issue-removing document (issue, transfer, adjustment-down, receipt reversal) would leave usable stock below reserved. Shipments pass `honourReservations: false` since they consume the reservation.
- **DEF-OTC-03:** `PostAsync`/`ReverseAsync` call `ReservationService.FillCoreAsync` (order-date order) for the touched items inside the same transaction for any non-issue document (receipts, returns, transfers in, adjustments up, opening balance, reversals). Also refilled when a sales order is opened and when a shipment is created/posted. `StockService` resolves `ReservationService` lazily via `IServiceProvider` to avoid a DI cycle.
- **DEF-OTC-04:** `ConfirmAsync` takes the `erp-ar-{customer}` applock first (then item locks) and computes the credit position inside the transaction, so concurrent confirmations serialise per customer.
- **DEF-OTC-05:** `Quotation.WarehouseId` (required on save, selected on the form); conversion uses it, no more first-active-warehouse fallback. Quotations without one cannot be converted.
- **Migration:** `Quotations.WarehouseId` (column, index, FK) is included in `AddOrderToCash` (regenerated, id kept as 20270101040126); no new migration.
- Result: Release build 0 warnings/0 errors; full suite 242/242.
