using System.Text.RegularExpressions;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Sales;

public class ShipLineInput
{
    public int SalesOrderLineId { get; set; }
    public decimal Quantity { get; set; }
    public int? LocationId { get; set; }
    public string? LotNumber { get; set; }
    public string? SerialsText { get; set; }
}

public class ShipInput
{
    public int SalesOrderId { get; set; }
    public DateOnly? ShipDate { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public List<ShipLineInput> Lines { get; set; } = [];
}

public class ReturnLineInput
{
    public int ShipmentLineId { get; set; }
    public decimal Quantity { get; set; }
    public int? LocationId { get; set; }
    public string? SerialsText { get; set; }
}

public class CustomerReturnInput
{
    public int ShipmentId { get; set; }
    public DateOnly? ReturnDate { get; set; }
    public CustomerReturnReason? Reason { get; set; }
    public string? Note { get; set; }
    public List<ReturnLineInput> Lines { get; set; } = [];
}

/// <summary>Shipments (with the linked stock issue), their reversal, and customer returns with credit notes.</summary>
public class ShippingService(ErpDbContext db, StockService stock, ReservationService reservations)
{
    private static DateOnly Today => StockService.Today;
    private static string F(decimal v) => SalesRules.F(v);
    private static decimal R2(decimal v) => SalesRules.R2(v);
    private static string? Trunc(string? s, int max) => SalesRules.Trunc(s, max);
    private static readonly Regex LineRe = new(@"^Line (\d+): (.*)$");
    private static readonly SalesOrderStatus[] Shippable = [SalesOrderStatus.Confirmed, SalesOrderStatus.PartiallyShipped];

    private async Task EventAsync(string type, int id, string ev, string? note = null)
    {
        db.DocumentEvents.Add(new DocumentEvent { DocType = type, DocumentId = id, Event = Trunc(ev, 80)!, Note = Trunc(note?.Trim(), 500) });
        await db.SaveChangesAsync();
    }

    private async Task<int?> DefaultLocationAsync(int warehouseId) =>
        await db.Locations.Where(l => l.WarehouseId == warehouseId && l.IsDefault && l.IsActive).Select(l => (int?)l.Id).FirstOrDefaultAsync();

    private static IEnumerable<string> Remap(IEnumerable<string> errors, List<int> map, string tail = "Nothing was posted.") =>
        errors.Select(e =>
        {
            var m = LineRe.Match(e);
            if (!m.Success) return e;
            var idx = int.Parse(m.Groups[1].Value) - 1;
            return $"Line {(idx >= 0 && idx < map.Count ? map[idx] : idx + 1)}: {m.Groups[2].Value.TrimEnd('.')}. {tail}";
        });

    private sealed record Plan(int N, SalesOrderLine Sol, decimal Qty, int LocationId, string? Lot, string? Serials);

    // ------------------------------------------------------------------ shipments

