using Erp.Domain.Inventory;
using Erp.Domain.Security;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class CountListModel
{
    public List<StockCount> Rows { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Locations { get; init; } = [];
}

public class CountLineView
{
    public int Id { get; init; }
    public string Item { get; init; } = "";
    public bool IsSerial { get; init; }
    public string Location { get; init; } = "";
    public string? Lot { get; init; }
    public DateOnly? Expiry { get; init; }
    public string? Serial { get; init; }
    public bool IsUnexpected { get; init; }
    public decimal System { get; init; }
    public decimal? Counted { get; init; }
    public SerialCountResult Result { get; init; }
}

public class CountSheetModel
{
    public StockCount Count { get; init; } = null!;
    public string WarehouseName { get; init; } = "";
    public List<CountLineView> Lines { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public List<SelectListItem> Locations { get; init; } = [];
    public bool Editable => Count.Status == StockCountStatus.InProgress;
}

[HasPermission(Permissions.InventoryView)]
public class StockCountsController(ErpDbContext db, StockService stock, IUserContext user) : Controller
{
    public async Task<IActionResult> Index() => View(new CountListModel
    {
        Rows = await db.StockCounts.AsNoTracking().Include(c => c.Warehouse).OrderByDescending(c => c.Id).Take(200).ToListAsync(),
        Warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Code).Select(w => new SelectListItem(w.Code + " - " + w.Name, w.Id.ToString())).ToListAsync(),
        Locations = await db.Locations.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.Warehouse!.Code).ThenBy(l => l.Code).Select(l => new SelectListItem(l.Warehouse!.Code + "/" + l.Code, l.Id.ToString())).ToListAsync(),
    });

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(int warehouseId, int? locationId, string? note)
    {
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId);
        if (wh is null) { TempData["Error"] = "Choose a warehouse."; return RedirectToAction(nameof(Index)); }
        if (locationId is not null && !await db.Locations.AnyAsync(l => l.Id == locationId && l.WarehouseId == warehouseId))
        { TempData["Error"] = "The location is not in that warehouse."; return RedirectToAction(nameof(Index)); }

        await using var tx = await db.Database.BeginTransactionAsync();
        var count = new StockCount { WarehouseId = warehouseId, LocationId = locationId, Note = note?.Trim(), SnapshotAt = DateTime.Now };
        count.Number = (await stock.NextNumberAsync("SC")).Replace("SC-", "SC-");

        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => b.Quantity > 0 && b.Location!.WarehouseId == warehouseId && (locationId == null || b.LocationId == locationId) && b.Item!.TrackingType != TrackingType.Serial)
            .Select(b => new { b.ItemId, b.LocationId, b.LotId, b.Quantity }).ToListAsync();
        foreach (var b in balances)
            count.Lines.Add(new StockCountLine { ItemId = b.ItemId, LocationId = b.LocationId, LotId = b.LotId, SystemQuantity = b.Quantity });
        var serials = await db.SerialNumbers.AsNoTracking()
            .Where(s => s.IsInStock && s.Location!.WarehouseId == warehouseId && (locationId == null || s.LocationId == locationId))
            .Select(s => new { s.Id, s.ItemId, s.LocationId }).ToListAsync();
        foreach (var s in serials)
            count.Lines.Add(new StockCountLine { ItemId = s.ItemId, LocationId = s.LocationId!.Value, SerialNumberId = s.Id, SystemQuantity = 1 });
        db.StockCounts.Add(count);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        TempData["Success"] = $"Stock count {count.Number} started with {count.Lines.Count} lines.";
        return RedirectToAction(nameof(Sheet), new { id = count.Id });
    }

    public async Task<IActionResult> Sheet(int id)
    {
        var count = await db.StockCounts.AsNoTracking().Include(c => c.Warehouse).FirstOrDefaultAsync(c => c.Id == id);
        if (count is null) return NotFound();
        var lines = await db.StockCountLines.AsNoTracking().Where(l => l.StockCountId == id)
            .OrderBy(l => l.Item!.Code).ThenBy(l => l.Location!.Code).ThenBy(l => l.Id)
            .Select(l => new CountLineView
            {
                Id = l.Id, Item = l.Item!.Code + " - " + l.Item.Name, IsSerial = l.Item.TrackingType == TrackingType.Serial,
                Location = l.Location!.Warehouse!.Code + "/" + l.Location.Code,
                Lot = l.Lot != null ? l.Lot.LotNumber : l.LotNumber, Expiry = l.Lot != null ? l.Lot.ExpiryDate : l.ExpiryDate,
                Serial = l.SerialNumber != null ? l.SerialNumber.Serial : l.SerialText,
                IsUnexpected = l.IsUnexpected, System = l.SystemQuantity, Counted = l.CountedQuantity, Result = l.SerialResult,
            }).ToListAsync();
        return View(new CountSheetModel
        {
            Count = count, WarehouseName = count.Warehouse!.Code + " - " + count.Warehouse.Name, Lines = lines,
            Items = await db.Items.AsNoTracking().Where(i => i.IsStockTracked && i.IsActive).OrderBy(i => i.Code).Select(i => new SelectListItem(i.Code + " - " + i.Name, i.Id.ToString())).ToListAsync(),
            Locations = await db.Locations.AsNoTracking().Where(l => l.IsActive && l.WarehouseId == count.WarehouseId).OrderBy(l => l.Code).Select(l => new SelectListItem(l.Code, l.Id.ToString())).ToListAsync(),
        });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Save(int id, Dictionary<int, string?> counted, Dictionary<int, string?> result)
    {
        var count = await db.StockCounts.Include(c => c.Lines).FirstOrDefaultAsync(c => c.Id == id);
        if (count is null) return NotFound();
        if (count.Status != StockCountStatus.InProgress) { TempData["Error"] = "This count is closed."; return RedirectToAction(nameof(Sheet), new { id }); }
        counted ??= [];
        result ??= [];
        foreach (var l in count.Lines)
        {
            if (counted.TryGetValue(l.Id, out var c))
            {
                if (string.IsNullOrWhiteSpace(c)) l.CountedQuantity = null;
                else if (decimal.TryParse(c, out var q) && q >= 0) l.CountedQuantity = q;
                else { TempData["Error"] = "Counted quantities must be zero or more."; return RedirectToAction(nameof(Sheet), new { id }); }
            }
            if (result.TryGetValue(l.Id, out var r) && Enum.TryParse<SerialCountResult>(r, out var sr)) l.SerialResult = sr;
        }
        await db.SaveChangesAsync();
        TempData["Success"] = "Count saved.";
        return RedirectToAction(nameof(Sheet), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> AddUnexpected(int id, int itemId, int locationId, string? lotNumber, DateOnly? expiry, string? serial, decimal quantity)
    {
        var count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == id);
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId);
        if (count is null || item is null) return NotFound();
        string? error = null;
        if (count.Status != StockCountStatus.InProgress) error = "This count is closed.";
        else if (!await db.Locations.AnyAsync(l => l.Id == locationId && l.WarehouseId == count.WarehouseId)) error = "Choose a location in the count's warehouse.";
        else if (item.TrackingType == TrackingType.Serial && string.IsNullOrWhiteSpace(serial)) error = "Enter the serial number.";
        else if (item.TrackingType == TrackingType.Lot && string.IsNullOrWhiteSpace(lotNumber)) error = "Enter the lot number.";
        else if (item.TrackingType != TrackingType.Serial && quantity <= 0) error = "Quantity must be more than zero.";
        if (error is not null) { TempData["Error"] = error; return RedirectToAction(nameof(Sheet), new { id }); }

        var isSerial = item.TrackingType == TrackingType.Serial;
        var sn = isSerial ? serial!.Trim() : null;
        var existingLot = item.TrackingType == TrackingType.Lot ? await db.Lots.FirstOrDefaultAsync(l => l.ItemId == itemId && l.LotNumber == lotNumber!.Trim()) : null;
        db.StockCountLines.Add(new StockCountLine
        {
            StockCountId = id, ItemId = itemId, LocationId = locationId, IsUnexpected = true, SystemQuantity = 0,
            LotId = existingLot?.Id, LotNumber = existingLot is null ? lotNumber?.Trim() : null, ExpiryDate = existingLot is null ? expiry : null,
            SerialText = sn, CountedQuantity = isSerial ? 1 : quantity, SerialResult = isSerial ? SerialCountResult.Found : SerialCountResult.NotCounted,
        });
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Sheet), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Cancel(int id)
    {
        var count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == id);
        if (count is null) return NotFound();
        if (count.Status != StockCountStatus.InProgress) { TempData["Error"] = "This count is closed."; return RedirectToAction(nameof(Sheet), new { id }); }
        count.Status = StockCountStatus.Cancelled;
        await db.SaveChangesAsync();
        TempData["Success"] = $"Count {count.Number} cancelled. No stock was changed.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Complete(int id)
    {
        var count = await db.StockCounts.Include(c => c.Lines).FirstOrDefaultAsync(c => c.Id == id);
        if (count is null) return NotFound();
        if (count.Status != StockCountStatus.InProgress) { TempData["Error"] = "This count is already closed."; return RedirectToAction(nameof(Sheet), new { id }); }

        var items = await db.Items.AsNoTracking().ToDictionaryAsync(i => i.Id);
        var lotNumbers = await db.Lots.AsNoTracking().Where(l => count.Lines.Select(x => x.LotId).Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.LotNumber);
        var serialNumbers = await db.SerialNumbers.AsNoTracking().Where(s => count.Lines.Select(x => x.SerialNumberId).Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Serial);

        var doc = new StockDocument
        {
            Type = StockDocumentType.Adjustment, Status = StockDocumentStatus.Draft, PostingDate = StockService.Today, WarehouseId = count.WarehouseId,
            Reason = AdjustmentReason.CountVariance, Reference = count.Number, Note = "Stock count " + count.Number, StockCountId = count.Id,
        };
        var n = 0;
        foreach (var l in count.Lines.OrderBy(x => x.Id))
        {
            var item = items[l.ItemId];
            if (item.TrackingType == TrackingType.Serial)
            {
                if (l.SerialNumberId is not null && l.SerialResult == SerialCountResult.Missing)
                    doc.Lines.Add(new StockDocumentLine { LineNo = ++n, ItemId = l.ItemId, LocationId = l.LocationId, SerialsText = serialNumbers[l.SerialNumberId.Value], Quantity = 1, IsIncrease = false });
                else if (l.IsUnexpected && !string.IsNullOrEmpty(l.SerialText))
                    doc.Lines.Add(new StockDocumentLine { LineNo = ++n, ItemId = l.ItemId, LocationId = l.LocationId, SerialsText = l.SerialText, Quantity = 1, IsIncrease = true, UnitCost = item.AverageCost });
                continue;
            }
            if (l.CountedQuantity is null) continue;
            var diff = l.CountedQuantity.Value - l.SystemQuantity;
            if (diff == 0) continue;
            var lot = l.LotId is { } lid ? lotNumbers[lid] : l.LotNumber;
            doc.Lines.Add(new StockDocumentLine
            {
                LineNo = ++n, ItemId = l.ItemId, LocationId = l.LocationId, LotNumber = lot, ExpiryDate = l.LotId is null ? l.ExpiryDate : null,
                Quantity = Math.Abs(diff), IsIncrease = diff > 0, UnitCost = diff > 0 ? item.AverageCost : null,
            });
        }

        if (doc.Lines.Count == 0)
        {
            count.Status = StockCountStatus.Completed;
            await db.SaveChangesAsync();
            TempData["Success"] = $"Count {count.Number} completed with no variances.";
            return RedirectToAction(nameof(Index));
        }

        var result = await stock.PostAsync(doc, () =>
        {
            count.Status = StockCountStatus.Completed;
            count.AdjustmentDocument = doc;
            return Task.CompletedTask;
        });
        if (!result.Success)
        {
            TempData["Error"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(Sheet), new { id });
        }
        TempData["Success"] = $"Count {count.Number} completed; adjustment {doc.Number} posted.";
        return RedirectToAction(nameof(Index));
    }
}
