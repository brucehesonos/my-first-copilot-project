using System.Data;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Sales;

public class InvLineInput
{
    public int? ShipmentLineId { get; set; }
    public decimal Quantity { get; set; }
    public int? RevenueCategoryId { get; set; }
    public string? Description { get; set; }
    public decimal UnitPrice { get; set; }
    public int? TaxCodeId { get; set; }
}

public class InvoiceInput
{
    public int CustomerId { get; set; }
    public List<int> ShipmentIds { get; set; } = [];
    public DateOnly? InvoiceDate { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public decimal? HeaderTotal { get; set; }
    public List<InvLineInput> Lines { get; set; } = [];
}

public class AllocationInput
{
    public int InvoiceId { get; set; }
    public decimal Amount { get; set; }
}

public class ReceiptInput
{
    public int? Id { get; set; }
    public int CustomerId { get; set; }
    public DateOnly? Date { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.BankTransfer;
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public decimal Amount { get; set; }
    public List<AllocationInput> Allocations { get; set; } = [];
}

/// <summary>Customer invoices, credit notes, receipts and refunds. Every AR change is serialized per customer.</summary>
public class ReceivablesService(ErpDbContext db, StockService stock, ICurrentUser user, SalesPolicy policy)
{
    private static DateOnly Today => StockService.Today;
    private static decimal R2(decimal v) => SalesRules.R2(v);
    private static string M(decimal v) => SalesRules.M(v);
    private static string F(decimal v) => SalesRules.F(v);
    public const string ConcurrencyMsg = "This document changed while you were working (paid, credited or invoiced by someone else). Nothing was saved; review and try again.";

    private bool SameUser(string? name) => name is not null && string.Equals(name, user.UserName, StringComparison.OrdinalIgnoreCase);

    private async Task EventAsync(string type, int id, string ev, string? note = null)
    {
        db.DocumentEvents.Add(new DocumentEvent { DocType = type, DocumentId = id, Event = SalesRules.Trunc(ev, 80)!, Note = SalesRules.Trunc(note?.Trim(), 500) });
        await db.SaveChangesAsync();
    }

    private Task LockCustomerAsync(int customerId) => stock.LockAsync("erp-ar-" + customerId);

    private static void SetStatus(CustomerInvoice i)
    {
        if (i.Status is CustomerInvoiceStatus.Draft or CustomerInvoiceStatus.Cancelled) return;
        i.Status = i.Open <= 0 ? CustomerInvoiceStatus.Paid : i.PaidAmount + i.CreditedAmount > 0 ? CustomerInvoiceStatus.PartiallyPaid : CustomerInvoiceStatus.Posted;
    }

    // ------------------------------------------------------------------ invoices

