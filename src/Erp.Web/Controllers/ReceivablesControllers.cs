using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Infrastructure.Sales;
using Erp.Web.Security;
using Erp.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using InvoiceInput = Erp.Infrastructure.Sales.InvoiceInput;

namespace Erp.Web.Controllers;

public class InvSelectModel
{
    public int? CustomerId { get; init; }
    public List<SelectListItem> Customers { get; init; } = [];
    public List<(int Id, string Number, string So, DateOnly ShipDate, decimal Remaining)> Shipments { get; init; } = [];
}

public class InvFormPage
{
    public required InvoiceInput Form { get; init; }
    public bool IsService { get; init; }
    public string CustomerName { get; init; } = "";
    public List<(int Id, string Number)> Shipments { get; init; } = [];
    public Dictionary<int, (string Item, string Shipment, decimal Remaining, decimal UnitPrice, decimal TaxRate)> Lines { get; init; } = [];
    public List<SelectListItem> Customers { get; init; } = [];
    public List<SelectListItem> Categories { get; init; } = [];
    public List<SelectListItem> Taxes { get; init; } = [];
    public List<string> Errors { get; init; } = [];
    public decimal Tolerance { get; init; }
}

public class CustInvDetails
{
    public required CustomerInvoice Inv { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number)> Shipments { get; init; } = [];
    public List<(int Id, string Number, decimal Amount, ReceiptStatus Status)> Payments { get; init; } = [];
    public List<(int Id, string Number, decimal Amount)> Credits { get; init; } = [];
}

[HasPermission(Permissions.ReceivablesView)]
public class CustomerInvoicesController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ReceivablesService svc) : SalesBaseController(db, ctx, policy)
{
    private static string Num(CustomerInvoice i) => string.IsNullOrEmpty(i.Number) ? "Draft" : i.Number;

