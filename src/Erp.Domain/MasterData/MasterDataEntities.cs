using System.ComponentModel.DataAnnotations;
using Erp.Domain.Common;

namespace Erp.Domain.MasterData;

public class UnitOfMeasure : MasterEntity
{
}

public class ItemCategory : MasterEntity
{
    [StringLength(500)]
    public string? Description { get; set; }
}

public class Item : MasterEntity
{
    [Display(Name = "Category")]
    public int CategoryId { get; set; }
    public ItemCategory? Category { get; set; }

    [Display(Name = "Unit of measure")]
    public int UnitOfMeasureId { get; set; }
    public UnitOfMeasure? UnitOfMeasure { get; set; }

    [StringLength(50)]
    public string? Barcode { get; set; }

    [Range(0, double.MaxValue), Display(Name = "Cost price")]
    public decimal CostPrice { get; set; }

    [Range(0, double.MaxValue), Display(Name = "Sale price")]
    public decimal SalePrice { get; set; }

    [Range(0, double.MaxValue), Display(Name = "Reorder level")]
    public decimal ReorderLevel { get; set; }

    [Display(Name = "Stock tracked")]
    public bool IsStockTracked { get; set; } = true;
}

/// <summary>Shared fields for trading partners.</summary>
public abstract class BusinessPartner : MasterEntity
{
    [EmailAddress, StringLength(200)]
    public string? Email { get; set; }

    [Phone, StringLength(50)]
    public string? Phone { get; set; }

    [StringLength(500)]
    public string? Address { get; set; }

    [StringLength(50), Display(Name = "Tax number")]
    public string? TaxNumber { get; set; }

    [Range(0, 3650), Display(Name = "Payment terms (days)")]
    public int PaymentTermsDays { get; set; } = 30;
}

public class Customer : BusinessPartner
{
    [Range(0, double.MaxValue), Display(Name = "Credit limit")]
    public decimal CreditLimit { get; set; }
}

public class Supplier : BusinessPartner
{
}
