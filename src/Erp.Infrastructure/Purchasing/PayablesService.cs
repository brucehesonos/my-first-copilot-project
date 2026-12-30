using Erp.Domain.Purchasing;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Purchasing;

public class InvoiceLineInput
{
    public int? GoodsReceiptLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string? Description { get; set; }
    public int? ExpenseCategoryId { get; set; }
    public int? TaxCodeId { get; set; }
}

public class InvoiceInput
{
    public int? Id { get; set; }
    public InvoiceType Type { get; set; } = InvoiceType.Supplier;
    public int SupplierId { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public DateOnly? InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    public decimal? Total { get; set; }
    public string? Note { get; set; }
    public byte[]? RowVersion { get; set; }
    public List<InvoiceLineInput> Lines { get; set; } = [];
}

public class PayAllocInput
{
    public int? SupplierInvoiceId { get; set; }
    public int? DebitNoteId { get; set; }
    public decimal Amount { get; set; }
}

public class PaymentInput
{
    public int SupplierId { get; set; }
    public DateOnly? PaymentDate { get; set; }
    public PaymentMethod? Method { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public List<PayAllocInput> Lines { get; set; } = [];
}

/// <summary>Supplier / expense invoices (three-way match) and payments.</summary>
public class PayablesService(ErpDbContext db, StockService stock, ICurrentUser user, ApprovalPolicy policy)
{
    public const decimal PriceTolerancePct = 5m;
    public const decimal TotalTolerance = 0.05m;

    private static DateOnly Today => StockService.Today;
    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static string F(decimal v) => v.ToString("0.####");
    private static string M(decimal v) => v.ToString("N2");
    private bool Me(string? name) => name is not null && string.Equals(name, user.UserName, StringComparison.OrdinalIgnoreCase);

    private async Task EventAsync(string type, int id, string ev, string? note = null)
    {
        db.DocumentEvents.Add(new DocumentEvent { DocType = type, DocumentId = id, Event = ev, Note = note?.Trim() });
        await db.SaveChangesAsync();
    }

    // ---------------------------------------------------------------- invoices

    public async Task<Res> SaveInvoiceAsync(InvoiceInput inp, bool submit)
    {
        var errs = new List<string>();
        SupplierInvoice? inv = null;
        if (inp.Id is int id)
        {
            inv = await db.SupplierInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id);
            if (inv is null) return Res.Fail("Invoice not found.");
            var editable = inv.Status == InvoiceStatus.Draft || inv.Status == InvoiceStatus.OnHold && inv.Type == InvoiceType.Supplier;
            if (!editable) return Res.Fail("This invoice can no longer be edited.");
            inp.Type = inv.Type;
            if (inv.Status == InvoiceStatus.OnHold) submit = true;
            if (inp.RowVersion is { Length: > 0 }) db.Entry(inv).Property(i => i.RowVersion).OriginalValue = inp.RowVersion;
        }
        var expense = inp.Type == InvoiceType.Expense;

        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == inp.SupplierId);
        if (supplier is null) errs.Add("Select a supplier.");
        var number = inp.SupplierInvoiceNumber?.Trim();
        if (string.IsNullOrEmpty(number)) errs.Add("Enter the supplier's invoice number.");
        else if (number.Length > 50) errs.Add("Supplier invoice number can be at most 50 characters.");
        else if (supplier is not null)
        {
            var dup = await db.SupplierInvoices.Where(i => i.SupplierId == supplier.Id && i.SupplierInvoiceNumber == number && i.Status != InvoiceStatus.Cancelled && i.Id != (inv != null ? inv.Id : 0))
                .Select(i => i.Number).FirstOrDefaultAsync();
            if (dup is not null) errs.Add($"Supplier invoice number {number} already exists for {supplier.Name} ({dup}).");
        }
        var date = inp.InvoiceDate ?? Today;
        if (inp.InvoiceDate is null) errs.Add("Enter the invoice date.");
        else if (date > Today) errs.Add("Invoice date cannot be in the future.");
        var due = inp.DueDate ?? PaymentTerms.DueDate(inp.PaymentTerm, date);
        if (due < date) errs.Add("Due date cannot be before the invoice date.");
        if ((inp.Note?.Length ?? 0) > 500) errs.Add("Note can be at most 500 characters.");
        if (inp.Lines.Count == 0) errs.Add("Add at least one line.");

