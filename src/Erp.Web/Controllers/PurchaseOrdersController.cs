using Erp.Domain.Purchasing;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class PoPage
{
    public required PoInput Form { get; init; }
    public string? Number { get; init; }
    public int Revision { get; init; } = 1;
    public List<string> Errors { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<SelectListItem> Suppliers { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public List<SelectListItem> Taxes { get; init; } = [];
    public Dictionary<int, decimal> Received { get; init; } = [];
}

public class PoDetails
{
    public required PurchaseOrder Po { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number, GoodsReceiptStatus Status)> Receipts { get; init; } = [];
    public List<(int Id, string Number)> Invoices { get; init; } = [];
    public bool CanApprove { get; init; }
    public string? ApproveHint { get; init; }
    public bool Print { get; init; }
}

[HasPermission(Permissions.PurchasingView)]
public class PurchaseOrdersController(ErpDbContext db, IUserContext ctx, PurchasingService svc, ApprovalPolicy policy) : PurchBaseController(db, ctx)
{
    private IQueryable<PurchaseOrder> Filter(string? search, string? status, int? supplierId)
    {
        var q = Db.PurchaseOrders.AsNoTracking().AsQueryable();
        if (Enum.TryParse<PurchaseOrderStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (supplierId is int s) q = q.Where(p => p.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Supplier!.Name.Contains(search) || (p.SupplierReference != null && p.SupplierReference.Contains(search)));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? supplierId, int page = 1)
    {
        var q = Filter(search, status, supplierId);
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, p.Number, Supplier = p.Supplier!.Name, p.OrderDate, p.RequiredDate, p.Total, p.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Purchase orders", FileName = "purchase-orders",
            Headers = ["PO", "Supplier", "Order date", "Required", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Supplier, p.OrderDate, p.RequiredDate, p.Total, Pretty(p.Status) }).ToList(),
            RowLinks = list.Select(p => (string?)$"/PurchaseOrders/Details/{p.Id}").ToList(),
        };
        return ListView(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, Search = search, Status = status, StatusNames = StatusNames<PurchaseOrderStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.PurchasingManage), CreateText = "New purchase order", SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId),
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? supplierId)
    {
        var list = await Filter(search, status, supplierId).OrderByDescending(p => p.Id)
            .Select(p => new { p.Number, Supplier = p.Supplier!.Name, p.OrderDate, p.RequiredDate, p.Total, p.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "purchase-orders", Headers = ["PO", "Supplier", "Order date", "Required", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Supplier, p.OrderDate, p.RequiredDate, p.Total, Pretty(p.Status) }).ToList(),
        });
    }

    private async Task<PoDetails?> LoadDetails(int id, bool print)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Supplier).Include(p => p.Warehouse)
            .Include(p => p.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).ThenInclude(i => i!.UnitOfMeasure)
            .Include(p => p.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.TaxCode)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (po is null) return null;
        string? hint = null;
        var can = false;
        if (po.Status == PurchaseOrderStatus.PendingApproval && Ctx.Has(Permissions.PurchasingApprove))
        {
            var me = User.Identity?.Name;
            if (string.Equals(po.CreatedBy, me, StringComparison.OrdinalIgnoreCase) || string.Equals(po.SubmittedBy, me, StringComparison.OrdinalIgnoreCase))
                hint = "You created this document, so you cannot approve it.";
            else if (po.Total > policy.Limit && !policy.IsHigh(Ctx.Roles))
                hint = $"Total is above {policy.Limit:N2}. An Administrator or Finance approver must approve it.";
            else can = true;
        }
        var receipts = (await Db.GoodsReceipts.AsNoTracking().Where(g => g.PurchaseOrderId == id).OrderBy(g => g.Id).Select(g => new { g.Id, g.Number, g.Status }).ToListAsync()).Select(g => (g.Id, g.Number, g.Status)).ToList();
        var lineIds = po.Lines.Select(l => l.Id).ToList();
        var invoices = (await Db.SupplierInvoiceLines.AsNoTracking().Where(l => l.PurchaseOrderLineId != null && lineIds.Contains(l.PurchaseOrderLineId.Value) && l.SupplierInvoice!.Status != InvoiceStatus.Cancelled)
            .Select(l => new { l.SupplierInvoiceId, l.SupplierInvoice!.Number }).Distinct().ToListAsync()).Select(i => (i.SupplierInvoiceId, i.Number)).ToList();
        return new PoDetails { Po = po, Events = await svc.HistoryAsync("PO", id), Receipts = receipts, Invoices = invoices, CanApprove = can, ApproveHint = hint, Print = print };
    }

    public async Task<IActionResult> Details(int id)
    {
        var m = await LoadDetails(id, false);
        return m is null ? NotFound() : View(m);
    }

    public async Task<IActionResult> Print(int id)
    {
        if (!Ctx.HasAny(Permissions.PurchasingManage, Permissions.PurchasingApprove)) return Forbid();
        var m = await LoadDetails(id, true);
        if (m is null) return NotFound();
        if (m.Po.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected)
        {
            Flash("Error", "Only approved purchase orders can be printed.");
            return RedirectToAction(nameof(Details), new { id });
        }
        return View(m);
    }

    public IActionResult Pdf(int id) => RedirectToAction(nameof(Print), new { id });

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> LastPrice(int supplierId, int itemId, int? excludePoId)
    {
        var p = await svc.LastPriceAsync(supplierId, itemId, excludePoId);
        return Json(new { price = p });
    }

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Create(int? supplierId)
    {
        var inp = new PoInput { OrderDate = Today, RequiredDate = Today.AddDays(14), Lines = [new PoLineInput()] };
        if (supplierId is int s && await Db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s) is { } sup)
        {
            inp.SupplierId = s; inp.PaymentTerm = sup.PaymentTerm;
        }
        await DefaultTax(inp);
        return View("Form", await PageAsync(inp, null, 1, [], [], new()));
    }

    private async Task DefaultTax(PoInput inp)
    {
        var d = await Db.TaxCodes.AsNoTracking().Where(t => t.IsDefault && t.IsActive).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        foreach (var l in inp.Lines) if (l.TaxCodeId == 0 && d != null) l.TaxCodeId = d.Value;
    }

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == id);
        if (po is null) return NotFound();
        return await EditForm(po, false);
    }

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Revise(int id)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == id);
        if (po is null) return NotFound();
        return await EditForm(po, true);
    }

    private async Task<IActionResult> EditForm(PurchaseOrder po, bool revise)
    {
        var ok = revise ? po.Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived
                        : po.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.Rejected;
        if (!ok) { Flash("Error", revise ? "Only approved purchase orders can be revised." : "Approved purchase orders are locked. Use Revise to change them."); return RedirectToAction(nameof(Details), new { id = po.Id }); }
        var inp = new PoInput
        {
            Id = po.Id, SupplierId = po.SupplierId, OrderDate = po.OrderDate, RequiredDate = po.RequiredDate, WarehouseId = po.WarehouseId, PaymentTerm = po.PaymentTerm,
            SupplierReference = po.SupplierReference, Note = po.Note, InternalNote = po.InternalNote, RequisitionId = po.RequisitionId, RowVersion = po.RowVersion,
            Lines = po.Lines.OrderBy(l => l.LineNo).Select(l => new PoLineInput { Id = l.Id, ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId, RequiredDate = l.RequiredDate }).ToList(),
        };
        if (inp.Lines.Count == 0) inp.Lines.Add(new PoLineInput());
        await DefaultTax(inp);
        var rec = po.Lines.ToDictionary(l => l.Id, l => l.ReceivedQuantity);
        ViewData["Revise"] = revise;
        return View("Form", await PageAsync(inp, po.Number, po.Revision, [], [], rec));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Create(PoInput inp, string? cmd) => SaveAsync(inp, null, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Edit(int id, PoInput inp, string? cmd) => SaveAsync(inp, id, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Revise(int id, PoInput inp, string? cmd) => SaveAsync(inp, id, "revise:" + cmd);

    private async Task<IActionResult> SaveAsync(PoInput inp, int? id, string? cmd)
    {
        inp.Id = id;
        inp.Lines ??= [];
        var revise = cmd?.StartsWith("revise:") == true;
        if (revise) cmd = cmd![7..];
        ViewData["Revise"] = revise;
        var number = id is int i ? await Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == i).Select(p => p.Number).FirstOrDefaultAsync() : null;
        var rev = id is int j ? await Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == j).Select(p => p.Revision).FirstOrDefaultAsync() : 1;
        var rec = id is int k ? await Db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == k).ToDictionaryAsync(l => l.Id, l => l.ReceivedQuantity) : new();
        if (cmd == "addline")
        {
            inp.Lines.Add(new PoLineInput()); await DefaultTax(inp);
            return View("Form", await PageAsync(inp, number, rev, [], [], rec));
        }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var ix) && ix >= 0 && ix < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(ix);
            if (inp.Lines.Count == 0) inp.Lines.Add(new PoLineInput());
            return View("Form", await PageAsync(inp, number, rev, [], [], rec));
        }
        var mode = revise ? "revise" : cmd == "submit" ? "submit" : "save";
        var res = await svc.SavePoAsync(inp, mode);
        if (!res.Ok) return View("Form", await PageAsync(inp, number, rev, res.Errors, [], rec));
        Flash("Success", mode switch { "submit" => $"Purchase order {res.Number} submitted for approval.", "revise" => $"Purchase order {res.Number} revised and sent for re-approval.", _ => $"Purchase order {res.Number} saved." });
        if (res.Warnings.Count > 0) Flash("Warning", string.Join(" ", res.Warnings));
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    private async Task<PoPage> PageAsync(PoInput inp, string? number, int rev, List<string> errs, List<string> warns, Dictionary<int, decimal> rec) => new()
    {
        Form = inp, Number = number, Revision = rev, Errors = errs, Warnings = warns, Received = rec,
        Suppliers = await SupplierOptions(inp.SupplierId), Warehouses = await WarehouseOptions(), Items = await ItemOptions(), Taxes = await TaxOptions(),
    };

    private async Task<IActionResult> Act(int id, string action, string? reason, string ok)
    {
        var res = await svc.PoActionAsync(id, action, reason, policy.IsHigh(Ctx.Roles));
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Submit(int id)
    {
        var po = await Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == id);
        if (po is null) return NotFound();
        if (po.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Rejected)) { Flash("Error", "Only draft or rejected purchase orders can be submitted."); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new PoInput
        {
            Id = po.Id, SupplierId = po.SupplierId, OrderDate = po.OrderDate, RequiredDate = po.RequiredDate, WarehouseId = po.WarehouseId, PaymentTerm = po.PaymentTerm,
            SupplierReference = po.SupplierReference, Note = po.Note, InternalNote = po.InternalNote, RequisitionId = po.RequisitionId, RowVersion = po.RowVersion,
            Lines = po.Lines.OrderBy(l => l.LineNo).Select(l => new PoLineInput { Id = l.Id, ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId, RequiredDate = l.RequiredDate }).ToList(),
        };
        var res = await svc.SavePoAsync(inp, "submit");
        if (!res.Ok) Flash("Error", string.Join(" ", res.Errors)); else Flash("Success", $"Purchase order {res.Number} submitted for approval.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Recall(int id) => Act(id, "recall", null, "Purchase order recalled to draft.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Send(int id) => Act(id, "send", null, "Purchase order marked as sent to the supplier.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Close(int id) => Act(id, "close", null, "Purchase order closed.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> CloseShort(int id, string? reason) => Act(id, "closeshort", reason, "Purchase order closed short.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Cancel(int id, string? reason) => Act(id, "cancel", reason, "Purchase order cancelled.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public Task<IActionResult> Approve(int id) => Act(id, "approve", null, "Purchase order approved.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public Task<IActionResult> Reject(int id, string? reason) => Act(id, "reject", reason, "Purchase order rejected.");
}