    public async Task<Res> PostShipmentAsync(ShipInput inp)
    {
        var fillIds = await db.SalesOrderLines.AsNoTracking().Where(l => l.SalesOrderId == inp.SalesOrderId && !l.IsDeleted).Select(l => l.ItemId).Distinct().ToListAsync();
        await reservations.FillAsync(fillIds);
        var so = await db.SalesOrders.Include(s => s.Customer).Include(s => s.Lines).ThenInclude(l => l.Item).FirstOrDefaultAsync(s => s.Id == inp.SalesOrderId);
        if (so is null) return Res.Fail("Sales order not found.");
        var errs = new List<string>();
        if (so.Status == SalesOrderStatus.OnCreditHold) errs.Add("This order is on credit hold. Release the hold before shipping.");
        else if (!Shippable.Contains(so.Status)) errs.Add("Only confirmed orders can be shipped.");
        if (so.Customer!.IsOnCreditHold) errs.Add("Customer is marked Credit hold. Goods cannot be shipped.");
        var date = inp.ShipDate ?? Today;
        if (inp.ShipDate is null) errs.Add("Enter the ship date.");
        else if (date > Today) errs.Add("Ship date cannot be in the future.");
        else if (date < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Ship date cannot be more than 30 days in the past.");
        else if (date < so.OrderDate) errs.Add("Ship date cannot be before the order date.");
        if (errs.Count > 0) return Res.Fail(errs);

        var defLoc = await DefaultLocationAsync(so.WarehouseId);
        var plans = new List<Plan>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            var sol = so.Lines.FirstOrDefault(x => x.Id == l.SalesOrderLineId && !x.IsDeleted);
            if (sol is null) { errs.Add($"Line {n}: This line does not belong to sales order {so.Number}."); continue; }
            var serial = sol.Item!.TrackingType == TrackingType.Serial;
            var qty = l.Quantity;
            List<string> sers = [];
            if (serial && !string.IsNullOrWhiteSpace(l.SerialsText))
            {
                var (parsed, perr) = SerialParser.Parse(l.SerialsText);
                if (perr is not null) { errs.Add($"Line {n}: {perr}"); continue; }
                sers = parsed;
                if (qty > 0 && qty != sers.Count) { errs.Add($"Line {n}: {sers.Count} serial numbers entered for quantity {F(qty)}."); continue; }
                qty = sers.Count;
            }
            if (qty == 0) continue;
            if (qty < 0) { errs.Add($"Line {n}: Quantity must be greater than zero."); continue; }
            if (decimal.Round(qty, 4) != qty) { errs.Add($"Line {n}: Quantity allows at most 4 decimals."); continue; }
            if (serial && string.IsNullOrWhiteSpace(l.SerialsText)) { errs.Add($"Line {n}: Enter the serial numbers to ship."); continue; }
            var loc = l.LocationId ?? defLoc;
            if (loc is null || !await db.Locations.AnyAsync(x => x.Id == loc && x.WarehouseId == so.WarehouseId)) { errs.Add($"Line {n}: Select a location in the order's warehouse."); continue; }
            plans.Add(new Plan(n, sol, qty, loc.Value, string.IsNullOrWhiteSpace(l.LotNumber) ? null : l.LotNumber.Trim(), serial ? string.Join('\n', sers) : null));
        }
        if (plans.Count == 0 && errs.Count == 0) errs.Add("Enter a quantity to ship on at least one line.");
        foreach (var g in plans.GroupBy(p => p.Sol.Id))
        {
            var sol = g.First().Sol; var tot = g.Sum(x => x.Qty);
            if (tot > sol.Outstanding) errs.Add($"Line {g.First().N}: shipping {F(tot)} exceeds the outstanding {F(sol.Outstanding)} (no over-shipment is allowed).");
            else if (tot > sol.ReservedQuantity) errs.Add($"Line {g.First().N}: only {F(sol.ReservedQuantity)} is reserved for this line. Ship at most the reserved quantity; the rest stays on backorder.");
        }
        if (errs.Count > 0) return Res.Fail(errs);

        // FEFO auto-split for lot-tracked items without an explicit lot.
        var expanded = new List<Plan>();
        foreach (var p in plans)
        {
            if (p.Sol.Item!.TrackingType == TrackingType.Lot && p.Lot is null)
            {
                var (allocs, shortfall) = await stock.SuggestLotsAsync(p.Sol.ItemId, p.LocationId, p.Qty, date);
                if (shortfall > 0) { errs.Add($"Line {p.N}: not enough usable stock in this location ({F(p.Qty - shortfall)} available, expired or blocked lots are excluded)."); continue; }
                foreach (var a in allocs) expanded.Add(p with { Qty = a.Quantity, Lot = a.LotNumber });
            }
            else expanded.Add(p);
        }
        if (errs.Count > 0) return Res.Fail(errs);

        var doc = new StockDocument
        {
            Type = StockDocumentType.Issue, WarehouseId = so.WarehouseId, PostingDate = date,
            Reference = Trunc($"{so.Number} {inp.Reference}".Trim(), 50), Note = Trunc(inp.Note?.Trim(), 500),
        };
        var k = 0;
        foreach (var p in expanded)
            doc.Lines.Add(new StockDocumentLine { LineNo = ++k, ItemId = p.Sol.ItemId, LocationId = p.LocationId, LotNumber = p.Lot, SerialsText = p.Serials, Quantity = p.Qty, IsIncrease = false });
        db.StockDocuments.Add(doc);

        Shipment? shp = null;
        var conflict = false;
        var soId = so.Id; var custId = so.CustomerId; var whId = so.WarehouseId;
        var snap = expanded.Select(p => (p.N, SolId: p.Sol.Id, p.Qty, p.LocationId, p.Lot, p.Serials)).ToList();
        var result = await stock.PostAsync(doc, async () =>
        {
            await reservations.RefreshAsync();
            var fresh = await db.SalesOrders.Include(s => s.Lines).FirstAsync(s => s.Id == soId);
            await db.Entry(fresh).ReloadAsync();
            if (!Shippable.Contains(fresh.Status)) { conflict = true; throw new DbUpdateException("SO changed"); }
            var costs = db.ChangeTracker.Entries<StockLedgerEntry>().Where(e => e.Entity.Document == doc).Select(e => e.Entity).ToList();
            shp = new Shipment { SalesOrderId = soId, CustomerId = custId, WarehouseId = whId, ShipDate = date, Status = ShipmentStatus.Posted, Reference = Trunc(inp.Reference?.Trim(), 60), Note = inp.Note?.Trim(), StockDocument = doc };
            shp.Number = await stock.NextNumberAsync("SHP");
            var sl = doc.Lines.OrderBy(l => l.LineNo).ToList();
            var no = 0;
            foreach (var g in snap.GroupBy(s => s.SolId))
            {
                var ol = fresh.Lines.First(x => x.Id == g.Key);
                var tot = g.Sum(s => s.Qty);
                if (tot > ol.Outstanding || tot > ol.ReservedQuantity) { conflict = true; throw new DbUpdateException("qty"); }
                ol.ShippedQuantity += tot; ol.ReservedQuantity -= tot;
            }
            for (var i = 0; i < snap.Count; i++)
            {
                var s = snap[i]; var ol = fresh.Lines.First(x => x.Id == s.SolId);
                var es = costs.Where(e => e.ItemId == ol.ItemId).ToList();
                var cost = es.Sum(e => Math.Abs(e.Quantity)) is var q and > 0 ? es.Sum(e => Math.Abs(e.Quantity) * e.UnitCost) / q : 0m;
                shp.Lines.Add(new ShipmentLine
                {
                    LineNo = ++no, SalesOrderLineId = ol.Id, ItemId = ol.ItemId, LocationId = sl[i].LocationId, LotNumber = sl[i].LotNumber, SerialsText = sl[i].SerialsText,
                    Quantity = s.Qty, UnitPrice = ol.NetUnitPrice, TaxRate = ol.TaxRate, UnitCost = Math.Round(cost, 4),
                });
            }
            SalesRules.Refresh(fresh);
            db.Shipments.Add(shp);
        }, honourReservations: false);
        if (!result.Success)
        {
            if (conflict || result.Errors is [StockService.ConcurrencyMessage])
                return Res.Fail("Another user shipped or changed this order at the same time. Nothing was posted. Review the outstanding quantities and try again.");
            return Res.Fail(Remap(result.Errors, expanded.Select(p => p.N).ToList()));
        }
        await EventAsync("SHP", shp!.Id, "Posted", $"Stock issue {result.Document?.Number}");
        await EventAsync("SO", soId, $"Shipped {shp.Number}");
        return Res.Success(shp.Id, shp.Number);
    }

