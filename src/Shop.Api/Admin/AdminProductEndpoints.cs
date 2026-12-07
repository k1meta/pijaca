using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Catalog;
using Shop.Api.Data;

namespace Shop.Api.Admin;

// One shape for reading and writing. On write, Reserved is ignored and a variant without Id is new.
public record AdminVariant(int? Id, string Sku, string? Size, string? Color, long? PriceOverrideFening, int Stock, int Reserved);

public record AdminProduct(
    int? Id, string Slug, string CategorySlug, string NameBs, string NameEn, string DescriptionBs, string DescriptionEn,
    long PriceFening, bool IsHidden, IReadOnlyList<string> Images, IReadOnlyList<AdminVariant> Variants);

public static partial class AdminProductEndpoints
{
    // ponytail: stock and price are edited here until Phase 4, when the ERP owns them and these fields lock.
    public static void MapAdminProducts(this RouteGroupBuilder admin)
    {
        // The stock view: every product, hidden ones included, with Stock / Reserved per variant.
        // ponytail: no paging; fine for a catalog of a few hundred products.
        admin.MapGet("/products", (ShopDbContext db) =>
            db.Products.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.NameBs).Select(ToDto).ToListAsync());

        admin.MapGet("/products/{id:int}", async (int id, ShopDbContext db) =>
            await Find(db, id) is { } p ? Results.Ok(p) : Results.NotFound());

        admin.MapPost("/products", async (AdminProduct body, ShopDbContext db) =>
        {
            var product = new Product
            {
                Slug = "", NameBs = "", NameEn = "", DescriptionBs = "", DescriptionEn = "",
            };
            if (await Apply(db, product, body) is { } invalid) return invalid;
            db.Products.Add(product);
            return await Save(db) ?? Results.Created($"/api/admin/products/{product.Id}", await Find(db, product.Id));
        });

        admin.MapPut("/products/{id:int}", async (int id, AdminProduct body, ShopDbContext db) =>
        {
            var product = await db.Products.IgnoreQueryFilters()
                .Include(p => p.Variants).Include(p => p.Images).AsSplitQuery()
                .FirstOrDefaultAsync(p => p.Id == id);
            if (product is null) return Results.NotFound();
            if (await Apply(db, product, body) is { } invalid) return invalid;
            return await Save(db) ?? Results.Ok(await Find(db, id));
        });

        // Hides instead of deleting: order lines point at the variants (FK restrict). PUT with IsHidden=false restores it.
        admin.MapDelete("/products/{id:int}", async (int id, ShopDbContext db) =>
            await db.Products.IgnoreQueryFilters().Where(p => p.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsHidden, true)) == 1
                ? Results.NoContent()
                : Results.NotFound());
    }

    static readonly Expression<Func<Product, AdminProduct>> ToDto = p => new AdminProduct(
        p.Id, p.Slug, p.Category.Slug, p.NameBs, p.NameEn, p.DescriptionBs, p.DescriptionEn, p.PriceFening, p.IsHidden,
        p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
        p.Variants.OrderBy(v => v.Id)
            .Select(v => new AdminVariant(v.Id, v.Sku, v.Size, v.Color, v.PriceOverrideFening, v.Stock, v.Reserved)).ToList());

    static Task<AdminProduct?> Find(ShopDbContext db, int id) =>
        db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == id).Select(ToDto).FirstOrDefaultAsync();

    /// <summary>Validates the body and copies it onto the product. Returns a 400 result if invalid.</summary>
    static async Task<IResult?> Apply(ShopDbContext db, Product product, AdminProduct body)
    {
        var errors = new Dictionary<string, string[]>();
        void Check(bool ok, string field, string message)
        {
            if (!ok) errors[field] = [message];
        }

        Check(SlugPattern().IsMatch(body.Slug ?? "") && body.Slug!.Length <= 150, "slug", "Use 1-150 lowercase letters, digits and dashes.");
        Check(Text(body.NameBs, 150) && Text(body.NameEn, 150), "name", "Name (BS and EN) is required, at most 150 characters.");
        Check(Text(body.DescriptionBs, 2000) && Text(body.DescriptionEn, 2000), "description", "Description (BS and EN) is required, at most 2000 characters.");
        Check(body.PriceFening > 0, "priceFening", "Price must be positive.");
        Check(body.Images is not null && body.Images.All(u => Text(u, 500)), "images", "Image URLs must be 1-500 characters.");

        var variants = body.Variants ?? [];
        Check(variants.Count > 0, "variants", "At least one variant is required.");
        Check(variants.All(v => Text(v.Sku, 50) && v.Size is not { Length: > 20 } && v.Color is not { Length: > 50 }),
            "variants.sku", "Each variant needs a SKU (max 50); size max 20, color max 50.");
        Check(variants.Select(v => v.Sku?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == variants.Count,
            "variants.sku", "SKUs must be unique.");
        Check(variants.All(v => v.Stock >= 0 && v.PriceOverrideFening is null or > 0),
            "variants.stock", "Stock can't be negative and a price override must be positive.");

        // Variants can be edited or added, not removed: order lines reference them.
        var byId = product.Variants.ToDictionary(v => v.Id);
        Check(variants.Where(v => v.Id is not null).All(v => byId.ContainsKey(v.Id!.Value)), "variants", "Unknown variant ID.");
        Check(byId.Keys.All(id => variants.Any(v => v.Id == id)), "variants", "Variants can't be removed.");
        Check(variants.All(v => v.Id is not { } id || !byId.TryGetValue(id, out var e) || v.Stock >= e.Reserved),
            "variants.stock", "Stock can't go below what open orders have reserved.");

        var categoryId = await db.Categories.Where(c => c.Slug == body.CategorySlug).Select(c => (int?)c.Id).FirstOrDefaultAsync();
        Check(categoryId is not null, "categorySlug", "Unknown category.");

        if (errors.Count > 0) return Results.ValidationProblem(errors);

        product.Slug = body.Slug!;
        product.CategoryId = categoryId!.Value;
        product.NameBs = body.NameBs.Trim();
        product.NameEn = body.NameEn.Trim();
        product.DescriptionBs = body.DescriptionBs.Trim();
        product.DescriptionEn = body.DescriptionEn.Trim();
        product.PriceFening = body.PriceFening;
        product.IsHidden = body.IsHidden;

        product.Images.Clear(); // orphaned image rows are deleted (required FK)
        product.Images.AddRange(body.Images!.Select((url, i) => new ProductImage { Url = url.Trim(), SortOrder = i }));

        foreach (var v in variants)
        {
            var variant = v.Id is { } id ? byId[id] : new ProductVariant { Sku = "" };
            variant.Sku = v.Sku.Trim();
            variant.Size = string.IsNullOrWhiteSpace(v.Size) ? null : v.Size.Trim();
            variant.Color = string.IsNullOrWhiteSpace(v.Color) ? null : v.Color.Trim();
            variant.PriceOverrideFening = v.PriceOverrideFening;
            variant.Stock = v.Stock; // only changed columns are written, so a concurrent reservation's Reserved survives
            if (v.Id is null) product.Variants.Add(variant);
        }
        return null;
    }

    /// <summary>Saves; maps a duplicate slug/SKU or a stock-below-reserved race to 409. Returns null on success.</summary>
    static async Task<IResult?> Save(ShopDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Results.Problem("The slug or a SKU is already used by another product.", statusCode: StatusCodes.Status409Conflict);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
        {
            return Results.Problem("Stock can't go below what open orders have reserved.", statusCode: StatusCodes.Status409Conflict);
        }
    }

    static bool Text(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Length <= max;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();
}
