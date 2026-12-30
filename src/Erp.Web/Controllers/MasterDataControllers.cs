using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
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
}
