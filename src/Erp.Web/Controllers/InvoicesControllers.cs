using Erp.Domain.Purchasing;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public record GrnOption(int Id, string Label, decimal Avail, decimal Price);

public class InvPage
{
    public required InvoiceInput Form { get; init; }
    public string? Number { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<SelectListItem> Suppliers { get; init; } = [];
    public List<GrnOption> GrnLines { get; init; } = [];
    public List<SelectListItem> Categories { get; init; } = [];
    public List<SelectListItem> Taxes { get; init; } = [];
    public bool IsExpense { get; init; }
}

public class InvDetails
{
    public required SupplierInvoice Inv { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number, DateOnly Date, decimal Amount, PaymentStatus Status)> Payments { get; init; } = [];
    public bool CanApprove { get; init; }
    public string? ApproveHint { get; init; }
}

public abstract class InvoicesControllerBase(ErpDbContext db, IUserContext ctx, PayablesService pay, PurchasingService svc, ApprovalPolicy policy, InvoiceType type) : PurchBaseController(db, ctx)
{
    protected PayablesService Pay => pay;
    protected ApprovalPolicy Policy => policy;
    protected string Prefix => type == InvoiceType.Expense ? "Expense invoices" : "Supplier invoices";

    private IQueryable<SupplierInvoice> Filter(string? search, string? status, int? supplierId)
    {
        var q = Db.SupplierInvoices.AsNoTracking().Where(i => i.Type == type);
        if (Enum.TryParse<InvoiceStatus>(status, out var st)) q = q.Where(i => i.Status == st);
        if (supplierId is int s) q = q.Where(i => i.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(i => i.Number.Contains(search) || i.SupplierInvoiceNumber.Contains(search) || i.Supplier!.Name.Contains(search));
        return q;
    }

    private static readonly string[] Heads = ["Invoice", "Supplier", "Supplier invoice no.", "Date", "Due", "Total", "Paid", "Status"];

    public async Task<IActionResult> Index(string? search, string? status, int? supplierId, int page = 1)
    {
        var q = Filter(search, status, supplierId);
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(i => i.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(i => new { i.Id, i.Number, Supplier = i.Supplier!.Name, i.SupplierInvoiceNumber, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, i.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = Prefix, FileName = type == InvoiceType.Expense ? "expense-invoices" : "supplier-invoices", Headers = Heads, AmountColumns = [5, 6],
            Rows = list.Select(i => new object?[] { i.Number, i.Supplier, i.SupplierInvoiceNumber, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, Pretty(i.Status) }).ToList(),
            RowLinks = list.Select(i => (string?)$"/{ControllerName}/Details/{i.Id}").ToList(),
        };
        return ListView(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Payables", Search = search, Status = status, StatusNames = StatusNames<InvoiceStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.PayablesManage), CreateText = type == InvoiceType.Expense ? "New expense invoice" : "New supplier invoice", SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId),
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? supplierId)
    {
        var list = await Filter(search, status, supplierId).OrderByDescending(i => i.Id)
            .Select(i => new { i.Number, Supplier = i.Supplier!.Name, i.SupplierInvoiceNumber, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, i.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = type == InvoiceType.Expense ? "expense-invoices" : "supplier-invoices", Headers = Heads, AmountColumns = [5, 6],
            Rows = list.Select(i => new object?[] { i.Number, i.Supplier, i.SupplierInvoiceNumber, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, Pretty(i.Status) }).ToList(),
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var inv = await Db.SupplierInvoices.AsNoTracking().Include(i => i.Supplier)
            .Include(i => i.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .Include(i => i.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.ExpenseCategory)
            .Include(i => i.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.GoodsReceiptLine).ThenInclude(g => g!.GoodsReceipt)
            .FirstOrDefaultAsync(i => i.Id == id && i.Type == type);
        if (inv is null) return NotFound();
        var pays = (await Db.PaymentAllocations.AsNoTracking().Where(a => a.SupplierInvoiceId == id)
            .Select(a => new { a.PaymentId, a.Payment!.Number, a.Payment.PaymentDate, a.Amount, a.Payment.Status }).ToListAsync())
            .Select(a => (a.PaymentId, a.Number, a.PaymentDate, a.Amount, a.Status)).ToList();
        string? hint = null; var can = false;
        if (type == InvoiceType.Expense && inv.Status == InvoiceStatus.PendingApproval && Ctx.Has(Permissions.PurchasingApprove))
        {
            if (string.Equals(inv.CreatedBy, User.Identity?.Name, StringComparison.OrdinalIgnoreCase)) hint = "You entered this invoice, so you cannot approve it.";
            else if (!policy.IsHigh(Ctx.Roles)) hint = $"Total is above {policy.Limit:N2}. An Administrator or Finance approver must approve it.";
            else can = true;
        }
        return View("~/Views/Shared/Doc/InvoiceDetails.cshtml", new InvDetails { Inv = inv, Events = await svc.HistoryAsync("API", id), Payments = pays, CanApprove = can, ApproveHint = hint });
    }

    private async Task<InvPage> PageAsync(InvoiceInput inp, string? number, List<string> errs)
    {
        var grn = new List<GrnOption>();
        if (type == InvoiceType.Supplier && inp.SupplierId > 0)
        {
            var own = (inp.Id is int iid ? await Db.SupplierInvoiceLines.AsNoTracking().Where(l => l.SupplierInvoiceId == iid && l.GoodsReceiptLineId != null && l.SupplierInvoice!.Status == InvoiceStatus.OnHold).ToListAsync() : [])
                .GroupBy(l => l.GoodsReceiptLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
            var lines = await Db.GoodsReceiptLines.AsNoTracking().Include(l => l.GoodsReceipt).Include(l => l.Item)
                .Where(l => l.GoodsReceipt!.SupplierId == inp.SupplierId && l.GoodsReceipt.Status == GoodsReceiptStatus.Posted).OrderBy(l => l.GoodsReceiptId).ThenBy(l => l.LineNo).ToListAsync();
            foreach (var l in lines)
            {
                var avail = l.Quantity - l.InvoicedQuantity - l.ReturnedQuantity + own.GetValueOrDefault(l.Id);
                if (avail > 0 || inp.Lines.Any(x => x.GoodsReceiptLineId == l.Id))
                    grn.Add(new GrnOption(l.Id, $"{l.GoodsReceipt!.Number} · {l.Item?.Code} · {l.Item?.Name}", Math.Max(0, avail), l.UnitPrice));
            }
        }
        return new InvPage
        {
            Form = inp, Number = number, Errors = errs, IsExpense = type == InvoiceType.Expense, GrnLines = grn,
            Suppliers = await SupplierOptions(inp.SupplierId), Categories = await Db.ExpenseCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Code).Select(c => new SelectListItem(c.Code + " - " + c.Name, c.Id.ToString())).ToListAsync(),
            Taxes = await TaxOptions(),
        };
    }

    [HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> Create(int? supplierId)
    {
        var inp = new InvoiceInput { Type = type, InvoiceDate = Today };
        if (supplierId is int s && s > 0)
        {
            var sup = await Db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s);
            if (sup != null) { inp.SupplierId = s; inp.PaymentTerm = sup.PaymentTerm; }
        }
        if (type == InvoiceType.Expense)
        {
            inp.Lines.Add(new InvoiceLineInput { TaxCodeId = await DefaultTaxAsync() });
            return View("~/Views/Shared/Doc/InvoiceForm.cshtml", await PageAsync(inp, null, []));
        }
        var page = await PageAsync(inp, null, []);
        foreach (var g in page.GrnLines.Where(x => x.Avail > 0))
            inp.Lines.Add(new InvoiceLineInput { GoodsReceiptLineId = g.Id, Quantity = g.Avail, UnitPrice = g.Price });
        return View("~/Views/Shared/Doc/InvoiceForm.cshtml", page);
    }

    private Task<int?> DefaultTaxAsync() => Db.TaxCodes.AsNoTracking().Where(t => t.IsDefault && t.IsActive).Select(t => (int?)t.Id).FirstOrDefaultAsync();

    [HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var inv = await Db.SupplierInvoices.AsNoTracking().Include(i => i.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(i => i.Id == id && i.Type == type);
        if (inv is null) return NotFound();
        if (!(inv.Status == InvoiceStatus.Draft || inv.Status == InvoiceStatus.OnHold && type == InvoiceType.Supplier))
        { Flash("Error", "This invoice can no longer be edited."); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new InvoiceInput
        {
            Id = id, Type = type, SupplierId = inv.SupplierId, SupplierInvoiceNumber = inv.SupplierInvoiceNumber, InvoiceDate = inv.InvoiceDate, DueDate = inv.DueDate, PaymentTerm = inv.PaymentTerm,
            Total = inv.Total, Note = inv.Note, RowVersion = inv.RowVersion,
            Lines = inv.Lines.OrderBy(l => l.LineNo).Select(l => new InvoiceLineInput { GoodsReceiptLineId = l.GoodsReceiptLineId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Description = l.Description, ExpenseCategoryId = l.ExpenseCategoryId, TaxCodeId = l.TaxCodeId }).ToList(),
        };
        return View("~/Views/Shared/Doc/InvoiceForm.cshtml", await PageAsync(inp, inv.Number, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesManage)]
    public Task<IActionResult> Create(InvoiceInput inp, string? cmd) => SaveAsync(inp, null, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesManage)]
    public Task<IActionResult> Edit(int id, InvoiceInput inp, string? cmd) => SaveAsync(inp, id, cmd);

    private async Task<IActionResult> SaveAsync(InvoiceInput inp, int? id, string? cmd)
    {
        inp.Id = id; inp.Type = type; inp.Lines ??= [];
        var number = id is int i ? await Db.SupplierInvoices.AsNoTracking().Where(x => x.Id == i).Select(x => x.Number).FirstOrDefaultAsync() : null;
        if (cmd == "addline")
        {
            inp.Lines.Add(new InvoiceLineInput { TaxCodeId = type == InvoiceType.Expense ? await DefaultTaxAsync() : null });
            return View("~/Views/Shared/Doc/InvoiceForm.cshtml", await PageAsync(inp, number, []));
        }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var ix) && ix >= 0 && ix < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(ix);
            return View("~/Views/Shared/Doc/InvoiceForm.cshtml", await PageAsync(inp, number, []));
        }
        var res = await Pay.SaveInvoiceAsync(inp, cmd == "submit");
        if (!res.Ok) return View("~/Views/Shared/Doc/InvoiceForm.cshtml", await PageAsync(inp, number, res.Errors));
        var inv = await Db.SupplierInvoices.AsNoTracking().FirstAsync(x => x.Id == res.Id);
        Flash("Success", cmd != "submit" ? $"Invoice {res.Number} saved." : inv.Status switch
        {
            InvoiceStatus.OnHold => $"Invoice {res.Number} is on hold: it does not match the purchase order. See the reasons below.",
            InvoiceStatus.PendingApproval => $"Invoice {res.Number} is pending approval.",
            _ => $"Invoice {res.Number} matched and is approved for payment.",
        });
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> Release(int id, string? reason, bool acceptVariance)
    {
        var res = await Pay.ReleaseAsync(id, reason, acceptVariance);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Invoice released for payment." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var res = await Pay.CancelInvoiceAsync(id, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Invoice cancelled." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> CheckNumber(int supplierId, string number, int? id)
    {
        var n = number?.Trim();
        var dup = await Db.SupplierInvoices.AsNoTracking().Where(i => i.SupplierId == supplierId && i.SupplierInvoiceNumber == n && i.Status != InvoiceStatus.Cancelled && i.Id != (id ?? 0)).Select(i => i.Number).FirstOrDefaultAsync();
        return Json(new { exists = dup != null, existing = dup });
    }
}

[HasPermission(Permissions.PayablesView)]
public class SupplierInvoicesController(ErpDbContext db, IUserContext ctx, PayablesService pay, PurchasingService svc, ApprovalPolicy policy)
    : InvoicesControllerBase(db, ctx, pay, svc, policy, InvoiceType.Supplier);

[HasPermission(Permissions.PayablesView)]
public class ExpenseInvoicesController(ErpDbContext db, IUserContext ctx, PayablesService pay, PurchasingService svc, ApprovalPolicy policy)
    : InvoicesControllerBase(db, ctx, pay, svc, policy, InvoiceType.Expense)
{
    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public async Task<IActionResult> Approve(int id)
    {
        var res = await Pay.ExpenseDecisionAsync(id, true, null, Policy.IsHigh(Ctx.Roles));
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Expense invoice approved for payment." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var res = await Pay.ExpenseDecisionAsync(id, false, reason, Policy.IsHigh(Ctx.Roles));
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Expense invoice rejected." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }
}
