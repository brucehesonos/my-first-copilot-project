using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Erp.Domain.Common;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;

namespace Erp.Domain.Sales;

public enum QuotationStatus { Draft = 0, Sent = 1, Accepted = 2, Rejected = 3, Expired = 4, Converted = 5 }

public enum SalesOrderStatus
{
    Draft = 0,
    [Display(Name = "Pending approval")] PendingApproval = 1,
    Rejected = 2,
    [Display(Name = "On credit hold")] OnCreditHold = 3,
    Confirmed = 4,
    [Display(Name = "Partially shipped")] PartiallyShipped = 5,
    Shipped = 6,
    Invoiced = 7,
    Closed = 8,
    Cancelled = 9,
}

public enum ShipmentStatus { Posted = 1, Reversed = 2 }

public enum CustomerInvoiceStatus { Draft = 0, Posted = 1, [Display(Name = "Partially paid")] PartiallyPaid = 2, Paid = 3, Cancelled = 4 }

public enum CreditNoteStatus { Open = 0, [Display(Name = "Partly applied")] PartlyApplied = 1, Applied = 2, Refunded = 3 }

public enum ReceiptStatus { Draft = 0, Posted = 1, Voided = 2 }

public enum ReceiptType { Receipt = 0, Refund = 1 }

public enum CustomerReturnReason { Damaged = 1, [Display(Name = "Wrong item")] WrongItem = 2, Quality = 3, [Display(Name = "Customer changed mind")] ChangedMind = 4, Other = 5 }

public class RevenueCategory : MasterEntity
{
    [StringLength(250)]
    public string? Description { get; set; }
}