    public async Task<Res> ReverseShipmentAsync(int id, string? reason)
    {
        var shp = await db.Shipments.Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == id);
        if (shp is null) return Res.Fail("Shipment not found.");
        if (shp.Status == ShipmentStatus.Reversed) return Res.Fail("This shipment has already been reversed.");
        if (SalesService.ReasonError(reason) is { } re) return Res.Fail(re);
        if (shp.Lines.Any(l => l.InvoicedQuantity > 0))
        {
            var lineIds = shp.Lines.Select(l => l.Id).ToList();
            var inv = await db.CustomerInvoiceLines.Where(l => l.ShipmentLineId != null && lineIds.Contains(l.ShipmentLineId.Value) && l.CustomerInvoice!.Status != CustomerInvoiceStatus.Cancelled)
                .Select(l => l.CustomerInvoice!.Number).FirstOrDefaultAsync();
            return Res.Fail($"Cannot reverse: this shipment has already been invoiced ({(string.IsNullOrEmpty(inv) ? "draft invoice" : inv)}).");
        }
        if (shp.Lines.Any(l => l.ReturnedQuantity > 0)) return Res.Fail("Cannot reverse: goods from this shipment have already been returned.");
        if (shp.StockDocumentId is null) return Res.Fail("Cannot reverse: no stock document is linked to this shipment.");
        var soStatus = await db.SalesOrders.Where(s => s.Id == shp.SalesOrderId).Select(s => s.Status).FirstAsync();
        if (soStatus is SalesOrderStatus.Cancelled or SalesOrderStatus.Closed) return Res.Fail("Cannot reverse: the sales order is closed.");