        var ownReserved = inv is { Status: InvoiceStatus.OnHold } ? inv.Lines.Where(l => !l.IsDeleted && l.GoodsReceiptLineId != null).GroupBy(l => l.GoodsReceiptLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity)) : [];
        var grnIds = inp.Lines.Where(l => l.GoodsReceiptLineId != null).Select(l => l.GoodsReceiptLineId!.Value).ToList();
        var grnLines = await db.GoodsReceiptLines.Include(l => l.GoodsReceipt).Include(l => l.PurchaseOrderLine!).ThenInclude(p => p.PurchaseOrder).Include(l => l.Item)
            .Where(l => grnIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
        var catIds = inp.Lines.Where(l => l.ExpenseCategoryId != null).Select(l => l.ExpenseCategoryId!.Value).ToList();
        var cats = await db.ExpenseCategories.Where(c => catIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var taxIds = inp.Lines.Where(l => l.TaxCodeId != null).Select(l => l.TaxCodeId!.Value).ToList();
        var taxes = await db.TaxCodes.Where(t => taxIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);

        var built = new List<SupplierInvoiceLine>();
        var holds = new List<string>();
        var used = new Dictionary<int, decimal>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            var line = new SupplierInvoiceLine { LineNo = n, Quantity = l.Quantity, UnitPrice = l.UnitPrice };
            if (l.UnitPrice < 0 || l.UnitPrice != Math.Round(l.UnitPrice, 4)) { errs.Add($"Line {n}: Unit price must not be negative and allows at most 4 decimals."); continue; }
            if (expense)
            {
                line.Quantity = 1;
                if (string.IsNullOrWhiteSpace(l.Description)) errs.Add($"Line {n}: Enter a description.");
                else if (l.Description.Trim().Length > 200) errs.Add($"Line {n}: Description can be at most 200 characters.");
                line.Description = l.Description?.Trim();
                if (l.ExpenseCategoryId is null || !cats.TryGetValue(l.ExpenseCategoryId.Value, out var cat)) errs.Add($"Line {n}: Select an expense category.");
                else if (!cat.IsActive) errs.Add($"Line {n}: Category {cat.Code} is inactive.");
                else line.ExpenseCategoryId = cat.Id;
                if (l.UnitPrice <= 0) errs.Add($"Line {n}: Amount must be greater than zero.");
                if (l.TaxCodeId is null || !taxes.TryGetValue(l.TaxCodeId.Value, out var tax)) errs.Add($"Line {n}: Select a tax code.");
                else { line.TaxCodeId = tax.Id; line.TaxRate = tax.Rate; }
            }
            else
            {
                if (l.Quantity <= 0) { errs.Add($"Line {n}: Quantity must be greater than zero."); continue; }
                if (l.Quantity != Math.Round(l.Quantity, 4)) { errs.Add($"Line {n}: Quantity allows at most 4 decimals."); continue; }
                if (l.GoodsReceiptLineId is null || !grnLines.TryGetValue(l.GoodsReceiptLineId.Value, out var g) || g.GoodsReceipt!.Status != GoodsReceiptStatus.Posted
                    || g.GoodsReceipt.SupplierId != inp.SupplierId)
                { errs.Add($"Line {n}: Select received goods of this supplier."); continue; }
                var avail = g.Quantity - g.InvoicedQuantity - g.ReturnedQuantity + ownReserved.GetValueOrDefault(g.Id) - used.GetValueOrDefault(g.Id);
                if (l.Quantity > avail) { errs.Add($"Line {n}: invoiced quantity {F(l.Quantity)} is more than received and not yet invoiced ({F(Math.Max(0, avail))})."); continue; }
                used[g.Id] = used.GetValueOrDefault(g.Id) + l.Quantity;
                if (submit && g.PurchaseOrderLine!.PurchaseOrder!.Status == PurchaseOrderStatus.PendingApproval)
                    errs.Add($"Line {n}: Purchase order {g.PurchaseOrderLine.PurchaseOrder.Number} has a pending revision and cannot be invoiced until it is approved.");
                line.GoodsReceiptLineId = g.Id; line.PurchaseOrderLineId = g.PurchaseOrderLineId; line.ItemId = g.ItemId;
                line.Description = g.Item?.Name; line.TaxRate = g.TaxRate; line.PoUnitPrice = g.UnitPrice;
                var po = g.UnitPrice;
                var pct = po == 0 ? (l.UnitPrice == 0 ? 0 : 100) : (l.UnitPrice - po) / po * 100m;
                if (pct == 0) line.MatchResult = MatchResult.Matched;
                else if (Math.Abs(pct) <= PriceTolerancePct) line.MatchResult = MatchResult.WithinTolerance;
                else
                {
                    line.MatchResult = MatchResult.PriceVariance;
                    line.MatchMessage = $"Price {F(l.UnitPrice)} is {Math.Abs(Math.Round(pct, 1))}% {(pct > 0 ? "above" : "below")} PO price {F(po)} (limit {PriceTolerancePct:0}%).";
                    holds.Add($"Line {n}: {line.MatchMessage}");
                }
            }
            line.LineNet = R2(line.Quantity * line.UnitPrice);
            line.LineTax = R2(line.LineNet * line.TaxRate / 100m);
            built.Add(line);
        }
        var calc = built.Sum(b => b.LineNet + b.LineTax);
        if (errs.Count == 0)
        {
            if (submit && (inp.Total ?? calc) <= 0) errs.Add("An invoice with a zero total cannot be submitted for payment. Correct the amounts or do not record the invoice.");
            if (inp.Total is null && !expense) errs.Add("Enter the invoice total.");
            else if (inp.Total is { } t && Math.Abs(t - calc) > TotalTolerance)
                errs.Add($"Invoice total {M(t)} does not equal lines plus tax {M(calc)}. Differences up to 0.05 are accepted.");
        }
        if (errs.Count > 0) return Res.Fail(errs);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var isNew = inv is null;
            if (inv is null) { inv = new SupplierInvoice { Type = inp.Type }; db.SupplierInvoices.Add(inv); }
            else
            {
                if (inv.Status == InvoiceStatus.OnHold) await ReleaseReservationAsync(inv);
                foreach (var old in inv.Lines.ToList()) db.SupplierInvoiceLines.Remove(old);
            }
            inv.SupplierId = inp.SupplierId; inv.SupplierInvoiceNumber = number!; inv.InvoiceDate = date; inv.PaymentTerm = inp.PaymentTerm; inv.DueDate = due;
            inv.Subtotal = built.Sum(b => b.LineNet); inv.TaxTotal = built.Sum(b => b.LineTax); inv.Total = inp.Total ?? calc;
            inv.Note = inp.Note?.Trim(); inv.HoldReasons = null; inv.HeldAt = null; inv.VarianceAmount = 0;
            foreach (var b in built) inv.Lines.Add(b);

            string ev;
            if (!submit) { inv.Status = InvoiceStatus.Draft; ev = isNew ? "Created" : "Saved"; }
            else if (expense)
            {
                inv.Status = inv.Total > policy.Limit ? InvoiceStatus.PendingApproval : InvoiceStatus.Approved;
                ev = inv.Status == InvoiceStatus.Approved ? "Submitted: approved for payment" : "Submitted: pending approval";
            }
            else
            {
                await ReserveAsync(built);
                if (holds.Count > 0) { inv.Status = InvoiceStatus.OnHold; inv.HoldReasons = string.Join("\n", holds); inv.HeldAt = DateTime.UtcNow; ev = "Matched: on hold"; }
                else { inv.Status = InvoiceStatus.Approved; ev = "Matched: approved for payment"; }
            }
            if (isNew) inv.Number = await stock.NextNumberAsync("API");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("API", inv.Id, ev, inv.HoldReasons);
            return Res.Success(inv.Id, inv.Number);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return Res.Fail("The invoice could not be saved because the received quantities or the invoice changed at the same time. Review the available quantities and try again.");
        }
    }

    private async Task ReserveAsync(List<SupplierInvoiceLine> lines)
    {
        foreach (var l in lines.Where(x => x.GoodsReceiptLineId != null))
        {
            var g = await db.GoodsReceiptLines.FirstAsync(x => x.Id == l.GoodsReceiptLineId);
            var p = await db.PurchaseOrderLines.FirstAsync(x => x.Id == l.PurchaseOrderLineId);
            g.InvoicedQuantity += l.Quantity; p.InvoicedQuantity += l.Quantity;
        }
    }

    private async Task ReleaseReservationAsync(SupplierInvoice inv)
    {
        foreach (var l in inv.Lines.Where(x => x.GoodsReceiptLineId != null && !x.IsDeleted))
        {
            var g = await db.GoodsReceiptLines.FirstAsync(x => x.Id == l.GoodsReceiptLineId);
            var p = await db.PurchaseOrderLines.FirstAsync(x => x.Id == l.PurchaseOrderLineId);
            g.InvoicedQuantity -= l.Quantity; p.InvoicedQuantity -= l.Quantity;
        }
    }

    public async Task<Res> ReleaseAsync(int id, string? reason, bool acceptVariance)
    {
        var inv = await db.SupplierInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id);
        if (inv is null) return Res.Fail("Invoice not found.");
        if (inv.Status != InvoiceStatus.OnHold) return Res.Fail("Only invoices on hold can be released.");
        if (string.IsNullOrWhiteSpace(reason)) return Res.Fail("Enter a reason to release this invoice.");
        if (reason.Trim().Length > 250) return Res.Fail(PurchasingService.TooLongReasonMsg);
        if (!acceptVariance) return Res.Fail("Tick the box to accept the variance.");
        inv.VarianceAmount = inv.Lines.Where(l => l.MatchResult == MatchResult.PriceVariance).Sum(l => R2((l.UnitPrice - l.PoUnitPrice) * l.Quantity));
        foreach (var l in inv.Lines.Where(l => l.MatchResult == MatchResult.PriceVariance)) l.MatchResult = MatchResult.AcceptedVariance;
        inv.Status = InvoiceStatus.Approved; inv.ReleasedBy = user.UserName; inv.ReleasedAt = DateTime.UtcNow; inv.ReleaseReason = reason.Trim();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return Res.Fail("This invoice was changed by someone else. Reload it and try again."); }
        await EventAsync("API", id, "Released from hold", $"{reason.Trim()} (variance {M(inv.VarianceAmount)})");
        return Res.Success(id, inv.Number);
    }

    public async Task<Res> ExpenseDecisionAsync(int id, bool approve, string? reason, bool isHigh)
    {
        var inv = await db.SupplierInvoices.FirstOrDefaultAsync(i => i.Id == id);
        if (inv is null || inv.Type != InvoiceType.Expense) return Res.Fail("Expense invoice not found.");
        if (inv.Status != InvoiceStatus.PendingApproval) return Res.Fail("Only invoices pending approval can be approved or rejected.");
        if (approve)
        {
            if (Me(inv.CreatedBy)) return Res.Fail("You entered this invoice, so you cannot approve it. Ask another approver.");
            if (inv.Total > policy.Limit && !isHigh) return Res.Fail($"This invoice total ({M(inv.Total)}) is above {M(policy.Limit)}. It needs approval by an Administrator or Finance approver.");
            inv.Status = InvoiceStatus.Approved; inv.ApprovedBy = user.UserName;
        }
        else
        {
            if (PurchasingService.ReasonError(reason) is { } e) return Res.Fail(e);
            inv.Status = InvoiceStatus.Draft; inv.Reason = reason!.Trim();
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return Res.Fail("This invoice was changed by someone else. Reload it and try again."); }
        await EventAsync("API", id, approve ? "Approved for payment" : "Rejected, returned to draft", reason);
        return Res.Success(id, inv.Number);
    }

    public async Task<Res> CancelInvoiceAsync(int id, string? reason)
    {
        var inv = await db.SupplierInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id);
        if (inv is null) return Res.Fail("Invoice not found.");
        if (inv.PaidAmount > 0 || inv.Status is InvoiceStatus.PartiallyPaid or InvoiceStatus.Paid)
            return Res.Fail("Cannot cancel: the invoice has payments. Void the payment first.");
        if (inv.Status == InvoiceStatus.Cancelled) return Res.Fail("This invoice is already cancelled.");
        if (PurchasingService.ReasonError(reason) is { } e) return Res.Fail(e);
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (inv.Status is InvoiceStatus.OnHold or InvoiceStatus.Approved) await ReleaseReservationAsync(inv);
            inv.Status = InvoiceStatus.Cancelled; inv.Reason = reason!.Trim();
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail("This invoice was changed by someone else. Reload it and try again."); }
        await EventAsync("API", id, "Cancelled", reason);
        return Res.Success(id, inv.Number);
    }

    // ---------------------------------------------------------------- payments

    public async Task<Res> PostPaymentAsync(PaymentInput inp)
    {
        var errs = new List<string>();
        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == inp.SupplierId);
        if (supplier is null) return Res.Fail("Select a supplier.");
        var date = inp.PaymentDate ?? Today;
        if (inp.PaymentDate is null) errs.Add("Enter the payment date.");
        else if (date > Today) errs.Add("Payment date cannot be in the future.");
        else if (date < Today.AddDays(-StockService.BackDatingDays)) errs.Add("Payment date cannot be more than 30 days in the past.");
        if (inp.Method is null) errs.Add("Select a payment method.");
        else if (inp.Method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(inp.Reference)) errs.Add("Reference is required for cheques and bank transfers.");
        if ((inp.Reference?.Trim().Length ?? 0) > 50) errs.Add("Reference can be at most 50 characters.");
        if ((inp.Note?.Trim().Length ?? 0) > 250) errs.Add("Note can be at most 250 characters.");

        var rows = inp.Lines.Where(l => l.Amount != 0).ToList();
        var invIds = rows.Where(r => r.SupplierInvoiceId != null).Select(r => r.SupplierInvoiceId!.Value).ToList();
        var dnIds = rows.Where(r => r.DebitNoteId != null).Select(r => r.DebitNoteId!.Value).ToList();
        var invoices = await db.SupplierInvoices.Where(i => invIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var notes = await db.DebitNotes.Where(d => dnIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
        var payment = new Payment { SupplierId = supplier.Id, PaymentDate = date, Method = inp.Method ?? PaymentMethod.BankTransfer, Reference = inp.Reference?.Trim(), Note = inp.Note?.Trim() };
        decimal total = 0;
        foreach (var r in rows)
        {
            if (r.Amount < 0 || r.Amount != Math.Round(r.Amount, 2)) { errs.Add("Amounts must be positive with at most 2 decimals."); continue; }
            if (r.SupplierInvoiceId is int iid)
            {
                if (!invoices.TryGetValue(iid, out var inv) || inv.SupplierId != supplier.Id) { errs.Add("An invoice does not belong to this supplier."); continue; }
                if (inv.Status == InvoiceStatus.OnHold) { errs.Add($"Invoice {inv.Number} is on hold and cannot be paid."); continue; }
                if (inv.Status is not (InvoiceStatus.Approved or InvoiceStatus.PartiallyPaid)) { errs.Add($"Invoice {inv.Number} is {inv.Status} and cannot be paid."); continue; }
                if (Me(inv.CreatedBy)) { errs.Add($"You entered {inv.Number}, so someone else must post the payment for it."); continue; }
                if (r.Amount > inv.Open) { errs.Add($"Amount allocated to {inv.Number} ({M(r.Amount)}) exceeds its open amount ({M(inv.Open)})."); continue; }
                inv.PaidAmount += r.Amount;
                inv.Status = inv.PaidAmount >= inv.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
                payment.Allocations.Add(new PaymentAllocation { SupplierInvoiceId = inv.Id, Amount = r.Amount });
                total += r.Amount;
            }
            else if (r.DebitNoteId is int did)
            {
                if (!notes.TryGetValue(did, out var dn) || dn.SupplierId != supplier.Id) { errs.Add("A debit note does not belong to this supplier."); continue; }
                if (r.Amount > dn.Open) { errs.Add($"Amount applied from {dn.Number} ({M(r.Amount)}) exceeds its open amount ({M(dn.Open)})."); continue; }
                dn.AppliedAmount += r.Amount;
                dn.Status = dn.AppliedAmount >= dn.Total ? DebitNoteStatus.Applied : DebitNoteStatus.PartlyApplied;
                payment.Allocations.Add(new PaymentAllocation { DebitNoteId = dn.Id, Amount = -r.Amount });
                total -= r.Amount;
            }
        }
        if (errs.Count == 0 && total <= 0) errs.Add("Payment total must be greater than zero.");
        if (errs.Count > 0) return Res.Fail(errs.Distinct());
        payment.Amount = total;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            payment.Number = await stock.NextNumberAsync("PAY");
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return Res.Fail("Another payment changed these invoices. Nothing was posted. Review the open amounts and try again.");
        }
        await EventAsync("PAY", payment.Id, "Posted");
        foreach (var iid in invIds.Distinct()) await EventAsync("API", iid, $"Payment {payment.Number}");
        return Res.Success(payment.Id, payment.Number);
    }

    public async Task<Res> VoidPaymentAsync(int id, string? reason)
    {
        var pay = await db.Payments.Include(p => p.Allocations).FirstOrDefaultAsync(p => p.Id == id);
        if (pay is null) return Res.Fail("Payment not found.");
        if (pay.Status == PaymentStatus.Voided) return Res.Fail("This payment has already been voided.");
        if (PurchasingService.ReasonError(reason) is { } e) return Res.Fail(e);
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            foreach (var a in pay.Allocations)
            {
                if (a.SupplierInvoiceId is int iid)
                {
                    var inv = await db.SupplierInvoices.FirstAsync(i => i.Id == iid);
                    inv.PaidAmount -= a.Amount;
                    inv.Status = inv.PaidAmount <= 0 ? InvoiceStatus.Approved : InvoiceStatus.PartiallyPaid;
                }
                else if (a.DebitNoteId is int did)
                {
                    var dn = await db.DebitNotes.FirstAsync(d => d.Id == did);
                    dn.AppliedAmount += a.Amount;
                    dn.Status = dn.AppliedAmount <= 0 ? DebitNoteStatus.Open : DebitNoteStatus.PartlyApplied;
                }
            }
            pay.Status = PaymentStatus.Voided; pay.VoidReason = reason!.Trim(); pay.VoidedBy = user.UserName; pay.VoidedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail("This payment was changed by someone else. Reload it and try again."); }
        await EventAsync("PAY", id, "Voided", reason);
        return Res.Success(id, pay.Number);
    }
}