    private IQueryable<CustomerInvoice> Filter(string? search, string? status, int? customerId)
    {
        var q = Db.CustomerInvoices.AsNoTracking().AsQueryable();
        if (Enum.TryParse<CustomerInvoiceStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Customer!.Name.Contains(search) || (p.Reference != null && p.Reference.Contains(search)));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? customerId, int page = 1)
    {
        var q = Filter(search, status, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, p.Number, Customer = p.Customer!.Name, p.InvoiceDate, p.DueDate, p.Total, Open = p.Total - p.PaidAmount - p.CreditedAmount, p.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Customer invoices", FileName = "customer-invoices", Headers = ["Invoice", "Customer", "Date", "Due", "Total", "Open", "Status"], AmountColumns = [4, 5],
            Rows = list.Select(p => new object?[] { string.IsNullOrEmpty(p.Number) ? "Draft" : p.Number, p.Customer, p.InvoiceDate, p.DueDate, p.Total, p.Status == CustomerInvoiceStatus.Cancelled ? 0m : p.Open, Pretty(p.Status) }).ToList(),
            RowLinks = list.Select(p => (string?)$"/CustomerInvoices/Details/{p.Id}").ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Receivables", Search = search, Status = status, StatusNames = StatusNames<CustomerInvoiceStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.ReceivablesManage), CreateText = "Invoice shipments", CreateAction = "SelectShipments", SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? customerId)
    {
        var list = await Filter(search, status, customerId).OrderByDescending(p => p.Id)
            .Select(p => new { p.Number, Customer = p.Customer!.Name, p.InvoiceDate, p.DueDate, p.Total, Open = p.Total - p.PaidAmount - p.CreditedAmount, p.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "customer-invoices", Headers = ["Invoice", "Customer", "Date", "Due", "Total", "Open", "Status"], AmountColumns = [4, 5],
            Rows = list.Select(p => new object?[] { string.IsNullOrEmpty(p.Number) ? "Draft" : p.Number, p.Customer, p.InvoiceDate, p.DueDate, p.Total, p.Status == CustomerInvoiceStatus.Cancelled ? 0m : p.Open, Pretty(p.Status) }).ToList(),
        });
    }

    [HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> SelectShipments(int? customerId)
    {
        var rows = new List<(int, string, string, DateOnly, decimal)>();
        if (customerId is int c)
        {
            var list = await Db.Shipments.AsNoTracking().Where(s => s.CustomerId == c && s.Status == ShipmentStatus.Posted && s.Lines.Any(l => l.Quantity - l.ReturnedQuantity - l.InvoicedQuantity > 0))
                .OrderBy(s => s.ShipDate).Select(s => new { s.Id, s.Number, So = s.SalesOrder!.Number, s.ShipDate, Rem = s.Lines.Sum(l => l.Quantity - l.ReturnedQuantity - l.InvoicedQuantity) }).ToListAsync();
            rows = list.Select(s => (s.Id, s.Number, s.So, s.ShipDate, s.Rem)).ToList();
        }
        return View(new InvSelectModel { CustomerId = customerId, Customers = await CustomerOptions(customerId), Shipments = rows });
    }

    private async Task<InvFormPage> PageAsync(InvoiceInput inp, bool service, List<string> errs)
    {
        var page = new InvFormPage
        {
            Form = inp, IsService = service, Errors = errs, Tolerance = Policy.Tolerance,
            Customers = await CustomerOptions(inp.CustomerId), Categories = await Db.RevenueCategories.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Name).Select(r => new SelectListItem(r.Name, r.Id.ToString())).ToListAsync(),
            Taxes = await TaxOptions(),
        };
        if (service) return page;
        var ships = await Db.Shipments.AsNoTracking().Where(s => inp.ShipmentIds.Contains(s.Id)).Include(s => s.Lines).ThenInclude(l => l.Item).ToListAsync();
        var lines = new Dictionary<int, (string, string, decimal, decimal, decimal)>();
        foreach (var s in ships) foreach (var l in s.Lines.Where(l => !l.IsDeleted)) lines[l.Id] = ($"{l.Item?.Code} - {l.Item?.Name}", s.Number, l.Quantity - l.ReturnedQuantity - l.InvoicedQuantity, l.UnitPrice, l.TaxRate);
        return new InvFormPage
        {
            Form = inp, IsService = false, Errors = errs, Tolerance = Policy.Tolerance, Customers = page.Customers, Categories = page.Categories, Taxes = page.Taxes,
            Shipments = ships.Select(s => (s.Id, s.Number)).ToList(), Lines = lines,
            CustomerName = (await Db.Customers.AsNoTracking().Where(c => c.Id == inp.CustomerId).Select(c => c.Name).FirstOrDefaultAsync()) ?? "",
        };
    }

    [HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Create(int customerId, int[] shipmentIds)
    {
        var ships = await Db.Shipments.AsNoTracking().Include(s => s.Lines).Where(s => shipmentIds.Contains(s.Id)).ToListAsync();
        if (ships.Count == 0 || ships.Any(s => s.CustomerId != customerId)) { Flash("Error", "Select at least one shipment of the same customer."); return RedirectToAction(nameof(SelectShipments), new { customerId }); }
        var inp = new InvoiceInput
        {
            CustomerId = customerId, ShipmentIds = ships.Select(s => s.Id).ToList(), InvoiceDate = Today,
            Lines = ships.SelectMany(s => s.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.LineNo)).Select(l => new InvLineInput { ShipmentLineId = l.Id, Quantity = Math.Max(0, l.Quantity - l.ReturnedQuantity - l.InvoicedQuantity) }).ToList(),
        };
        return View("Form", await PageAsync(inp, false, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Create(InvoiceInput inp)
    {
        inp.Lines ??= []; inp.ShipmentIds ??= [];
        var res = await svc.CreateInvoiceAsync(inp);
        if (!res.Ok) return View("Form", await PageAsync(inp, false, res.Errors));
        Flash("Success", "Draft invoice created. Review and post it.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    [HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> CreateService(int? customerId)
    {
        var inp = new InvoiceInput { CustomerId = customerId ?? 0, InvoiceDate = Today, Lines = [new InvLineInput { Quantity = 1 }] };
        return View("Form", await PageAsync(inp, true, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> CreateService(InvoiceInput inp, string? cmd)
    {
        inp.Lines ??= [];
        if (cmd == "addline") { inp.Lines.Add(new InvLineInput { Quantity = 1 }); return View("Form", await PageAsync(inp, true, [])); }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var ix) && ix >= 0 && ix < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(ix);
            if (inp.Lines.Count == 0) inp.Lines.Add(new InvLineInput { Quantity = 1 });
            return View("Form", await PageAsync(inp, true, []));
        }
        var res = await svc.CreateServiceInvoiceAsync(inp);
        if (!res.Ok) return View("Form", await PageAsync(inp, true, res.Errors));
        Flash("Success", "Draft service invoice created. Review and post it.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var i = await Db.CustomerInvoices.AsNoTracking().Include(x => x.Customer)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.RevenueCategory)
            .Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.ShipmentLine).ThenInclude(s => s!.Shipment)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (i is null) return NotFound();
        var ships = i.Lines.Where(l => l.ShipmentLine?.Shipment != null).Select(l => (l.ShipmentLine!.ShipmentId, l.ShipmentLine.Shipment!.Number)).Distinct().ToList();
        var pays = (await Db.CustomerReceiptAllocations.AsNoTracking().Where(a => a.CustomerInvoiceId == id && a.CustomerReceipt!.Status == ReceiptStatus.Posted)
            .Select(a => new { a.CustomerReceiptId, a.CustomerReceipt!.Number, a.Amount, a.CustomerReceipt.Status }).ToListAsync()).Select(a => (a.CustomerReceiptId, a.Number, a.Amount, a.Status)).ToList();
        var creds = (await Db.CreditNoteApplications.AsNoTracking().Where(a => a.CustomerInvoiceId == id).Select(a => new { a.CreditNoteId, a.CreditNote!.Number, a.Amount }).ToListAsync()).Select(a => (a.CreditNoteId, a.Number, a.Amount)).ToList();
        return View(new CustInvDetails { Inv = i, Events = await svc.HistoryAsync("INV", id), Shipments = ships, Payments = pays, Credits = creds });
    }

    public async Task<IActionResult> Print(int id)
    {
        var m = await Details(id);
        return m is ViewResult v ? View(v.Model) : m;
    }

    public IActionResult Pdf(int id) => RedirectToAction(nameof(Print), new { id });

    private IActionResult Done(Res res, int id, string ok)
    {
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Post(int id)
    {
        var res = await svc.PostInvoiceAsync(id);
        return Done(res, id, $"Invoice {res.Number} posted.");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Cancel(int id, string? reason) => Done(await svc.CancelInvoiceAsync(id, reason), id, "Invoice cancelled.");
}

public class CnPage
{
    public required CreditNote Cn { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number, decimal Open)> OpenInvoices { get; init; } = [];
    public List<(string Invoice, int InvoiceId, decimal Amount, DateOnly Date)> Applications { get; init; } = [];
    public List<(int Id, string Number, decimal Amount, ReceiptStatus Status)> Refunds { get; init; } = [];
    public string? ReturnNumber { get; init; }
    public int? ReturnId { get; init; }
}

[HasPermission(Permissions.ReceivablesView)]
public class CreditNotesController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ReceivablesService svc) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<CreditNote> Filter(string? search, int? customerId)
    {
        var q = Db.CreditNotes.AsNoTracking().AsQueryable();
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Customer!.Name.Contains(search));
        return q;
    }

    private static object?[] Row(string number, string customer, DateOnly date, decimal total, decimal open, CreditNoteStatus st) => [number, customer, date, total, open, Pretty(st)];

    public async Task<IActionResult> Index(string? search, int? customerId, int page = 1)
    {
        var q = Filter(search, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize).Include(p => p.Customer).ToListAsync();
        var data = new ReportData
        {
            Title = "Credit notes", FileName = "credit-notes", Headers = ["Credit note", "Customer", "Date", "Total", "Open", "Status"], AmountColumns = [3, 4],
            Rows = list.Select(p => Row(p.Number, p.Customer!.Name, p.Date, p.Total, p.Open, p.Status)).ToList(),
            RowLinks = list.Select(p => (string?)$"/CreditNotes/Details/{p.Id}").ToList(),
        };
        return SalesList(new DocListModel { Data = Visible(data), ControllerName = ControllerName, PreTitle = "Receivables", Search = search, Page = page, TotalPages = pages, SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer" });
    }

    public async Task<IActionResult> Export(string? search, int? customerId)
    {
        var list = await Filter(search, customerId).OrderByDescending(p => p.Id).Include(p => p.Customer).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "credit-notes", Headers = ["Credit note", "Customer", "Date", "Total", "Open", "Status"], AmountColumns = [3, 4],
            Rows = list.Select(p => Row(p.Number, p.Customer!.Name, p.Date, p.Total, p.Open, p.Status)).ToList(),
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var cn = await Db.CreditNotes.AsNoTracking().Include(c => c.Customer).FirstOrDefaultAsync(c => c.Id == id);
        if (cn is null) return NotFound();
        var invs = (await Db.CustomerInvoices.AsNoTracking().Where(i => i.CustomerId == cn.CustomerId && (i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid))
            .OrderBy(i => i.DueDate).Select(i => new { i.Id, i.Number, Open = i.Total - i.PaidAmount - i.CreditedAmount }).ToListAsync()).Select(i => (i.Id, i.Number, i.Open)).ToList();
        var apps = (await Db.CreditNoteApplications.AsNoTracking().Where(a => a.CreditNoteId == id).Select(a => new { a.CustomerInvoice!.Number, a.CustomerInvoiceId, a.Amount, a.Date }).ToListAsync()).Select(a => (a.Number, a.CustomerInvoiceId, a.Amount, a.Date)).ToList();
        var refs = (await Db.CustomerReceipts.AsNoTracking().Where(r => r.CreditNoteId == id).Select(r => new { r.Id, r.Number, r.Amount, r.Status }).ToListAsync()).Select(r => (r.Id, r.Number, r.Amount, r.Status)).ToList();
        var ret = await Db.CustomerReturns.AsNoTracking().Where(r => r.CreditNoteId == id).Select(r => new { r.Id, r.Number }).FirstOrDefaultAsync();
        return View(new CnPage { Cn = cn, Events = await svc.HistoryAsync("CN", id), OpenInvoices = invs, Applications = apps, Refunds = refs, ReturnId = ret?.Id, ReturnNumber = ret?.Number });
    }

    private IActionResult Done(Res res, int id, string ok)
    {
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Apply(int id, int invoiceId, decimal amount, string? date) => Done(await svc.ApplyCreditNoteAsync(id, invoiceId, amount, D(date)), id, "Credit applied to the invoice.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Refund(int id, decimal amount, PaymentMethod method, string? reference, string? date, string? note) =>
        Done(await svc.RefundCreditNoteAsync(id, amount, method, reference, D(date), note), id, "Refund recorded.");
}

public class RctForm
{
    public required ReceiptInput Form { get; init; }
    public string? Number { get; init; }
    public List<SelectListItem> Customers { get; init; } = [];
    public List<(int Id, string Number, DateOnly Due, decimal Open)> Invoices { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public class RctDetails
{
    public required CustomerReceipt Rct { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number, decimal Amount)> Allocations { get; init; } = [];
    public bool CanVoid { get; init; }
    public string? VoidHint { get; init; }
}

[HasPermission(Permissions.ReceivablesView)]
public class CustomerReceiptsController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ReceivablesService svc) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<CustomerReceipt> Filter(string? search, string? status, int? customerId)
    {
        var q = Db.CustomerReceipts.AsNoTracking().AsQueryable();
        if (Enum.TryParse<ReceiptStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Customer!.Name.Contains(search) || (p.Reference != null && p.Reference.Contains(search)));
        return q;
    }

    private static object?[] Row(CustomerReceipt p, string customer) => [string.IsNullOrEmpty(p.Number) ? "Draft" : p.Number, p.Type.ToString(), customer, p.Date, p.Method.ToString(), p.Amount, p.Status.ToString()];

    public async Task<IActionResult> Index(string? search, string? status, int? customerId, int page = 1)
    {
        var q = Filter(search, status, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize).Include(p => p.Customer).ToListAsync();
        var data = new ReportData
        {
            Title = "Customer receipts", FileName = "customer-receipts", Headers = ["Receipt", "Type", "Customer", "Date", "Method", "Amount", "Status"], AmountColumns = [5],
            Rows = list.Select(p => Row(p, p.Customer!.Name)).ToList(),
            RowLinks = list.Select(p => (string?)$"/CustomerReceipts/Details/{p.Id}").ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Receivables", Search = search, Status = status, StatusNames = StatusNames<ReceiptStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.ReceivablesManage), CreateText = "New receipt", SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? customerId)
    {
        var list = await Filter(search, status, customerId).OrderByDescending(p => p.Id).Include(p => p.Customer).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "customer-receipts", Headers = ["Receipt", "Type", "Customer", "Date", "Method", "Amount", "Status"], AmountColumns = [5],
            Rows = list.Select(p => Row(p, p.Customer!.Name)).ToList(),
        });
    }

    private async Task<RctForm> PageAsync(ReceiptInput inp, string? number, List<string> errs)
    {
        var invs = inp.CustomerId == 0 ? [] : (await Db.CustomerInvoices.AsNoTracking().Where(i => i.CustomerId == inp.CustomerId && (i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid))
            .OrderBy(i => i.DueDate).Select(i => new { i.Id, i.Number, i.DueDate, Open = i.Total - i.PaidAmount - i.CreditedAmount }).ToListAsync()).Select(i => (i.Id, i.Number, i.DueDate, i.Open)).ToList();
        return new RctForm { Form = inp, Number = number, Errors = errs, Customers = await CustomerOptions(inp.CustomerId), Invoices = invs };
    }

    [HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Create(int? customerId)
    {
        var inp = new ReceiptInput { CustomerId = customerId ?? 0, Date = Today };
        return View("Form", await PageAsync(inp, null, []));
    }

    [HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var r = await Db.CustomerReceipts.AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.Type == ReceiptType.Receipt);
        if (r is null) return NotFound();
        if (r.Status != ReceiptStatus.Draft) { Flash("Error", "Only draft receipts can be edited."); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new ReceiptInput
        {
            Id = r.Id, CustomerId = r.CustomerId, Date = r.Date, Method = r.Method, Reference = r.Reference, Note = r.Note, Amount = r.Amount,
            Allocations = r.Allocations.Select(a => new AllocationInput { InvoiceId = a.CustomerInvoiceId, Amount = a.Amount }).ToList(),
        };
        return View("Form", await PageAsync(inp, null, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public Task<IActionResult> Create(ReceiptInput inp) => SaveAsync(inp, null);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public Task<IActionResult> Edit(int id, ReceiptInput inp) => SaveAsync(inp, id);

    private async Task<IActionResult> SaveAsync(ReceiptInput inp, int? id)
    {
        inp.Id = id; inp.Allocations ??= [];
        var res = await svc.SaveReceiptAsync(inp);
        if (!res.Ok) return View("Form", await PageAsync(inp, null, res.Errors));
        Flash("Success", "Receipt saved as a draft. Post it to apply the payment.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await Db.CustomerReceipts.AsNoTracking().Include(x => x.Customer).Include(x => x.CreditNote).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        var allocs = (await Db.CustomerReceiptAllocations.AsNoTracking().Where(a => a.CustomerReceiptId == id).Select(a => new { a.CustomerInvoiceId, a.CustomerInvoice!.Number, a.Amount }).ToListAsync()).Select(a => (a.CustomerInvoiceId, a.Number, a.Amount)).ToList();
        string? hint = null; var can = false;
        if (r.Status == ReceiptStatus.Posted && Ctx.Has(Permissions.ReceivablesCollect))
        {
            if (string.Equals(r.CreatedBy, User.Identity?.Name, StringComparison.OrdinalIgnoreCase)) hint = "You entered this receipt, so someone else must void it.";
            else can = true;
        }
        return View(new RctDetails { Rct = r, Events = await svc.HistoryAsync("RCT", id), Allocations = allocs, CanVoid = can, VoidHint = hint });
    }

    private IActionResult Done(Res res, int id, string ok)
    {
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesCollect)]
    public async Task<IActionResult> Post(int id)
    {
        var res = await svc.PostReceiptAsync(id);
        return Done(res, id, $"Receipt {res.Number} posted.");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesCollect)]
    public async Task<IActionResult> Void(int id, string? reason) => Done(await svc.VoidReceiptAsync(id, reason), id, "Receipt voided.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var res = await svc.DeleteReceiptDraftAsync(id);
        if (!res.Ok) return Done(res, id, "");
        Flash("Success", "Draft receipt deleted.");
        return RedirectToAction(nameof(Index));
    }
}

public class BalanceRow
{
    public int Id { get; init; }
    public string Customer { get; init; } = "";
    public decimal Limit { get; init; }
    public decimal Invoices { get; init; }
    public decimal Credits { get; init; }
    public bool OnHold { get; init; }
    public decimal Balance => Invoices - Credits;
}

public class BalanceDetails
{
    public required Customer Customer { get; init; }
    public decimal Balance { get; init; }
    public decimal OpenOrders { get; init; }
    public List<(int Id, string Number, DateOnly Due, decimal Total, decimal Open)> Invoices { get; init; } = [];
    public List<(int Id, string Number, decimal Open)> Credits { get; init; } = [];
    public List<(int Id, string Number, DateOnly Date, decimal Amount, string Status)> Receipts { get; init; } = [];
}

[HasPermission(Permissions.ReceivablesView)]
public class CustomerBalancesController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesService sales) : SalesBaseController(db, ctx, policy)
{
    private async Task<List<BalanceRow>> RowsAsync(string? search)
    {
        var cq = Db.Customers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search)) cq = cq.Where(c => c.Name.Contains(search) || c.Code.Contains(search));
        var custs = await cq.OrderBy(c => c.Name).Select(c => new { c.Id, c.Code, c.Name, c.CreditLimit, c.IsOnCreditHold }).ToListAsync();
        var inv = (await Db.CustomerInvoices.AsNoTracking().Where(i => i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid)
            .Select(i => new { i.CustomerId, Open = i.Total - i.PaidAmount - i.CreditedAmount }).ToListAsync()).GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => g.Sum(x => x.Open));
        var cn = (await Db.CreditNotes.AsNoTracking().Select(c => new { c.CustomerId, Open = c.Total - c.AppliedAmount - c.RefundedAmount }).ToListAsync()).GroupBy(c => c.CustomerId).ToDictionary(g => g.Key, g => g.Sum(x => x.Open));
        return custs.Select(c => new BalanceRow { Id = c.Id, Customer = $"{c.Code} - {c.Name}", Limit = c.CreditLimit, Invoices = inv.GetValueOrDefault(c.Id), Credits = cn.GetValueOrDefault(c.Id), OnHold = c.IsOnCreditHold })
            .Where(r => r.Balance != 0 || r.Invoices != 0 || r.Credits != 0 || r.OnHold).ToList();
    }

    private static ReportData ToData(List<BalanceRow> rows) => new()
    {
        Title = "Customer balances", FileName = "customer-balances", Headers = ["Customer", "Credit limit", "Open invoices", "Unapplied credits", "Balance", "Credit hold"], AmountColumns = [1, 2, 3, 4],
        Rows = rows.Select(r => new object?[] { r.Customer, r.Limit, r.Invoices, r.Credits, r.Balance, r.OnHold ? "Yes" : "" }).ToList(),
        RowLinks = rows.Select(r => (string?)$"/CustomerBalances/Details/{r.Id}").ToList(),
    };

    public async Task<IActionResult> Index(string? search) =>
        Page(ToData(await RowsAsync(search)), [new ReportFilter { Name = "search", Label = "Search", Value = search }], "Receivables", gate: false);

    public async Task<IActionResult> Export(string? search) => ExportCsv(ToData(await RowsAsync(search)));

    public async Task<IActionResult> Details(int id)
    {
        var c = await Db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        var invs = (await Db.CustomerInvoices.AsNoTracking().Where(i => i.CustomerId == id && (i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid))
            .OrderBy(i => i.DueDate).Select(i => new { i.Id, i.Number, i.DueDate, i.Total, Open = i.Total - i.PaidAmount - i.CreditedAmount }).ToListAsync()).Select(i => (i.Id, i.Number, i.DueDate, i.Total, i.Open)).ToList();
        var cns = (await Db.CreditNotes.AsNoTracking().Where(x => x.CustomerId == id).Select(x => new { x.Id, x.Number, Open = x.Total - x.AppliedAmount - x.RefundedAmount }).ToListAsync()).Where(x => x.Open > 0).Select(x => (x.Id, x.Number, x.Open)).ToList();
        var rcts = (await Db.CustomerReceipts.AsNoTracking().Where(x => x.CustomerId == id).OrderByDescending(x => x.Id).Take(10).Select(x => new { x.Id, x.Number, x.Date, x.Amount, x.Status, x.Type }).ToListAsync())
            .Select(x => (x.Id, string.IsNullOrEmpty(x.Number) ? "Draft" : x.Number, x.Date, x.Amount, $"{x.Type} {x.Status}")).ToList();
        var openOrders = await Db.SalesOrderLines.AsNoTracking().Where(l => l.SalesOrder!.CustomerId == id && (l.SalesOrder.Status == SalesOrderStatus.Confirmed || l.SalesOrder.Status == SalesOrderStatus.PartiallyShipped || l.SalesOrder.Status == SalesOrderStatus.OnCreditHold || l.SalesOrder.Status == SalesOrderStatus.Shipped))
            .Select(l => new { l.Quantity, l.CancelledQuantity, l.InvoicedQuantity, l.ReturnedQuantity, l.UnitPrice, l.DiscountPct, l.TaxRate }).ToListAsync();
        var open = openOrders.Sum(l => Math.Max(0, l.Quantity - l.CancelledQuantity - l.InvoicedQuantity - l.ReturnedQuantity) * Math.Round(l.UnitPrice * (1 - l.DiscountPct / 100m), 4) * (1 + l.TaxRate / 100m));
        return View(new BalanceDetails { Customer = c, Balance = await sales.BalanceAsync(id), OpenOrders = Math.Round(open, 2), Invoices = invs, Credits = cns, Receipts = rcts });
    }
}

public class PriceFormPage
{
    public required CustomerPrice Price { get; init; }
    public List<SelectListItem> Customers { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

[HasPermission(Permissions.MasterDataView)]
public class CustomerPricesController(ErpDbContext db, IUserContext ctx, SalesPolicy policy) : SalesBaseController(db, ctx, policy)
{
    private bool CanEdit => Ctx.HasAny(Permissions.MasterDataManage, Permissions.SalesManage);

    public async Task<IActionResult> Index(int? customerId, int page = 1)
    {
        var q = Db.CustomerPrices.AsNoTracking().Where(p => !p.IsDeleted);
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderBy(p => p.Customer!.Name).ThenBy(p => p.Item!.Code).ThenByDescending(p => p.EffectiveFrom).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, Customer = p.Customer!.Name, Item = p.Item!.Code + " - " + p.Item.Name, p.UnitPrice, p.EffectiveFrom, p.EffectiveTo }).ToListAsync();
        var data = new ReportData
        {
            Title = "Customer prices", FileName = "customer-prices", Headers = ["Customer", "Item", "Unit price", "From", "To"], AmountColumns = [2],
            Rows = list.Select(p => new object?[] { p.Customer, p.Item, p.UnitPrice, p.EffectiveFrom, p.EffectiveTo }).ToList(),
            RowLinks = list.Select(p => CanEdit ? $"/CustomerPrices/Edit/{p.Id}" : null).ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Master data", Page = page, TotalPages = pages, CanCreate = CanEdit, CreateText = "New customer price",
            SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    private async Task<PriceFormPage> PageAsync(CustomerPrice p, List<string> errs) => new()
    {
        Price = p, Errors = errs, Customers = await CustomerOptions(p.CustomerId), Items = await ItemOptions(),
    };

    public async Task<IActionResult> Create()
    {
        if (!CanEdit) return Forbid();
        return View("Form", await PageAsync(new CustomerPrice { EffectiveFrom = Today }, []));
    }

    public async Task<IActionResult> Edit(int id)
    {
        if (!CanEdit) return Forbid();
        var p = await Db.CustomerPrices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        return p is null ? NotFound() : View("Form", await PageAsync(p, []));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(CustomerPrice m) => SaveAsync(m, null);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, CustomerPrice m) => SaveAsync(m, id);

    private async Task<IActionResult> SaveAsync(CustomerPrice m, int? id)
    {
        if (!CanEdit) return Forbid();
        var errs = new List<string>();
        if (!await Db.Customers.AnyAsync(c => c.Id == m.CustomerId)) errs.Add("Select a customer.");
        if (!await Db.Items.AnyAsync(i => i.Id == m.ItemId)) errs.Add("Select an item.");
        if (m.UnitPrice <= 0 || decimal.Round(m.UnitPrice, 4) != m.UnitPrice) errs.Add("Enter a unit price greater than zero (max 4 decimals).");
        if (m.EffectiveFrom == default) errs.Add("Enter the effective-from date.");
        if (m.EffectiveTo is DateOnly et && et < m.EffectiveFrom) errs.Add("Effective-to cannot be before effective-from.");
        if (errs.Count == 0)
        {
            var to = m.EffectiveTo ?? DateOnly.MaxValue;
            var overlap = await Db.CustomerPrices.AnyAsync(p => !p.IsDeleted && p.Id != (id ?? 0) && p.CustomerId == m.CustomerId && p.ItemId == m.ItemId
                && p.EffectiveFrom <= to && (p.EffectiveTo == null || p.EffectiveTo >= m.EffectiveFrom));
            if (overlap) errs.Add("Another price for this customer and item overlaps these dates.");
        }
        if (errs.Count > 0) return View("Form", await PageAsync(m, errs));
        CustomerPrice e;
        if (id is int i)
        {
            var found = await Db.CustomerPrices.FirstOrDefaultAsync(x => x.Id == i && !x.IsDeleted);
            if (found is null) return NotFound();
            e = found;
        }
        else { e = new CustomerPrice(); Db.CustomerPrices.Add(e); }
        e.CustomerId = m.CustomerId; e.ItemId = m.ItemId; e.UnitPrice = m.UnitPrice; e.EffectiveFrom = m.EffectiveFrom; e.EffectiveTo = m.EffectiveTo;
        await Db.SaveChangesAsync();
        Flash("Success", "Customer price saved.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (!CanEdit) return Forbid();
        var p = await Db.CustomerPrices.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (p is null) return NotFound();
        p.IsDeleted = true;
        await Db.SaveChangesAsync();
        Flash("Success", "Customer price deleted.");
        return RedirectToAction(nameof(Index));
    }
}

public class AvailPage
{
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public int? ItemId { get; init; }
    public int? WarehouseId { get; init; }
    public List<(string Item, string Warehouse, decimal OnHand, decimal Unavailable, decimal Reserved, decimal Available)> Rows { get; init; } = [];
}

[HasPermission(Permissions.SalesView)]
public class StockAvailabilityController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, ReservationService reservations) : SalesBaseController(db, ctx, policy)
{
    private async Task<List<(string, string, decimal, decimal, decimal, decimal)>> RowsAsync(int? itemId, int? warehouseId)
    {
        await reservations.RefreshAsync();
        var snap = await reservations.SnapshotAsync(itemId is int i ? [i] : null, warehouseId);
        var items = await Db.Items.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code + " - " + x.Name);
        var whs = await Db.Warehouses.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name);
        return snap.Where(s => s.Value.Total != 0 || s.Value.Reserved != 0)
            .Select(s => (items.GetValueOrDefault(s.Key.Item, "?"), whs.GetValueOrDefault(s.Key.Warehouse, "?"), s.Value.Total, s.Value.Total - s.Value.Usable, s.Value.Reserved, s.Value.Available))
            .OrderBy(r => r.Item1).ThenBy(r => r.Item2).ToList();
    }

    public async Task<IActionResult> Index(int? itemId, int? warehouseId)
    {
        var page = new AvailPage
        {
            Items = await ItemOptions(), Warehouses = await WarehouseOptions(), ItemId = itemId, WarehouseId = warehouseId, Rows = await RowsAsync(itemId, warehouseId),
        };
        return View(page);
    }

    public async Task<IActionResult> Export(int? itemId, int? warehouseId)
    {
        var rows = await RowsAsync(itemId, warehouseId);
        return Csv.File("stock-availability", ["Item", "Warehouse", "On hand", "Blocked/expired", "Reserved", "Available"], rows.Select(r => new object?[] { r.Item1, r.Item2, r.Item3, r.Item4, r.Item5, r.Item6 }).ToList());
    }

    public async Task<IActionResult> Lookup(int itemId, int? warehouseId)
    {
        var rows = await RowsAsync(itemId, warehouseId);
        return Json(rows.Select(r => new { item = r.Item1, warehouse = r.Item2, onHand = r.Item3, reserved = r.Item5, available = r.Item6 }));
    }
}
