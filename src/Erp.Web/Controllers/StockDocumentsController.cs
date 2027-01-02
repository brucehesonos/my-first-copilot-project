using Erp.Domain.Inventory;
using Erp.Domain.Security;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class StockLineForm
{
    public int ItemId { get; set; }
    public int? LocationId { get; set; }
    public string? LotNumber { get; set; }
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? SerialsText { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public bool IsIncrease { get; set; } = true;
}

public class StockDocumentForm
{
    public int Id { get; set; }
    public StockDocumentType Type { get; set; }
    public DateOnly PostingDate { get; set; }
    public int? WarehouseId { get; set; }
    public int? FromLocationId { get; set; }
    public int? ToLocationId { get; set; }
    public AdjustmentReason? Reason { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public List<StockLineForm> Lines { get; set; } = [];
}

public class StockItemOption
{
    public int Id { get; init; }
    public string Text { get; init; } = "";
    public TrackingType Tracking { get; init; }
    public bool Expiry { get; init; }
}

public class StockDocumentPage
{
    public required StockDocumentForm Form { get; init; }
    public StockDocumentStatus Status { get; init; }
    public string? Number { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<StockItemOption> Items { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Locations { get; init; } = [];
    public string Controller { get; init; } = "";
    public string Title { get; init; } = "";
    public bool ShowCost { get; init; }
    public bool IsOpening => Form.Type == StockDocumentType.Opening;
}

public class StockDocumentDetails
{
    public required StockDocument Document { get; init; }
    public Dictionary<int, string> Locations { get; init; } = [];
    public string Controller { get; init; } = "";
    public string Title { get; init; } = "";
    public bool ShowCost { get; init; }
}

public class StockDocumentListModel
{
    public List<(StockDocument Doc, int Lines)> Rows { get; init; } = [];
    public string? Search { get; init; }
    public string? Status { get; init; }
    public int Page { get; init; }
    public int TotalPages { get; init; }
    public string Controller { get; init; } = "";
    public string Title { get; init; } = "";
    public string Singular { get; init; } = "";
    public bool Opening { get; init; }
}

[HasPermission(Permissions.InventoryView)]
public abstract class StockDocumentsController(ErpDbContext db, StockService stock, IUserContext user) : Controller
{
    private int PageSize => Paging.Size(Request);

    protected abstract StockDocumentType[] Types { get; }
    protected abstract string Title { get; }
    protected abstract string Singular { get; }
    protected string ControllerName => (string)RouteData.Values["controller"]!;
    private bool ShowCost => user.Has(Permissions.InventoryViewCost);

    private StockDocumentType Resolve(StockDocumentType requested) => Types.Contains(requested) ? requested : Types[0];

    public async Task<IActionResult> Index(string? search, string? status, bool opening = false, int page = 1)
    {
        var types = Types.Length > 1 ? Types.Where(t => (t == StockDocumentType.Opening) == opening).ToArray() : Types;
        var query = db.StockDocuments.AsNoTracking().Include(d => d.Warehouse).Where(d => types.Contains(d.Type));
        if (status == "Draft") query = query.Where(d => d.Status == StockDocumentStatus.Draft);
        else if (status == "Posted") query = query.Where(d => d.Status == StockDocumentStatus.Posted);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(d => (d.Number != null && d.Number.Contains(search)) || (d.Reference != null && d.Reference.Contains(search)));
        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var docs = await query.OrderByDescending(d => d.PostingDate).ThenByDescending(d => d.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        var ids = docs.Select(d => d.Id).ToList();
        var counts = await db.StockDocumentLines.Where(l => ids.Contains(l.StockDocumentId)).GroupBy(l => l.StockDocumentId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View("~/Views/Shared/Stock/Index.cshtml", new StockDocumentListModel
        {
            Rows = docs.Select(d => (d, counts.GetValueOrDefault(d.Id))).ToList(), Search = search, Status = status, Page = page, TotalPages = totalPages,
            Controller = ControllerName, Title = opening ? "Opening balances" : Title, Singular = opening ? "opening balance" : Singular, Opening = opening,
        });
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(bool opening = false)
    {
        var form = new StockDocumentForm { Type = opening && Types.Contains(StockDocumentType.Opening) ? StockDocumentType.Opening : Types[0], PostingDate = StockService.Today };
        if (form.Type != StockDocumentType.Transfer) form.Lines.Add(new StockLineForm());
        else form.Lines.Add(new StockLineForm());
        return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, StockDocumentStatus.Draft, null, []));
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public Task<IActionResult> Create(StockDocumentForm form, string? cmd) => SubmitAsync(null, form, cmd);

    public async Task<IActionResult> Edit(int id)
    {
        var doc = await db.StockDocuments.AsNoTracking().Include(d => d.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(d => d.Id == id && Types.Contains(d.Type));
        if (doc is null) return NotFound();
        if (doc.Status == StockDocumentStatus.Posted) return RedirectToAction(nameof(Details), new { id });
        if (!user.Has(Permissions.InventoryManage)) return RedirectToAction(nameof(Details), new { id });
        var form = new StockDocumentForm
        {
            Id = doc.Id, Type = doc.Type, PostingDate = doc.PostingDate, WarehouseId = doc.WarehouseId, FromLocationId = doc.FromLocationId, ToLocationId = doc.ToLocationId,
            Reason = doc.Reason, Reference = doc.Reference, Note = doc.Note,
            Lines = doc.Lines.Select(l => new StockLineForm
            {
                ItemId = l.ItemId, LocationId = l.LocationId, LotNumber = l.LotNumber, ManufactureDate = l.ManufactureDate, ExpiryDate = l.ExpiryDate,
                SerialsText = l.SerialsText, Quantity = l.Quantity, UnitCost = ShowCost ? l.UnitCost : null, IsIncrease = l.IsIncrease,
            }).ToList(),
        };
        if (form.Lines.Count == 0) form.Lines.Add(new StockLineForm());
        return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, doc.Status, doc.Number, []));
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public Task<IActionResult> Edit(int id, StockDocumentForm form, string? cmd) => SubmitAsync(id, form, cmd);

    public async Task<IActionResult> Details(int id)
    {
        var doc = await db.StockDocuments.AsNoTracking()
            .Include(d => d.Lines.OrderBy(l => l.LineNo)).ThenInclude(l => l.Item)
            .Include(d => d.Warehouse).Include(d => d.FromLocation!.Warehouse).Include(d => d.ToLocation!.Warehouse)
            .Include(d => d.ReversesDocument).Include(d => d.ReversedByDocument)
            .FirstOrDefaultAsync(d => d.Id == id && Types.Contains(d.Type));
        if (doc is null) return NotFound();
        if (doc.Status == StockDocumentStatus.Draft && user.Has(Permissions.InventoryManage)) return RedirectToAction(nameof(Edit), new { id });
        var locIds = doc.Lines.Where(l => l.LocationId != null).Select(l => l.LocationId!.Value).Distinct().ToList();
        var locs = await db.Locations.AsNoTracking().Include(l => l.Warehouse).Where(l => locIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Warehouse!.Code + "/" + l.Code);
        return View("~/Views/Shared/Stock/Details.cshtml", new StockDocumentDetails
        {
            Document = doc, Locations = locs, Controller = ControllerName, Title = Singular, ShowCost = ShowCost,
        });
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id && Types.Contains(d.Type));
        if (doc is null) return NotFound();
        if (doc.Status != StockDocumentStatus.Draft)
        {
            TempData["Error"] = "Posted documents cannot be deleted. Reverse the document instead.";
            return RedirectToAction(nameof(Details), new { id });
        }
        foreach (var l in doc.Lines) db.StockDocumentLines.Remove(l);
        db.StockDocuments.Remove(doc);
        await db.SaveChangesAsync();
        TempData["Success"] = "Draft deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Reverse(int id, string? note)
    {
        var doc = await db.StockDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && Types.Contains(d.Type));
        if (doc is null) return NotFound();
        var result = await stock.ReverseAsync(id, note);
        if (!result.Success)
        {
            TempData["Error"] = string.Join(" ", result.Errors);
            return RedirectToAction(nameof(Details), new { id });
        }
        TempData["Success"] = $"Reversed as {result.Document!.Number}.";
        return RedirectToAction(nameof(Details), new { id = result.Document.Id });
    }

    private async Task<IActionResult> SubmitAsync(int? id, StockDocumentForm form, string? cmd)
    {
        form.Type = Resolve(form.Type);
        form.Lines ??= [];
        if (form.PostingDate == default) form.PostingDate = StockService.Today;
        var errors = new List<string>();

        if (!string.IsNullOrEmpty(cmd) && cmd != "save" && cmd != "post")
        {
            await ApplyLineCommandAsync(form, cmd, errors);
            return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, StockDocumentStatus.Draft, await NumberOf(id), errors));
        }

        var post = cmd == "post";
        if (form.Lines.Any(l => (l.LotNumber?.Trim().Length ?? 0) > 40))
        {
            errors.Add("Lot numbers can be up to 40 characters.");
            return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, StockDocumentStatus.Draft, await NumberOf(id), errors));
        }
        StockDocument? doc = null;
        Dictionary<int, decimal?> oldCosts = [];
        if (id is not null)
        {
            doc = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id && Types.Contains(d.Type));
            if (doc is null) return NotFound();
            if (doc.Status != StockDocumentStatus.Draft)
            {
                TempData["Error"] = "This document is already posted.";
                return RedirectToAction(nameof(Details), new { id });
            }
            oldCosts = doc.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.LineNo).Select((l, i) => (i, l.UnitCost)).ToDictionary(x => x.i, x => x.UnitCost);
        }
        else
        {
            doc = new StockDocument { Status = StockDocumentStatus.Draft };
            db.StockDocuments.Add(doc);
        }

        doc.Type = form.Type;
        doc.PostingDate = form.PostingDate;
        doc.WarehouseId = form.Type == StockDocumentType.Transfer ? null : form.WarehouseId;
        doc.FromLocationId = form.Type == StockDocumentType.Transfer ? form.FromLocationId : null;
        doc.ToLocationId = form.Type == StockDocumentType.Transfer ? form.ToLocationId : null;
        doc.Reason = form.Type == StockDocumentType.Adjustment ? form.Reason : null;
        doc.Reference = Trim(form.Reference, 50);
        doc.Note = Trim(form.Note, 500);

        var existing = doc.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.LineNo).ToList();
        var forms = form.Lines.Where(l => l.ItemId != 0 || l.Quantity != 0 || !string.IsNullOrWhiteSpace(l.SerialsText) || !string.IsNullOrWhiteSpace(l.LotNumber)).ToList();
        for (var i = 0; i < forms.Count; i++)
        {
            var f = forms[i];
            var line = i < existing.Count ? existing[i] : new StockDocumentLine();
            if (i >= existing.Count) doc.Lines.Add(line);
            line.LineNo = i + 1;
            line.ItemId = f.ItemId;
            line.LocationId = form.Type == StockDocumentType.Transfer ? null : f.LocationId;
            line.LotNumber = Trim(f.LotNumber, 40);
            line.ManufactureDate = f.ManufactureDate;
            line.ExpiryDate = f.ExpiryDate;
            line.SerialsText = string.IsNullOrWhiteSpace(f.SerialsText) ? null : f.SerialsText.Trim();
            line.Quantity = f.Quantity;
            line.UnitCost = ShowCost ? f.UnitCost : oldCosts.GetValueOrDefault(i);
            line.IsIncrease = form.Type switch
            {
                StockDocumentType.Adjustment => f.IsIncrease,
                StockDocumentType.Receipt or StockDocumentType.Opening => true,
                _ => false,
            };
        }
        for (var i = forms.Count; i < existing.Count; i++) { existing[i].IsDeleted = true; }
        // Removed draft lines are discarded together with the draft's other changes if posting fails.
        form.Lines = forms.Count == 0 ? [new StockLineForm()] : forms;

        if (post)
        {
            var needsCost = form.Type is StockDocumentType.Receipt or StockDocumentType.Opening
                || (form.Type == StockDocumentType.Adjustment && form.Lines.Any(l => l.IsIncrease));
            if (!ShowCost && needsCost)
            {
                errors.Add("You need cost permission to post receipts.");
            }
            else
            {
                var result = await stock.PostAsync(doc);
                if (result.Success)
                {
                    TempData["Success"] = $"{Singular.FirstCharToUpper()} {doc.Number} posted.";
                    return RedirectToAction(nameof(Details), new { id = doc.Id });
                }
                errors.AddRange(result.Errors);
            }
            db.ChangeTracker.Clear();
            return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, StockDocumentStatus.Draft, await NumberOf(id), errors));
        }

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            errors.Add("The draft could not be saved. Check the values and try again.");
            return View("~/Views/Shared/Stock/Form.cshtml", await PageAsync(form, StockDocumentStatus.Draft, await NumberOf(id), errors));
        }
        TempData["Success"] = "Draft saved.";
        return RedirectToAction(nameof(Edit), new { id = doc.Id });
    }

    private async Task<string?> NumberOf(int? id) => id is null ? null : await db.StockDocuments.AsNoTracking().Where(d => d.Id == id).Select(d => d.Number).FirstOrDefaultAsync();

    private static string? Trim(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        return s.Length > max ? s[..max] : s;
    }

    private async Task ApplyLineCommandAsync(StockDocumentForm form, string cmd, List<string> errors)
    {
        if (cmd == "addline") { form.Lines.Add(new StockLineForm()); return; }
        var parts = cmd.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var n) || n < 0 || n >= form.Lines.Count) return;
        if (parts[0] == "remove")
        {
            form.Lines.RemoveAt(n);
            if (form.Lines.Count == 0) form.Lines.Add(new StockLineForm());
            return;
        }
        if (parts[0] != "suggest") return;

        var line = form.Lines[n];
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == line.ItemId);
        if (item is null || item.TrackingType != TrackingType.Lot) { errors.Add("Select a lot-tracked item and a quantity to suggest lots."); return; }
        if (line.Quantity <= 0) { errors.Add("Enter a quantity to suggest lots."); return; }
        var locId = form.Type == StockDocumentType.Transfer ? form.FromLocationId : line.LocationId;
        if (locId is null && form.WarehouseId is { } wid)
            locId = await db.Locations.Where(l => l.WarehouseId == wid && l.IsDefault).Select(l => (int?)l.Id).FirstOrDefaultAsync();
        if (locId is null) { errors.Add("Select a location first."); return; }
        var (allocs, shortfall) = await stock.SuggestLotsAsync(item.Id, locId.Value, line.Quantity, form.PostingDate);
        if (allocs.Count == 0) { errors.Add($"No usable lots of {item.Code} at that location."); return; }
        form.Lines.RemoveAt(n);
        form.Lines.InsertRange(n, allocs.Select(a => new StockLineForm { ItemId = item.Id, LocationId = line.LocationId, LotNumber = a.LotNumber, Quantity = a.Quantity, IsIncrease = false }));
        if (shortfall > 0) errors.Add($"Only {StockService.Fmt(line.Quantity - shortfall)} of {StockService.Fmt(line.Quantity)} is available in usable lots; short by {StockService.Fmt(shortfall)}.");
    }

    private async Task<StockDocumentPage> PageAsync(StockDocumentForm form, StockDocumentStatus status, string? number, List<string> errors)
    {
        var items = await db.Items.AsNoTracking().Where(i => i.IsStockTracked && i.IsActive).OrderBy(i => i.Code)
            .Select(i => new StockItemOption { Id = i.Id, Text = i.Code + " - " + i.Name, Tracking = i.TrackingType, Expiry = i.IsExpiryTracked }).ToListAsync();
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Code)
            .Select(w => new SelectListItem(w.Code + " - " + w.Name, w.Id.ToString())).ToListAsync();
        var locations = await db.Locations.AsNoTracking().Where(l => l.IsActive && l.Warehouse!.IsActive).OrderBy(l => l.Warehouse!.Code).ThenBy(l => l.Code)
            .Select(l => new SelectListItem(l.Warehouse!.Code + "/" + l.Code + (l.IsQuarantine ? " (quarantine)" : ""), l.Id.ToString())).ToListAsync();
        return new StockDocumentPage
        {
            Form = form, Status = status, Number = number, Errors = errors, Items = items, Warehouses = warehouses, Locations = locations,
            Controller = ControllerName, Title = form.Type == StockDocumentType.Opening ? "opening balance" : Singular, ShowCost = ShowCost,
        };
    }
}

internal static class StringExtensions
{
    public static string FirstCharToUpper(this string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

public class ReceiptsController(ErpDbContext db, StockService stock, IUserContext user) : StockDocumentsController(db, stock, user)
{
    protected override StockDocumentType[] Types => [StockDocumentType.Receipt, StockDocumentType.Opening];
    protected override string Title => "Receipts";
    protected override string Singular => "receipt";
}

public class IssuesController(ErpDbContext db, StockService stock, IUserContext user) : StockDocumentsController(db, stock, user)
{
    protected override StockDocumentType[] Types => [StockDocumentType.Issue];
    protected override string Title => "Issues";
    protected override string Singular => "issue";
}

public class TransfersController(ErpDbContext db, StockService stock, IUserContext user) : StockDocumentsController(db, stock, user)
{
    protected override StockDocumentType[] Types => [StockDocumentType.Transfer];
    protected override string Title => "Transfers";
    protected override string Singular => "transfer";
}

public class AdjustmentsController(ErpDbContext db, StockService stock, IUserContext user) : StockDocumentsController(db, stock, user)
{
    protected override StockDocumentType[] Types => [StockDocumentType.Adjustment];
    protected override string Title => "Adjustments";
    protected override string Singular => "adjustment";
}
