using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Domain.Security;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class UnitsOfMeasureController(ErpDbContext db) : MasterController<UnitOfMeasure>(db)
{
    protected override string Title => "Unit of Measure";
}

public class ItemCategoriesController(ErpDbContext db) : MasterController<ItemCategory>(db)
{
    protected override string Title => "Item Category";
}

public class ItemsController(ErpDbContext db) : MasterController<Item>(db)
{
    protected override string Title => "Item";

    protected override async Task LoadLookupsAsync()
    {
        await Lookup(nameof(Item.CategoryId), Db.ItemCategories);
        await Lookup(nameof(Item.UnitOfMeasureId), Db.UnitsOfMeasure);
    }

    protected override async Task ValidateEntityAsync(Item item)
    {
        if (!item.IsStockTracked)
        {
            item.TrackingType = TrackingType.None;
            item.IsExpiryTracked = false;
        }
        else if (item.TrackingType != TrackingType.Lot) item.IsExpiryTracked = false;

        if (item.TrackingType == TrackingType.Serial
            && !await Db.UnitsOfMeasure.AnyAsync(u => u.Id == item.UnitOfMeasureId && u.IsWholeNumber))
            ModelState.AddModelError(nameof(Item.UnitOfMeasureId), "Serial items need a unit of measure that uses whole numbers.");

        if (item.Id > 0 && await Db.StockLedgerEntries.AnyAsync(e => e.ItemId == item.Id))
        {
            var entry = Db.Entry(item);
            if (entry.Property(i => i.TrackingType).OriginalValue != item.TrackingType
                || entry.Property(i => i.UnitOfMeasureId).OriginalValue != item.UnitOfMeasureId
                || entry.Property(i => i.IsExpiryTracked).OriginalValue != item.IsExpiryTracked
                || entry.Property(i => i.IsStockTracked).OriginalValue != item.IsStockTracked)
                ModelState.AddModelError("", "Unit of measure and tracking type cannot be changed after the first movement.");
        }
    }
}

public class CustomersController(ErpDbContext db, Erp.Infrastructure.Sales.SalesService sales, IUserContext ctx) : MasterController<Customer>(db)
{
    protected override string Title => "Customer";

    // Credit fields are changed only through the gated actions below, never through the generic edit form (DEF-PTP-01).
    protected override IReadOnlySet<string> ExtraProtectedProperties { get; } =
        new HashSet<string> { nameof(Customer.CreditLimit), nameof(Customer.IsOnCreditHold), nameof(Customer.CreditHoldReason) };

    protected override Task LoadLookupsAsync() => Lookup(nameof(Customer.DefaultTaxCodeId), Db.TaxCodes.Where(t => t.IsActive));

    public class CreditTermsPage
    {
        public required Customer Customer { get; init; }
        public List<CustomerShipTo> ShipTos { get; init; } = [];
        public List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem> Taxes { get; init; } = [];
        public decimal Balance { get; init; }
        public bool CanManage { get; init; }
        public bool CanHold { get; init; }
    }

