using System.Text.RegularExpressions;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Erp.Infrastructure.Purchasing;

public class Res
{
    public bool Ok { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<string> Warnings { get; set; } = [];
    public int Id { get; init; }
    public string? Number { get; set; }
    public static Res Success(int id = 0, string? number = null) => new() { Ok = true, Id = id, Number = number };
    public static Res Fail(string error) => new() { Errors = [error] };
    public static Res Fail(IEnumerable<string> errors) => new() { Errors = errors.ToList() };
}

public class ApprovalPolicy(IConfiguration cfg)
{
    public decimal Limit { get; } = decimal.TryParse(cfg["Purchasing:HighApprovalLimit"], System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var l) ? l : 10000m;
    public string[] HighRoles { get; } = (cfg["Purchasing:HighApprovalRoles"] ?? "Administrator,Finance").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    public bool IsHigh(IEnumerable<string> roles) => roles.Any(r => HighRoles.Contains(r, StringComparer.OrdinalIgnoreCase));
}

public class PoLineInput
{
    public int? Id { get; set; }
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public int TaxCodeId { get; set; }
    public DateOnly? RequiredDate { get; set; }
}

public class PoInput
{
    public int? Id { get; set; }
    public int SupplierId { get; set; }
    public DateOnly? OrderDate { get; set; }
    public DateOnly? RequiredDate { get; set; }
    public int WarehouseId { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    public string? SupplierReference { get; set; }
    public string? Note { get; set; }
    public string? InternalNote { get; set; }
    public int? RequisitionId { get; set; }
    public byte[]? RowVersion { get; set; }
    public List<PoLineInput> Lines { get; set; } = [];
}

public class ReqLineInput
{
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? EstimatedPrice { get; set; }
    public string? Note { get; set; }
}

public class ReqInput
{
    public int? Id { get; set; }
    public string? Department { get; set; }
    public DateOnly? RequiredDate { get; set; }
    public string? Note { get; set; }
    public List<ReqLineInput> Lines { get; set; } = [];
}

public class GrnLineInput
{
    public int PurchaseOrderLineId { get; set; }
    public decimal Quantity { get; set; }
    public int? LocationId { get; set; }
    public string? LotNumber { get; set; }
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? SerialsText { get; set; }
}

public class GrnInput
{
    public int PurchaseOrderId { get; set; }
    public DateOnly? ReceiptDate { get; set; }
    public string? DeliveryNote { get; set; }
    public string? Note { get; set; }
    public List<GrnLineInput> Lines { get; set; } = [];
}

public class ReturnLineInput
{
    public int GoodsReceiptLineId { get; set; }
    public decimal Quantity { get; set; }
    public string? SerialsText { get; set; }
}

public class ReturnInput
{
    public int GoodsReceiptId { get; set; }
    public DateOnly? ReturnDate { get; set; }
    public ReturnReason? Reason { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public List<ReturnLineInput> Lines { get; set; } = [];
}

/// <summary>Requisitions, purchase orders, goods receipts and supplier returns.</summary>
public class PurchasingService(ErpDbContext db, StockService stock, ICurrentUser user, ApprovalPolicy policy)
{
    public const string OnlyReasonMsg = "Enter a reason.";
    public const string TooLongReasonMsg = "Reason can be at most 250 characters.";
    public const decimal ReceiptTolerance = 0.10m;

    private static DateOnly Today => StockService.Today;
    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static string F(decimal v) => v.ToString("0.####");
    private static string M(decimal v) => v.ToString("N2");

    public static string? ReasonError(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? OnlyReasonMsg : reason.Trim().Length > 250 ? TooLongReasonMsg : null;

    public static readonly PurchaseOrderStatus[] ReceivableStatuses =
        [PurchaseOrderStatus.Approved, PurchaseOrderStatus.Sent, PurchaseOrderStatus.PartiallyReceived];

    private async Task AddEventAsync(string type, int id, string ev, string? note = null)
    {
        db.DocumentEvents.Add(new DocumentEvent { DocType = type, DocumentId = id, Event = ev, Note = note?.Trim() });
        await db.SaveChangesAsync();
    }

    public Task<List<DocumentEvent>> HistoryAsync(string type, int id) =>
        db.DocumentEvents.AsNoTracking().Where(e => e.DocType == type && e.DocumentId == id).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync();

    // ---------------------------------------------------------------- price helpers

    public async Task<decimal?> LastPriceAsync(int supplierId, int itemId, int? excludePoId = null) =>
        await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.ItemId == itemId && l.PurchaseOrder!.SupplierId == supplierId && l.PurchaseOrderId != excludePoId
                        && l.PurchaseOrder.Status != PurchaseOrderStatus.Draft && l.PurchaseOrder.Status != PurchaseOrderStatus.Rejected && l.PurchaseOrder.Status != PurchaseOrderStatus.Cancelled)
            .OrderByDescending(l => l.PurchaseOrder!.OrderDate).ThenByDescending(l => l.Id)
            .Select(l => (decimal?)(l.UnitPrice * (1 - l.DiscountPct / 100m))).FirstOrDefaultAsync();

    // ---------------------------------------------------------------- requisitions

