using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Erp.Domain.Common;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;

namespace Erp.Domain.Purchasing;

public enum PaymentTerm
{
    Immediate = 0,
    [Display(Name = "Net 7")] Net7 = 1,
    [Display(Name = "Net 14")] Net14 = 2,
    [Display(Name = "Net 30")] Net30 = 3,
    [Display(Name = "Net 45")] Net45 = 4,
    [Display(Name = "Net 60")] Net60 = 5,
    [Display(Name = "2/10 Net 30")] TwoTenNet30 = 6,
    [Display(Name = "End of month + 30")] EndOfMonth30 = 7,
}

public static class PaymentTerms
{
    public static int Days(PaymentTerm t) => t switch
    {
        PaymentTerm.Immediate => 0, PaymentTerm.Net7 => 7, PaymentTerm.Net14 => 14, PaymentTerm.Net30 => 30,
        PaymentTerm.Net45 => 45, PaymentTerm.Net60 => 60, PaymentTerm.TwoTenNet30 => 30, PaymentTerm.EndOfMonth30 => 30, _ => 30,
    };

    public static string Label(PaymentTerm t) => t switch
    {
        PaymentTerm.Immediate => "Immediate", PaymentTerm.TwoTenNet30 => "2/10 Net 30", PaymentTerm.EndOfMonth30 => "End of month + 30", _ => $"Net {Days(t)}",
    };

    public static DateOnly DueDate(PaymentTerm t, DateOnly invoiceDate)
    {
        if (t != PaymentTerm.EndOfMonth30) return invoiceDate.AddDays(Days(t));
        var eom = new DateOnly(invoiceDate.Year, invoiceDate.Month, DateTime.DaysInMonth(invoiceDate.Year, invoiceDate.Month));
        return eom.AddDays(30);
    }

    public static string? DiscountNote(PaymentTerm t) => t == PaymentTerm.TwoTenNet30 ? "2% discount if paid within 10 days (shown only, not applied)." : null;
}

public enum RequisitionStatus { Draft = 0, Submitted = 1, Approved = 2, Rejected = 3, Converted = 4, Cancelled = 5 }

public enum PurchaseOrderStatus
{
    Draft = 0,
    [Display(Name = "Pending approval")] PendingApproval = 1,
    Approved = 2,
    Sent = 3,
    [Display(Name = "Partially received")] PartiallyReceived = 4,
    Received = 5,
    Closed = 6,
    Rejected = 7,
    Cancelled = 8,
}

public enum GoodsReceiptStatus { Posted = 1, Reversed = 2 }

public enum ReturnReason { Damaged = 1, [Display(Name = "Wrong item")] WrongItem = 2, Quality = 3, [Display(Name = "Over-delivery")] OverDelivery = 4, Other = 5 }

public enum InvoiceType { Supplier = 1, Expense = 2 }

public enum InvoiceStatus
{
    Draft = 0,
    [Display(Name = "On hold")] OnHold = 1,
    [Display(Name = "Pending approval")] PendingApproval = 2,
    [Display(Name = "Approved for payment")] Approved = 3,
    [Display(Name = "Partially paid")] PartiallyPaid = 4,
    Paid = 5,
    Cancelled = 6,
}

public enum MatchResult { None = 0, Matched = 1, WithinTolerance = 2, PriceVariance = 3, QuantityVariance = 4, AcceptedVariance = 5 }

public enum DebitNoteStatus { Open = 0, PartlyApplied = 1, Applied = 2 }

public enum PaymentMethod { [Display(Name = "Bank transfer")] BankTransfer = 1, Cheque = 2, Cash = 3 }

public enum PaymentStatus { Posted = 1, Voided = 2 }

public class TaxCode : MasterEntity
{
    [Range(0, 100), Display(Name = "Rate (%)")]
    public decimal Rate { get; set; }

    [Display(Name = "Default for purchases")]
    public bool IsDefault { get; set; }
}

