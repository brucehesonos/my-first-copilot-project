using Erp.Domain.Inventory;
using Erp.Domain.Security;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Web.Security;
using Erp.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public record OnHandRow(int ItemId, string Code, string Name, string Uom, TrackingType Tracking, decimal OnHand, decimal Unusable, decimal Reorder, decimal AvgCost)
{
    public decimal Value => Math.Round(OnHand * AvgCost, 2);
}

public record ValueGroup(string Name, decimal Value);

public record OnHandDetailRow(string Code, string Name, string Location, string? Lot, DateOnly? Expiry, string Status, decimal Qty, decimal AvgCost)
{
    public decimal Value => Math.Round(Qty * AvgCost, 2);
}

public class StockOnHandModel
{
    public string Tab { get; init; } = "stock";
    public bool Expanded { get; init; }
    public string? Search { get; init; }
    public int? WarehouseId { get; init; }
    public int? LocationId { get; init; }
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Locations { get; init; } = [];
    public List<OnHandRow> Rows { get; init; } = [];
    public List<OnHandDetailRow> Detail { get; init; } = [];
    public int? CategoryId { get; init; }
    public string? Tracking { get; init; }
    public List<SelectListItem> Categories { get; init; } = [];
    public List<ValueGroup> ByWarehouse { get; init; } = [];
    public List<ValueGroup> ByCategory { get; init; } = [];
    public decimal TotalValue { get; init; }
    public bool ShowCost { get; init; }
    public int Page { get; init; }
    public int TotalPages { get; init; }
}

[HasPermission(Permissions.InventoryView)]
public class StockOnHandController(ErpDbContext db, IUserContext user) : Controller
{
    private int PageSize => Paging.Size(Request);

