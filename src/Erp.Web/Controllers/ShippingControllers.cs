using Erp.Domain.Inventory;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Domain.Security;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Infrastructure.Sales;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class ShipPage
{
    public required ShipInput Form { get; init; }
    public required SalesOrder So { get; init; }
    public List<SelectListItem> Locations { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public class ShipDetails
{
    public required Shipment Shp { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number)> Returns { get; init; } = [];
    public bool CanReverse { get; init; }
}

public class SelectSoModel
{
    public List<(int Id, string Number, string Customer, DateOnly? Requested, string Status)> Orders { get; init; } = [];
}

public class ReturnFormPage
{
    public required CustomerReturnInput Form { get; init; }
    public required Shipment Shp { get; init; }
    public List<SelectListItem> Locations { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public class ReturnViewPage
{
    public required CustomerReturn Ret { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public string? CreditNoteNumber { get; init; }
}

[HasPermission(Permissions.SalesView)]
public class ShipmentsController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ShippingService svc, SalesService sales, ReservationService reservations, StockService stock) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<Shipment> Filter(string? search, string? status, int? customerId)
    {
        var q = Db.Shipments.AsNoTracking().AsQueryable();
        if (Enum.TryParse<ShipmentStatus>(status, out var st)) q = q.Where(g => g.Status == st);
        if (customerId is int c) q = q.Where(g => g.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(g => g.Number.Contains(search) || g.SalesOrder!.Number.Contains(search));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? customerId, int page = 1)
    {
        var q = Filter(search, status, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(g => g.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(g => new { g.Id, g.Number, So = g.SalesOrder!.Number, Customer = g.Customer!.Name, g.ShipDate, g.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Shipments", FileName = "shipments", Headers = ["Shipment", "Order", "Customer", "Date", "Status"],
            Rows = list.Select(g => new object?[] { g.Number, g.So, g.Customer, g.ShipDate, g.Status.ToString() }).ToList(),
            RowLinks = list.Select(g => (string?)$"/Shipments/Details/{g.Id}").ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = data, ControllerName = ControllerName, PreTitle = "Sales", Search = search, Status = status, StatusNames = StatusNames<ShipmentStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.InventoryManage), CreateText = "Ship goods", CreateAction = "SelectSo", SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? customerId)
    {
        var list = await Filter(search, status, customerId).OrderByDescending(g => g.Id)
            .Select(g => new { g.Number, So = g.SalesOrder!.Number, Customer = g.Customer!.Name, g.ShipDate, g.Status }).ToListAsync();
        return ExportCsv(new ReportData { FileName = "shipments", Headers = ["Shipment", "Order", "Customer", "Date", "Status"], Rows = list.Select(g => new object?[] { g.Number, g.So, g.Customer, g.ShipDate, g.Status.ToString() }).ToList() });
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> SelectSo()
    {
        var list = await Db.SalesOrders.AsNoTracking().Where(p => p.Status == SalesOrderStatus.Confirmed || p.Status == SalesOrderStatus.PartiallyShipped)
            .OrderBy(p => p.RequestedDate).Select(p => new { p.Id, p.Number, Customer = p.Customer!.Name, p.RequestedDate, p.Status }).ToListAsync();
        return View(new SelectSoModel { Orders = list.Select(p => (p.Id, p.Number, p.Customer, p.RequestedDate, Pretty(p.Status))).ToList() });
    }

    private async Task<ShipPage?> PageAsync(ShipInput inp, List<string> errs)
    {
        var so = await Db.SalesOrders.AsNoTracking().Include(p => p.Customer).Include(p => p.Warehouse)
            .Include(p => p.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .FirstOrDefaultAsync(p => p.Id == inp.SalesOrderId);
        if (so is null) return null;
        var locs = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == so.WarehouseId && l.IsActive).OrderBy(l => l.Code)
            .Select(l => new SelectListItem(l.Code + (l.Name != null ? " - " + l.Name : ""), l.Id.ToString())).ToListAsync();
        return new ShipPage { Form = inp, So = so, Locations = locs, Errors = errs };
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(int soId)
    {
        await reservations.FillAsync(await Db.SalesOrderLines.AsNoTracking().Where(l => l.SalesOrderId == soId && !l.IsDeleted).Select(l => l.ItemId).Distinct().ToListAsync());
        await reservations.RefreshAsync();
        var so = await Db.SalesOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == soId);
        if (so is null) return NotFound();
        if (so.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyShipped))
        { Flash("Error", so.Status == SalesOrderStatus.OnCreditHold ? "This order is on credit hold. Release the hold before shipping." : "Only confirmed orders can be shipped."); return RedirectToAction("Details", "SalesOrders", new { id = soId }); }
        var defLoc = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == so.WarehouseId && l.IsActive).OrderByDescending(l => l.IsDefault).Select(l => (int?)l.Id).FirstOrDefaultAsync();
        var inp = new ShipInput
        {
            SalesOrderId = soId, ShipDate = Today,
            Lines = so.Lines.OrderBy(l => l.LineNo).Where(l => l.Outstanding > 0)
                .Select(l => new ShipLineInput { SalesOrderLineId = l.Id, Quantity = Math.Min(l.Outstanding, l.ReservedQuantity), LocationId = defLoc }).ToList(),
        };
        return View("Form", await PageAsync(inp, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(ShipInput inp)
    {
        inp.Lines ??= [];
        var res = await svc.PostShipmentAsync(inp);
        if (!res.Ok)
        {
            var page = await PageAsync(inp, res.Errors);
            return page is null ? NotFound() : View("Form", page);
        }
        Flash("Success", $"Shipment {res.Number} posted. Stock has been issued.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> SuggestLots(int itemId, int locationId, decimal quantity)
    {
        var (allocs, shortfall) = await stock.SuggestLotsAsync(itemId, locationId, quantity, Today);
        return Json(new { lots = allocs.Select(a => new { lot = a.LotNumber, qty = a.Quantity, expiry = a.ExpiryDate?.ToString("yyyy-MM-dd") }), shortfall });
    }

    private async Task<ShipDetails?> LoadAsync(int id)
    {
        var g = await Db.Shipments.AsNoTracking().Include(x => x.SalesOrder).Include(x => x.Customer).Include(x => x.Warehouse).Include(x => x.StockDocument).Include(x => x.ReversalStockDocument)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).ThenInclude(i => i!.UnitOfMeasure)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Location)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return null;
        var rets = (await Db.CustomerReturns.AsNoTracking().Where(r => r.ShipmentId == id).Select(r => new { r.Id, r.Number }).ToListAsync()).Select(r => (r.Id, r.Number)).ToList();
        return new ShipDetails { Shp = g, Events = await sales.HistoryAsync("SHP", id), Returns = rets, CanReverse = Ctx.Has(Permissions.InventoryManage) && g.Status == ShipmentStatus.Posted };
    }

    public async Task<IActionResult> Details(int id)
    {
        var m = await LoadAsync(id);
        return m is null ? NotFound() : View(m);
    }

    public async Task<IActionResult> Print(int id)
    {
        var m = await LoadAsync(id);
        return m is null ? NotFound() : View(m);
    }

    public IActionResult Pdf(int id) => RedirectToAction(nameof(Print), new { id });

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Reverse(int id, string? reason)
    {
        var res = await svc.ReverseShipmentAsync(id, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Shipment reversed. Stock has been returned." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }
}

[HasPermission(Permissions.SalesView)]
public class CustomerReturnsController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ShippingService svc, SalesService sales) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<CustomerReturn> Filter(string? search, int? customerId)
    {
        var q = Db.CustomerReturns.AsNoTracking().AsQueryable();
        if (customerId is int c) q = q.Where(r => r.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(r => r.Number.Contains(search) || r.Shipment!.Number.Contains(search));
        return q;
    }

    public async Task<IActionResult> Index(string? search, int? customerId, int page = 1)
    {
        var q = Filter(search, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(r => r.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(r => new { r.Id, r.Number, Shp = r.Shipment!.Number, Customer = r.Customer!.Name, r.ReturnDate, r.Reason }).ToListAsync();
        var data = new ReportData
        {
            Title = "Customer returns", FileName = "customer-returns", Headers = ["Return", "Shipment", "Customer", "Date", "Reason"],
            Rows = list.Select(r => new object?[] { r.Number, r.Shp, r.Customer, r.ReturnDate, Pretty(r.Reason) }).ToList(),
            RowLinks = list.Select(r => (string?)$"/CustomerReturns/Details/{r.Id}").ToList(),
        };
        return SalesList(new DocListModel { Data = data, ControllerName = ControllerName, PreTitle = "Sales", Search = search, Page = page, TotalPages = pages, SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer" });
    }

    public async Task<IActionResult> Export(string? search, int? customerId)
    {
        var list = await Filter(search, customerId).OrderByDescending(r => r.Id).Select(r => new { r.Number, Shp = r.Shipment!.Number, Customer = r.Customer!.Name, r.ReturnDate, r.Reason }).ToListAsync();
        return ExportCsv(new ReportData { FileName = "customer-returns", Headers = ["Return", "Shipment", "Customer", "Date", "Reason"], Rows = list.Select(r => new object?[] { r.Number, r.Shp, r.Customer, r.ReturnDate, Pretty(r.Reason) }).ToList() });
    }

    private async Task<ReturnFormPage?> PageAsync(CustomerReturnInput inp, List<string> errs)
    {
        var s = await Db.Shipments.AsNoTracking().Include(x => x.SalesOrder).Include(x => x.Customer)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).FirstOrDefaultAsync(x => x.Id == inp.ShipmentId);
        if (s is null) return null;
        var locs = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == s.WarehouseId && l.IsActive).OrderBy(l => l.Code)
            .Select(l => new SelectListItem(l.Code + (l.Name != null ? " - " + l.Name : ""), l.Id.ToString())).ToListAsync();
        return new ReturnFormPage { Form = inp, Shp = s, Locations = locs, Errors = errs };
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(int shipmentId)
    {
        var s = await Db.Shipments.AsNoTracking().Include(x => x.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(x => x.Id == shipmentId);
        if (s is null) return NotFound();
        if (s.Status != ShipmentStatus.Posted) { Flash("Error", "A reversed shipment cannot be returned."); return RedirectToAction("Details", "Shipments", new { id = shipmentId }); }
        var defLoc = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == s.WarehouseId && l.IsActive).OrderByDescending(l => l.IsDefault).Select(l => (int?)l.Id).FirstOrDefaultAsync();
        var inp = new CustomerReturnInput
        {
            ShipmentId = shipmentId, ReturnDate = Today,
            Lines = s.Lines.OrderBy(l => l.LineNo).Select(l => new Erp.Infrastructure.Sales.ReturnLineInput { ShipmentLineId = l.Id, Quantity = 0, LocationId = defLoc }).ToList(),
        };
        return View("Form", await PageAsync(inp, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(CustomerReturnInput inp)
    {
        inp.Lines ??= [];
        var res = await svc.PostReturnAsync(inp);
        if (!res.Ok)
        {
            var page = await PageAsync(inp, res.Errors);
            return page is null ? NotFound() : View("Form", page);
        }
        Flash("Success", $"Customer return {res.Number} posted. Returned goods were received into stock.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await Db.CustomerReturns.AsNoTracking().Include(x => x.Shipment).Include(x => x.Customer).Include(x => x.StockDocument)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Location)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        var cn = r.CreditNoteId is int c ? await Db.CreditNotes.AsNoTracking().Where(x => x.Id == c).Select(x => x.Number).FirstOrDefaultAsync() : null;
        return View(new ReturnViewPage { Ret = r, Events = await sales.HistoryAsync("RMA", id), CreditNoteNumber = cn });
    }
}
