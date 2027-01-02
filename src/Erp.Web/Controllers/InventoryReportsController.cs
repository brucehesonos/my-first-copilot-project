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

public record LedgerRow(DateOnly Date, int DocumentId, string? Number, StockDocumentType Type, bool IsReversal, string Item, string Location, string? Lot, string? Serial, decimal Qty, decimal UnitCost, decimal Balance)
{
    public decimal Value => Math.Round(Qty * UnitCost, 2);
}

public class LedgerModel
{
    public int? ItemId { get; init; }
    public int? WarehouseId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public List<SelectListItem> Items { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<LedgerRow> Rows { get; init; } = [];
    public bool ShowCost { get; init; }
    public bool Reconciled { get; init; } = true;
    public int Page { get; init; }
    public int TotalPages { get; init; }
}

[HasPermission(Permissions.InventoryView)]
public class StockLedgerController(ErpDbContext db, IUserContext user) : Controller
{
    private int PageSize => Paging.Size(Request);

    public async Task<IActionResult> Index(int? itemId, int? warehouseId, DateOnly? from, DateOnly? to, int page = 1)
    {
        var rows = await LoadAsync(itemId, warehouseId, from, to);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var reconciled = true;
        if (itemId is not null)
        {
            var onHand = await db.StockBalances.Where(b => b.ItemId == itemId).SumAsync(b => (decimal?)b.Quantity) ?? 0;
            var ledger = await db.StockLedgerEntries.Where(e => e.ItemId == itemId).SumAsync(e => (decimal?)e.Quantity) ?? 0;
            reconciled = onHand == ledger;
        }
        return View(new LedgerModel
        {
            ItemId = itemId, WarehouseId = warehouseId, From = from, To = to,
            Items = await db.Items.AsNoTracking().Where(i => i.IsStockTracked).OrderBy(i => i.Code).Select(i => new SelectListItem(i.Code + " - " + i.Name, i.Id.ToString())).ToListAsync(),
            Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).Select(w => new SelectListItem(w.Code + " - " + w.Name, w.Id.ToString())).ToListAsync(),
            Rows = rows.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
            ShowCost = user.Has(Permissions.InventoryViewCost), Reconciled = reconciled, Page = page, TotalPages = totalPages,
        });
    }

    public async Task<IActionResult> Csv(int? itemId, int? warehouseId, DateOnly? from, DateOnly? to)
    {
        var showCost = user.Has(Permissions.InventoryViewCost);
        var rows = await LoadAsync(itemId, warehouseId, from, to);
        var headers = new List<string> { "Date", "Document", "Type", "Item", "Location", "Lot", "Serial", "Quantity", "Balance" };
        if (showCost) headers.AddRange(["Unit cost", "Value"]);
        return Services.Csv.File("stock-ledger", headers, rows.Select(r =>
        {
            var c = new List<object?> { r.Date, r.Number, r.Type.ToString(), r.Item, r.Location, r.Lot, r.Serial, r.Qty, r.Balance };
            if (showCost) c.AddRange([r.UnitCost, r.Value]);
            return c.ToArray();
        }));
    }