    public async Task<Res> CreateInvoiceAsync(InvoiceInput inp)
    {
        var errs = new List<string>();
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == inp.CustomerId);
        if (customer is null) return Res.Fail("Select a customer.");
        var date = inp.InvoiceDate ?? Today;
        if (date > Today) errs.Add("Invoice date cannot be in the future.");
        if (inp.ShipmentIds.Count == 0) errs.Add("Select at least one shipment to invoice.");
        var shipments = await db.Shipments.Include(s => s.Lines).Where(s => inp.ShipmentIds.Contains(s.Id)).ToListAsync();
        foreach (var s in shipments)
        {
            if (s.CustomerId != inp.CustomerId) errs.Add($"Shipment {s.Number} belongs to another customer.");
            else if (s.Status != ShipmentStatus.Posted) errs.Add($"Shipment {s.Number} was reversed and cannot be invoiced.");
        }
        if (shipments.Count != inp.ShipmentIds.Distinct().Count()) errs.Add("A selected shipment was not found.");
        var shipLines = shipments.SelectMany(s => s.Lines).ToDictionary(l => l.Id);
        var items = await db.Items.Where(i => shipLines.Values.Select(l => l.ItemId).Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var prepared = new List<(ShipmentLine S, decimal Qty, int N)>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            if (l.ShipmentLineId is not int slId || !shipLines.TryGetValue(slId, out var sl)) { errs.Add($"Line {n}: This line does not belong to the selected shipments."); continue; }
            if (l.Quantity == 0) continue;
            if (l.Quantity < 0 || decimal.Round(l.Quantity, 4) != l.Quantity) { errs.Add($"Line {n}: Quantity must be greater than zero (max 4 decimals)."); continue; }
            prepared.Add((sl, l.Quantity, n));
        }
        if (prepared.Count == 0 && errs.Count == 0) errs.Add("Enter a quantity to invoice on at least one line.");
        foreach (var g in prepared.GroupBy(p => p.S.Id))
        {
            var s = g.First().S;
            var room = s.Quantity - s.ReturnedQuantity - s.InvoicedQuantity;
            if (g.Sum(x => x.Qty) > room) errs.Add($"Line {g.First().N}: invoicing {F(g.Sum(x => x.Qty))} exceeds the shipped quantity not yet invoiced ({F(Math.Max(0, room))}).");
        }
        var (net, tax) = SalesRules.Totals(prepared.Select(p => (p.Qty, p.S.UnitPrice, p.S.TaxRate)));
        if (errs.Count == 0)
        {
            if (net + tax <= 0) errs.Add("The invoice total must be greater than zero.");
            else if (inp.HeaderTotal is decimal ht && Math.Abs(ht - (net + tax)) > policy.Tolerance)
                errs.Add($"The entered total {M(ht)} differs from the calculated total {M(net + tax)} by more than {M(policy.Tolerance)}.");
        }
        if (errs.Count > 0) return Res.Fail(errs);

        var invoice = new CustomerInvoice
        {
            CustomerId = inp.CustomerId, InvoiceDate = date, Status = CustomerInvoiceStatus.Draft, PaymentTerm = customer.PaymentTerm,
            DueDate = PaymentTerms.DueDate(customer.PaymentTerm, date), Reference = SalesRules.Trunc(inp.Reference?.Trim(), 60), Note = inp.Note?.Trim(),
            Net = net, Tax = tax, Total = net + tax,
        };
        var no = 0;
        var solIds = prepared.Select(p => p.S.SalesOrderLineId).Distinct().ToList();
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await LockCustomerAsync(inp.CustomerId);
            foreach (var e in db.ChangeTracker.Entries<ShipmentLine>().ToList()) await e.ReloadAsync();
            var sols = await db.SalesOrderLines.Where(x => solIds.Contains(x.Id)).ToListAsync();
            foreach (var p in prepared)
            {
                var fresh = await db.ShipmentLines.FirstAsync(x => x.Id == p.S.Id);
                await db.Entry(fresh).ReloadAsync();
                if (fresh.Quantity - fresh.ReturnedQuantity - fresh.InvoicedQuantity < p.Qty) return Res.Fail(ConcurrencyMsg);
                fresh.InvoicedQuantity += p.Qty;
                sols.First(x => x.Id == fresh.SalesOrderLineId).InvoicedQuantity += p.Qty;
                invoice.Lines.Add(new CustomerInvoiceLine
                {
                    LineNo = ++no, ShipmentLineId = fresh.Id, SalesOrderLineId = fresh.SalesOrderLineId, ItemId = fresh.ItemId, Quantity = p.Qty,
                    UnitPrice = fresh.UnitPrice, UnitCost = fresh.UnitCost, TaxRate = fresh.TaxRate,
                });
            }
            db.CustomerInvoices.Add(invoice);
            await db.SaveChangesAsync();
            foreach (var soId in await db.SalesOrderLines.Where(x => solIds.Contains(x.Id)).Select(x => x.SalesOrderId).Distinct().ToListAsync())
            {
                var so = await db.SalesOrders.Include(x => x.Lines).FirstAsync(x => x.Id == soId);
                SalesRules.Refresh(so);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
        await EventAsync("INV", invoice.Id, "Created (draft)");
        return Res.Success(invoice.Id, "Draft");
    }

