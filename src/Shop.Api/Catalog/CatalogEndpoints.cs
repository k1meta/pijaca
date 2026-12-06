using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;

namespace Shop.Api.Catalog;

public record CategoryDto(string Slug, string NameBs, string NameEn);

public record ProductListItem(
    string Slug, string NameBs, string NameEn, string CategorySlug,
    long FromPriceFening, string? ImageUrl, bool InStock);

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public record VariantDto(int Id, string Sku, string? Size, string? Color, long PriceFening, int Available);

public record ProductDetail(
    string Slug, string NameBs, string NameEn, string DescriptionBs, string DescriptionEn,
    CategoryDto Category, long PriceFening, IReadOnlyList<string> Images, IReadOnlyList<VariantDto> Variants);

public static class CatalogEndpoints
{
    public static void MapCatalog(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/categories", (ShopDbContext db) => db.Categories
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new CategoryDto(c.Slug, c.NameBs, c.NameEn))
            .ToListAsync());

        api.MapGet("/products", async (ShopDbContext db, string? category, string? q, int page = 1, int pageSize = 12) =>
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 48);

            var query = db.Products.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(category))
                query = query.Where(p => p.Category.Slug == category);
            if (!string.IsNullOrWhiteSpace(q))
            {
                // ponytail: LIKE '%q%' scans the table; fine for a few thousand products. Semantic search arrives in Phase 5.
                var term = q.Trim();
                query = query.Where(p => p.NameBs.Contains(term) || p.NameEn.Contains(term)
                    || p.DescriptionBs.Contains(term) || p.DescriptionEn.Contains(term));
            }

            var total = await query.CountAsync();
            var rows = await query
                .OrderBy(p => p.NameBs).ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(p => new
                {
                    p.Slug, p.NameBs, p.NameEn, CategorySlug = p.Category.Slug, p.PriceFening,
                    // SQL Server can't aggregate "override ?? outer base price", so fetch the parts.
                    MinOverride = p.Variants.Min(v => v.PriceOverrideFening),
                    AnyAtBase = !p.Variants.Any() || p.Variants.Any(v => v.PriceOverrideFening == null),
                    ImageUrl = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).FirstOrDefault(),
                    InStock = p.Variants.Any(v => v.Stock - v.Reserved > 0),
                })
                .ToListAsync();

            var items = rows.Select(r => new ProductListItem(
                r.Slug, r.NameBs, r.NameEn, r.CategorySlug,
                r.MinOverride is not { } min ? r.PriceFening : r.AnyAtBase ? Math.Min(min, r.PriceFening) : min,
                r.ImageUrl, r.InStock)).ToList();

            return new PagedResult<ProductListItem>(items, total, page, pageSize);
        });

        api.MapGet("/products/{slug}", async (ShopDbContext db, string slug) =>
        {
            var product = await db.Products
                .AsNoTracking()
                .Where(p => p.Slug == slug)
                .Select(p => new ProductDetail(
                    p.Slug, p.NameBs, p.NameEn, p.DescriptionBs, p.DescriptionEn,
                    new CategoryDto(p.Category.Slug, p.Category.NameBs, p.Category.NameEn),
                    p.PriceFening,
                    p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
                    p.Variants.OrderBy(v => v.Id)
                        .Select(v => new VariantDto(v.Id, v.Sku, v.Size, v.Color, v.PriceOverrideFening ?? p.PriceFening, v.Stock - v.Reserved))
                        .ToList()))
                .FirstOrDefaultAsync();

            return product is null ? Results.NotFound() : Results.Ok(product);
        });
    }
}