    private async Task<CreditTermsPage?> PageAsync(int id)
    {
        var c = await Db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return null;
        return new CreditTermsPage
        {
            Customer = c, ShipTos = await Db.CustomerShipTos.AsNoTracking().Where(s => s.CustomerId == id && !s.IsDeleted).OrderBy(s => s.Name).ToListAsync(),
            Taxes = await Db.TaxCodes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Code).Select(t => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(t.Code + " - " + t.Name, t.Id.ToString())).ToListAsync(),
            Balance = await sales.BalanceAsync(id),
            CanManage = ctx.Has(Permissions.ReceivablesManage),
            CanHold = ctx.HasAny(Permissions.ReceivablesManage, Permissions.SalesApprove),
        };
    }

    [HasPermission(Permissions.ReceivablesView)]
    public async Task<IActionResult> CreditTerms(int id)
    {
        var m = await PageAsync(id);
        return m is null ? NotFound() : View(m);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.ReceivablesManage)]
    public async Task<IActionResult> CreditTerms(int id, decimal creditLimit, PaymentTerm paymentTerm, int? defaultTaxCodeId)
    {
        var res = await sales.SaveCreditTermsAsync(id, creditLimit, paymentTerm, defaultTaxCodeId);
        TempData[res.Ok ? "Success" : "Error"] = res.Ok ? "Credit terms saved." : string.Join(" ", res.Errors);
        return RedirectToAction(nameof(CreditTerms), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCreditHold(int id, bool on, string? reason)
    {
        if (!ctx.HasAny(Permissions.ReceivablesManage, Permissions.SalesApprove)) return Forbid();
        var res = await sales.SetCustomerHoldAsync(id, on, reason);
        TempData[res.Ok ? "Success" : "Error"] = res.Ok ? (on ? "Customer placed on credit hold." : "Customer credit hold cleared.") : string.Join(" ", res.Errors);
        return RedirectToAction(nameof(CreditTerms), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> AddShipTo(int id, string? name, string? address, bool isDefault)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(address)) { TempData["Error"] = "Ship-to name and address are required."; return RedirectToAction(nameof(CreditTerms), new { id }); }
        if (!await Db.Customers.AnyAsync(c => c.Id == id)) return NotFound();
        if (isDefault) foreach (var s in await Db.CustomerShipTos.Where(s => s.CustomerId == id && s.IsDefault).ToListAsync()) s.IsDefault = false;
        Db.CustomerShipTos.Add(new CustomerShipTo { CustomerId = id, Name = name.Trim(), Address = address.Trim(), IsDefault = isDefault });
        await Db.SaveChangesAsync();
        TempData["Success"] = "Ship-to address added.";
        return RedirectToAction(nameof(CreditTerms), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> RemoveShipTo(int id, int shipToId)
    {
        var s = await Db.CustomerShipTos.FirstOrDefaultAsync(x => x.Id == shipToId && x.CustomerId == id);
        if (s is null) return NotFound();
        if (await Db.SalesOrders.AnyAsync(o => o.ShipToId == shipToId)) { TempData["Error"] = "This address is used on sales orders and cannot be removed."; return RedirectToAction(nameof(CreditTerms), new { id }); }
        s.IsDeleted = true;
        await Db.SaveChangesAsync();
        TempData["Success"] = "Ship-to address removed.";
        return RedirectToAction(nameof(CreditTerms), new { id });
    }
}

public class RevenueCategoriesController(ErpDbContext db) : MasterController<RevenueCategory>(db)
{
    protected override string Title => "Revenue Category";

    protected override async Task<string?> DeleteBlockAsync(RevenueCategory c) =>
        await Db.CustomerInvoiceLines.AnyAsync(l => l.RevenueCategoryId == c.Id) ? "This category is used on invoices and cannot be deleted. Deactivate it instead." : null;
}

public class SuppliersController(ErpDbContext db) : MasterController<Supplier>(db)
{
    protected override string Title => "Supplier";

    protected override IReadOnlySet<string> ExtraProtectedProperties { get; } =
        new HashSet<string> { nameof(Supplier.BankName), nameof(Supplier.BankAccountName), nameof(Supplier.BankAccountNumber), nameof(Supplier.BankSwift), nameof(Supplier.BankBranch) };

    protected override Task LoadLookupsAsync() => Lookup(nameof(Supplier.DefaultTaxCodeId), Db.TaxCodes.Where(t => t.IsActive));

    protected override Task ValidateEntityAsync(Supplier s)
    {
        s.PaymentTermsDays = Erp.Domain.Purchasing.PaymentTerms.Days(s.PaymentTerm);
        return Task.CompletedTask;
    }

    [HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> PaymentDetails(int id)
    {
        var s = await Db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return s is null ? NotFound() : View(s);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PayablesManage)]
    public async Task<IActionResult> PaymentDetails(int id, string? bankName, string? bankAccountName, string? bankAccountNumber, string? bankSwift, string? bankBranch)
    {
        var s = await Db.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return NotFound();
        bankAccountNumber = bankAccountNumber?.Trim(); bankSwift = bankSwift?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(bankAccountNumber) && !System.Text.RegularExpressions.Regex.IsMatch(bankAccountNumber, @"^[A-Za-z0-9 \-]{1,34}$"))
            ModelState.AddModelError("bankAccountNumber", "Account number may contain letters, digits, spaces and hyphens only.");
        if (!string.IsNullOrEmpty(bankSwift) && bankSwift.Length != 8 && bankSwift.Length != 11)
            ModelState.AddModelError("bankSwift", "SWIFT/BIC must be 8 or 11 characters.");
        if (!ModelState.IsValid) return View(s);
        s.BankName = bankName?.Trim(); s.BankAccountName = bankAccountName?.Trim(); s.BankAccountNumber = bankAccountNumber;
        s.BankSwift = bankSwift; s.BankBranch = bankBranch?.Trim();
        Db.DocumentEvents.Add(new Erp.Domain.Purchasing.DocumentEvent { DocType = "SUP", DocumentId = id, Event = "Bank details changed", Note = null });
        await Db.SaveChangesAsync();
        TempData["Success"] = "Payment details saved.";
        return RedirectToAction(nameof(Index));
    }
}

public class TaxCodesController(ErpDbContext db) : MasterController<TaxCode>(db)
{
    protected override string Title => "Tax Code";

    protected override async Task ValidateEntityAsync(TaxCode t)
    {
        t.Code = t.Code.Trim().ToUpperInvariant();
        if (t.Code.Length > 10) ModelState.AddModelError(nameof(TaxCode.Code), "Code may be at most 10 characters.");
        var entry = Db.Entry(t);
        if (entry.State != EntityState.Added)
        {
            var orig = entry.Property(x => x.Rate).OriginalValue;
            if (orig != t.Rate && (await Db.SupplierInvoiceLines.AnyAsync(l => l.TaxCodeId == t.Id) || await Db.PurchaseOrderLines.AnyAsync(l => l.TaxCodeId == t.Id)))
                ModelState.AddModelError(nameof(TaxCode.Rate), "The rate cannot change once the tax code is used. Create a new tax code instead.");
            if (!t.IsActive && entry.Property(x => x.IsDefault).OriginalValue)
                ModelState.AddModelError(nameof(TaxCode.IsActive), "Choose another default tax code first.");
        }
        if (!t.IsActive && t.IsDefault) ModelState.AddModelError(nameof(TaxCode.IsActive), "Choose another default tax code first.");
        if (t.IsDefault && ModelState.IsValid)
            foreach (var o in await Db.TaxCodes.Where(x => x.IsDefault && x.Id != t.Id).ToListAsync()) o.IsDefault = false;
    }
}

public class ExpenseCategoriesController(ErpDbContext db) : MasterController<ExpenseCategory>(db)
{
    protected override string Title => "Expense Category";

    protected override async Task<string?> DeleteBlockAsync(ExpenseCategory c) =>
        await Db.SupplierInvoiceLines.AnyAsync(l => l.ExpenseCategoryId == c.Id) ? "This category is used on invoices and cannot be deleted. Deactivate it instead." : null;
}