    public async Task<Res> CreateServiceInvoiceAsync(InvoiceInput inp)
    {
        var errs = new List<string>();
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == inp.CustomerId);
        if (customer is null) return Res.Fail("Select a customer.");
        var date = inp.InvoiceDate ?? Today;
        if (date > Today) errs.Add("Invoice date cannot be in the future.");
        var cats = await db.RevenueCategories.ToDictionaryAsync(c => c.Id);
        var taxes = await db.TaxCodes.ToDictionaryAsync(t => t.Id);
        var defTax = customer.DefaultTaxCodeId ?? await db.TaxCodes.Where(t => t.IsActive).OrderByDescending(t => t.IsDefault).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        var lines = new List<CustomerInvoiceLine>();
        var n = 0;
        foreach (var l in inp.Lines)
        {
            n++;
            if (l.RevenueCategoryId is not int cid || !cats.TryGetValue(cid, out var cat)) { errs.Add($"Line {n}: Select a revenue category."); continue; }
            if (!cat.IsActive) errs.Add($"Line {n}: Revenue category {cat.Name} is inactive.");
            if (string.IsNullOrWhiteSpace(l.Description)) errs.Add($"Line {n}: Enter a description.");
            if (l.Quantity <= 0) errs.Add($"Line {n}: Quantity must be greater than zero.");
            if (l.UnitPrice < 0) errs.Add($"Line {n}: Unit price cannot be negative.");
            var tid = l.TaxCodeId ?? defTax;
            if (tid is null || !taxes.TryGetValue(tid.Value, out var tc)) { errs.Add($"Line {n}: Select a tax code."); continue; }
            lines.Add(new CustomerInvoiceLine { LineNo = n, RevenueCategoryId = cid, Description = SalesRules.Trunc(l.Description?.Trim(), 200), Quantity = l.Quantity, UnitPrice = l.UnitPrice, TaxRate = tc.Rate });
        }
        if (lines.Count == 0 && errs.Count == 0) errs.Add("Add at least one line.");
        var (net, tax) = SalesRules.Totals(lines.Select(l => (l.Quantity, l.UnitPrice, l.TaxRate)));
        if (errs.Count == 0)
        {
            if (net + tax <= 0) errs.Add("The invoice total must be greater than zero.");
            else if (inp.HeaderTotal is decimal ht && Math.Abs(ht - (net + tax)) > policy.Tolerance)
                errs.Add($"The entered total {M(ht)} differs from the calculated total {M(net + tax)} by more than {M(policy.Tolerance)}.");
        }
        if (errs.Count > 0) return Res.Fail(errs);
        var invoice = new CustomerInvoice
        {
            CustomerId = inp.CustomerId, InvoiceDate = date, Status = CustomerInvoiceStatus.Draft, IsService = true, PaymentTerm = customer.PaymentTerm,
            DueDate = PaymentTerms.DueDate(customer.PaymentTerm, date), Reference = SalesRules.Trunc(inp.Reference?.Trim(), 60), Note = inp.Note?.Trim(),
            Net = net, Tax = tax, Total = net + tax, Lines = lines,
        };
        db.CustomerInvoices.Add(invoice);
        await db.SaveChangesAsync();
        await EventAsync("INV", invoice.Id, "Created (draft)");
        return Res.Success(invoice.Id, "Draft");
    }

