using System.Linq.Expressions;
using Erp.Domain.Common;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Persistence;

public interface ICurrentUser
{
    string UserName { get; }
}

public class ErpDbContext(DbContextOptions<ErpDbContext> options, ICurrentUser currentUser) : IdentityDbContext<ApplicationUser, ApplicationRole, int>(options)
{
    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Lot> Lots => Set<Lot>();
    public DbSet<SerialNumber> SerialNumbers => Set<SerialNumber>();
    public DbSet<TrackingStatusLog> TrackingStatusLogs => Set<TrackingStatusLog>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();
    public DbSet<StockDocumentLine> StockDocumentLines => Set<StockDocumentLine>();
    public DbSet<StockLedgerEntry> StockLedgerEntries => Set<StockLedgerEntry>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<StockCount> StockCounts => Set<StockCount>();
    public DbSet<StockCountLine> StockCountLines => Set<StockCountLine>();
    public DbSet<TaxCode> TaxCodes => Set<TaxCode>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<DocumentEvent> DocumentEvents => Set<DocumentEvent>();
    public DbSet<Requisition> Requisitions => Set<Requisition>();
    public DbSet<RequisitionLine> RequisitionLines => Set<RequisitionLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<SupplierReturn> SupplierReturns => Set<SupplierReturn>();
    public DbSet<SupplierReturnLine> SupplierReturnLines => Set<SupplierReturnLine>();
    public DbSet<DebitNote> DebitNotes => Set<DebitNote>();
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();
    public DbSet<SupplierInvoiceLine> SupplierInvoiceLines => Set<SupplierInvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();