    public async Task<IActionResult> Index(string? search, int? warehouseId, int? locationId, int? categoryId, string? tracking, bool expanded = false, string tab = "stock", int page = 1)
    {
        var showCost = user.Has(Permissions.InventoryViewCost);
        if (tab == "valuation" && !showCost) return Forbid();
        var (rows, detail, byWh, byCat) = await LoadAsync(search, warehouseId, locationId, categoryId, tracking);
        var totalPages = Math.Max(1, (int)Math.Ceiling((expanded ? detail.Count : rows.Count) / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        return View(new StockOnHandModel
        {
            Tab = tab, Expanded = expanded, Search = search, CategoryId = categoryId, Tracking = tracking, ByWarehouse = byWh, ByCategory = byCat,
            Categories = await db.ItemCategories.AsNoTracking().OrderBy(c => c.Name).Select(c => new SelectListItem(c.Name, c.Id.ToString())).ToListAsync(), WarehouseId = warehouseId, LocationId = locationId,
            Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).Select(w => new SelectListItem(w.Code + " - " + w.Name, w.Id.ToString())).ToListAsync(),
            Locations = await db.Locations.AsNoTracking().OrderBy(l => l.Warehouse!.Code).ThenBy(l => l.Code).Select(l => new SelectListItem(l.Warehouse!.Code + "/" + l.Code, l.Id.ToString())).ToListAsync(),
            Rows = rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
            Detail = detail.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
            TotalValue = rows.Sum(r => r.Value), ShowCost = showCost, Page = page, TotalPages = totalPages,
        });
    }

    public async Task<IActionResult> Csv(string? search, int? warehouseId, int? locationId, int? categoryId, string? tracking, bool expanded = false)
    {
        var showCost = user.Has(Permissions.InventoryViewCost);
        var (rows, detail, byWh, byCat) = await LoadAsync(search, warehouseId, locationId, categoryId, tracking);
        if (expanded)
        {
            var headers = new List<string> { "Item code", "Item name", "Location", "Lot", "Expiry date", "Status", "Quantity" };
            if (showCost) headers.AddRange(["Average cost", "Value"]);
            return Csv(headers, detail.Select(d =>
            {
                var r = new List<object?> { d.Code, d.Name, d.Location, d.Lot, d.Expiry, d.Status, d.Qty };
                if (showCost) r.AddRange([d.AvgCost, d.Value]);
                return r.ToArray();
            }), "stock-on-hand-detail");
        }
        var h = new List<string> { "Item code", "Item name", "Unit", "Tracking", "On hand", "Blocked or expired", "Reorder level" };
        if (showCost) h.AddRange(["Average cost", "Value"]);
        return Csv(h, rows.Select(d =>
        {
            var r = new List<object?> { d.Code, d.Name, d.Uom, d.Tracking.ToString(), d.OnHand, d.Unusable, d.Reorder };
            if (showCost) r.AddRange([d.AvgCost, d.Value]);
            return r.ToArray();
        }), "stock-on-hand");
    }

    private static FileContentResult Csv(IEnumerable<string> headers, IEnumerable<object?[]> rows, string name) => Services.Csv.File(name, headers, rows);

    private async Task<(List<OnHandRow>, List<OnHandDetailRow>, List<ValueGroup>, List<ValueGroup>)> LoadAsync(string? search, int? warehouseId, int? locationId, int? categoryId, string? tracking)
    {
        var today = StockService.Today;
        var q = db.StockBalances.AsNoTracking().Where(b => b.Quantity != 0);
        if (warehouseId is not null) q = q.Where(b => b.Location!.WarehouseId == warehouseId);
        if (locationId is not null) q = q.Where(b => b.LocationId == locationId);
        if (categoryId is not null) q = q.Where(b => b.Item!.CategoryId == categoryId);
        if (Enum.TryParse<TrackingType>(tracking, out var tt)) q = q.Where(b => b.Item!.TrackingType == tt);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(b => b.Item!.Code.Contains(s) || b.Item.Name.Contains(s)
                || (b.Lot != null && b.Lot.LotNumber.Contains(s))
                || db.SerialNumbers.Any(sn => sn.ItemId == b.ItemId && sn.IsInStock && sn.Serial.Contains(s)));
        }
        var balances = await q.Select(b => new
        {
            b.ItemId, Code = b.Item!.Code, Name = b.Item.Name, Uom = b.Item.UnitOfMeasure!.Code, b.Item.TrackingType, Reorder = b.Item.ReorderLevel, Avg = b.Item.AverageCost,
            Loc = b.Location!.Warehouse!.Code + "/" + b.Location.Code, b.LocationId, Wh = b.Location.Warehouse.Code, Cat = b.Item.Category!.Name,
            Lot = b.Lot != null ? b.Lot.LotNumber : null, Expiry = b.Lot != null ? b.Lot.ExpiryDate : null,
            Blocked = b.Lot != null && b.Lot.Status == TrackingStatus.Blocked, Expired = b.Lot != null && b.Lot.ExpiryDate < today, b.Quantity,
        }).ToListAsync();

        var sq = db.SerialNumbers.AsNoTracking().Where(s => s.IsInStock && s.Status == TrackingStatus.Blocked);
        if (warehouseId is not null) sq = sq.Where(s => s.Location!.WarehouseId == warehouseId);
        if (locationId is not null) sq = sq.Where(s => s.LocationId == locationId);
        var blockedSerials = await sq.GroupBy(s => s.ItemId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);

        var rows = balances.GroupBy(b => b.ItemId).Select(g =>
        {
            var f = g.First();
            var unusable = g.Where(x => x.Blocked || x.Expired).Sum(x => x.Quantity) + blockedSerials.GetValueOrDefault(g.Key);
            return new OnHandRow(g.Key, f.Code, f.Name, f.Uom, f.TrackingType, g.Sum(x => x.Quantity), unusable, f.Reorder, f.Avg);
        }).OrderBy(r => r.Code).ToList();

        var detail = balances.OrderBy(b => b.Code).ThenBy(b => b.Loc).ThenBy(b => b.Expiry).ThenBy(b => b.Lot).Select(b =>
            new OnHandDetailRow(b.Code, b.Name, b.Loc, b.Lot, b.Expiry, b.Blocked ? "Blocked" : b.Expired ? "Expired" : "Available", b.Quantity, b.Avg)).ToList();
        var byWh = balances.GroupBy(b => b.Wh).OrderBy(g => g.Key).Select(g => new ValueGroup(g.Key, g.Sum(x => Math.Round(x.Quantity * x.Avg, 2)))).ToList();
        var byCat = balances.GroupBy(b => b.Cat).OrderBy(g => g.Key).Select(g => new ValueGroup(g.Key, g.Sum(x => Math.Round(x.Quantity * x.Avg, 2)))).ToList();
        return (rows, detail, byWh, byCat);
    }
}