    private async Task<List<LedgerRow>> LoadAsync(int? itemId, int? warehouseId, DateOnly? from, DateOnly? to)
    {
        var q = db.StockLedgerEntries.AsNoTracking().AsQueryable();
        if (itemId is not null) q = q.Where(e => e.ItemId == itemId);
        if (warehouseId is not null) q = q.Where(e => e.Location!.WarehouseId == warehouseId);
        var all = await q.OrderBy(e => e.PostingDate).ThenBy(e => e.Id).Select(e => new
        {
            e.PostingDate, e.StockDocumentId, e.Document!.Number, e.Document.Type, Reversal = e.Document.ReversesDocumentId != null,
            Item = e.Item!.Code + " - " + e.Item.Name, Loc = e.Location!.Warehouse!.Code + "/" + e.Location.Code,
            Lot = e.Lot != null ? e.Lot.LotNumber : null, Serial = e.SerialNumber != null ? e.SerialNumber.Serial : null,
            e.Quantity, e.UnitCost, e.ItemId,
        }).ToListAsync();

        // Running balance per item, over the filtered scope; rows before "from" feed the opening balance.
        var running = new Dictionary<int, decimal>();
        var result = new List<LedgerRow>();
        foreach (var e in all)
        {
            running[e.ItemId] = running.GetValueOrDefault(e.ItemId) + e.Quantity;
            if (from is not null && e.PostingDate < from) continue;
            if (to is not null && e.PostingDate > to) continue;
            result.Add(new LedgerRow(e.PostingDate, e.StockDocumentId, e.Number, e.Type, e.Reversal, e.Item, e.Loc, e.Lot, e.Serial, e.Quantity, e.UnitCost, itemId is null ? 0 : running[e.ItemId]));
        }
        result.Reverse();
        return result;
    }
}

public class TraceModel
{
    public string? Query { get; init; }
    public List<TraceHit> Hits { get; init; } = [];
    public bool CanManage { get; init; }
}

public class TraceHit
{
    public bool IsLot { get; init; }
    public int Id { get; init; }
    public string Item { get; init; } = "";
    public string Number { get; init; } = "";
    public DateOnly? Expiry { get; init; }
    public TrackingStatus Status { get; init; }
    public bool Expired { get; init; }
    public string Where { get; init; } = "";
    public List<(DateOnly Date, int DocId, string? DocNumber, string Type, string Location, decimal Qty)> History { get; init; } = [];
    public List<(DateTime At, string Who, string Change, string Note)> Log { get; init; } = [];
}