    public async Task<Res> PostInvoiceAsync(int id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var inv = await db.CustomerInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id);
            if (inv is null) return Res.Fail("Invoice not found.");
            if (inv.Status != CustomerInvoiceStatus.Draft) return Res.Fail("Only draft invoices can be posted.");
            if (inv.Total <= 0) return Res.Fail("The invoice total must be greater than zero.");
            await LockCustomerAsync(inv.CustomerId);
            await db.Entry(inv).ReloadAsync();
            if (inv.Status != CustomerInvoiceStatus.Draft) return Res.Fail(ConcurrencyMsg);
            inv.Number = await stock.NextNumberAsync("INV");
            inv.Status = CustomerInvoiceStatus.Posted;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("INV", id, "Posted");
            return Res.Success(id, inv.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    public async Task<Res> CancelInvoiceAsync(int id, string? reason)
    {
        if (SalesService.ReasonError(reason) is { } re) return Res.Fail(re);
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var inv = await db.CustomerInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id);
            if (inv is null) return Res.Fail("Invoice not found.");
            await LockCustomerAsync(inv.CustomerId);
            await db.Entry(inv).ReloadAsync();
            if (inv.Status != CustomerInvoiceStatus.Draft) return Res.Fail("Only draft invoices can be cancelled. Correct a posted invoice with a credit note.");
            if (inv.PaidAmount > 0 || inv.CreditedAmount > 0) return Res.Fail("Cannot cancel: payments or credit notes are applied to this invoice. Void the receipts first.");
            var solIds = new HashSet<int>();
            foreach (var l in inv.Lines.Where(l => l.ShipmentLineId != null))
            {
                var sl = await db.ShipmentLines.FirstAsync(x => x.Id == l.ShipmentLineId);
                sl.InvoicedQuantity -= l.Quantity;
                var ol = await db.SalesOrderLines.FirstAsync(x => x.Id == sl.SalesOrderLineId);
                ol.InvoicedQuantity -= l.Quantity;
                solIds.Add(ol.SalesOrderId);
            }
            inv.Status = CustomerInvoiceStatus.Cancelled; inv.CancelReason = reason!.Trim();
            await db.SaveChangesAsync();
            foreach (var soId in solIds)
            {
                var so = await db.SalesOrders.Include(x => x.Lines).FirstAsync(x => x.Id == soId);
                SalesRules.Refresh(so);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("INV", id, "Cancelled", reason);
            return Res.Success(id, inv.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    // ------------------------------------------------------------------ credit notes

    public async Task<Res> ApplyCreditNoteAsync(int creditNoteId, int invoiceId, decimal amount, DateOnly? date)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var cn = await db.CreditNotes.FirstOrDefaultAsync(c => c.Id == creditNoteId);
            var inv = await db.CustomerInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId);
            if (cn is null || inv is null) return Res.Fail("Credit note or invoice not found.");
            await LockCustomerAsync(cn.CustomerId);
            await db.Entry(cn).ReloadAsync(); await db.Entry(inv).ReloadAsync();
            if (cn.CustomerId != inv.CustomerId) return Res.Fail("The credit note and the invoice belong to different customers.");
            if (inv.Status is not (CustomerInvoiceStatus.Posted or CustomerInvoiceStatus.PartiallyPaid)) return Res.Fail("Credit can only be applied to an open posted invoice.");
            if (amount <= 0 || decimal.Round(amount, 2) != amount) return Res.Fail("Enter an amount greater than zero (2 decimals).");
            if (amount > cn.Open) return Res.Fail($"Amount exceeds the open credit note balance ({M(cn.Open)}).");
            if (amount > inv.Open) return Res.Fail($"Amount exceeds the open invoice balance ({M(inv.Open)}).");
            cn.AppliedAmount += amount; inv.CreditedAmount += amount;
            SetStatus(inv);
            db.CreditNoteApplications.Add(new CreditNoteApplication { CreditNoteId = cn.Id, CustomerInvoiceId = inv.Id, Amount = amount, Date = date ?? Today });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("CN", cn.Id, "Applied", $"{M(amount)} to {inv.Number}");
            await EventAsync("INV", inv.Id, "Credit applied", $"{M(amount)} from {cn.Number}");
            return Res.Success(cn.Id, cn.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    public async Task<Res> RefundCreditNoteAsync(int creditNoteId, decimal amount, PaymentMethod method, string? reference, DateOnly? date, string? note)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var cn = await db.CreditNotes.FirstOrDefaultAsync(c => c.Id == creditNoteId);
            if (cn is null) return Res.Fail("Credit note not found.");
            await LockCustomerAsync(cn.CustomerId);
            await db.Entry(cn).ReloadAsync();
            if (amount <= 0 || decimal.Round(amount, 2) != amount) return Res.Fail("Enter an amount greater than zero (2 decimals).");
            if (amount > cn.Open) return Res.Fail($"Amount exceeds the open credit note balance ({M(cn.Open)}).");
            if (method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(reference)) return Res.Fail("Enter a reference for this payment method.");
            var d = date ?? Today;
            if (d > Today) return Res.Fail("Date cannot be in the future.");
            var r = new CustomerReceipt
            {
                Type = ReceiptType.Refund, CustomerId = cn.CustomerId, Date = d, Method = method, Reference = SalesRules.Trunc(reference?.Trim(), 60), Note = note?.Trim(),
                Amount = amount, Status = ReceiptStatus.Posted, CreditNoteId = cn.Id,
            };
            r.Number = await stock.NextNumberAsync("RCT");
            cn.RefundedAmount += amount;
            db.CustomerReceipts.Add(r);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("CN", cn.Id, "Refund recorded", $"{M(amount)} ({r.Number})");
            await EventAsync("RCT", r.Id, "Posted");
            return Res.Success(r.Id, r.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    // ------------------------------------------------------------------ receipts

    public async Task<Res> SaveReceiptAsync(ReceiptInput inp)
    {
        var errs = new List<string>();
        CustomerReceipt? r = null;
        if (inp.Id is int id)
        {
            r = await db.CustomerReceipts.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.Type == ReceiptType.Receipt);
            if (r is null) return Res.Fail("Receipt not found.");
            if (r.Status != ReceiptStatus.Draft) return Res.Fail("Only draft receipts can be edited.");
        }
        var cust = await db.Customers.FirstOrDefaultAsync(c => c.Id == inp.CustomerId);
        if (cust is null) errs.Add("Select a customer.");
        var date = inp.Date ?? Today;
        if (date > Today) errs.Add("Receipt date cannot be in the future.");
        if (inp.Amount <= 0 || decimal.Round(inp.Amount, 2) != inp.Amount) errs.Add("Enter an amount greater than zero (2 decimals).");
        if (inp.Method != PaymentMethod.Cash && string.IsNullOrWhiteSpace(inp.Reference)) errs.Add("Enter a reference (cheque or transfer number) for this payment method.");
        var allocs = inp.Allocations.Where(a => a.Amount != 0).ToList();
        if (allocs.Count > 0)
        {
            if (allocs.GroupBy(a => a.InvoiceId).Any(g => g.Count() > 1)) errs.Add("An invoice can only be allocated once.");
            if (allocs.Sum(a => a.Amount) != inp.Amount) errs.Add($"The allocations ({M(allocs.Sum(a => a.Amount))}) must add up to the receipt amount ({M(inp.Amount)}).");
            var ids = allocs.Select(a => a.InvoiceId).ToList();
            var invs = await db.CustomerInvoices.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
            foreach (var a in allocs)
            {
                if (!invs.TryGetValue(a.InvoiceId, out var inv) || inv.CustomerId != inp.CustomerId) { errs.Add("An allocated invoice does not belong to this customer."); continue; }
                if (a.Amount < 0) errs.Add($"Allocation to {inv.Number} must be positive.");
                else if (a.Amount > inv.Open) errs.Add($"Allocation to {inv.Number} ({M(a.Amount)}) exceeds its open amount ({M(inv.Open)}).");
            }
        }
        else if (errs.Count == 0) errs.Add("Allocate the receipt to at least one invoice.");
        if (errs.Count > 0) return Res.Fail(errs);
        try
        {
            if (r is null) { r = new CustomerReceipt { Type = ReceiptType.Receipt, Status = ReceiptStatus.Draft }; db.CustomerReceipts.Add(r); }
            else foreach (var old in r.Allocations.ToList()) db.CustomerReceiptAllocations.Remove(old);
            r.CustomerId = inp.CustomerId; r.Date = date; r.Method = inp.Method; r.Reference = SalesRules.Trunc(inp.Reference?.Trim(), 60); r.Note = inp.Note?.Trim(); r.Amount = inp.Amount;
            foreach (var a in allocs) r.Allocations.Add(new CustomerReceiptAllocation { CustomerInvoiceId = a.InvoiceId, Amount = a.Amount });
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
        await EventAsync("RCT", r.Id, "Saved (draft)");
        return Res.Success(r.Id, "Draft");
    }

    public async Task<Res> PostReceiptAsync(int id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var r = await db.CustomerReceipts.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.Type == ReceiptType.Receipt);
            if (r is null) return Res.Fail("Receipt not found.");
            await LockCustomerAsync(r.CustomerId);
            await db.Entry(r).ReloadAsync();
            if (r.Status != ReceiptStatus.Draft) return Res.Fail("Only draft receipts can be posted.");
            foreach (var a in r.Allocations)
            {
                var inv = await db.CustomerInvoices.FirstAsync(i => i.Id == a.CustomerInvoiceId);
                await db.Entry(inv).ReloadAsync();
                if (inv.Status is not (CustomerInvoiceStatus.Posted or CustomerInvoiceStatus.PartiallyPaid)) return Res.Fail($"Invoice {inv.Number} is no longer open.");
                if (a.Amount > inv.Open) return Res.Fail($"Allocation to {inv.Number} ({M(a.Amount)}) exceeds its open amount ({M(inv.Open)}). Someone else may have paid or credited it.");
                inv.PaidAmount += a.Amount;
                SetStatus(inv);
            }
            r.Number = await stock.NextNumberAsync("RCT");
            r.Status = ReceiptStatus.Posted;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("RCT", id, "Posted");
            foreach (var a in r.Allocations) await EventAsync("INV", a.CustomerInvoiceId, "Payment received", $"{M(a.Amount)} ({r.Number})");
            return Res.Success(id, r.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    public async Task<Res> DeleteReceiptDraftAsync(int id)
    {
        var r = await db.CustomerReceipts.FirstOrDefaultAsync(x => x.Id == id && x.Type == ReceiptType.Receipt);
        if (r is null) return Res.Fail("Receipt not found.");
        if (r.Status != ReceiptStatus.Draft) return Res.Fail("Only draft receipts can be deleted.");
        db.CustomerReceipts.Remove(r);
        await db.SaveChangesAsync();
        return Res.Success(id);
    }

    public async Task<Res> VoidReceiptAsync(int id, string? reason)
    {
        if (SalesService.ReasonError(reason) is { } re) return Res.Fail(re);
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var r = await db.CustomerReceipts.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id);
            if (r is null) return Res.Fail("Receipt not found.");
            await LockCustomerAsync(r.CustomerId);
            await db.Entry(r).ReloadAsync();
            if (r.Status == ReceiptStatus.Voided) return Res.Fail("This receipt has already been voided.");
            if (r.Status != ReceiptStatus.Posted) return Res.Fail("Only posted receipts can be voided.");
            if (SameUser(r.CreatedBy)) return Res.Fail("You entered this receipt, so someone else must void it.");
            if (r.Type == ReceiptType.Refund)
            {
                var cn = await db.CreditNotes.FirstAsync(c => c.Id == r.CreditNoteId);
                cn.RefundedAmount -= r.Amount;
            }
            else
                foreach (var a in r.Allocations)
                {
                    var inv = await db.CustomerInvoices.FirstAsync(i => i.Id == a.CustomerInvoiceId);
                    await db.Entry(inv).ReloadAsync();
                    inv.PaidAmount -= a.Amount;
                    if (inv.Status == CustomerInvoiceStatus.Paid) inv.Status = CustomerInvoiceStatus.Posted;
                    SetStatus(inv);
                }
            r.Status = ReceiptStatus.Voided; r.VoidReason = reason!.Trim(); r.VoidedBy = user.UserName;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("RCT", id, "Voided", reason);
            foreach (var a in r.Allocations) await EventAsync("INV", a.CustomerInvoiceId, "Payment voided", $"{M(a.Amount)} ({r.Number})");
            return Res.Success(id, r.Number);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    public Task<List<DocumentEvent>> HistoryAsync(string type, int id) =>
        db.DocumentEvents.AsNoTracking().Where(e => e.DocType == type && e.DocumentId == id).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync();
}
