using AutoPro.Domain.Common;
using AutoPro.Infrastructure.Identity;
using AutoPro.Domain.Inventory;
using AutoPro.Domain.Commerce;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AutoPro.Infrastructure.Persistence;

public sealed class AutoProDbContext(DbContextOptions<AutoProDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleImage> VehicleImages => Set<VehicleImage>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<VehicleReservation> VehicleReservations => Set<VehicleReservation>();
    public DbSet<VehicleContract> VehicleContracts => Set<VehicleContract>();
    public DbSet<VehicleReturn> VehicleReturns => Set<VehicleReturn>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(x => x.DisplayName).HasMaxLength(150).IsRequired();
            entity.Property(x => x.IsActive).IsRequired();
            entity.Property(x => x.CreatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.ToTable("Vehicles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Make).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Model).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Vin).HasMaxLength(17);
            entity.HasIndex(x => x.Vin).IsUnique().HasFilter("[Vin] IS NOT NULL");
            entity.Property(x => x.PlateNumber).HasMaxLength(30);
            entity.Property(x => x.Color).HasMaxLength(60);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.PurchasePrice).HasPrecision(18, 2);
            entity.Property(x => x.AskingPrice).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.Status, x.Make, x.ModelYear });
        });

        modelBuilder.Entity<VehicleImage>(entity =>
        {
            entity.ToTable("VehicleImages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.StorageKey).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.StorageKey).IsUnique();
            entity.HasIndex(x => x.VehicleId);
            entity.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("Customers"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(30); entity.Property(x => x.Email).HasMaxLength(254);
            entity.Property(x => x.Address).HasMaxLength(500); entity.HasIndex(x => x.Name);
        });
        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.ToTable("Suppliers"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(30); entity.Property(x => x.Email).HasMaxLength(254);
            entity.Property(x => x.Address).HasMaxLength(500); entity.HasIndex(x => x.Name);
        });
        modelBuilder.Entity<Purchase>(entity =>
        {
            entity.ToTable("Purchases"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Reference).HasMaxLength(100);
            entity.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        });
        modelBuilder.Entity<Sale>(entity =>
        {
            entity.ToTable("Sales"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.VehicleId, x.Status });
            entity.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        });
        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.ToTable("Invoices"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Number).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => x.Number).IsUnique();
            entity.HasIndex(x => x.SaleId).IsUnique();
            entity.Property(x => x.TotalAmount).HasPrecision(18, 2);
            entity.Property(x => x.PaidAmount).HasPrecision(18, 2);
            entity.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("Payments"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Method).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(100);
            entity.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.InvoiceId, x.PaidAtUtc });
        });

        modelBuilder.Entity<VehicleReservation>(entity =>
        {
            entity.ToTable("VehicleReservations"); entity.HasKey(x => x.Id);
            entity.Property(x => x.DepositAmount).HasPrecision(18, 2);
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.VehicleId, x.Status });
            entity.HasIndex(x => new { x.Status, x.ExpiresAtUtc });
        });
        modelBuilder.Entity<VehicleContract>(entity =>
        {
            entity.ToTable("VehicleContracts"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Number).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Terms).HasMaxLength(10000).IsRequired();
            entity.HasIndex(x => x.Number).IsUnique();
            entity.HasIndex(x => x.SaleId).IsUnique();
            entity.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<VehicleReturn>(entity =>
        {
            entity.ToTable("VehicleReturns"); entity.HasKey(x => x.Id);
            entity.Property(x => x.RefundAmount).HasPrecision(18, 2);
            entity.Property(x => x.RetainedAmount).HasPrecision(18, 2);
            entity.Property(x => x.Reason).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.ResolutionNotes).HasMaxLength(1000);
            entity.HasIndex(x => x.SaleId).IsUnique();
            entity.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditEntry>(entity =>
        {
            entity.ToTable("AuditEntries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Actor).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(100).IsRequired();
            entity.Property(x => x.EntityName).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Details).HasMaxLength(4000);
            entity.Property(x => x.OccurredAtUtc).IsRequired();
        });
    }
}
