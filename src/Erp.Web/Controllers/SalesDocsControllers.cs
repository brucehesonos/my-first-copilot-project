using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Infrastructure.Sales;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class SoPage
{
    public required SoInput Form { get; init; }
    public string? Number { get; init; }
    public int Revision { get; init; } = 1;
    public List<string> Errors { get; init; } = [];
    public List<SelectListItem> Customers { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public List<SelectListItem> Taxes { get; init; } = [];
    public List<SelectListItem> ShipTos { get; init; } = [];
    public Dictionary<int, decimal> Shipped { get; init; } = [];
    public bool ShowAmounts { get; init; }
    public bool WarehouseLocked { get; init; }
}

public class SoDetails
{
    public required SalesOrder So { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<(int Id, string Number, ShipmentStatus Status)> Shipments { get; init; } = [];
    public List<(int Id, string Number)> Invoices { get; init; } = [];
    public string? QuotationNumber { get; init; }
    public bool CanApprove { get; init; }
    public string? ApproveHint { get; init; }
    public bool CanRelease { get; init; }
    public string? ReleaseHint { get; init; }
    public List<string> ApprovalReasons { get; init; } = [];
    public bool Print { get; init; }
    public bool CustomerHold { get; init; }
}

public class QuotePage
{
    public required QuoteInput Form { get; init; }
    public string? Number { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<SelectListItem> Customers { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
    public List<SelectListItem> Taxes { get; init; } = [];
    public bool ShowAmounts { get; init; }
}

public class QuoteDetails
{
    public required Quotation Q { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public string? OrderNumber { get; init; }
}

[HasPermission(Permissions.SalesView)]
public class QuotationsController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesService svc) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<Quotation> Filter(string? search, string? status, int? customerId)
    {
        var q = Db.Quotations.AsNoTracking().AsQueryable();
        if (Enum.TryParse<QuotationStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Customer!.Name.Contains(search));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? customerId, int page = 1)
    {
        await svc.ExpireQuotationsAsync();
        var q = Filter(search, status, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, p.Number, Customer = p.Customer!.Name, p.QuotationDate, p.ValidUntil, p.Total, p.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Quotations", FileName = "quotations", Headers = ["Quotation", "Customer", "Date", "Valid until", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Customer, p.QuotationDate, p.ValidUntil, p.Total, Pretty(p.Status) }).ToList(),
            RowLinks = list.Select(p => (string?)$"/Quotations/Details/{p.Id}").ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Sales", Search = search, Status = status, StatusNames = StatusNames<QuotationStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.SalesManage), CreateText = "New quotation", SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? customerId)
    {
        var list = await Filter(search, status, customerId).OrderByDescending(p => p.Id)
            .Select(p => new { p.Number, Customer = p.Customer!.Name, p.QuotationDate, p.ValidUntil, p.Total, p.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "quotations", Headers = ["Quotation", "Customer", "Date", "Valid until", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Customer, p.QuotationDate, p.ValidUntil, p.Total, Pretty(p.Status) }).ToList(),
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        await svc.ExpireQuotationsAsync();
        var q = await Db.Quotations.AsNoTracking().Include(x => x.Customer).Include(x => x.Warehouse).Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).FirstOrDefaultAsync(x => x.Id == id);
        if (q is null) return NotFound();
        var so = q.SalesOrderId is int s ? await Db.SalesOrders.AsNoTracking().Where(o => o.Id == s).Select(o => o.Number).FirstOrDefaultAsync() : null;
        return View(new QuoteDetails { Q = q, Events = await svc.HistoryAsync("QT", id), OrderNumber = so });
    }

    private async Task<QuotePage> PageAsync(QuoteInput inp, string? number, List<string> errs) => new()
    {
        Form = inp, Number = number, Errors = errs, Customers = await CustomerOptions(inp.CustomerId), Warehouses = await WarehouseOptions(), Items = await ItemOptions(), Taxes = await TaxOptions(), ShowAmounts = Amounts,
    };

    private async Task FillTax(QuoteInput inp)
    {
        var d = await Db.TaxCodes.AsNoTracking().Where(t => t.IsDefault && t.IsActive).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        foreach (var l in inp.Lines) if ((l.TaxCodeId ?? 0) == 0 && d != null) l.TaxCodeId = d.Value;
    }

    [HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Create()
    {
        var inp = new QuoteInput { QuotationDate = Today, ValidUntil = Today.AddDays(30), Lines = [new SoLineInput()] };
        await FillTax(inp);
        return View("Form", await PageAsync(inp, null, []));
    }

    [HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var q = await Db.Quotations.AsNoTracking().Include(x => x.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(x => x.Id == id);
        if (q is null) return NotFound();
        if (q.Status != QuotationStatus.Draft) { Flash("Error", "Only draft quotations can be edited."); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new QuoteInput
        {
            Id = q.Id, CustomerId = q.CustomerId, QuotationDate = q.QuotationDate, ValidUntil = q.ValidUntil, WarehouseId = q.WarehouseId, Note = q.Note, RowVersion = q.RowVersion,
            Lines = q.Lines.OrderBy(l => l.LineNo).Select(l => new SoLineInput { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId }).ToList(),
        };
        if (inp.Lines.Count == 0) inp.Lines.Add(new SoLineInput());
        return View("Form", await PageAsync(inp, q.Number, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Create(QuoteInput inp, string? cmd) => SaveAsync(inp, null, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Edit(int id, QuoteInput inp, string? cmd) => SaveAsync(inp, id, cmd);

    private async Task<IActionResult> SaveAsync(QuoteInput inp, int? id, string? cmd)
    {
        inp.Id = id; inp.Lines ??= [];
        var number = id is int i ? await Db.Quotations.AsNoTracking().Where(p => p.Id == i).Select(p => p.Number).FirstOrDefaultAsync() : null;
        if (cmd == "addline") { inp.Lines.Add(new SoLineInput()); await FillTax(inp); return View("Form", await PageAsync(inp, number, [])); }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var ix) && ix >= 0 && ix < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(ix);
            if (inp.Lines.Count == 0) inp.Lines.Add(new SoLineInput());
            return View("Form", await PageAsync(inp, number, []));
        }
        var res = await svc.SaveQuotationAsync(inp);
        if (!res.Ok) return View("Form", await PageAsync(inp, number, res.Errors));
        Flash("Success", $"Quotation {res.Number} saved.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    private async Task<IActionResult> Act(int id, string action, string? reason, string ok)
    {
        var res = await svc.QuotationActionAsync(id, action, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return action == "convert" && res.Ok ? RedirectToAction("Details", "SalesOrders", new { id = res.Id }) : RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Send(int id) => Act(id, "send", null, "Quotation marked as sent.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Accept(int id) => Act(id, "accept", null, "Quotation accepted.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Reject(int id, string? reason) => Act(id, "reject", reason, "Quotation rejected.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Convert(int id) => Act(id, "convert", null, "Quotation converted to a draft sales order.");
}

[HasPermission(Permissions.SalesView)]
public class SalesOrdersController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesService svc, ReservationService reservations) : SalesBaseController(db, ctx, policy)
{
    private IQueryable<SalesOrder> Filter(string? search, string? status, int? customerId)
    {
        var q = Db.SalesOrders.AsNoTracking().AsQueryable();
        if (Enum.TryParse<SalesOrderStatus>(status, out var st)) q = q.Where(p => p.Status == st);
        if (customerId is int c) q = q.Where(p => p.CustomerId == c);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(p => p.Number.Contains(search) || p.Customer!.Name.Contains(search) || (p.CustomerReference != null && p.CustomerReference.Contains(search)));
        return q;
    }

    public async Task<IActionResult> Index(string? search, string? status, int? customerId, int page = 1)
    {
        var q = Filter(search, status, customerId);
        var pages = TotalPagesFor(await q.CountAsync());
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(p => p.Id).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(p => new { p.Id, p.Number, Customer = p.Customer!.Name, p.OrderDate, p.RequestedDate, p.Total, p.Status }).ToListAsync();
        var data = new ReportData
        {
            Title = "Sales orders", FileName = "sales-orders", Headers = ["Order", "Customer", "Order date", "Requested", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Customer, p.OrderDate, p.RequestedDate, p.Total, Pretty(p.Status) }).ToList(),
            RowLinks = list.Select(p => (string?)$"/SalesOrders/Details/{p.Id}").ToList(),
        };
        return SalesList(new DocListModel
        {
            Data = Visible(data), ControllerName = ControllerName, PreTitle = "Sales", Search = search, Status = status, StatusNames = StatusNames<SalesOrderStatus>(), Page = page, TotalPages = pages,
            CanCreate = Ctx.Has(Permissions.SalesManage), CreateText = "New sales order", SupplierId = customerId, Suppliers = await CustomerOptions(customerId), PartyParam = "customerId", PartyLabel = "customer",
        });
    }

    public async Task<IActionResult> Export(string? search, string? status, int? customerId)
    {
        var list = await Filter(search, status, customerId).OrderByDescending(p => p.Id)
            .Select(p => new { p.Number, Customer = p.Customer!.Name, p.OrderDate, p.RequestedDate, p.Total, p.Status }).ToListAsync();
        return ExportCsv(new ReportData
        {
            FileName = "sales-orders", Headers = ["Order", "Customer", "Order date", "Requested", "Total", "Status"], AmountColumns = [4],
            Rows = list.Select(p => new object?[] { p.Number, p.Customer, p.OrderDate, p.RequestedDate, p.Total, Pretty(p.Status) }).ToList(),
        });
    }

    private async Task<SoDetails?> LoadDetails(int id, bool print)
    {
        // Backfill backorders before showing the order.
        await reservations.FillAsync(await Db.SalesOrderLines.AsNoTracking().Where(l => l.SalesOrderId == id && !l.IsDeleted && ReservationService.Reserving.Contains(l.SalesOrder!.Status)).Select(l => l.ItemId).Distinct().ToListAsync());
        await reservations.RefreshAsync();
        var so = await Db.SalesOrders.AsNoTracking().Include(p => p.Customer).Include(p => p.Warehouse).Include(p => p.ShipTo)
            .Include(p => p.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).ThenInclude(i => i!.UnitOfMeasure)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (so is null) return null;
        string? ah = null, rh = null; var can = false; var rel = false;
        var me = User.Identity?.Name;
        var reasons = svc.ApprovalReasons(so);
        if (so.Status == SalesOrderStatus.PendingApproval && Ctx.Has(Permissions.SalesApprove))
        {
            if (string.Equals(so.CreatedBy, me, StringComparison.OrdinalIgnoreCase)) ah = "You created this document, so you cannot approve it.";
            else if (so.Total > Policy.HighLimit && !Policy.IsHigh(Ctx.Roles)) ah = $"Total is above {Policy.HighLimit:N2}. An Administrator or Finance approver must approve it.";
            else can = true;
        }
        if (so.Status == SalesOrderStatus.OnCreditHold && Ctx.HasAny(Permissions.SalesApprove, Permissions.ReceivablesCollect))
        {
            if (string.Equals(so.CreatedBy, me, StringComparison.OrdinalIgnoreCase)) rh = "You created this order, so someone else must release the credit hold.";
            else if (so.Customer!.IsOnCreditHold) rh = "The customer is marked Credit hold. Clear the flag on the customer first.";
            else if (so.Total > Policy.ReleaseLimit && !Actor().CanReleaseHigh) rh = $"Needs a Receivables collector or Administrator (order above {Policy.ReleaseLimit:N2}).";
            else rel = true;
        }
        var ships = (await Db.Shipments.AsNoTracking().Where(g => g.SalesOrderId == id).OrderBy(g => g.Id).Select(g => new { g.Id, g.Number, g.Status }).ToListAsync()).Select(g => (g.Id, g.Number, g.Status)).ToList();
        var lineIds = so.Lines.Select(l => l.Id).ToList();
        var invoices = (await Db.CustomerInvoiceLines.AsNoTracking().Where(l => l.SalesOrderLineId != null && lineIds.Contains(l.SalesOrderLineId.Value) && l.CustomerInvoice!.Status != CustomerInvoiceStatus.Cancelled)
            .Select(l => new { l.CustomerInvoiceId, l.CustomerInvoice!.Number }).Distinct().ToListAsync()).Select(i => (i.CustomerInvoiceId, i.Number)).ToList();
        var qn = so.QuotationId is int qi ? await Db.Quotations.AsNoTracking().Where(x => x.Id == qi).Select(x => x.Number).FirstOrDefaultAsync() : null;
        return new SoDetails
        {
            So = so, Events = await svc.HistoryAsync("SO", id), Shipments = ships, Invoices = invoices, QuotationNumber = qn, CanApprove = can, ApproveHint = ah,
            CanRelease = rel, ReleaseHint = rh, ApprovalReasons = reasons, Print = print, CustomerHold = so.Customer!.IsOnCreditHold,
        };
    }

    public async Task<IActionResult> Details(int id)
    {
        var m = await LoadDetails(id, false);
        return m is null ? NotFound() : View(m);
    }

    public async Task<IActionResult> Print(int id)
    {
        if (!Ctx.HasAny(Permissions.SalesManage, Permissions.SalesApprove)) return Forbid();
        var m = await LoadDetails(id, true);
        if (m is null) return NotFound();
        if (m.So.Status is SalesOrderStatus.Draft or SalesOrderStatus.PendingApproval or SalesOrderStatus.Rejected)
        {
            Flash("Error", "Only confirmed sales orders can be printed.");
            return RedirectToAction(nameof(Details), new { id });
        }
        return View(m);
    }

    public IActionResult Pdf(int id) => RedirectToAction(nameof(Print), new { id });

    [HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> PriceFor(int customerId, int itemId)
    {
        var p = await svc.PriceForAsync(customerId, itemId, Today);
        return Json(new { price = p.Price, source = p.Source });
    }

    private async Task<SoPage> PageAsync(SoInput inp, string? number, int rev, List<string> errs, Dictionary<int, decimal> shipped) => new()
    {
        Form = inp, Number = number, Revision = rev, Errors = errs, Shipped = shipped, ShowAmounts = Amounts, WarehouseLocked = shipped.Values.Any(v => v > 0),
        Customers = await CustomerOptions(inp.CustomerId), Warehouses = await WarehouseOptions(), Items = await ItemOptions(), Taxes = await TaxOptions(),
        ShipTos = await Db.CustomerShipTos.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name).Select(s => new SelectListItem(s.Name, s.Id.ToString())).ToListAsync(),
    };

    private async Task FillTax(SoInput inp)
    {
        var d = await Db.TaxCodes.AsNoTracking().Where(t => t.IsDefault && t.IsActive).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        foreach (var l in inp.Lines) if ((l.TaxCodeId ?? 0) == 0 && d != null) l.TaxCodeId = d.Value;
    }

    [HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Create(int? customerId)
    {
        var inp = new SoInput { OrderDate = Today, RequestedDate = Today.AddDays(7), Lines = [new SoLineInput()] };
        if (customerId is int c && await Db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c) is { } cu) { inp.CustomerId = c; inp.PaymentTerm = cu.PaymentTerm; }
        inp.WarehouseId = await Db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Id).Select(w => w.Id).FirstOrDefaultAsync();
        await FillTax(inp);
        return View("Form", await PageAsync(inp, null, 1, [], []));
    }

    [HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var so = await Db.SalesOrders.AsNoTracking().Include(p => p.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(p => p.Id == id);
        if (so is null) return NotFound();
        if (so.Status != SalesOrderStatus.Draft) { Flash("Error", SalesService.LockedMsg); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new SoInput
        {
            Id = so.Id, CustomerId = so.CustomerId, OrderDate = so.OrderDate, RequestedDate = so.RequestedDate, WarehouseId = so.WarehouseId, ShipToId = so.ShipToId, PaymentTerm = so.PaymentTerm,
            CustomerReference = so.CustomerReference, Note = so.Note, QuotationId = so.QuotationId, RowVersion = so.RowVersion,
            Lines = so.Lines.OrderBy(l => l.LineNo).Select(l => new SoLineInput { Id = l.Id, ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId }).ToList(),
        };
        if (inp.Lines.Count == 0) inp.Lines.Add(new SoLineInput());
        return View("Form", await PageAsync(inp, so.Number, so.Revision, [], so.Lines.ToDictionary(l => l.Id, l => l.ShippedQuantity)));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Create(SoInput inp, string? cmd) => SaveAsync(inp, null, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public Task<IActionResult> Edit(int id, SoInput inp, string? cmd) => SaveAsync(inp, id, cmd);

    private async Task<IActionResult> SaveAsync(SoInput inp, int? id, string? cmd)
    {
        inp.Id = id; inp.Lines ??= [];
        var number = id is int i ? await Db.SalesOrders.AsNoTracking().Where(p => p.Id == i).Select(p => p.Number).FirstOrDefaultAsync() : null;
        var rev = id is int j ? await Db.SalesOrders.AsNoTracking().Where(p => p.Id == j).Select(p => p.Revision).FirstOrDefaultAsync() : 1;
        var shipped = id is int k ? await Db.SalesOrderLines.AsNoTracking().Where(l => l.SalesOrderId == k).ToDictionaryAsync(l => l.Id, l => l.ShippedQuantity) : new();
        if (cmd == "addline") { inp.Lines.Add(new SoLineInput()); await FillTax(inp); return View("Form", await PageAsync(inp, number, rev, [], shipped)); }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var ix) && ix >= 0 && ix < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(ix);
            if (inp.Lines.Count == 0) inp.Lines.Add(new SoLineInput());
            return View("Form", await PageAsync(inp, number, rev, [], shipped));
        }
        var res = await svc.SaveOrderAsync(inp, cmd == "submit", null, Actor());
        if (!res.Ok) return View("Form", await PageAsync(inp, number, rev, res.Errors, shipped));
        Flash("Success", cmd == "submit" ? $"Sales order {res.Number} submitted." : $"Sales order {res.Number} saved.");
        if (res.Warnings.Count > 0) Flash("Warning", string.Join(" ", res.Warnings));
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    private IActionResult Done(Res res, int id, string ok)
    {
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        if (res.Ok && res.Warnings.Count > 0) Flash("Warning", string.Join(" ", res.Warnings));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Submit(int id) => Done(await svc.SubmitAsync(id), id, "Sales order submitted.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Recall(int id) => Done(await svc.RecallAsync(id), id, "Sales order recalled to draft.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesApprove)]
    public async Task<IActionResult> Approve(int id) => Done(await svc.ApproveAsync(id, Actor()), id, "Sales order approved.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesApprove)]
    public async Task<IActionResult> Reject(int id, string? reason) => Done(await svc.RejectAsync(id, reason), id, "Sales order rejected.");

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Release(int id, string? reason)
    {
        if (!Ctx.HasAny(Permissions.SalesApprove, Permissions.ReceivablesCollect)) return Forbid();
        return Done(await svc.ReleaseHoldAsync(id, reason, Actor()), id, "Credit hold released.");
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Revise(int id, string? reason) => Done(await svc.ReviseAsync(id, reason), id, "Order reopened as a draft revision. Edit it and submit again.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> CloseShort(int id, string? reason) => Done(await svc.CloseShortAsync(id, reason), id, "Sales order closed short.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Close(int id) => Done(await svc.CloseAsync(id), id, "Sales order closed.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> Cancel(int id, string? reason) => Done(await svc.CancelAsync(id, reason), id, "Sales order cancelled.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.SalesManage)]
    public async Task<IActionResult> DeleteDraft(int id)
    {
        var res = await svc.DeleteDraftAsync(id);
        if (!res.Ok) return Done(res, id, "");
        Flash("Success", "Draft deleted.");
        return RedirectToAction(nameof(Index));
    }
}

[HasPermission(Permissions.SalesView)]
public class CreditHoldsController(ErpDbContext db, IUserContext ctx, SalesPolicy policy) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index()
    {
        var list = await Db.SalesOrders.AsNoTracking().Where(s => s.Status == SalesOrderStatus.OnCreditHold).OrderBy(s => s.SubmittedAt ?? s.CreatedAt)
            .Select(s => new { s.Id, s.Number, Customer = s.Customer!.Name, s.OrderDate, s.Total, s.CreditHoldReasons }).ToListAsync();
        var data = new ReportData
        {
            Title = "Credit holds", FileName = "credit-holds", Headers = ["Order", "Customer", "Order date", "Total", "Reasons"], AmountColumns = [3],
            Rows = list.Select(s => new object?[] { s.Number, s.Customer, s.OrderDate, s.Total, s.CreditHoldReasons }).ToList(),
            RowLinks = list.Select(s => (string?)$"/SalesOrders/Details/{s.Id}").ToList(),
        };
        return Page(data, []);
    }

    public async Task<IActionResult> Export() => await Index() is ViewResult ? ExportCsv(new ReportData
    {
        FileName = "credit-holds", Headers = ["Order", "Customer", "Order date", "Total", "Reasons"], AmountColumns = [3],
        Rows = (await Db.SalesOrders.AsNoTracking().Where(s => s.Status == SalesOrderStatus.OnCreditHold)
            .Select(s => new { s.Number, Customer = s.Customer!.Name, s.OrderDate, s.Total, s.CreditHoldReasons }).ToListAsync())
            .Select(s => new object?[] { s.Number, s.Customer, s.OrderDate, s.Total, s.CreditHoldReasons }).ToList(),
    }) : NotFound();
}