        var shpId = shp.Id; var soId = shp.SalesOrderId;
        var res = await stock.ReverseAsync(shp.StockDocumentId.Value, reason, async rev =>
        {
            await reservations.RefreshAsync();
            var s = await db.Shipments.Include(x => x.Lines).FirstAsync(x => x.Id == shpId);
            await db.Entry(s).ReloadAsync();
            if (s.Status == ShipmentStatus.Reversed) throw new DbUpdateException("already reversed");
            var so = await db.SalesOrders.Include(x => x.Lines).FirstAsync(x => x.Id == soId);
            await db.Entry(so).ReloadAsync();
            foreach (var l in s.Lines)
            {
                if (l.InvoicedQuantity > 0 || l.ReturnedQuantity > 0) throw new DbUpdateException("changed");
                var ol = so.Lines.First(x => x.Id == l.SalesOrderLineId);
                ol.ShippedQuantity -= l.Quantity; ol.ReservedQuantity += l.Quantity;
            }
            SalesRules.Refresh(so);
            s.Status = ShipmentStatus.Reversed; s.ReversalStockDocument = rev; s.ReversalReason = reason!.Trim();
        });
        if (!res.Success)
            return Res.Fail(res.Errors.Select(e => e == StockService.ConcurrencyMessage ? "Another user changed this shipment or order at the same time. Nothing was reversed. Reload and try again." : e));
        await EventAsync("SHP", shpId, "Reversed", reason);
        await EventAsync("SO", soId, $"Shipment {shp.Number} reversed", reason);
        return Res.Success(shpId, shp.Number);
    }

    // ------------------------------------------------------------------ customer returns

