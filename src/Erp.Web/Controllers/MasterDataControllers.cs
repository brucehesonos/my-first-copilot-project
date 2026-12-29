using Erp.Domain.MasterData;
using Erp.Infrastructure.Persistence;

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
}

public class CustomersController(ErpDbContext db) : MasterController<Customer>(db)
{
    protected override string Title => "Customer";
}

public class SuppliersController(ErpDbContext db) : MasterController<Supplier>(db)
{
    protected override string Title => "Supplier";
}