[HasPermission(Permissions.InventoryView)]
public class TraceabilityController(ErpDbContext db, StockService stock, IUserContext user) : Controller
{
    public async Task<IActionResult> Index(string? q)
    {
        var hits = new List<TraceHit>();
        var today = StockService.Today;
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            var lots = await db.Lots.AsNoTracking().Where(l => l.LotNumber == q).Select(l => new { l.Id, Item = l.Item!.Code + " - " + l.Item.Name, l.LotNumber, l.ExpiryDate, l.Status }).ToListAsync();
            foreach (var l in lots)
            {
                var entries = await db.StockLedgerEntries.AsNoTracking().Where(e => e.LotId == l.Id).OrderBy(e => e.PostingDate).ThenBy(e => e.Id)
                    .Select(e => new { e.PostingDate, e.StockDocumentId, e.Document!.Number, e.Document.Type, Loc = e.Location!.Warehouse!.Code + "/" + e.Location.Code, e.Quantity }).ToListAsync();
                var bal = await db.StockBalances.AsNoTracking().Where(b => b.LotId == l.Id && b.Quantity != 0).Select(b => b.Location!.Warehouse!.Code + "/" + b.Location.Code + ": " + b.Quantity.ToString("0.####")).ToListAsync();
                var log = await db.TrackingStatusLogs.AsNoTracking().Where(x => x.LotId == l.Id).OrderBy(x => x.Id).Select(x => new { x.CreatedAt, x.CreatedBy, x.ToStatus, x.Note }).ToListAsync();
                hits.Add(new TraceHit
                {
                    IsLot = true, Id = l.Id, Item = l.Item, Number = l.LotNumber, Expiry = l.ExpiryDate, Status = l.Status, Expired = l.ExpiryDate < today,
                    Where = bal.Count == 0 ? "No stock" : string.Join("; ", bal),
                    History = entries.Select(e => (e.PostingDate, e.StockDocumentId, e.Number, e.Type.ToString(), e.Loc, e.Quantity)).ToList(),
                    Log = log.Select(x => (x.CreatedAt, x.CreatedBy ?? "", x.ToStatus == TrackingStatus.Blocked ? "Blocked" : "Unblocked", x.Note)).ToList(),
                });
            }
            var serials = await db.SerialNumbers.AsNoTracking().Where(s => s.Serial == q).Select(s => new { s.Id, Item = s.Item!.Code + " - " + s.Item.Name, s.Serial, s.Status, s.IsInStock, Loc = s.Location != null ? s.Location.Warehouse!.Code + "/" + s.Location.Code : null }).ToListAsync();
            foreach (var s in serials)
            {
                var entries = await db.StockLedgerEntries.AsNoTracking().Where(e => e.SerialNumberId == s.Id).OrderBy(e => e.PostingDate).ThenBy(e => e.Id)
                    .Select(e => new { e.PostingDate, e.StockDocumentId, e.Document!.Number, e.Document.Type, Loc = e.Location!.Warehouse!.Code + "/" + e.Location.Code, e.Quantity }).ToListAsync();
                var log = await db.TrackingStatusLogs.AsNoTracking().Where(x => x.SerialNumberId == s.Id).OrderBy(x => x.Id).Select(x => new { x.CreatedAt, x.CreatedBy, x.ToStatus, x.Note }).ToListAsync();
                hits.Add(new TraceHit
                {
                    IsLot = false, Id = s.Id, Item = s.Item, Number = s.Serial, Status = s.Status,
                    Where = s.IsInStock ? "In stock at " + s.Loc : "Not in stock",
                    History = entries.Select(e => (e.PostingDate, e.StockDocumentId, e.Number, e.Type.ToString(), e.Loc, e.Quantity)).ToList(),
                    Log = log.Select(x => (x.CreatedAt, x.CreatedBy ?? "", x.ToStatus == TrackingStatus.Blocked ? "Blocked" : "Unblocked", x.Note)).ToList(),
                });
            }
        }
        return View(new TraceModel { Query = q, Hits = hits, CanManage = user.Has(Permissions.InventoryManage) });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> SetStatus(string q, bool isLot, int id, bool block, string? note)
    {
        var error = await stock.SetStatusAsync(isLot ? id : null, isLot ? null : id, block, note);
        if (error is null) TempData["Success"] = block ? "Blocked." : "Unblocked.";
        else TempData["Error"] = error;
        return RedirectToAction(nameof(Index), new { q });
    }
}

public class ExpiryModel
{
    public int Days { get; init; }
    public List<ExpiryRow> Rows { get; init; } = [];
}

[HasPermission(Permissions.InventoryView)]
public class ExpiryReportController(InventoryAlertService alerts) : Controller
{
    public async Task<IActionResult> Index(int days = 30)
    {
        days = Math.Clamp(days, 0, 3650);
        return View(new ExpiryModel { Days = days, Rows = await alerts.ExpiryAsync(days) });
    }

    public async Task<IActionResult> Csv(int days = 30)
    {
        days = Math.Clamp(days, 0, 3650);
        var rows = await alerts.ExpiryAsync(days);
        return Services.Csv.File("expiry-report", ["Item code", "Item name", "Lot", "Expiry date", "Days left", "Status", "Quantity", "Locations"],
            rows.Select(r => new object?[] { r.ItemCode, r.ItemName, r.LotNumber, r.Expiry, r.DaysLeft, r.Status.ToString(), r.Quantity, r.Locations }));
    }
}

[HasPermission(Permissions.InventoryView)]
public class LowStockController(InventoryAlertService alerts) : Controller
{
    public async Task<IActionResult> Index() => View(await alerts.LowStockAsync());

    public async Task<IActionResult> Csv()
    {
        var rows = await alerts.LowStockAsync();
        return Services.Csv.File("low-stock", ["Item code", "Item name", "Unit", "On hand", "Blocked or expired", "Usable", "Reorder level", "Shortfall"],
            rows.Select(r => new object?[] { r.Code, r.Name, r.Uom, r.OnHand, r.Unusable, r.Usable, r.Reorder, r.Shortfall }));
    }
}
