using System.ComponentModel.DataAnnotations;
using Erp.Domain.Common;

namespace Erp.Domain.MasterData;

public class UnitOfMeasure : MasterEntity
{
    /// <summary>Piece-type unit: quantities are whole numbers (required for serial-tracked items).</summary>
    [Display(Name = "Whole numbers only")]
    public bool IsWholeNumber { get; set; }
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

    [Display(Name = "Tracking type")]
    public Inventory.TrackingType TrackingType { get; set; }

    [Display(Name = "Expiry tracked")]
    public bool IsExpiryTracked { get; set; }

    /// <summary>Moving average cost per base unit, maintained by the stock posting service.</summary>
    [ScaffoldColumn(false)]
    public decimal AverageCost { get; set; }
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
    // Credit fields are edited only through the Receivables pages, never on the generic form.
    [ScaffoldColumn(false), Range(0, double.MaxValue), Display(Name = "Credit limit")]
    public decimal CreditLimit { get; set; }

    [Display(Name = "Payment terms")]
    public Purchasing.PaymentTerm PaymentTerm { get; set; } = Purchasing.PaymentTerm.Net30;

    [Display(Name = "Default tax code")]
    public int? DefaultTaxCodeId { get; set; }
    public Purchasing.TaxCode? DefaultTaxCode { get; set; }

    [ScaffoldColumn(false)] public bool IsOnCreditHold { get; set; }
    [ScaffoldColumn(false), StringLength(250)] public string? CreditHoldReason { get; set; }
}

public class Supplier : BusinessPartner
{
    [Display(Name = "Payment terms")]
    public Purchasing.PaymentTerm PaymentTerm { get; set; } = Purchasing.PaymentTerm.Net30;

    [Display(Name = "Default tax code")]
    public int? DefaultTaxCodeId { get; set; }
    public Purchasing.TaxCode? DefaultTaxCode { get; set; }

    // Bank details: edited only through the Payables.Manage page, never on the generic form.
    [ScaffoldColumn(false), StringLength(100)] public string? BankName { get; set; }
    [ScaffoldColumn(false), StringLength(100)] public string? BankAccountName { get; set; }
    [ScaffoldColumn(false), StringLength(34)] public string? BankAccountNumber { get; set; }
    [ScaffoldColumn(false), StringLength(11)] public string? BankSwift { get; set; }
    [ScaffoldColumn(false), StringLength(20)] public string? BankBranch { get; set; }
}
