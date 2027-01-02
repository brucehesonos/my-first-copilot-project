using Erp.Domain.Inventory;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class WarehouseListViewModel
{
    public required List<(Warehouse Warehouse, int Locations, bool HasHistory)> Rows { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; }
    public int TotalPages { get; init; }
}

public class WarehouseEditViewModel
{
    public required Warehouse Warehouse { get; init; }
    public List<(Location Location, decimal OnHand, bool HasHistory)> Locations { get; init; } = [];
    public bool CodeLocked { get; init; }
}

[HasPermission(Permissions.InventoryView)]
public class WarehousesController(ErpDbContext db) : Controller
{
    private int PageSize => Paging.Size(Request);

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        var query = db.Warehouses.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(w => w.Code.Contains(search) || w.Name.Contains(search));
        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var list = await query.OrderBy(w => w.Code).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        var ids = list.Select(w => w.Id).ToList();
        var counts = await db.Locations.Where(l => ids.Contains(l.WarehouseId)).GroupBy(l => l.WarehouseId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var used = (await db.StockLedgerEntries.Where(e => ids.Contains(e.Location!.WarehouseId)).Select(e => e.Location!.WarehouseId).Distinct().ToListAsync()).ToHashSet();
        return View(new WarehouseListViewModel
        {
            Rows = list.Select(w => (w, counts.GetValueOrDefault(w.Id), used.Contains(w.Id))).ToList(),
            Search = search, Page = page, TotalPages = totalPages,
        });
    }