public class ExpenseCategory : MasterEntity
{
    [StringLength(250)]
    public string? Description { get; set; }
}

/// <summary>History row for any purchasing document (PO-70).</summary>
public class DocumentEvent : BaseEntity
{
    [Required, StringLength(20)]
    public string DocType { get; set; } = string.Empty;
    public int DocumentId { get; set; }

    [Required, StringLength(80)]
    public string Event { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Note { get; set; }
}

public class Requisition : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public RequisitionStatus Status { get; set; }
    [StringLength(100)] public string Requester { get; set; } = string.Empty;
    [StringLength(100)] public string? Department { get; set; }
    public DateOnly RequiredDate { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    [StringLength(250)] public string? RejectReason { get; set; }
    [StringLength(100)] public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public List<RequisitionLine> Lines { get; set; } = [];
}

public class RequisitionLine : BaseEntity
{
    public int RequisitionId { get; set; }
    public Requisition? Requisition { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal? EstimatedPrice { get; set; }
    [StringLength(200)] public string? Note { get; set; }
    public int? PurchaseOrderId { get; set; }
}

public class PurchaseOrder : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int Revision { get; set; } = 1;
    public PurchaseOrderStatus Status { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public DateOnly OrderDate { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public DateOnly RequiredDate { get; set; }
    [StringLength(50)] public string? SupplierReference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    [StringLength(500)] public string? InternalNote { get; set; }
    public int? RequisitionId { get; set; }
    public Requisition? Requisition { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    [StringLength(100)] public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    [StringLength(100)] public string? SubmittedBy { get; set; }
    public DateTime? SentAt { get; set; }
    [StringLength(100)] public string? SentBy { get; set; }
    [StringLength(250)] public string? Reason { get; set; }
    public bool ClosedShort { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = [];
}

public class PurchaseOrderLine : BaseEntity
{
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public int TaxCodeId { get; set; }
    public TaxCode? TaxCode { get; set; }
    public decimal TaxRate { get; set; }
    public DateOnly RequiredDate { get; set; }
    public decimal LineNet { get; set; }
    public decimal LineTax { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }

    /// <summary>Price after discount: the stock cost of a receipt and the match price of an invoice.</summary>
    [NotMapped]
    public decimal NetUnitPrice => Math.Round(UnitPrice * (1 - DiscountPct / 100m), 4);

    [NotMapped]
    public decimal Outstanding => Math.Max(0, Quantity - ReceivedQuantity);
}

public class GoodsReceipt : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public DateOnly ReceiptDate { get; set; }
    [StringLength(50)] public string DeliveryNote { get; set; } = string.Empty;
    [StringLength(500)] public string? Note { get; set; }
    public GoodsReceiptStatus Status { get; set; } = GoodsReceiptStatus.Posted;
    public int? StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }
    public int? ReversalStockDocumentId { get; set; }
    public StockDocument? ReversalStockDocument { get; set; }
    [StringLength(250)] public string? ReversalReason { get; set; }
    public List<GoodsReceiptLine> Lines { get; set; } = [];
}

public class GoodsReceiptLine : BaseEntity
{
    public int GoodsReceiptId { get; set; }
    public GoodsReceipt? GoodsReceipt { get; set; }
    public int LineNo { get; set; }
    public int PurchaseOrderLineId { get; set; }
    public PurchaseOrderLine? PurchaseOrderLine { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [StringLength(40)] public string? LotNumber { get; set; }
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? SerialsText { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>PO price after discount at the time of receipt (stock cost).</summary>
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
}

public class SupplierReturn : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int GoodsReceiptId { get; set; }
    public GoodsReceipt? GoodsReceipt { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public DateOnly ReturnDate { get; set; }
    public ReturnReason Reason { get; set; }
    [StringLength(50)] public string? Reference { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public int? StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }
    public int? DebitNoteId { get; set; }
    public DebitNote? DebitNote { get; set; }
    public List<SupplierReturnLine> Lines { get; set; } = [];
}

public class SupplierReturnLine : BaseEntity
{
    public int SupplierReturnId { get; set; }
    public SupplierReturn? SupplierReturn { get; set; }
    public int LineNo { get; set; }
    public int GoodsReceiptLineId { get; set; }
    public GoodsReceiptLine? GoodsReceiptLine { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string? SerialsText { get; set; }
}

public class DebitNote : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public DateOnly Date { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public decimal AppliedAmount { get; set; }
    public DebitNoteStatus Status { get; set; }

    [NotMapped]
    public decimal Open => Total - AppliedAmount;
}

public class SupplierInvoice : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public InvoiceType Type { get; set; } = InvoiceType.Supplier;
    public InvoiceStatus Status { get; set; }
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    [StringLength(50)] public string SupplierInvoiceNumber { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public PaymentTerm PaymentTerm { get; set; } = PaymentTerm.Net30;
    public DateOnly DueDate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }

    /// <summary>Total as printed on the supplier's invoice (within 0.05 of lines + tax).</summary>
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    [StringLength(500)] public string? Note { get; set; }
    public string? HoldReasons { get; set; }
    public DateTime? HeldAt { get; set; }
    [StringLength(100)] public string? ReleasedBy { get; set; }
    public DateTime? ReleasedAt { get; set; }
    [StringLength(250)] public string? ReleaseReason { get; set; }
    public decimal VarianceAmount { get; set; }
    [StringLength(100)] public string? ApprovedBy { get; set; }
    [StringLength(250)] public string? Reason { get; set; }
    public List<SupplierInvoiceLine> Lines { get; set; } = [];

    [NotMapped]
    public decimal Open => Total - PaidAmount;
}

public class SupplierInvoiceLine : BaseEntity
{
    public int SupplierInvoiceId { get; set; }
    public SupplierInvoice? SupplierInvoice { get; set; }
    public int LineNo { get; set; }
    public int? GoodsReceiptLineId { get; set; }
    public GoodsReceiptLine? GoodsReceiptLine { get; set; }
    public int? PurchaseOrderLineId { get; set; }
    public PurchaseOrderLine? PurchaseOrderLine { get; set; }
    public int? ItemId { get; set; }
    public Item? Item { get; set; }
    [StringLength(200)] public string? Description { get; set; }
    public int? ExpenseCategoryId { get; set; }
    public ExpenseCategory? ExpenseCategory { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public int? TaxCodeId { get; set; }
    public TaxCode? TaxCode { get; set; }
    public decimal TaxRate { get; set; }
    public decimal LineNet { get; set; }
    public decimal LineTax { get; set; }
    public decimal PoUnitPrice { get; set; }
    public MatchResult MatchResult { get; set; }
    [StringLength(300)] public string? MatchMessage { get; set; }
}

public class Payment : BaseEntity
{
    [StringLength(30)] public string Number { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }
    public DateOnly PaymentDate { get; set; }
    public PaymentMethod Method { get; set; }
    [StringLength(50)] public string? Reference { get; set; }
    [StringLength(250)] public string? Note { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Posted;
    [StringLength(250)] public string? VoidReason { get; set; }
    [StringLength(100)] public string? VoidedBy { get; set; }
    public DateTime? VoidedAt { get; set; }
    public List<PaymentAllocation> Allocations { get; set; } = [];
}

public class PaymentAllocation : BaseEntity
{
    public int PaymentId { get; set; }
    public Payment? Payment { get; set; }
    public int? SupplierInvoiceId { get; set; }
    public SupplierInvoice? SupplierInvoice { get; set; }
    public int? DebitNoteId { get; set; }
    public DebitNote? DebitNote { get; set; }

    /// <summary>Signed: positive for invoices, negative for debit notes.</summary>
    public decimal Amount { get; set; }
}
