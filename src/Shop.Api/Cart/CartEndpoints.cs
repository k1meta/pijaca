using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Shop.Api.Orders;

namespace Shop.Api.Cart;

public record CartLine(
    int VariantId, string Sku, string ProductSlug, string NameBs, string NameEn, string? Size, string? Color,
    string? ImageUrl, long UnitPriceFening, int Quantity, int Available);

public record CartDto(IReadOnlyList<CartLine> Lines, long TotalFening, long VatFening);

public record SetQuantity(int Quantity);

public static class CartEndpoints
{
    public const int MaxQuantity = 20;
    const string CookieName = "cart_id";

    static readonly CookieOptions CookieOptions = new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
        MaxAge = TimeSpan.FromDays(30),
    };

    public static void MapCart(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/cart");

        api.MapGet("", async (HttpContext http, ShopDbContext db) =>
        {
            var cart = await GetCart(http, db, create: false);
            return ToDto(cart is null ? [] : await LoadLines(db, cart.Id));
        });

        api.MapPut("/items/{variantId:int}", async (int variantId, SetQuantity body, HttpContext http, ShopDbContext db) =>
        {
            if (body.Quantity is < 0 or > MaxQuantity)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["quantity"] = [$"Quantity must be between 0 and {MaxQuantity}."],
                });
            if (!await db.ProductVariants.AnyAsync(v => v.Id == variantId && !v.Product.IsHidden))
                return Results.NotFound();

            var cart = (await GetCart(http, db, create: true))!;
            var item = cart.Items.Find(i => i.VariantId == variantId);
            if (body.Quantity == 0)
            {
                if (item is not null) cart.Items.Remove(item);
            }
            else if (item is null)
                cart.Items.Add(new CartItem { VariantId = variantId, Quantity = body.Quantity });
            else
                item.Quantity = body.Quantity;

            cart.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(await LoadLines(db, cart.Id)));
        });
    }

    public static string? UserId(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <summary>
    /// The caller's cart: by user ID when logged in, otherwise by the cart_id cookie.
    /// A logged-in request that still carries the cookie merges the anonymous cart into the user's cart,
    /// so "merge on login" needs no hook into the login endpoint.
    /// </summary>
    public static async Task<ShoppingCart?> GetCart(HttpContext http, ShopDbContext db, bool create)
    {
        var userId = http.User.UserId();
        Guid? cookieId = Guid.TryParse(http.Request.Cookies[CookieName], out var id) ? id : null;
        var anon = cookieId is null
            ? null
            : await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.Id == cookieId && c.UserId == null);

        if (userId is null)
        {
            if (anon is null && create)
            {
                anon = new ShoppingCart { Id = Guid.NewGuid(), UpdatedAt = DateTime.UtcNow };
                db.Carts.Add(anon);
                await db.SaveChangesAsync();
                http.Response.Cookies.Append(CookieName, anon.Id.ToString(), CookieOptions);
            }
            return anon;
        }

        // ponytail: two first-ever cart requests from one user at the same moment can both insert;
        // the unique index on UserId rejects the second (500). Retry on 2601 if that ever shows up.
        var cart = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.UserId == userId);
        if (cart is null && (create || anon is { Items.Count: > 0 }))
        {
            cart = new ShoppingCart { Id = Guid.NewGuid(), UserId = userId, UpdatedAt = DateTime.UtcNow };
            db.Carts.Add(cart);
        }

        if (anon is not null)
        {
            foreach (var item in anon.Items)
            {
                var existing = cart!.Items.Find(i => i.VariantId == item.VariantId);
                if (existing is null)
                    cart.Items.Add(new CartItem { VariantId = item.VariantId, Quantity = item.Quantity });
                else
                    existing.Quantity = Math.Min(existing.Quantity + item.Quantity, MaxQuantity);
            }
            db.Carts.Remove(anon);
        }
        if (cookieId is not null)
            http.Response.Cookies.Delete(CookieName);

        await db.SaveChangesAsync();
        return cart;
    }

    /// <summary>Cart lines with current prices and stock from the catalog (never from the client).</summary>
    public static Task<List<CartLine>> LoadLines(ShopDbContext db, Guid cartId) => db.CartItems
        .AsNoTracking()
        .Where(i => i.CartId == cartId)
        .OrderBy(i => i.Variant.ProductId).ThenBy(i => i.VariantId)
        .Select(i => new CartLine(
            i.VariantId, i.Variant.Sku, i.Variant.Product.Slug, i.Variant.Product.NameBs, i.Variant.Product.NameEn,
            i.Variant.Size, i.Variant.Color,
            i.Variant.Product.Images.OrderBy(img => img.SortOrder).Select(img => img.Url).FirstOrDefault(),
            i.Variant.PriceOverrideFening ?? i.Variant.Product.PriceFening,
            i.Quantity,
            i.Variant.Stock - i.Variant.Reserved))
        .ToListAsync();

    static CartDto ToDto(List<CartLine> lines)
    {
        var total = lines.Sum(l => l.UnitPriceFening * l.Quantity);
        return new CartDto(lines, total, Money.VatFromGross(total));
    }
}