    public DbSet<RevenueCategory> RevenueCategories => Set<RevenueCategory>();
    public DbSet<CustomerShipTo> CustomerShipTos => Set<CustomerShipTo>();
    public DbSet<CustomerPrice> CustomerPrices => Set<CustomerPrice>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<QuotationLine> QuotationLines => Set<QuotationLine>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentLine> ShipmentLines => Set<ShipmentLine>();
    public DbSet<CustomerReturn> CustomerReturns => Set<CustomerReturn>();
    public DbSet<CustomerReturnLine> CustomerReturnLines => Set<CustomerReturnLine>();
    public DbSet<CreditNote> CreditNotes => Set<CreditNote>();
    public DbSet<CreditNoteApplication> CreditNoteApplications => Set<CreditNoteApplication>();
    public DbSet<CustomerInvoice> CustomerInvoices => Set<CustomerInvoice>();
    public DbSet<CustomerInvoiceLine> CustomerInvoiceLines => Set<CustomerInvoiceLine>();
    public DbSet<CustomerReceipt> CustomerReceipts => Set<CustomerReceipt>();
    public DbSet<CustomerReceiptAllocation> CustomerReceiptAllocations => Set<CustomerReceiptAllocation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ApplicationUser>().Property(u => u.FullName).HasMaxLength(100);
        modelBuilder.Entity<ApplicationUser>().Property(u => u.CreatedBy).HasMaxLength(100);
        modelBuilder.Entity<ApplicationUser>().Property(u => u.UpdatedBy).HasMaxLength(100);
        modelBuilder.Entity<ApplicationRole>().Property(r => r.Description).HasMaxLength(200);

        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType).ToList())
        {
            if (!typeof(BaseEntity).IsAssignableFrom(type)) continue;

            modelBuilder.Entity(type).Property(nameof(BaseEntity.RowVersion)).IsRowVersion();
            modelBuilder.Entity(type).Property(nameof(BaseEntity.CreatedBy)).HasMaxLength(100);
            modelBuilder.Entity(type).Property(nameof(BaseEntity.UpdatedBy)).HasMaxLength(100);

            var p = Expression.Parameter(type, "e");
            var notDeleted = Expression.Not(Expression.Property(p, nameof(BaseEntity.IsDeleted)));
            modelBuilder.Entity(type).HasQueryFilter(Expression.Lambda(notDeleted, p));
        }

        // Codes are unique among non-deleted rows only, so a code can be reused after soft delete.
        foreach (var type in new[] { typeof(UnitOfMeasure), typeof(ItemCategory), typeof(Item), typeof(Customer), typeof(Supplier) })
        {
            modelBuilder.Entity(type).Property(nameof(MasterEntity.Code)).HasMaxLength(30);
            modelBuilder.Entity(type).Property(nameof(MasterEntity.Name)).HasMaxLength(200);
            modelBuilder.Entity(type).HasIndex(nameof(MasterEntity.Code)).IsUnique().HasFilter("[IsDeleted] = 0");
        }

        modelBuilder.Entity<Item>(b =>
        {
            b.Property(i => i.CostPrice).HasPrecision(18, 4);
            b.Property(i => i.SalePrice).HasPrecision(18, 4);
            b.Property(i => i.ReorderLevel).HasPrecision(18, 4);
            b.Property(i => i.AverageCost).HasPrecision(18, 4);
            b.Property(i => i.TrackingType).HasConversion<int>();
            b.HasOne(i => i.Category).WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(i => i.UnitOfMeasure).WithMany().HasForeignKey(i => i.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Customer>().Property(c => c.CreditLimit).HasPrecision(18, 2);

        ConfigureInventory(modelBuilder);
        ConfigurePurchasing(modelBuilder);
        ConfigureSales(modelBuilder);
        var seedDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        modelBuilder.Entity<UnitOfMeasure>().HasData(
            new UnitOfMeasure { Id = 1, Code = "PCS", Name = "Piece", IsWholeNumber = true, CreatedAt = seedDate, CreatedBy = "seed" },
            new UnitOfMeasure { Id = 2, Code = "KG", Name = "Kilogram", CreatedAt = seedDate, CreatedBy = "seed" },
            new UnitOfMeasure { Id = 3, Code = "BOX", Name = "Box", IsWholeNumber = true, CreatedAt = seedDate, CreatedBy = "seed" });
        modelBuilder.Entity<ItemCategory>().HasData(
            new ItemCategory { Id = 1, Code = "GENERAL", Name = "General", CreatedAt = seedDate, CreatedBy = "seed" });
    }

    private static void ConfigurePurchasing(ModelBuilder mb)
    {
        mb.Entity<Supplier>(b =>
        {
            b.HasOne(s => s.DefaultTaxCode).WithMany().HasForeignKey(s => s.DefaultTaxCodeId).OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<TaxCode>(b =>
        {
            b.Property(x => x.Code).HasMaxLength(10);
            b.Property(x => x.Name).HasMaxLength(60);
            b.Property(x => x.Rate).HasPrecision(5, 2);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        });
        mb.Entity<ExpenseCategory>(b =>
        {
            b.Property(x => x.Code).HasMaxLength(30);
            b.Property(x => x.Name).HasMaxLength(100);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        });
        mb.Entity<DocumentEvent>().HasIndex(e => new { e.DocType, e.DocumentId });
        mb.Entity<Requisition>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(x => x.Lines).WithOne(l => l.Requisition).HasForeignKey(l => l.RequisitionId);
        });
        mb.Entity<PurchaseOrder>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => new { x.Status, x.SupplierId });
            b.HasMany(x => x.Lines).WithOne(l => l.PurchaseOrder).HasForeignKey(l => l.PurchaseOrderId);
        });
        mb.Entity<GoodsReceipt>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasOne(x => x.StockDocument).WithMany().HasForeignKey(x => x.StockDocumentId);
            b.HasOne(x => x.ReversalStockDocument).WithMany().HasForeignKey(x => x.ReversalStockDocumentId);
            b.HasMany(x => x.Lines).WithOne(l => l.GoodsReceipt).HasForeignKey(l => l.GoodsReceiptId);
        });
        mb.Entity<SupplierReturn>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(x => x.Lines).WithOne(l => l.SupplierReturn).HasForeignKey(l => l.SupplierReturnId);
        });
        mb.Entity<DebitNote>().HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
        mb.Entity<SupplierInvoice>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => new { x.SupplierId, x.SupplierInvoiceNumber }).IsUnique().HasFilter("[IsDeleted] = 0 AND [Status] <> 6");
            b.HasIndex(x => x.Status);
            b.HasMany(x => x.Lines).WithOne(l => l.SupplierInvoice).HasForeignKey(l => l.SupplierInvoiceId);
        });
        mb.Entity<Payment>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(x => x.Allocations).WithOne(l => l.Payment).HasForeignKey(l => l.PaymentId);
        });

        foreach (var t in mb.Model.GetEntityTypes().Where(t => t.ClrType.Namespace == typeof(TaxCode).Namespace).ToList())
        {
            foreach (var p in t.GetProperties().Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
            {
                if (t.ClrType == typeof(TaxCode)) continue;
                var qty = p.Name.Contains("Quantity") || p.Name.Contains("Price") || p.Name.Contains("Pct");
                p.SetPrecision(18);
                p.SetScale(qty ? 4 : 2);
            }
            foreach (var fk in t.GetForeignKeys()) fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    private static void ConfigureSales(ModelBuilder mb)
    {
        mb.Entity<Customer>(b =>
        {
            b.HasOne(c => c.DefaultTaxCode).WithMany().HasForeignKey(c => c.DefaultTaxCodeId).OnDelete(DeleteBehavior.Restrict);
            b.Property(c => c.CreditHoldReason).HasMaxLength(250);
        });
        mb.Entity<RevenueCategory>(b =>
        {
            b.Property(x => x.Code).HasMaxLength(30);
            b.Property(x => x.Name).HasMaxLength(100);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        });
        mb.Entity<CustomerPrice>().HasIndex(x => new { x.CustomerId, x.ItemId });
        mb.Entity<Quotation>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(x => x.Lines).WithOne(l => l.Quotation).HasForeignKey(l => l.QuotationId);
        });
        mb.Entity<SalesOrder>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => new { x.Status, x.CustomerId });
            b.HasMany(x => x.Lines).WithOne(l => l.SalesOrder).HasForeignKey(l => l.SalesOrderId);
        });
        mb.Entity<Shipment>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasOne(x => x.StockDocument).WithMany().HasForeignKey(x => x.StockDocumentId);
            b.HasOne(x => x.ReversalStockDocument).WithMany().HasForeignKey(x => x.ReversalStockDocumentId);
            b.HasMany(x => x.Lines).WithOne(l => l.Shipment).HasForeignKey(l => l.ShipmentId);
        });
        mb.Entity<CustomerReturn>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasOne(x => x.StockDocument).WithMany().HasForeignKey(x => x.StockDocumentId);
            b.HasMany(x => x.Lines).WithOne(l => l.CustomerReturn).HasForeignKey(l => l.CustomerReturnId);
        });
        mb.Entity<CreditNote>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(x => x.Applications).WithOne(a => a.CreditNote).HasForeignKey(a => a.CreditNoteId);
        });
        mb.Entity<CustomerInvoice>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[Number] <> '' AND [IsDeleted] = 0");
            b.HasIndex(x => new { x.CustomerId, x.Status });
            b.HasMany(x => x.Lines).WithOne(l => l.CustomerInvoice).HasForeignKey(l => l.CustomerInvoiceId);
        });
        mb.Entity<CustomerReceipt>(b =>
        {
            b.HasIndex(x => x.Number).IsUnique().HasFilter("[Number] <> '' AND [IsDeleted] = 0");
            b.HasMany(x => x.Allocations).WithOne(a => a.CustomerReceipt).HasForeignKey(a => a.CustomerReceiptId);
        });

        foreach (var t in mb.Model.GetEntityTypes().Where(t => t.ClrType.Namespace == typeof(Quotation).Namespace).ToList())
        {
            foreach (var p in t.GetProperties().Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
            {
                var four = p.Name.Contains("Quantity") || p.Name.Contains("Price") || p.Name.Contains("Pct") || p.Name.Contains("Cost") || p.Name.Contains("TaxRate");
                p.SetPrecision(18);
                p.SetScale(four ? 4 : 2);
            }
            foreach (var fk in t.GetForeignKeys()) fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    private static void ConfigureInventory(ModelBuilder mb)
    {
        mb.Entity<Warehouse>(b =>
        {
            b.HasIndex(w => w.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(w => w.Locations).WithOne(l => l.Warehouse).HasForeignKey(l => l.WarehouseId);
        });
        mb.Entity<Location>().HasIndex(l => new { l.WarehouseId, l.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        mb.Entity<Lot>(b =>
        {
            b.HasIndex(l => new { l.ItemId, l.LotNumber }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(l => l.ExpiryDate);
        });
        mb.Entity<SerialNumber>(b =>
        {
            b.HasIndex(s => new { s.ItemId, s.Serial }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(s => s.Serial);
        });
        mb.Entity<TrackingStatusLog>(b =>
        {
            b.HasIndex(l => l.LotId);
            b.HasIndex(l => l.SerialNumberId);
        });
        mb.Entity<StockBalance>(b =>
        {
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.HasIndex(x => new { x.ItemId, x.LocationId, x.LotId }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.LocationId);
        });
        mb.Entity<StockDocument>(b =>
        {
            b.HasIndex(d => d.Number).IsUnique().HasFilter("[Number] IS NOT NULL AND [IsDeleted] = 0");
            b.HasIndex(d => new { d.Type, d.Status });
            b.HasOne(d => d.ReversesDocument).WithMany().HasForeignKey(d => d.ReversesDocumentId);
            b.HasOne(d => d.ReversedByDocument).WithMany().HasForeignKey(d => d.ReversedByDocumentId);
            b.HasOne(d => d.Warehouse).WithMany().HasForeignKey(d => d.WarehouseId);
            b.HasOne(d => d.FromLocation).WithMany().HasForeignKey(d => d.FromLocationId);
            b.HasOne(d => d.ToLocation).WithMany().HasForeignKey(d => d.ToLocationId);
            b.HasMany(d => d.Lines).WithOne(l => l.Document).HasForeignKey(l => l.StockDocumentId);
        });
        mb.Entity<StockDocumentLine>(b =>
        {
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
        });
        mb.Entity<StockLedgerEntry>(b =>
        {
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
            b.HasIndex(x => new { x.ItemId, x.PostingDate });
            b.HasIndex(x => x.LotId);
            b.HasIndex(x => x.SerialNumberId);
            b.HasIndex(x => x.LocationId);
            b.HasIndex(x => x.StockDocumentId);
        });
        mb.Entity<DocumentSequence>().HasIndex(s => new { s.Prefix, s.Year }).IsUnique().HasFilter("[IsDeleted] = 0");
        mb.Entity<StockCount>(b =>
        {
            b.HasIndex(c => c.Number).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasMany(c => c.Lines).WithOne(l => l.StockCount).HasForeignKey(l => l.StockCountId);
            b.HasOne(c => c.AdjustmentDocument).WithMany().HasForeignKey(c => c.AdjustmentDocumentId);
        });
        mb.Entity<StockCountLine>(b =>
        {
            b.Property(x => x.SystemQuantity).HasPrecision(18, 4);
            b.Property(x => x.CountedQuantity).HasPrecision(18, 4);
        });

        // Never cascade: history must not disappear with its parents (posted data is never physically deleted).
        foreach (var fk in mb.Model.GetEntityTypes()
                     .Where(t => t.ClrType.Namespace == typeof(Warehouse).Namespace)
                     .SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyAudit()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = currentUser.UserName;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = currentUser.UserName;
                    entry.Property(nameof(BaseEntity.CreatedAt)).IsModified = false;
                    entry.Property(nameof(BaseEntity.CreatedBy)).IsModified = false;
                    break;
                case EntityState.Deleted:
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = currentUser.UserName;
                    break;
            }
        }
    }
}
