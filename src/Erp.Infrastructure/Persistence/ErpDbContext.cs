using System.Linq.Expressions;
using Erp.Domain.Common;
using Erp.Domain.MasterData;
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
            b.HasOne(i => i.Category).WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(i => i.UnitOfMeasure).WithMany().HasForeignKey(i => i.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Customer>().Property(c => c.CreditLimit).HasPrecision(18, 2);

        var seedDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        modelBuilder.Entity<UnitOfMeasure>().HasData(
            new UnitOfMeasure { Id = 1, Code = "PCS", Name = "Piece", CreatedAt = seedDate, CreatedBy = "seed" },
            new UnitOfMeasure { Id = 2, Code = "KG", Name = "Kilogram", CreatedAt = seedDate, CreatedBy = "seed" },
            new UnitOfMeasure { Id = 3, Code = "BOX", Name = "Box", CreatedAt = seedDate, CreatedBy = "seed" });
        modelBuilder.Entity<ItemCategory>().HasData(
            new ItemCategory { Id = 1, Code = "GENERAL", Name = "General", CreatedAt = seedDate, CreatedBy = "seed" });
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