public class CustomerShipTo : BaseEntity
{
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [Required, StringLength(500)] public string Address { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

public class CustomerPrice : BaseEntity
{
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
}

public class Quotation : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly QuotationDate { get; set; }
    public DateOnly ValidUntil { get; set; }
    public int? WarehouseId { get; set; }
    public Erp.Domain.Inventory.Warehouse? Warehouse { get; set; }
    public QuotationStatus Status { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    [StringLength(250)] public string? StatusReason { get; set; }
    public int? SalesOrderId { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public List<QuotationLine> Lines { get; set; } = [];
}

public class QuotationLine : BaseEntity
{
    public int QuotationId { get; set; }
    public Quotation? Quotation { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public int TaxCodeId { get; set; }
    public decimal TaxRate { get; set; }

    [NotMapped] public decimal NetUnitPrice => Math.Round(UnitPrice * (1 - DiscountPct / 100m), 4);
}

public class SalesOrder : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public int? ShipToId { get; set; }
    public CustomerShipTo? ShipTo { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? RequestedDate { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    [StringLength(60)] public string? CustomerReference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public SalesOrderStatus Status { get; set; }
    public int Revision { get; set; } = 1;
    public int? QuotationId { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    [StringLength(250)] public string? ApprovalReason { get; set; }
    [StringLength(1000)] public string? CreditHoldReasons { get; set; }
    [StringLength(250)] public string? ReleaseReason { get; set; }
    [StringLength(250)] public string? StatusReason { get; set; }
    public bool ClosedShort { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public List<SalesOrderLine> Lines { get; set; } = [];
}

public class SalesOrderLine : BaseEntity
{
    public int SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReservedQuantity { get; set; }
    public decimal ShippedQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal CancelledQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public int TaxCodeId { get; set; }
    public decimal TaxRate { get; set; }

    [NotMapped] public decimal NetUnitPrice => Math.Round(UnitPrice * (1 - DiscountPct / 100m), 4);
    [NotMapped] public decimal Outstanding => Math.Max(0, Quantity - CancelledQuantity - ShippedQuantity);
    [NotMapped] public decimal Backordered => Math.Max(0, Outstanding - ReservedQuantity);
}

public class Shipment : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public DateOnly ShipDate { get; set; }
    public ShipmentStatus Status { get; set; }
    [StringLength(60)] public string? Reference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public int? StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }
    public int? ReversalStockDocumentId { get; set; }
    public StockDocument? ReversalStockDocument { get; set; }
    [StringLength(250)] public string? ReversalReason { get; set; }
    public List<ShipmentLine> Lines { get; set; } = [];
}

public class ShipmentLine : BaseEntity
{
    public int ShipmentId { get; set; }
    public Shipment? Shipment { get; set; }
    public int LineNo { get; set; }
    public int SalesOrderLineId { get; set; }
    public SalesOrderLine? SalesOrderLine { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [StringLength(50)] public string? LotNumber { get; set; }
    public string? SerialsText { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal UnitCost { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
}

public class CustomerReturn : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int ShipmentId { get; set; }
    public Shipment? Shipment { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int WarehouseId { get; set; }
    public DateOnly ReturnDate { get; set; }
    public CustomerReturnReason Reason { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public int? StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }
    public int? CreditNoteId { get; set; }
    public CreditNote? CreditNote { get; set; }
    public List<CustomerReturnLine> Lines { get; set; } = [];
}

public class CustomerReturnLine : BaseEntity
{
    public int CustomerReturnId { get; set; }
    public CustomerReturn? CustomerReturn { get; set; }
    public int LineNo { get; set; }
    public int ShipmentLineId { get; set; }
    public ShipmentLine? ShipmentLine { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [StringLength(50)] public string? LotNumber { get; set; }
    public string? SerialsText { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
}

public class CreditNote : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly Date { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal RefundedAmount { get; set; }
    [StringLength(250)] public string? Note { get; set; }
    public List<CreditNoteApplication> Applications { get; set; } = [];

    [NotMapped] public decimal Open => Total - AppliedAmount - RefundedAmount;
    [NotMapped]
    public CreditNoteStatus Status => Open <= 0 ? (RefundedAmount > 0 ? CreditNoteStatus.Refunded : CreditNoteStatus.Applied)
        : AppliedAmount + RefundedAmount > 0 ? CreditNoteStatus.PartlyApplied : CreditNoteStatus.Open;
}

public class CreditNoteApplication : BaseEntity
{
    public int CreditNoteId { get; set; }
    public CreditNote? CreditNote { get; set; }
    public int CustomerInvoiceId { get; set; }
    public CustomerInvoice? CustomerInvoice { get; set; }
    public decimal Amount { get; set; }
    public DateOnly Date { get; set; }
}

public class CustomerInvoice : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public CustomerInvoiceStatus Status { get; set; }
    public bool IsService { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    [StringLength(60)] public string? Reference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    [StringLength(250)] public string? CancelReason { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal CreditedAmount { get; set; }
    public List<CustomerInvoiceLine> Lines { get; set; } = [];

    [NotMapped] public decimal Open => Total - PaidAmount - CreditedAmount;
}

public class CustomerInvoiceLine : BaseEntity
{
    public int CustomerInvoiceId { get; set; }
    public CustomerInvoice? CustomerInvoice { get; set; }
    public int LineNo { get; set; }
    public int? ShipmentLineId { get; set; }
    public ShipmentLine? ShipmentLine { get; set; }
    public int? SalesOrderLineId { get; set; }
    public int? ItemId { get; set; }
    public Item? Item { get; set; }
    [StringLength(200)] public string? Description { get; set; }
    public int? RevenueCategoryId { get; set; }
    public RevenueCategory? RevenueCategory { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TaxRate { get; set; }
}

public class CustomerReceipt : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public ReceiptType Type { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly Date { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.BankTransfer;
    [StringLength(60)] public string? Reference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public decimal Amount { get; set; }
    public ReceiptStatus Status { get; set; }
    public int? CreditNoteId { get; set; }
    public CreditNote? CreditNote { get; set; }
    [StringLength(250)] public string? VoidReason { get; set; }
    [StringLength(100)] public string? VoidedBy { get; set; }
    public List<CustomerReceiptAllocation> Allocations { get; set; } = [];
}

public class CustomerReceiptAllocation : BaseEntity
{
    public int CustomerReceiptId { get; set; }
    public CustomerReceipt? CustomerReceipt { get; set; }
    public int CustomerInvoiceId { get; set; }
    public CustomerInvoice? CustomerInvoice { get; set; }
    public decimal Amount { get; set; }
}