    public async Task<Res> PostReturnAsync(CustomerReturnInput inp)
    {
        var shp = await db.Shipments.Include(s => s.Lines).ThenInclude(l => l.Item).FirstOrDefaultAsync(s => s.Id == inp.ShipmentId);
        if (shp is null) return Res.Fail("Select a shipment.");
        if (shp.Status != ShipmentStatus.Posted) return Res.Fail("A reversed shipment cannot be returned.");
        var errs = new List<string>();
        var date = inp.ReturnDate ?? Today;
        if (inp.ReturnDate is null) errs.Add("Enter the return date.");
        else if (date > Today) errs.Add("Return date cannot be in the future.");
        else if (date < shp.ShipDate) errs.Add("Return date cannot be before the shipment date.");
        else if (date < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Return date cannot be more than 30 days in the past.");
        if (inp.Reason is null) errs.Add("Select a reason.");
        else if (inp.Reason == CustomerReturnReason.Other && string.IsNullOrWhiteSpace(inp.Note)) errs.Add("Describe the reason in the note.");

        var defLoc = await DefaultLocationAsync(shp.WarehouseId);
        var active = new List<(ReturnLineInput L, int N, ShipmentLine S, decimal Qty, int Loc)>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            var s = shp.Lines.FirstOrDefault(x => x.Id == l.ShipmentLineId);
            if (s is null) { errs.Add($"Line {n}: This line does not belong to shipment {shp.Number}."); continue; }
            var qty = l.Quantity;
            if (s.Item!.TrackingType == TrackingType.Serial && !string.IsNullOrWhiteSpace(l.SerialsText))
            {
                var (ser, perr) = SerialParser.Parse(l.SerialsText);
                if (perr is not null) { errs.Add($"Line {n}: {perr}"); continue; }
                var shipped = SerialParser.Parse(s.SerialsText ?? "").Item1.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (ser.Any(x => !shipped.Contains(x))) { errs.Add($"Line {n}: a serial number was not shipped on this line."); continue; }
                qty = ser.Count;
            }
            if (qty == 0) continue;
            if (qty < 0) { errs.Add($"Line {n}: Quantity must be greater than zero."); continue; }
            if (s.Item.TrackingType == TrackingType.Serial && string.IsNullOrWhiteSpace(l.SerialsText)) { errs.Add($"Line {n}: Enter the serial numbers to return."); continue; }
            var remaining = s.Quantity - s.ReturnedQuantity;
            if (qty > remaining) { errs.Add($"Line {n}: Return quantity {F(qty)} exceeds the quantity shipped and not yet returned ({F(remaining)})."); continue; }
            var loc = l.LocationId ?? defLoc;
            if (loc is null || !await db.Locations.AnyAsync(x => x.Id == loc && x.WarehouseId == shp.WarehouseId)) { errs.Add($"Line {n}: Select a location in the shipment's warehouse."); continue; }
            active.Add((l, n, s, qty, loc.Value));
        }
        if (active.Count == 0 && errs.Count == 0) errs.Add("Enter a return quantity on at least one line.");
        if (errs.Count > 0) return Res.Fail(errs);

        var doc = new StockDocument
        {
            Type = StockDocumentType.Receipt, WarehouseId = shp.WarehouseId, PostingDate = date, Reference = Trunc(shp.Number, 50),
            Note = Trunc($"Customer return ({inp.Reason}) {inp.Note?.Trim()}".Trim(), 500),
        };
        var k = 0;
        foreach (var a in active)
        {
            var lot = a.S.LotNumber is null ? null : await db.Lots.AsNoTracking().FirstOrDefaultAsync(x => x.ItemId == a.S.ItemId && x.LotNumber == a.S.LotNumber);
            doc.Lines.Add(new StockDocumentLine
            {
                LineNo = ++k, ItemId = a.S.ItemId, LocationId = a.Loc, LotNumber = a.S.LotNumber, ExpiryDate = lot?.ExpiryDate, ManufactureDate = lot?.ManufactureDate,
                SerialsText = a.S.Item!.TrackingType == TrackingType.Serial ? a.L.SerialsText : null, Quantity = a.Qty, UnitCost = a.S.UnitCost, IsIncrease = true,
            });
        }
        db.StockDocuments.Add(doc);

        CustomerReturn? ret = null;
        CreditNote? cn = null;
        var conflict = false;
        var shpId = shp.Id; var custId = shp.CustomerId; var whId = shp.WarehouseId;
        var snap = active.Select(a => (a.S.Id, a.Qty, a.Loc, a.L.SerialsText, a.N)).ToList();
        var reason = inp.Reason!.Value;
        var res = await stock.PostAsync(doc, async () =>
        {
            await reservations.RefreshAsync();
            foreach (var e in db.ChangeTracker.Entries<ShipmentLine>().Where(e => e.State == EntityState.Unchanged).ToList()) await e.ReloadAsync();
            var s2 = await db.Shipments.Include(s => s.Lines).FirstAsync(s => s.Id == shpId);
            var sols = await db.SalesOrderLines.Where(x => s2.Lines.Select(l => l.SalesOrderLineId).Contains(x.Id)).ToListAsync();
            foreach (var p in sols) await db.Entry(p).ReloadAsync();
            ret = new CustomerReturn { ShipmentId = shpId, CustomerId = custId, WarehouseId = whId, ReturnDate = date, Reason = reason, Note = inp.Note?.Trim(), StockDocument = doc };
            decimal net = 0, tax = 0;
            var no = 0;
            foreach (var s in snap)
            {
                var sl = s2.Lines.First(x => x.Id == s.Id);
                if (s.Qty > sl.Quantity - sl.ReturnedQuantity) { conflict = true; throw new DbUpdateException("returned"); }
                var uninvoiced = Math.Max(0, sl.Quantity - sl.ReturnedQuantity - sl.InvoicedQuantity);
                var creditQty = Math.Max(0, s.Qty - uninvoiced);
                var ln = R2(creditQty * sl.UnitPrice);
                net += ln; tax += R2(ln * sl.TaxRate / 100m);
                sl.ReturnedQuantity += s.Qty;
                sols.First(p => p.Id == sl.SalesOrderLineId).ReturnedQuantity += s.Qty;
                ret.Lines.Add(new CustomerReturnLine { LineNo = ++no, ShipmentLineId = sl.Id, ItemId = sl.ItemId, LocationId = s.Loc, LotNumber = sl.LotNumber, SerialsText = s.SerialsText, Quantity = s.Qty, UnitPrice = sl.UnitPrice, TaxRate = sl.TaxRate });
            }
            if (net + tax > 0)
            {
                cn = new CreditNote { CustomerId = custId, Date = date, Net = net, Tax = tax, Total = net + tax, Note = Trunc($"Return of {s2.Number}", 250) };
                cn.Number = await stock.NextNumberAsync("CN");
                ret.CreditNote = cn;
            }
            ret.Number = await stock.NextNumberAsync("RMA");
            var so = await db.SalesOrders.Include(x => x.Lines).FirstAsync(x => x.Id == s2.SalesOrderId);
            SalesRules.Refresh(so);
            db.CustomerReturns.Add(ret);
        });
        if (!res.Success)
        {
            if (conflict || res.Errors is [StockService.ConcurrencyMessage])
                return Res.Fail("Another user returned goods against this shipment at the same time. Nothing was posted. Review the quantities and try again.");
            return Res.Fail(Remap(res.Errors, active.Select(a => a.N).ToList()));
        }
        await EventAsync("RMA", ret!.Id, "Posted", cn is null ? "No credit note (goods were not yet invoiced)" : $"Credit note {cn.Number}");
        await EventAsync("SHP", shpId, $"Goods returned {ret.Number}");
        if (cn is not null) await EventAsync("CN", cn.Id, "Created", $"From return {ret.Number}");
        return Res.Success(ret.Id, ret.Number);
    }
}
