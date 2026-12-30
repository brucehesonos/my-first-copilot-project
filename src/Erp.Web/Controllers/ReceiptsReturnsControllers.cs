using Erp.Domain.Inventory;
using Erp.Domain.Purchasing;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class GrnPage
{
    public required GrnInput Form { get; init; }
    public required PurchaseOrder Po { get; init; }
    public List<SelectListItem> Locations { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public class GrnDetails
{
    public required GoodsReceipt Grn { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number)> Returns { get; init; } = [];
    public bool CanReverse { get; init; }
}

public class SelectPoModel
{
    public List<(int Id, string Number, string Supplier, DateOnly Required, string Status)> Orders { get; init; } = [];
}

[HasPermission(Permissions.PurchasingView)]
public class GoodsReceiptsController(ErpDbContext db, IUserContext ctx, PurchasingService svc) : PurchBaseController(db, ctx)
{
    private IQueryable<GoodsReceipt> Filter(string? search, string? status, int? supplierId)
    {
        var q = Db.GoodsReceipts.AsNoTracking().AsQueryable();
        if (Enum.TryParse<GoodsReceiptStatus>(status, out var st)) q = q.Where(g => g.Status == st);
        if (supplierId is int s) q = q.Where(g => g.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(g => g.Number.Contains(search) || g.DeliveryNote.Contains(search) || g.PurchaseOrder!.Number.Contains(search));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? supplierId, int page = 1)
    {
        var q = Filter(search, status, supplierId);
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(g => g.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(g => new { g.Id, g.Number, Po = g.PurchaseOrder!.Number, Supplier = g.Supplier!.Name, g.ReceiptDate, g.DeliveryNote, g.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Goods receipts", FileName = "goods-receipts", Headers = ["Receipt", "PO", "Supplier", "Date", "Delivery note", "Status"],
            Rows = list.Select(g => new object?[] { g.Number, g.Po, g.Supplier, g.ReceiptDate, g.DeliveryNote, g.Status.ToString() }).ToList(),
            RowLinks = list.Select(g => (string?)$"/GoodsReceipts/Details/{g.Id}").ToList(),
        };
        return ListView(new DocListModel
        {
            Data = data, ControllerName = ControllerName, Search = search, Status = status, StatusNames = StatusNames<GoodsReceiptStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.InventoryManage), CreateText = "Receive goods", CreateAction = "SelectPo", SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId),
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? supplierId)
    {
        var list = await Filter(search, status, supplierId).OrderByDescending(g => g.Id)
            .Select(g => new { g.Number, Po = g.PurchaseOrder!.Number, Supplier = g.Supplier!.Name, g.ReceiptDate, g.DeliveryNote, g.Status }).ToListAsync();
        return ExportCsv(new ReportData { FileName = "goods-receipts", Headers = ["Receipt", "PO", "Supplier", "Date", "Delivery note", "Status"], Rows = list.Select(g => new object?[] { g.Number, g.Po, g.Supplier, g.ReceiptDate, g.DeliveryNote, g.Status.ToString() }).ToList() });
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> SelectPo()
    {
        var list = await Db.PurchaseOrders.AsNoTracking()
            .Where(p => p.Status == PurchaseOrderStatus.Approved || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived)
            .OrderBy(p => p.RequiredDate).Select(p => new { p.Id, p.Number, Supplier = p.Supplier!.Name, p.RequiredDate, p.Status }).ToListAsync();
        return View(new SelectPoModel { Orders = list.Select(p => (p.Id, p.Number, p.Supplier, p.RequiredDate, Pretty(p.Status))).ToList() });
    }

    private async Task<GrnPage?> PageAsync(GrnInput inp, List<string> errs)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Supplier).Include(p => p.Warehouse)
            .Include(p => p.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .FirstOrDefaultAsync(p => p.Id == inp.PurchaseOrderId);
        if (po is null) return null;
        var locs = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == po.WarehouseId && l.IsActive).OrderBy(l => l.Code)
            .Select(l => new SelectListItem(l.Code + (l.Name != null ? " - " + l.Name : ""), l.Id.ToString())).ToListAsync();
        return new GrnPage { Form = inp, Po = po, Locations = locs, Errors = errs };
    }

    [HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(int poId)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == poId);
        if (po is null) return NotFound();
        if (po.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived))
        { Flash("Error", "Goods can only be received against an approved purchase order."); return RedirectToAction("Details", "PurchaseOrders", new { id = poId }); }
        var defLoc = await Db.Locations.AsNoTracking().Where(l => l.WarehouseId == po.WarehouseId && l.IsActive).OrderByDescending(l => l.IsDefault).Select(l => (int?)l.Id).FirstOrDefaultAsync();
        var inp = new GrnInput
        {
            PurchaseOrderId = poId, ReceiptDate = Today,
            Lines = po.Lines.OrderBy(l => l.LineNo).Where(l => l.Outstanding > 0)
                .Select(l => new GrnLineInput { PurchaseOrderLineId = l.Id, Quantity = l.Outstanding, LocationId = defLoc }).ToList(),
        };
        return View("Form", await PageAsync(inp, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Create(GrnInput inp)
    {
        inp.Lines ??= [];
        var res = await svc.PostGrnAsync(inp);
        if (!res.Ok)
        {
            var page = await PageAsync(inp, res.Errors);
            return page is null ? NotFound() : View("Form", page);
        }
        Flash("Success", $"Goods receipt {res.Number} posted. Stock has been updated.");
        if (res.Warnings.Count > 0) Flash("Warning", string.Join(" ", res.Warnings));
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await Db.GoodsReceipts.AsNoTracking().Include(x => x.PurchaseOrder).Include(x => x.Supplier).Include(x => x.Warehouse)
            .Include(x => x.StockDocument).Include(x => x.ReversalStockDocument)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Location)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (g is null) return NotFound();
        var rets = (await Db.SupplierReturns.AsNoTracking().Where(r => r.GoodsReceiptId == id).Select(r => new { r.Id, r.Number }).ToListAsync()).Select(r => (r.Id, r.Number)).ToList();
        return View(new GrnDetails { Grn = g, Events = await svc.HistoryAsync("GRN", id), Returns = rets, CanReverse = Ctx.Has(Permissions.InventoryManage) && g.Status == GoodsReceiptStatus.Posted });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.InventoryManage)]
    public async Task<IActionResult> Reverse(int id, string? reason)
    {
        var res = await svc.ReverseGrnAsync(id, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Goods receipt reversed. Stock has been reduced." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }
}

public class ReturnPage
{
    public required ReturnInput Form { get; init; }
    public required GoodsReceipt Grn { get; init; }
    public List<string> Errors { get; init; } = [];
}

public class ReturnDetails
{
    public required SupplierReturn Ret { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
}

[HasPermission(Permissions.PurchasingView)]
public class SupplierReturnsController(ErpDbContext db, IUserContext ctx, PurchasingService svc) : PurchBaseController(db, ctx)
{
    public async Task<IActionResult> Index(string? search, int? supplierId, int page = 1)
    {
        var q = Db.SupplierReturns.AsNoTracking().AsQueryable();
        if (supplierId is int s) q = q.Where(r => r.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(r => r.Number.Contains(search) || r.GoodsReceipt!.Number.Contains(search));
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(r => r.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(r => new { r.Id, r.Number, Grn = r.GoodsReceipt!.Number, Supplier = r.Supplier!.Name, r.ReturnDate, r.Reason }).ToListAsync();
        var data = new ReportData
        {
            Title = "Supplier returns", FileName = "supplier-returns", Headers = ["Return", "Receipt", "Supplier", "Date", "Reason"],
            Rows = list.Select(r => new object?[] { r.Number, r.Grn, r.Supplier, r.ReturnDate, Pretty(r.Reason) }).ToList(),
            RowLinks = list.Select(r => (string?)$"/SupplierReturns/Details/{r.Id}").ToList(),
        };
        return ListView(new DocListModel { Data = data, ControllerName = ControllerName, Search = search, Page = page, TotalPages = pages, SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId) });
    }

    public async Task<IActionResult> Export(string? search, int? supplierId)
    {
        var q = Db.SupplierReturns.AsNoTracking().AsQueryable();
        if (supplierId is int s) q = q.Where(r => r.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(r => r.Number.Contains(search) || r.GoodsReceipt!.Number.Contains(search));
        var list = await q.OrderByDescending(r => r.Id).Select(r => new { r.Number, Grn = r.GoodsReceipt!.Number, Supplier = r.Supplier!.Name, r.ReturnDate, r.Reason }).ToListAsync();
        return ExportCsv(new ReportData { FileName = "supplier-returns", Headers = ["Return", "Receipt", "Supplier", "Date", "Reason"], Rows = list.Select(r => new object?[] { r.Number, r.Grn, r.Supplier, r.ReturnDate, Pretty(r.Reason) }).ToList() });
    }

    private async Task<ReturnPage?> PageAsync(ReturnInput inp, List<string> errs)
    {
        var g = await Db.GoodsReceipts.AsNoTracking().Include(x => x.Supplier).Include(x => x.PurchaseOrder)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).FirstOrDefaultAsync(x => x.Id == inp.GoodsReceiptId);
        return g is null ? null : new ReturnPage { Form = inp, Grn = g, Errors = errs };
    }

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Create(int grnId)
    {
        var g = await Db.GoodsReceipts.AsNoTracking().Include(x => x.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(x => x.Id == grnId);
        if (g is null) return NotFound();
        if (g.Status != GoodsReceiptStatus.Posted) { Flash("Error", "A reversed goods receipt cannot be returned."); return RedirectToAction("Details", "GoodsReceipts", new { id = grnId }); }
        var inp = new ReturnInput
        {
            GoodsReceiptId = grnId, ReturnDate = Today,
            Lines = g.Lines.OrderBy(l => l.LineNo).Select(l => new ReturnLineInput { GoodsReceiptLineId = l.Id, Quantity = 0 }).ToList(),
        };
        return View("Form", await PageAsync(inp, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Create(ReturnInput inp)
    {
        inp.Lines ??= [];
        var res = await svc.PostReturnAsync(inp);
        if (!res.Ok)
        {
            var page = await PageAsync(inp, res.Errors);
            return page is null ? NotFound() : View("Form", page);
        }
        Flash("Success", $"Supplier return {res.Number} posted and a debit note was created.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await Db.SupplierReturns.AsNoTracking().Include(x => x.GoodsReceipt).Include(x => x.Supplier).Include(x => x.DebitNote)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).FirstOrDefaultAsync(x => x.Id == id);
        return r is null ? NotFound() : View(new ReturnDetails { Ret = r, Events = await svc.HistoryAsync("RTN", id) });
    }
}

public class DebitNoteDetails
{
    public required DebitNote Note { get; init; }
    public List<(int Id, string Number)> Returns { get; init; } = [];
    public List<(int PaymentId, string Payment, string? Invoice, decimal Amount, PaymentStatus Status)> Applications { get; init; } = [];
}

public class DebitNotesController(ErpDbContext db, IUserContext ctx) : PurchBaseController(db, ctx)
{
    private bool CanView => Ctx.HasAny(Permissions.PayablesView, Permissions.PurchasingManage);

    public async Task<IActionResult> Index(string? search, int? supplierId, int page = 1)
    {
        if (!CanView) return Forbid();
        var q = Db.DebitNotes.AsNoTracking().AsQueryable();
        if (supplierId is int s) q = q.Where(d => d.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(d => d.Number.Contains(search));
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(d => d.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(d => new { d.Id, d.Number, Supplier = d.Supplier!.Name, d.Date, d.Total, d.AppliedAmount, d.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Debit notes", FileName = "debit-notes", Headers = ["Debit note", "Supplier", "Date", "Total", "Applied", "Status"], AmountColumns = [3, 4],
            Rows = list.Select(d => new object?[] { d.Number, d.Supplier, d.Date, d.Total, d.AppliedAmount, Pretty(d.Status) }).ToList(),
            RowLinks = list.Select(d => (string?)$"/DebitNotes/Details/{d.Id}").ToList(),
        };
        return ListView(new DocListModel { Data = Visible(data), ControllerName = ControllerName, PreTitle = "Payables", Search = search, Page = page, TotalPages = pages, SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId) });
    }

    public async Task<IActionResult> Export(string? search, int? supplierId)
    {
        if (!CanView) return Forbid();
        var q = Db.DebitNotes.AsNoTracking().AsQueryable();
        if (supplierId is int s) q = q.Where(d => d.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(d => d.Number.Contains(search));
        var list = await q.OrderByDescending(d => d.Id).Select(d => new { d.Number, Supplier = d.Supplier!.Name, d.Date, d.Total, d.AppliedAmount, d.Status }).ToListAsync();
        return ExportCsv(new ReportData { FileName = "debit-notes", Headers = ["Debit note", "Supplier", "Date", "Total", "Applied", "Status"], AmountColumns = [3, 4], Rows = list.Select(d => new object?[] { d.Number, d.Supplier, d.Date, d.Total, d.AppliedAmount, Pretty(d.Status) }).ToList() });
    }

    public async Task<IActionResult> Details(int id)
    {
        if (!CanView) return Forbid();
        var n = await Db.DebitNotes.AsNoTracking().Include(d => d.Supplier).FirstOrDefaultAsync(d => d.Id == id);
        if (n is null) return NotFound();
        var rets = (await Db.SupplierReturns.AsNoTracking().Where(r => r.DebitNoteId == id).Select(r => new { r.Id, r.Number }).ToListAsync()).Select(r => (r.Id, r.Number)).ToList();
        var apps = (await Db.PaymentAllocations.AsNoTracking().Where(a => a.DebitNoteId == id)
            .Select(a => new { a.PaymentId, Pay = a.Payment!.Number, a.Payment.Status, a.Amount }).ToListAsync())
            .Select(a => (a.PaymentId, a.Pay, (string?)null, -a.Amount, a.Status)).ToList();
        return View(new DebitNoteDetails { Note = n, Returns = rets, Applications = apps });
    }
}
