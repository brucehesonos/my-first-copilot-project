using System.ComponentModel.DataAnnotations;
using Erp.Domain.Common;
using Erp.Domain.MasterData;

namespace Erp.Domain.Inventory;

public enum TrackingType { None = 0, Lot = 1, Serial = 2 }

public enum TrackingStatus { Available = 0, Blocked = 1 }

public enum StockDocumentType { Receipt = 1, Issue = 2, Transfer = 3, Adjustment = 4, Opening = 5 }

public enum StockDocumentStatus { Draft = 0, Posted = 1 }

public enum AdjustmentReason
{
    [Display(Name = "Count variance")] CountVariance = 1,
    Damage = 2,
    Loss = 3,
    Found = 4,
    [Display(Name = "Expired write-off")] ExpiredWriteOff = 5,
    Other = 6,
}

public enum StockCountStatus { InProgress = 1, Completed = 2, Cancelled = 3 }

public enum SerialCountResult { NotCounted = 0, Found = 1, Missing = 2 }

public class Warehouse : BaseEntity
{
    [Required, StringLength(20)]
    public string Code { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [StringLength(250)]
    public string? Address { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public List<Location> Locations { get; set; } = [];
}

public class Location : BaseEntity
{
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    [Required, StringLength(20)]
    public string Code { get; set; } = string.Empty;

    [StringLength(100)]
    public string? Name { get; set; }

    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }

    /// <summary>Expired lots may only be transferred into a quarantine location (Q16).</summary>
    public bool IsQuarantine { get; set; }
}

public class Lot : BaseEntity
{
    public int ItemId { get; set; }
    public Item? Item { get; set; }

    [Required, StringLength(40)]
    public string LotNumber { get; set; } = string.Empty;

    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public TrackingStatus Status { get; set; }
    public DateOnly FirstReceiptDate { get; set; }
}

public class SerialNumber : BaseEntity
{
    public int ItemId { get; set; }
    public Item? Item { get; set; }

    [Required, StringLength(60)]
    public string Serial { get; set; } = string.Empty;

    public TrackingStatus Status { get; set; }
    public bool IsInStock { get; set; }

    /// <summary>Current location while in stock.</summary>
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
}

/// <summary>Audit log of block/unblock actions on a lot or serial (IN-28).</summary>
public class TrackingStatusLog : BaseEntity
{
    public int? LotId { get; set; }
    public int? SerialNumberId { get; set; }
    public TrackingStatus FromStatus { get; set; }
    public TrackingStatus ToStatus { get; set; }

    [Required, StringLength(250)]
    public string Note { get; set; } = string.Empty;
}

/// <summary>Stock on hand per item x location x lot (serial items: LotId null, quantity = serials at the location).</summary>
public class StockBalance : BaseEntity
{
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int LocationId { get; set; }
    public Location? Location { get; set; }
    public int? LotId { get; set; }
    public Lot? Lot { get; set; }
    public decimal Quantity { get; set; }
}

public class StockDocument : BaseEntity
{
    public StockDocumentType Type { get; set; }
    public StockDocumentStatus Status { get; set; }

    /// <summary>Assigned at posting (gapless per type and year).</summary>
    [StringLength(30)]
    public string? Number { get; set; }

    public DateOnly PostingDate { get; set; }

    public int? WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public int? FromLocationId { get; set; }
    public Location? FromLocation { get; set; }
    public int? ToLocationId { get; set; }
    public Location? ToLocation { get; set; }

    public AdjustmentReason? Reason { get; set; }

    [StringLength(50)]
    public string? Reference { get; set; }

    [StringLength(500)]
    public string? Note { get; set; }

    public int? ReversesDocumentId { get; set; }
    public StockDocument? ReversesDocument { get; set; }
    public int? ReversedByDocumentId { get; set; }
    public StockDocument? ReversedByDocument { get; set; }

    public int? StockCountId { get; set; }
    public DateTime? PostedAt { get; set; }

    [StringLength(100)]
    public string? PostedBy { get; set; }

    public List<StockDocumentLine> Lines { get; set; } = [];
}

public class StockDocumentLine : BaseEntity
{
    public int StockDocumentId { get; set; }
    public StockDocument? Document { get; set; }
    public int LineNo { get; set; }

    public int ItemId { get; set; }
    public Item? Item { get; set; }

    /// <summary>Source location (Transfer: taken from the document header).</summary>
    public int? LocationId { get; set; }
    public Location? Location { get; set; }

    [StringLength(40)]
    public string? LotNumber { get; set; }
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }

    /// <summary>Serial numbers as entered (lines, commas, ranges); expanded at posting.</summary>
    public string? SerialsText { get; set; }

    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }

    /// <summary>Adjustments only: true = increase, false = decrease.</summary>
    public bool IsIncrease { get; set; }
}

/// <summary>One row per posted movement (per serial for serial items). Quantity is signed.</summary>
public class StockLedgerEntry : BaseEntity
{
    public int StockDocumentId { get; set; }
    public StockDocument? Document { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int LocationId { get; set; }
    public Location? Location { get; set; }
    public int? LotId { get; set; }
    public Lot? Lot { get; set; }
    public int? SerialNumberId { get; set; }
    public SerialNumber? SerialNumber { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
}

public class DocumentSequence : BaseEntity
{
    [Required, StringLength(10)]
    public string Prefix { get; set; } = string.Empty;
    public int Year { get; set; }
    public int LastNumber { get; set; }
}

public class StockCount : BaseEntity
{
    [StringLength(30)]
    public string Number { get; set; } = string.Empty;

    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }

    public StockCountStatus Status { get; set; } = StockCountStatus.InProgress;

    [StringLength(500)]
    public string? Note { get; set; }

    public DateTime SnapshotAt { get; set; }
    public int? AdjustmentDocumentId { get; set; }
    public StockDocument? AdjustmentDocument { get; set; }

    public List<StockCountLine> Lines { get; set; } = [];
}

public class StockCountLine : BaseEntity
{
    public int StockCountId { get; set; }
    public StockCount? StockCount { get; set; }

    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int LocationId { get; set; }
    public Location? Location { get; set; }

    public int? LotId { get; set; }
    public Lot? Lot { get; set; }
    public int? SerialNumberId { get; set; }
    public SerialNumber? SerialNumber { get; set; }

    /// <summary>Unexpected finds that are not in stock yet: the lot / serial as entered.</summary>
    [StringLength(40)]
    public string? LotNumber { get; set; }
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    [StringLength(60)]
    public string? SerialText { get; set; }

    public bool IsUnexpected { get; set; }
    public decimal SystemQuantity { get; set; }

    /// <summary>Quantity lines: null = not counted.</summary>
    public decimal? CountedQuantity { get; set; }
    public SerialCountResult SerialResult { get; set; }
}
