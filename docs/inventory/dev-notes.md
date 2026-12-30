# Inventory – developer notes (deviations / deferred)

- Document line entry is a plain form: item is a normal select (no typeahead), no serial modal (serials typed as text: newline/comma/`A1-A9` ranges), "Suggest lots" is a submit button, all line fields always visible (not hidden per tracking type).
- Header warehouse is optional; a blank line location uses the warehouse's default MAIN location.
- Adjustment-up cost defaults to the item's average cost; stock-count completion posts at average cost without a ViewCost check.
- Reversal is built from the original ledger entries (same cost, opposite sign); in average-cost mode a Transfer reversal has no cost effect.
- A stock count's `SC-` number is assigned at creation; serial handling in counts is basic.
- Block/unblock is available from Traceability only.
- Item screens use the generic CRUD form with the new fields (no On-hand column/filters). Warehouse delete uses a confirm() dialog.
- Seeded Inventory.View for Purchasing, Sales, Viewer, Finance; Inventory.ViewCost for Finance, Warehouse, Administrator (migration syncs role claims for existing DBs).
- Opening-balance-only-once rule and whole-number quantity vs. UoM checks, plus some rare lot/serial edge-case messages, are only partially implemented.
- Existing test expectations (role permission lists, admin permission count) were updated for the new permissions.