    [HasPermission(Permissions.InventoryManage)]
    public IActionResult Create() => View("Form", new WarehouseEditViewModel { Warehouse = new Warehouse() });

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(Warehouse model)
    {
        model.Code = (model.Code ?? "").Trim().ToUpperInvariant();
        model.Name = (model.Name ?? "").Trim();
        Validate(model);
        if (ModelState.IsValid && await db.Warehouses.AnyAsync(w => w.Code == model.Code))
            ModelState.AddModelError(nameof(Warehouse.Code), $"Code {model.Code} is already in use.");
        if (!ModelState.IsValid) return View("Form", new WarehouseEditViewModel { Warehouse = model });

        var warehouse = new Warehouse { Code = model.Code, Name = model.Name, Address = model.Address?.Trim(), IsActive = true };
        warehouse.Locations.Add(new Location { Code = "MAIN", Name = "Main", IsDefault = true });
        db.Warehouses.Add(warehouse);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(nameof(Warehouse.Code), $"Code {model.Code} is already in use.");
            return View("Form", new WarehouseEditViewModel { Warehouse = model });
        }
        TempData["Success"] = $"Warehouse {warehouse.Code} created with default location MAIN.";
        return RedirectToAction(nameof(Edit), new { id = warehouse.Id });
    }

    public async Task<IActionResult> Edit(int id)
    {
        var vm = await LoadAsync(id);
        return vm is null ? NotFound() : View("Form", vm);
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Edit(int id, Warehouse model)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == id);
        if (warehouse is null) return NotFound();
        var locked = await HasHistoryAsync(id);
        var code = locked ? warehouse.Code : (model.Code ?? "").Trim().ToUpperInvariant();
        model.Code = code;
        model.Name = (model.Name ?? "").Trim();
        Validate(model);
        if (ModelState.IsValid && await db.Warehouses.AnyAsync(w => w.Code == code && w.Id != id))
            ModelState.AddModelError(nameof(Warehouse.Code), $"Code {code} is already in use.");
        if (ModelState.IsValid && warehouse.IsActive && !model.IsActive
            && await db.StockBalances.AnyAsync(b => b.Location!.WarehouseId == id && b.Quantity != 0))
            ModelState.AddModelError(nameof(Warehouse.IsActive), $"Cannot deactivate {warehouse.Code}: stock on hand is not zero.");
        if (!ModelState.IsValid)
        {
            var vm = await LoadAsync(id);
            model.Id = id;
            return View("Form", new WarehouseEditViewModel { Warehouse = model, Locations = vm!.Locations, CodeLocked = locked });
        }
        warehouse.Code = code;
        warehouse.Name = model.Name;
        warehouse.Address = model.Address?.Trim();
        warehouse.IsActive = model.IsActive;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            TempData["Error"] = "The warehouse could not be saved. The code may already be in use.";
            return RedirectToAction(nameof(Edit), new { id });
        }
        TempData["Success"] = $"Warehouse {warehouse.Code} saved.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var warehouse = await db.Warehouses.Include(w => w.Locations).FirstOrDefaultAsync(w => w.Id == id);
        if (warehouse is null) return NotFound();
        if (await HasHistoryAsync(id) || await db.StockDocuments.AnyAsync(d => d.WarehouseId == id))
        {
            TempData["Error"] = $"{warehouse.Code} has movements: deactivate instead.";
            return RedirectToAction(nameof(Index));
        }
        foreach (var l in warehouse.Locations) db.Locations.Remove(l);
        db.Warehouses.Remove(warehouse);
        await db.SaveChangesAsync();
        TempData["Success"] = $"Warehouse {warehouse.Code} deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> AddLocation(int warehouseId, string? code, string? name)
    {
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId);
        if (warehouse is null) return NotFound();
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0) TempData["Error"] = "Location code is required.";
        else if (code.Length > 20) TempData["Error"] = "Location code allows at most 20 characters.";
        else if (await db.Locations.AnyAsync(l => l.WarehouseId == warehouseId && l.Code == code))
            TempData["Error"] = $"Location {code} already exists in {warehouse.Code}.";
        else
        {
            db.Locations.Add(new Location { WarehouseId = warehouseId, Code = code, Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(100, name.Trim().Length)] });
            try
            {
                await db.SaveChangesAsync();
                TempData["Success"] = $"Location {warehouse.Code}/{code} added.";
            }
            catch (DbUpdateException) { TempData["Error"] = $"Location {code} already exists in {warehouse.Code}."; }
        }
        return RedirectToAction(nameof(Edit), new { id = warehouseId });
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> ToggleLocation(int id)
    {
        var loc = await db.Locations.Include(l => l.Warehouse).FirstOrDefaultAsync(l => l.Id == id);
        if (loc is null) return NotFound();
        var label = $"{loc.Warehouse!.Code}/{loc.Code}";
        if (loc.IsActive)
        {
            if (await db.StockBalances.AnyAsync(b => b.LocationId == id && b.Quantity != 0))
                TempData["Error"] = $"Cannot deactivate {label}: stock on hand is not zero.";
            else if (loc.IsDefault && !await db.Locations.AnyAsync(l => l.WarehouseId == loc.WarehouseId && l.Id != id && l.IsActive))
                TempData["Error"] = $"Cannot deactivate {label}: it is the only active location.";
            else
            {
                loc.IsActive = false;
                await db.SaveChangesAsync();
                TempData["Success"] = $"Location {label} deactivated.";
            }
        }
        else
        {
            loc.IsActive = true;
            await db.SaveChangesAsync();
            TempData["Success"] = $"Location {label} activated.";
        }
        return RedirectToAction(nameof(Edit), new { id = loc.WarehouseId });
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> ToggleQuarantine(int id)
    {
        var loc = await db.Locations.Include(l => l.Warehouse).FirstOrDefaultAsync(l => l.Id == id);
        if (loc is null) return NotFound();
        loc.IsQuarantine = !loc.IsQuarantine;
        await db.SaveChangesAsync();
        TempData["Success"] = $"Location {loc.Warehouse!.Code}/{loc.Code} is {(loc.IsQuarantine ? "now" : "no longer")} a quarantine location.";
        return RedirectToAction(nameof(Edit), new { id = loc.WarehouseId });
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> DeleteLocation(int id)
    {
        var loc = await db.Locations.Include(l => l.Warehouse).FirstOrDefaultAsync(l => l.Id == id);
        if (loc is null) return NotFound();
        var label = $"{loc.Warehouse!.Code}/{loc.Code}";
        if (await db.StockLedgerEntries.AnyAsync(e => e.LocationId == id))
            TempData["Error"] = $"{label} has movements: deactivate instead.";
        else
        {
            db.Locations.Remove(loc);
            await db.SaveChangesAsync();
            TempData["Success"] = $"Location {label} deleted.";
        }
        return RedirectToAction(nameof(Edit), new { id = loc.WarehouseId });
    }

    private void Validate(Warehouse w)
    {
        // Code and Name are validated manually below, with the documented messages.
        ModelState.Remove(nameof(Warehouse.Code));
        ModelState.Remove(nameof(Warehouse.Name));
        if (w.Code.Length == 0) ModelState.AddModelError(nameof(Warehouse.Code), "Code is required.");
        else if (w.Code.Length > 20) ModelState.AddModelError(nameof(Warehouse.Code), "Code allows at most 20 characters.");
        if (w.Name.Length == 0) ModelState.AddModelError(nameof(Warehouse.Name), "Name is required.");
        else if (w.Name.Length > 100) ModelState.AddModelError(nameof(Warehouse.Name), "Name allows at most 100 characters.");
        if (w.Address?.Length > 250) ModelState.AddModelError(nameof(Warehouse.Address), "Address allows at most 250 characters.");
    }

    private Task<bool> HasHistoryAsync(int warehouseId) =>
        db.StockLedgerEntries.AnyAsync(e => e.Location!.WarehouseId == warehouseId);

    private async Task<WarehouseEditViewModel?> LoadAsync(int id)
    {
        var warehouse = await db.Warehouses.AsNoTracking().Include(w => w.Locations.OrderBy(l => l.Code)).FirstOrDefaultAsync(w => w.Id == id);
        if (warehouse is null) return null;
        var ids = warehouse.Locations.Select(l => l.Id).ToList();
        var onHand = await db.StockBalances.Where(b => ids.Contains(b.LocationId) && b.Quantity != 0)
            .GroupBy(b => b.LocationId).Select(g => new { g.Key, Qty = g.Select(x => x.ItemId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => (decimal)x.Qty);
        var used = (await db.StockLedgerEntries.Where(e => ids.Contains(e.LocationId)).Select(e => e.LocationId).Distinct().ToListAsync()).ToHashSet();
        return new WarehouseEditViewModel
        {
            Warehouse = warehouse,
            CodeLocked = used.Count > 0,
            Locations = warehouse.Locations.Select(l => (l, onHand.GetValueOrDefault(l.Id), used.Contains(l.Id))).ToList(),
        };
    }
}
