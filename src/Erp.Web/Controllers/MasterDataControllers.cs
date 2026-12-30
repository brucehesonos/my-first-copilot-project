using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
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

public class CustomersController(ErpDbContext db) : MasterController<Customer>(db)
{
    protected override string Title => "Customer";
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
