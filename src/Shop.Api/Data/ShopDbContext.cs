using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Catalog;
using Shop.Api.Checkout;
using Shop.Api.Orders;
using Shop.Api.Sync;

namespace Shop.Api.Data;

public class ShopDbContext(DbContextOptions<ShopDbContext> options) : IdentityDbContext<IdentityUser>(options)
{
    // Case- and accent-insensitive, so a search for "hlace" finds "Hlače".
    // Set per column because Azure SQL does not allow ALTER DATABASE COLLATE.
    const string SearchCollation = "Latin1_General_100_CI_AI";

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ShoppingCart> Carts => Set<ShoppingCart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderStatusChange> OrderStatusChanges => Set<OrderStatusChange>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboundWebhook> InboundWebhooks => Set<InboundWebhook>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b); // Identity tables

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(100);
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.NameBs).HasMaxLength(100);
            e.Property(x => x.NameEn).HasMaxLength(100);
        });

        b.Entity<Product>(e =>
        {
            e.HasQueryFilter(x => !x.IsHidden); // hidden products are gone from the storefront; admin uses IgnoreQueryFilters
            e.Property(x => x.Slug).HasMaxLength(150);
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.NameBs).HasMaxLength(150).UseCollation(SearchCollation);
            e.Property(x => x.NameEn).HasMaxLength(150).UseCollation(SearchCollation);
            e.Property(x => x.DescriptionBs).HasMaxLength(2000).UseCollation(SearchCollation);
            e.Property(x => x.DescriptionEn).HasMaxLength(2000).UseCollation(SearchCollation);
        });

        b.Entity<ProductVariant>(e =>
        {
            e.Property(x => x.Sku).HasMaxLength(50);
            e.HasIndex(x => x.Sku).IsUnique();
            e.Property(x => x.Size).HasMaxLength(20);
            e.Property(x => x.Color).HasMaxLength(50);
            // Stock >= Reserved: payment turns a reservation into a stock decrement, which must never go negative.
            e.ToTable(t => t.HasCheckConstraint("CK_ProductVariants_Stock", "[Stock] >= [Reserved] AND [Reserved] >= 0"));
        });

        b.Entity<ProductImage>(e => e.Property(x => x.Url).HasMaxLength(500));

        b.Entity<ShoppingCart>(e =>
        {
            e.ToTable("Carts");
            e.Property(x => x.UserId).HasMaxLength(450);
            e.HasIndex(x => x.UserId).IsUnique(); // filtered to non-null by the SQL Server provider
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.CartId);
        });

        b.Entity<CartItem>(e => e.HasKey(x => new { x.CartId, x.VariantId }));

        b.Entity<Order>(e =>
        {
            e.HasIndex(x => x.PublicId).IsUnique();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Status, x.CreatedAt }); // expiry job
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.UserId).HasMaxLength(450);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.StripeSessionId).HasMaxLength(255);
            e.HasIndex(x => x.StripeSessionId).IsUnique();
            e.Property(x => x.StripePaymentIntentId).HasMaxLength(255);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId);
            e.HasMany(x => x.History).WithOne().HasForeignKey(x => x.OrderId);
        });

        b.Entity<OrderStatusChange>(e =>
        {
            e.Property(x => x.From).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.To).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ChangedBy).HasMaxLength(256);
            e.Property(x => x.Note).HasMaxLength(500);
        });

        b.Entity<OrderLine>(e =>
        {
            e.Property(x => x.Sku).HasMaxLength(50);
            e.Property(x => x.NameBs).HasMaxLength(150);
            e.Property(x => x.NameEn).HasMaxLength(150);
            e.Property(x => x.Size).HasMaxLength(20);
            e.Property(x => x.Color).HasMaxLength(50);
            // Ordered variants can't be deleted; Phase 3 product admin hides them instead.
            e.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ProcessedWebhookEvent>(e =>
        {
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).HasMaxLength(255);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(50);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.NextAttemptAt }); // the outbox worker's query
        });

        b.Entity<InboundWebhook>(e =>
        {
            e.Property(x => x.EventId).HasMaxLength(255);
            e.HasIndex(x => x.EventId).IsUnique();
            e.Property(x => x.Type).HasMaxLength(50);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Error).HasMaxLength(500);
        });
    }
}
