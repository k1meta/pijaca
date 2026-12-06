using Microsoft.EntityFrameworkCore;
using Shop.Api.Catalog;

namespace Shop.Api.Data;

public class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    // Case- and accent-insensitive, so a search for "hlace" finds "Hlače".
    // Set per column because Azure SQL does not allow ALTER DATABASE COLLATE.
    const string SearchCollation = "Latin1_General_100_CI_AI";

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Category>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(100);
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.NameBs).HasMaxLength(100);
            e.Property(x => x.NameEn).HasMaxLength(100);
        });

        b.Entity<Product>(e =>
        {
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
            e.ToTable(t => t.HasCheckConstraint("CK_ProductVariants_Stock", "[Stock] >= 0 AND [Reserved] >= 0"));
        });

        b.Entity<ProductImage>(e => e.Property(x => x.Url).HasMaxLength(500));
    }
}
