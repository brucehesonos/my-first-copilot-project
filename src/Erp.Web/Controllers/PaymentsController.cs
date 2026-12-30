using Erp.Domain.Purchasing;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public record PayRow(int? InvoiceId, int? DebitNoteId, string Number, string? Ref, DateOnly Due, decimal Open, bool Disabled, string? Hint);

public class PayPage
{
    public required PaymentInput Form { get; init; }
    public List<SelectListItem> Suppliers { get; init; } = [];
    public List<PayRow> Rows { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public class PayDetails
{
    public required Payment Pay { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public Dictionary<int, string> InvoiceNumbers { get; init; } = [];
    public Dictionary<int, string> NoteNumbers { get; init; } = [];
}

[HasPermission(Permissions.PayablesView)]
public class PaymentsController(ErpDbContext db, IUserContext ctx, PayablesService pay, PurchasingService svc) : PurchBaseController(db, ctx)
{
    private IQueryable<Payment> Filter(string? search, string? status, int? supplierId)
    {
        var q = Db.Payments.AsNoTracking().AsQueryable();
        if (Enum.TryParse<PaymentStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (supplierId is int s) q = q.Where(p => p.SupplierId == s);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || (p.Reference != null && p.Reference.Contains(search)));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? supplierId, int page = 1)
    {
        var q = Filter(search, status, supplierId);
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, p.Number, Supplier = p.Supplier!.Name, p.PaymentDate, p.Method, p.Reference, p.Amount, p.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Payments", FileName = "payments", Headers = ["Payment", "Supplier", "Date", "Method", "Reference", "Amount", "Status"], AmountColumns = [5],
            Rows = list.Select(p => new object?[] { p.Number, p.Supplier, p.PaymentDate, Pretty(p.Method), p.Reference, p.Amount, p.Status.ToString() }).ToList(),
            RowLinks = list.Select(p => (string?)$"/Payments/Details/{p.Id}").ToList(),
        };
        return ListView(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Payables", Search = search, Status = status, StatusNames = StatusNames<PaymentStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.PayablesPay), CreateText = "New payment", SupplierId = supplierId, Suppliers = await SupplierOptions(supplierId),
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? supplierId)
    {
        var list = await Filter(search, status, supplierId).OrderByDescending(p => p.Id)
            .Select(p => new { p.Number, Supplier = p.Supplier!.Name, p.PaymentDate, p.Method, p.Reference, p.Amount, p.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "payments", Headers = ["Payment", "Supplier", "Date", "Method", "Reference", "Amount", "Status"], AmountColumns = [5],
            Rows = list.Select(p => new object?[] { p.Number, p.Supplier, p.PaymentDate, Pretty(p.Method), p.Reference, p.Amount, p.Status.ToString() }).ToList(),
        });
    }

    private async Task<PayPage> PageAsync(PaymentInput inp, List<string> errs)
    {
        var rows = new List<PayRow>();
        if (inp.SupplierId > 0)
        {
            var me = User.Identity?.Name;
            var invs = await Db.SupplierInvoices.AsNoTracking().Where(i => i.SupplierId == inp.SupplierId && (i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.PartiallyPaid))
                .OrderBy(i => i.DueDate).ToListAsync();
            foreach (var i in invs)
            {
                var own = string.Equals(i.CreatedBy, me, StringComparison.OrdinalIgnoreCase);
                rows.Add(new PayRow(i.Id, null, i.Number, i.SupplierInvoiceNumber, i.DueDate, i.Open, own, own ? "You entered this invoice; someone else must pay it." : null));
            }
            var dns = await Db.DebitNotes.AsNoTracking().Where(d => d.SupplierId == inp.SupplierId && d.Status != DebitNoteStatus.Applied).OrderBy(d => d.Date).ToListAsync();
            foreach (var d in dns) rows.Add(new PayRow(null, d.Id, d.Number, "Debit note", d.Date, d.Open, false, null));
        }
        return new PayPage { Form = inp, Suppliers = await SupplierOptions(inp.SupplierId), Rows = rows, Errors = errs };
    }

    [HasPermission(Permissions.PayablesPay)]
    public async Task<IActionResult> Create(int? supplierId) =>
        View("Form", await PageAsync(new PaymentInput { SupplierId = supplierId ?? 0, PaymentDate = Today, Method = PaymentMethod.BankTransfer }, []));

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesPay)]
    public async Task<IActionResult> Create(PaymentInput inp)
    {
        inp.Lines ??= [];
        var res = await pay.PostPaymentAsync(inp);
        if (!res.Ok) return View("Form", await PageAsync(inp, res.Errors));
        Flash("Success", $"Payment {res.Number} posted.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var p = await Db.Payments.AsNoTracking().Include(x => x.Supplier).Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        var iids = p.Allocations.Where(a => a.SupplierInvoiceId != null).Select(a => a.SupplierInvoiceId!.Value).ToList();
        var dids = p.Allocations.Where(a => a.DebitNoteId != null).Select(a => a.DebitNoteId!.Value).ToList();
        return View(new PayDetails
        {
            Pay = p, Events = await svc.HistoryAsync("PAY", id),
            InvoiceNumbers = await Db.SupplierInvoices.AsNoTracking().Where(i => iids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number),
            NoteNumbers = await Db.DebitNotes.AsNoTracking().Where(d => dids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number),
        });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesPay)]
    public async Task<IActionResult> Void(int id, string? reason)
    {
        var res = await pay.VoidPaymentAsync(id, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? "Payment voided. Invoices are open again." : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }
}