    public async Task<Res> SaveRequisitionAsync(ReqInput inp, bool submit)
    {
        var errs = new List<string>();
        Requisition? req = null;
        if (inp.Id is int id)
        {
            req = await db.Requisitions.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id);
            if (req is null) return Res.Fail("Requisition not found.");
            if (req.Status != RequisitionStatus.Draft) return Res.Fail("Only draft requisitions can be edited.");
        }
        if (inp.RequiredDate is null) errs.Add("Enter the required date.");
        else if (inp.RequiredDate < Today && req is null) errs.Add("Required date cannot be in the past.");
        if (inp.Lines.Count == 0) errs.Add("Add at least one line.");
        var items = await db.Items.Include(i => i.UnitOfMeasure).Where(i => inp.Lines.Select(l => l.ItemId).Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            if (!items.TryGetValue(l.ItemId, out var item)) { errs.Add($"Line {n}: Select an item."); continue; }
            if (!item.IsActive) errs.Add($"Line {n}: Item {item.Code} is inactive.");
            else if (!item.IsStockTracked) errs.Add($"Line {n}: Item {item.Code} is not stock-tracked. Use an expense invoice for services.");
            QtyErrors(l.Quantity, item, n, errs);
            if (l.EstimatedPrice < 0) errs.Add($"Line {n}: Unit price cannot be negative.");
        }
        if (errs.Count > 0) return Res.Fail(errs);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (req is null)
            {
                req = new Requisition { Requester = user.UserName };
                db.Requisitions.Add(req);
            }
            else foreach (var old in req.Lines.ToList()) db.RequisitionLines.Remove(old);
            req.Department = inp.Department?.Trim();
            req.RequiredDate = inp.RequiredDate!.Value;
            req.Note = inp.Note?.Trim();
            req.Status = submit ? RequisitionStatus.Submitted : RequisitionStatus.Draft;
            var no = 0;
            foreach (var l in inp.Lines)
                req.Lines.Add(new RequisitionLine { LineNo = ++no, ItemId = l.ItemId, Quantity = l.Quantity, EstimatedPrice = l.EstimatedPrice, Note = l.Note?.Trim() });
            var isNew = string.IsNullOrEmpty(req.Number);
            if (isNew) req.Number = await stock.NextNumberAsync("PR");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await AddEventAsync("PR", req.Id, submit ? "Submitted for approval" : isNew ? "Created" : "Saved");
            return Res.Success(req.Id, req.Number);
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail("Another user changed this requisition. Reload and try again."); }
    }

    public async Task<Res> RequisitionActionAsync(int id, string action, string? reason = null)
    {
        var req = await db.Requisitions.FirstOrDefaultAsync(r => r.Id == id);
        if (req is null) return Res.Fail("Requisition not found.");
        switch (action)
        {
            case "submit":
                if (req.Status != RequisitionStatus.Draft) return Res.Fail("Only draft requisitions can be submitted.");
                req.Status = RequisitionStatus.Submitted;
                break;
            case "approve":
                if (req.Status != RequisitionStatus.Submitted) return Res.Fail("Only submitted requisitions can be approved.");
                if (string.Equals(req.CreatedBy, user.UserName, StringComparison.OrdinalIgnoreCase)) return Res.Fail("You requested this, so you cannot approve it.");
                req.Status = RequisitionStatus.Approved; req.DecidedBy = user.UserName; req.DecidedAt = DateTime.UtcNow;
                break;
            case "reject":
                if (req.Status != RequisitionStatus.Submitted) return Res.Fail("Only submitted requisitions can be rejected.");
                if (ReasonError(reason) is { } e) return Res.Fail(e);
                req.Status = RequisitionStatus.Rejected; req.RejectReason = reason!.Trim(); req.DecidedBy = user.UserName; req.DecidedAt = DateTime.UtcNow;
                break;
            case "cancel":
                if (req.Status is not (RequisitionStatus.Draft or RequisitionStatus.Submitted or RequisitionStatus.Approved)) return Res.Fail("This requisition can no longer be cancelled.");
                req.Status = RequisitionStatus.Cancelled;
                break;
            default: return Res.Fail("Unknown action.");
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return Res.Fail("Another user changed this requisition. Reload and try again."); }
        await AddEventAsync("PR", id, action switch { "submit" => "Submitted for approval", "approve" => "Approved", "reject" => "Rejected", _ => "Cancelled" }, reason);
        return Res.Success(id, req.Number);
    }

    public async Task<Res> ConvertRequisitionAsync(int id, int supplierId, int warehouseId)
    {
        var req = await db.Requisitions.Include(r => r.Lines).ThenInclude(l => l.Item).FirstOrDefaultAsync(r => r.Id == id);
        if (req is null) return Res.Fail("Requisition not found.");
        if (req.Status != RequisitionStatus.Approved) return Res.Fail("Only approved requisitions can be converted to a purchase order.");
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId);
        if (supplier is null) return Res.Fail("Select a supplier.");
        var defTax = supplier.DefaultTaxCodeId ?? await db.TaxCodes.Where(t => t.IsDefault && t.IsActive).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        if (defTax is null) return Res.Fail("Select a tax code.");
        var inp = new PoInput
        {
            SupplierId = supplierId, WarehouseId = warehouseId, OrderDate = Today, RequiredDate = req.RequiredDate < Today ? Today : req.RequiredDate,
            PaymentTerm = supplier.PaymentTerm, RequisitionId = id, Note = req.Note,
            Lines = req.Lines.OrderBy(l => l.LineNo).Select(l => new PoLineInput { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.EstimatedPrice ?? l.Item!.CostPrice, TaxCodeId = defTax.Value }).ToList(),
        };
        db.ChangeTracker.Clear();
        var res = await SavePoAsync(inp, "save");
        if (!res.Ok) return res;
        var r2 = await db.Requisitions.Include(r => r.Lines).FirstAsync(r => r.Id == id);
        r2.Status = RequisitionStatus.Converted;
        foreach (var l in r2.Lines) l.PurchaseOrderId = res.Id;
        await db.SaveChangesAsync();
        await AddEventAsync("PR", id, "Converted to purchase order", res.Number);
        return res;
    }

    private static void QtyErrors(decimal qty, Item item, int n, List<string> errs)
    {
        if (qty <= 0) errs.Add($"Line {n}: Quantity must be greater than zero.");
        else if (qty != Math.Round(qty, 4)) errs.Add($"Line {n}: Quantity allows at most 4 decimals.");
        else if (item.TrackingType == TrackingType.Serial && qty != Math.Floor(qty)) errs.Add($"Line {n}: Serial items must be whole numbers.");
        else if (item.UnitOfMeasure is { IsWholeNumber: true } && qty != Math.Floor(qty)) errs.Add($"Line {n}: Quantity must be a whole number for unit {item.UnitOfMeasure.Code}.");
    }

    // ---------------------------------------------------------------- purchase orders

    public async Task<Res> SavePoAsync(PoInput inp, string mode)
    {
        var errs = new List<string>();
        PurchaseOrder? po = null;
        if (inp.Id is int pid)
        {
            po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == pid);
            if (po is null) return Res.Fail("Purchase order not found.");
            if (mode == "revise")
            {
                if (po.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived))
                    return Res.Fail("Only approved purchase orders can be revised.");
            }
            else if (po.Status == PurchaseOrderStatus.PendingApproval) return Res.Fail("This purchase order is pending approval. Recall it first to edit it.");
            else if (po.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Rejected))
                return Res.Fail("Approved purchase orders are locked. Use Revise to change them.");
            if (inp.RowVersion is { Length: > 0 }) db.Entry(po).Property(p => p.RowVersion).OriginalValue = inp.RowVersion;
        }

        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == inp.SupplierId);
        if (supplier is null) errs.Add("Select a supplier.");
        else if (!supplier.IsActive && (po is null || po.SupplierId != supplier.Id))
            errs.Add($"Supplier {supplier.Name} is inactive and cannot receive new purchase orders.");
        if (po is not null && supplier is not null && po.SupplierId != supplier.Id && po.Lines.Any(l => l.ReceivedQuantity > 0))
            errs.Add("The supplier cannot be changed after goods have been received.");

        var orderDate = inp.OrderDate ?? Today;
        if (inp.OrderDate is null) errs.Add("Enter the order date.");
        else if (po is null || po.OrderDate != orderDate)
        {
            if (orderDate > Today) errs.Add("Order date cannot be in the future.");
            else if (orderDate < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Order date cannot be more than 30 days in the past.");
        }
        if (inp.RequiredDate is null) errs.Add("Enter the required date.");
        else if (inp.RequiredDate < orderDate) errs.Add("Required date cannot be before the order date.");
        var wh = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == inp.WarehouseId);
        if (wh is null) errs.Add("Select a warehouse.");
        else if (!wh.IsActive && (po is null || po.WarehouseId != wh.Id)) errs.Add($"Warehouse {wh.Code} is inactive.");
        if (po is not null && wh is not null && po.WarehouseId != inp.WarehouseId && po.Lines.Any(l => l.ReceivedQuantity > 0))
            errs.Add("The warehouse cannot be changed after goods were received.");
        if ((inp.Note?.Length ?? 0) > 500 || (inp.InternalNote?.Length ?? 0) > 500) errs.Add("Notes can be at most 500 characters.");
        if (inp.Lines.Count == 0) errs.Add("Add at least one line.");

        var itemIds = inp.Lines.Select(l => l.ItemId).ToList();
        var taxIds = inp.Lines.Select(l => l.TaxCodeId).ToList();
        var items = await db.Items.Include(i => i.UnitOfMeasure).Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var taxes = await db.TaxCodes.Where(t => taxIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
        var warnings = new List<string>();
        var n = 0;
        var seen = new HashSet<int>();
        foreach (var l in inp.Lines)
        {
            n++;
            var ex = l.Id is int lid ? po?.Lines.FirstOrDefault(x => x.Id == lid) : null;
            if (l.Id is not null && ex is null) { errs.Add($"Line {n}: This line no longer exists. Reload the purchase order."); continue; }
            if (ex is not null) seen.Add(ex.Id);
            if (!items.TryGetValue(l.ItemId, out var item)) { errs.Add($"Line {n}: Select an item."); continue; }
            if (!item.IsActive && ex is null) errs.Add($"Line {n}: Item {item.Code} is inactive.");
            else if (!item.IsStockTracked) errs.Add($"Line {n}: Item {item.Code} is not stock-tracked. Use an expense invoice for services.");
            QtyErrors(l.Quantity, item, n, errs);
            if (l.UnitPrice < 0) errs.Add($"Line {n}: Unit price cannot be negative.");
            else if (l.UnitPrice != Math.Round(l.UnitPrice, 4)) errs.Add($"Line {n}: Unit price allows at most 4 decimals.");
            if (l.DiscountPct is < 0 or > 100) errs.Add($"Line {n}: Discount must be between 0 and 100.");
            if (!taxes.TryGetValue(l.TaxCodeId, out var tax)) errs.Add($"Line {n}: Select a tax code.");
            else if (!tax.IsActive && (ex is null || ex.TaxCodeId != tax.Id)) errs.Add($"Line {n}: Tax code {tax.Code} is inactive.");
            if (ex is not null)
            {
                if (ex.ItemId != l.ItemId && (ex.ReceivedQuantity > 0 || ex.InvoicedQuantity > 0)) errs.Add($"Line {n}: The item cannot be changed after goods were received.");
                if (l.Quantity < ex.ReceivedQuantity) errs.Add($"Line {n}: Quantity cannot be below the received quantity ({F(ex.ReceivedQuantity)}).");
                if (ex.ReceivedQuantity > 0 && (l.UnitPrice != ex.UnitPrice || l.DiscountPct != ex.DiscountPct))
                    errs.Add($"Line {n}: The price cannot be changed on a line that has been received.");
            }
        }
        if (po is not null)
            foreach (var old in po.Lines.Where(x => !seen.Contains(x.Id)))
                if (old.ReceivedQuantity > 0 || old.InvoicedQuantity > 0) errs.Add($"Cannot remove line {old.LineNo}: it has been received or invoiced.");
        if (errs.Count > 0) return Res.Fail(errs);

        foreach (var l in inp.Lines)
            if (await LastPriceAsync(inp.SupplierId, l.ItemId, po?.Id) is { } last && last > 0)
            {
                var net = l.UnitPrice * (1 - l.DiscountPct / 100m);
                if (net > last * 1.10m)
                    warnings.Add($"Price is {Math.Round((net / last - 1) * 100, 1)}% above the last price paid to this supplier ({M(last)}) for {items[l.ItemId].Code}.");
            }

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var isNew = po is null;
            if (po is null) { po = new PurchaseOrder(); db.PurchaseOrders.Add(po); }
            po.SupplierId = inp.SupplierId;
            po.OrderDate = orderDate;
            po.RequiredDate = inp.RequiredDate!.Value;
            po.WarehouseId = inp.WarehouseId;
            po.PaymentTerm = inp.PaymentTerm;
            po.SupplierReference = inp.SupplierReference?.Trim();
            po.Note = inp.Note?.Trim();
            po.InternalNote = inp.InternalNote?.Trim();
            po.RequisitionId ??= inp.RequisitionId;
            foreach (var old in po.Lines.Where(x => !seen.Contains(x.Id)).ToList()) db.PurchaseOrderLines.Remove(old);
            var no = 0;
            foreach (var l in inp.Lines)
            {
                no++;
                var line = l.Id is int lid ? po.Lines.First(x => x.Id == lid) : new PurchaseOrderLine();
                if (l.Id is null) po.Lines.Add(line);
                var tax = taxes[l.TaxCodeId];
                line.LineNo = no; line.ItemId = l.ItemId; line.Quantity = l.Quantity; line.UnitPrice = l.UnitPrice; line.DiscountPct = l.DiscountPct;
                line.TaxCodeId = tax.Id;
                if (l.Id is null || line.ReceivedQuantity == 0) line.TaxRate = tax.Rate;
                line.RequiredDate = l.RequiredDate ?? inp.RequiredDate!.Value;
                line.LineNet = R2(l.Quantity * l.UnitPrice * (1 - l.DiscountPct / 100m));
                line.LineTax = R2(line.LineNet * line.TaxRate / 100m);
            }
            var live = po.Lines.Where(x => !x.IsDeleted && seen.Contains(x.Id) || x.Id == 0).ToList();
            po.Subtotal = live.Sum(x => x.LineNet);
            po.TaxTotal = live.Sum(x => x.LineTax);
            po.Total = po.Subtotal + po.TaxTotal;

            string ev;
            if (mode == "revise")
            {
                po.Revision++; po.Status = PurchaseOrderStatus.PendingApproval; po.SubmittedBy = user.UserName; ev = $"Revised (revision {po.Revision}), pending approval";
            }
            else if (mode == "submit") { po.Status = PurchaseOrderStatus.PendingApproval; po.SubmittedBy = user.UserName; ev = "Submitted for approval"; }
            else { po.Status = PurchaseOrderStatus.Draft; ev = isNew ? "Created" : "Saved"; }
            if (isNew) po.Number = await stock.NextNumberAsync("PO");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await AddEventAsync("PO", po.Id, ev);
            return new Res { Ok = true, Id = po.Id, Number = po.Number, Warnings = warnings };
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail("This purchase order was changed by someone else. Reload it and try again."); }
    }

    public async Task<Res> PoActionAsync(int id, string action, string? reason = null, bool isHighApprover = false)
    {
        var po = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id);
        if (po is null) return Res.Fail("Purchase order not found.");
        string ev;
        switch (action)
        {
            case "approve":
                if (po.Status != PurchaseOrderStatus.PendingApproval) return Res.Fail("Only purchase orders pending approval can be approved.");
                if (SameUser(po.CreatedBy) || SameUser(po.SubmittedBy)) return Res.Fail("You created this document, so you cannot approve it. Ask another approver.");
                if (po.Total > policy.Limit && !isHighApprover)
                    return Res.Fail($"This PO total ({M(po.Total)}) is above {M(policy.Limit)}. It needs approval by an Administrator or Finance approver.");
                var received = po.Lines.Where(l => !l.IsDeleted).ToList();
                po.Status = received.Count > 0 && received.All(l => l.ReceivedQuantity >= l.Quantity) ? PurchaseOrderStatus.Received
                    : received.Any(l => l.ReceivedQuantity > 0) ? PurchaseOrderStatus.PartiallyReceived : PurchaseOrderStatus.Approved;
                po.ApprovedBy = user.UserName; po.ApprovedAt = DateTime.UtcNow; po.Reason = null;
                ev = $"Approved (revision {po.Revision})";
                break;
            case "reject":
                if (po.Status != PurchaseOrderStatus.PendingApproval) return Res.Fail("Only purchase orders pending approval can be rejected.");
                if (ReasonError(reason) is { } re) return Res.Fail(re);
                po.Status = PurchaseOrderStatus.Rejected; po.Reason = reason!.Trim();
                ev = "Rejected";
                break;
            case "recall":
                if (po.Status != PurchaseOrderStatus.PendingApproval) return Res.Fail("Only purchase orders pending approval can be recalled.");
                if (!SameUser(po.CreatedBy) && !SameUser(po.SubmittedBy)) return Res.Fail("Only the person who submitted this purchase order can recall it.");
                po.Status = PurchaseOrderStatus.Draft;
                ev = "Recalled to draft";
                break;
            case "send":
                if (po.Status != PurchaseOrderStatus.Approved) return Res.Fail("Only approved purchase orders can be marked as sent.");
                po.Status = PurchaseOrderStatus.Sent; po.SentAt = DateTime.UtcNow; po.SentBy = user.UserName;
                ev = "Marked as sent to supplier";
                break;
            case "close":
                if (po.Status != PurchaseOrderStatus.Received) return Res.Fail("Only fully received purchase orders can be closed.");
                po.Status = PurchaseOrderStatus.Closed;
                ev = "Closed";
                break;
            case "closeshort":
                if (po.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived)) return Res.Fail("This purchase order cannot be closed short.");
                if (ReasonError(reason) is { } rc) return Res.Fail(rc);
                po.Status = PurchaseOrderStatus.Closed; po.ClosedShort = true; po.Reason = reason!.Trim();
                ev = "Closed short";
                break;
            case "cancel":
                if (po.Status is PurchaseOrderStatus.Closed or PurchaseOrderStatus.Cancelled) return Res.Fail("This purchase order can no longer be cancelled.");
                if (po.Lines.Any(l => l.ReceivedQuantity > 0) || po.Status is PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received)
                    return Res.Fail("Cannot cancel: goods have already been received. Close the PO short instead.");
                if (ReasonError(reason) is { } rx) return Res.Fail(rx);
                po.Status = PurchaseOrderStatus.Cancelled; po.Reason = reason!.Trim();
                ev = "Cancelled";
                break;
            default: return Res.Fail("Unknown action.");
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return Res.Fail("This purchase order was changed by someone else. Reload it and try again."); }
        await AddEventAsync("PO", id, ev, reason);
        return Res.Success(id, po.Number);
    }

    private bool SameUser(string? name) => name is not null && string.Equals(name, user.UserName, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- goods receipts

    public async Task<Res> PostGrnAsync(GrnInput inp)
    {
        const string noPo = "Goods can only be received against a purchase order.";
        if (inp.PurchaseOrderId == 0) return Res.Fail(noPo);
        var po = await db.PurchaseOrders.Include(p => p.Lines).ThenInclude(l => l.Item).ThenInclude(i => i!.UnitOfMeasure).FirstOrDefaultAsync(p => p.Id == inp.PurchaseOrderId);
        if (po is null) return Res.Fail(noPo);
        if (!ReceivableStatuses.Contains(po.Status))
            return Res.Fail(po.Status == PurchaseOrderStatus.PendingApproval
                ? "This purchase order has a pending revision and cannot receive goods until it is approved."
                : $"Purchase order {po.Number} is {po.Status} and cannot receive goods.");

        var errs = new List<string>();
        var date = inp.ReceiptDate ?? Today;
        if (inp.ReceiptDate is null) errs.Add("Enter the receipt date.");
        else if (date > Today) errs.Add("Receipt date cannot be in the future.");
        else if (date < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Receipt date cannot be more than 30 days in the past.");
        var dn = inp.DeliveryNote?.Trim();
        if (string.IsNullOrEmpty(dn)) errs.Add("Enter the supplier's delivery note number.");
        else if (dn.Length > 50) errs.Add("Delivery note can be at most 50 characters.");

        var active = new List<(GrnLineInput L, int N, PurchaseOrderLine Pol, decimal Qty)>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            var pol = po.Lines.FirstOrDefault(x => x.Id == l.PurchaseOrderLineId && !x.IsDeleted);
            if (pol is null) { errs.Add($"Line {n}: This line does not belong to purchase order {po.Number}."); continue; }
            var qty = l.Quantity;
            if (pol.Item?.TrackingType == TrackingType.Serial && qty <= 0 && !string.IsNullOrWhiteSpace(l.SerialsText))
            {
                var (ser, perr) = SerialParser.Parse(l.SerialsText);
                if (perr is null) qty = ser.Count;
            }
            if (qty < 0) { errs.Add($"Line {n}: Quantity must be greater than zero."); continue; }
            if (qty == 0) continue;
            active.Add((l, n, pol, qty));
        }
        if (active.Count == 0 && errs.Count == 0) errs.Add("Enter a received quantity on at least one line.");
        foreach (var g in active.GroupBy(a => a.Pol.Id))
        {
            var pol = g.First().Pol;
            var max = pol.Quantity * (1 + ReceiptTolerance) - pol.ReceivedQuantity;
            if (g.Sum(x => x.Qty) > max)
                errs.Add($"Line {g.First().N}: receiving {F(g.Sum(x => x.Qty))} exceeds the outstanding {F(pol.Outstanding)} by more than the 10% tolerance (maximum {F(Math.Max(0, Math.Round(max, 4)))}).");
        }
        if (errs.Count > 0) return Res.Fail(errs);

        var doc = new StockDocument
        {
            Type = StockDocumentType.Receipt, WarehouseId = po.WarehouseId, PostingDate = date,
            Reference = Trunc($"{po.Number} {dn}", 50), Note = Trunc(inp.Note?.Trim(), 500),
        };
        var k = 0;
        foreach (var a in active)
            doc.Lines.Add(new StockDocumentLine
            {
                LineNo = ++k, ItemId = a.Pol.ItemId, LocationId = a.L.LocationId, LotNumber = a.L.LotNumber?.Trim(), ManufactureDate = a.L.ManufactureDate,
                ExpiryDate = a.L.ExpiryDate, SerialsText = a.L.SerialsText, Quantity = a.Qty, UnitCost = a.Pol.NetUnitPrice, IsIncrease = true,
            });
        db.StockDocuments.Add(doc);

        GoodsReceipt? grn = null;
        var conflict = false;
        var poId = po.Id;
        var snapshot = active.Select(a => (a.Pol.Id, a.Qty, a.L, a.N)).ToList();
        var result = await stock.PostAsync(doc, async () =>
        {
            var fresh = await db.PurchaseOrders.Include(p => p.Lines).FirstAsync(p => p.Id == poId);
            foreach (var e in db.ChangeTracker.Entries<PurchaseOrderLine>().Where(e => e.State == EntityState.Unchanged).ToList()) await e.ReloadAsync();
            await db.Entry(fresh).ReloadAsync();
            if (!ReceivableStatuses.Contains(fresh.Status)) { conflict = true; throw new DbUpdateException("PO changed"); }
            foreach (var g in snapshot.GroupBy(s => s.Id))
            {
                var pl = fresh.Lines.First(x => x.Id == g.Key);
                if (g.Sum(s => s.Qty) > pl.Quantity * (1 + ReceiptTolerance) - pl.ReceivedQuantity) { conflict = true; throw new DbUpdateException("tolerance"); }
            }
            grn = new GoodsReceipt
            {
                PurchaseOrderId = poId, SupplierId = fresh.SupplierId, WarehouseId = fresh.WarehouseId, ReceiptDate = date, DeliveryNote = dn!,
                Note = inp.Note?.Trim(), StockDocument = doc, Status = GoodsReceiptStatus.Posted,
            };
            grn.Number = await stock.NextNumberAsync("GRN");
            var sl = doc.Lines.OrderBy(l => l.LineNo).ToList();
            for (var i = 0; i < snapshot.Count; i++)
            {
                var s = snapshot[i];
                var pl = fresh.Lines.First(x => x.Id == s.Id);
                grn.Lines.Add(new GoodsReceiptLine
                {
                    LineNo = i + 1, PurchaseOrderLineId = pl.Id, ItemId = pl.ItemId, LocationId = sl[i].LocationId, LotNumber = sl[i].LotNumber,
                    ManufactureDate = sl[i].ManufactureDate, ExpiryDate = sl[i].ExpiryDate, SerialsText = sl[i].SerialsText, Quantity = s.Qty,
                    UnitPrice = pl.NetUnitPrice, TaxRate = pl.TaxRate,
                });
                pl.ReceivedQuantity += s.Qty;
            }
            var live = fresh.Lines.Where(x => !x.IsDeleted).ToList();
            fresh.Status = live.All(x => x.ReceivedQuantity >= x.Quantity) ? PurchaseOrderStatus.Received : PurchaseOrderStatus.PartiallyReceived;
            db.GoodsReceipts.Add(grn);
        });

        if (!result.Success)
        {
            if (conflict)
                return Res.Fail("Another user received against this PO at the same time. Nothing was posted. Review the outstanding quantities and try again.");
            var map = active.Select(a => a.N).ToList();
            var re = new Regex(@"^Line (\d+): (.*)$");
            var msgs = result.Errors.Select(e =>
            {
                var m = re.Match(e);
                if (!m.Success) return e;
                var idx = int.Parse(m.Groups[1].Value) - 1;
                return $"Line {(idx >= 0 && idx < map.Count ? map[idx] : idx + 1)}: {m.Groups[2].Value.TrimEnd('.')}. Nothing was posted.";
            }).ToList();
            if (result.Errors is [StockService.ConcurrencyMessage])
                msgs = ["Another user received against this PO at the same time. Nothing was posted. Review the outstanding quantities and try again."];
            return Res.Fail(msgs);
        }
        await AddEventAsync("GRN", grn!.Id, "Posted", $"Stock receipt {result.Document?.Number}");
        await AddEventAsync("PO", poId, $"Goods received {grn.Number}");
        return Res.Success(grn.Id, grn.Number);
    }

    public async Task<Res> ReverseGrnAsync(int id, string? reason)
    {
        var grn = await db.GoodsReceipts.Include(g => g.Lines).FirstOrDefaultAsync(g => g.Id == id);
        if (grn is null) return Res.Fail("Receipt not found.");
        if (grn.Status == GoodsReceiptStatus.Reversed) return Res.Fail("This receipt has already been reversed.");
        if (ReasonError(reason) is { } re) return Res.Fail(re);
        var lineIds = grn.Lines.Select(l => l.Id).ToList();
        if (grn.Lines.Any(l => l.InvoicedQuantity > 0))
        {
            var inv = await db.SupplierInvoiceLines.Where(l => l.GoodsReceiptLineId != null && lineIds.Contains(l.GoodsReceiptLineId.Value) && l.SupplierInvoice!.Status != InvoiceStatus.Cancelled)
                .Select(l => l.SupplierInvoice!.Number).FirstOrDefaultAsync();
            return Res.Fail($"Cannot reverse: this receipt has already been invoiced ({inv}).");
        }
        if (grn.Lines.Any(l => l.ReturnedQuantity > 0)) return Res.Fail("Cannot reverse: goods from this receipt have already been returned.");
        if (grn.StockDocumentId is null) return Res.Fail("Cannot reverse: no stock document is linked to this receipt.");

        var poId = grn.PurchaseOrderId;
        var grnId = grn.Id;
        var res = await stock.ReverseAsync(grn.StockDocumentId.Value, reason, async rev =>
        {
            var g = await db.GoodsReceipts.Include(x => x.Lines).FirstAsync(x => x.Id == grnId);
            await db.Entry(g).ReloadAsync();
            if (g.Status == GoodsReceiptStatus.Reversed) throw new DbUpdateException("already reversed");
            var po = await db.PurchaseOrders.Include(p => p.Lines).FirstAsync(p => p.Id == poId);
            foreach (var l in g.Lines) po.Lines.First(x => x.Id == l.PurchaseOrderLineId).ReceivedQuantity -= l.Quantity;
            var live = po.Lines.Where(x => !x.IsDeleted).ToList();
            if (po.Status is PurchaseOrderStatus.Received or PurchaseOrderStatus.PartiallyReceived)
                po.Status = live.All(x => x.ReceivedQuantity >= x.Quantity) ? PurchaseOrderStatus.Received
                    : live.Any(x => x.ReceivedQuantity > 0) ? PurchaseOrderStatus.PartiallyReceived : (po.SentAt != null ? PurchaseOrderStatus.Sent : PurchaseOrderStatus.Approved);
            g.Status = GoodsReceiptStatus.Reversed; g.ReversalStockDocument = rev; g.ReversalReason = reason!.Trim();
        });
        if (!res.Success)
            return Res.Fail(res.Errors.Select(e => e == StockService.ConcurrencyMessage ? "Another user changed this receipt or purchase order at the same time. Nothing was reversed. Reload and try again." : e));
        await AddEventAsync("GRN", grnId, "Reversed", reason);
        await AddEventAsync("PO", poId, $"Receipt {grn.Number} reversed", reason);
        return Res.Success(grnId, grn.Number);
    }

    // ---------------------------------------------------------------- supplier returns

    public async Task<Res> PostReturnAsync(ReturnInput inp)
    {
        var grn = await db.GoodsReceipts.Include(g => g.Lines).ThenInclude(l => l.Item).FirstOrDefaultAsync(g => g.Id == inp.GoodsReceiptId);
        if (grn is null) return Res.Fail("Select a goods receipt.");
        if (grn.Status != GoodsReceiptStatus.Posted) return Res.Fail("A reversed receipt cannot be returned.");
        var errs = new List<string>();
        var date = inp.ReturnDate ?? Today;
        if (inp.ReturnDate is null) errs.Add("Enter the return date.");
        else if (date > Today) errs.Add("Return date cannot be in the future.");
        else if (date < grn.ReceiptDate) errs.Add("Return date cannot be before the receipt date.");
        else if (date < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Return date cannot be more than 30 days in the past.");
        if (inp.Reason is null) errs.Add("Select a reason.");
        else if (inp.Reason == ReturnReason.Other && string.IsNullOrWhiteSpace(inp.Note)) errs.Add("Describe the reason in the note.");

        var active = new List<(ReturnLineInput L, int N, GoodsReceiptLine G)>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            var g = grn.Lines.FirstOrDefault(x => x.Id == l.GoodsReceiptLineId);
            if (g is null || l.Quantity == 0 && string.IsNullOrWhiteSpace(l.SerialsText)) continue;
            var qty = l.Quantity;
            if (g.Item?.TrackingType == TrackingType.Serial && qty <= 0)
            {
                var (ser, perr) = SerialParser.Parse(l.SerialsText);
                if (perr is null) qty = ser.Count;
            }
            if (qty <= 0) { errs.Add($"Line {n}: Quantity must be greater than zero."); continue; }
            l.Quantity = qty;
            if (g.Item?.TrackingType == TrackingType.Serial && string.IsNullOrWhiteSpace(l.SerialsText)) { errs.Add($"Line {n}: Enter the serial numbers to return."); continue; }
            var remaining = g.Quantity - g.ReturnedQuantity;
            if (qty > remaining) { errs.Add($"Line {n}: Return quantity {F(qty)} exceeds the quantity received ({F(remaining)})."); continue; }
            var lotId = g.LotNumber is null ? (int?)null : await db.Lots.Where(x => x.ItemId == g.ItemId && x.LotNumber == g.LotNumber).Select(x => (int?)x.Id).FirstOrDefaultAsync();
            if (g.Item?.TrackingType != TrackingType.Serial && g.LocationId is int loc)
            {
                var avail = await db.StockBalances.Where(b => b.ItemId == g.ItemId && b.LocationId == loc && b.LotId == lotId).SumAsync(b => (decimal?)b.Quantity) ?? 0;
                if (qty > avail) { errs.Add($"Line {n}: Return quantity exceeds the stock still available ({F(avail)})."); continue; }
            }
            active.Add((l, n, g));
        }
        if (active.Count == 0 && errs.Count == 0) errs.Add("Enter a return quantity on at least one line.");
        if (errs.Count > 0) return Res.Fail(errs);

        var doc = new StockDocument
        {
            Type = StockDocumentType.Issue, WarehouseId = grn.WarehouseId, PostingDate = date, Reference = Trunc(grn.Number, 50),
            Note = Trunc($"Supplier return ({inp.Reason}) {inp.Note?.Trim()}".Trim(), 500),
        };
        var k = 0;
        foreach (var a in active)
            doc.Lines.Add(new StockDocumentLine
            {
                LineNo = ++k, ItemId = a.G.ItemId, LocationId = a.G.LocationId, LotNumber = a.G.LotNumber, SerialsText = a.L.SerialsText, Quantity = a.L.Quantity, IsIncrease = false,
            });
        db.StockDocuments.Add(doc);

        SupplierReturn? ret = null;
        DebitNote? dn = null;
        var conflict = false;
        var grnId = grn.Id;
        var snap = active.Select(a => (a.G.Id, a.L.Quantity, a.L.SerialsText, a.N)).ToList();
        var supplierId = grn.SupplierId;
        var res = await stock.PostAsync(doc, async () =>
        {
            foreach (var e in db.ChangeTracker.Entries<GoodsReceiptLine>().Where(e => e.State == EntityState.Unchanged).ToList()) await e.ReloadAsync();
            var g2 = await db.GoodsReceipts.Include(g => g.Lines).FirstAsync(g => g.Id == grnId);
            var pol = await db.PurchaseOrderLines.Where(p => g2.Lines.Select(l => l.PurchaseOrderLineId).Contains(p.Id)).ToListAsync();
            foreach (var p in pol) await db.Entry(p).ReloadAsync();
            ret = new SupplierReturn
            {
                GoodsReceiptId = grnId, SupplierId = supplierId, ReturnDate = date, Reason = inp.Reason!.Value, Reference = inp.Reference?.Trim(), Note = inp.Note?.Trim(), StockDocument = doc,
            };
            decimal net = 0, tax = 0;
            var no = 0;
            foreach (var s in snap)
            {
                var gl = g2.Lines.First(x => x.Id == s.Id);
                if (s.Quantity > gl.Quantity - gl.ReturnedQuantity) { conflict = true; throw new DbUpdateException("returned"); }
                var ln = R2(s.Quantity * gl.UnitPrice);
                net += ln; tax += R2(ln * gl.TaxRate / 100m);
                gl.ReturnedQuantity += s.Quantity;
                pol.First(p => p.Id == gl.PurchaseOrderLineId).ReturnedQuantity += s.Quantity;
                ret.Lines.Add(new SupplierReturnLine { LineNo = ++no, GoodsReceiptLineId = gl.Id, ItemId = gl.ItemId, Quantity = s.Quantity, UnitPrice = gl.UnitPrice, SerialsText = s.SerialsText });
            }
            dn = new DebitNote { SupplierId = supplierId, Date = date, Net = net, Tax = tax, Total = net + tax, Status = DebitNoteStatus.Open };
            dn.Number = await stock.NextNumberAsync("DN");
            ret.Number = await stock.NextNumberAsync("RTN");
            ret.DebitNote = dn;
            db.SupplierReturns.Add(ret);
        });
        if (!res.Success)
        {
            if (conflict) return Res.Fail("Another user returned goods against this receipt at the same time. Nothing was posted. Review the quantities and try again.");
            var map = active.Select(a => a.N).ToList();
            var re = new Regex(@"^Line (\d+): (.*)$");
            return Res.Fail(res.Errors.Select(e =>
            {
                var m = re.Match(e);
                if (!m.Success) return e;
                var idx = int.Parse(m.Groups[1].Value) - 1;
                return $"Line {(idx >= 0 && idx < map.Count ? map[idx] : idx + 1)}: {m.Groups[2].Value.TrimEnd('.')}. Nothing was posted.";
            }));
        }
        await AddEventAsync("RTN", ret!.Id, "Posted", $"Debit note {dn!.Number}");
        await AddEventAsync("GRN", grnId, $"Goods returned {ret.Number}");
        return Res.Success(ret.Id, ret.Number);
    }

    private static string? Trunc(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
