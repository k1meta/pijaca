using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Checkout;
using Shop.Api.Orders;

namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class CartTests(ApiFactory factory)
{
    // Variants from the start of the seed (checkout tests use the end).
    Task<int[]> Variants(int count) => factory.WithDb(db =>
        db.ProductVariants.Where(v => v.Stock > 3).OrderBy(v => v.Id).Select(v => v.Id).Take(count).ToArrayAsync());

    static async Task Login(HttpClient client, string email)
    {
        const string password = "Pijaca-Test-1";
        (await client.PostAsJsonAsync("/api/auth/register", new { email, password })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email, password })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cart_totals_include_vat()
    {
        var client = factory.CreateClient();
        var ids = await Variants(1);

        var cart = await (await client.PutAsJsonAsync($"/api/cart/items/{ids[0]}", new SetQuantity(2)))
            .Content.ReadFromJsonAsync<CartDto>();

        var line = Assert.Single(cart!.Lines);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(line.UnitPriceFening * 2, cart.TotalFening);
        Assert.Equal(Money.VatFromGross(cart.TotalFening), cart.VatFening);
    }

    [Fact]
    public async Task Invalid_quantity_and_unknown_variant_are_rejected()
    {
        var client = factory.CreateClient();
        var ids = await Variants(1);

        var tooMany = await client.PutAsJsonAsync($"/api/cart/items/{ids[0]}", new SetQuantity(CartEndpoints.MaxQuantity + 1));
        var unknown = await client.PutAsJsonAsync("/api/cart/items/999999", new SetQuantity(1));

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Guest_cart_merges_into_the_user_cart_on_login()
    {
        var client = factory.CreateClient();
        var ids = await Variants(2);
        await client.PutAsJsonAsync($"/api/cart/items/{ids[0]}", new SetQuantity(1));
        await client.PutAsJsonAsync($"/api/cart/items/{ids[1]}", new SetQuantity(2));

        await Login(client, "merge@example.com");
        var cart = await client.GetFromJsonAsync<CartDto>("/api/cart");

        Assert.Equal([(ids[0], 1), (ids[1], 2)], cart!.Lines.Select(l => (l.VariantId, l.Quantity)).OrderBy(x => x.VariantId));
        Assert.Equal(0, await factory.WithDb(db => db.Carts.CountAsync(c => c.UserId == null && c.Items.Any(i => i.VariantId == ids[1] && i.Quantity == 2))));
    }

    [Fact]
    public async Task Logged_in_checkout_uses_the_account_email_and_shows_in_my_orders()
    {
        var client = factory.CreateClient();
        var ids = await Variants(1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/orders")).StatusCode);

        await Login(client, "moje@example.com");
        await client.PutAsJsonAsync($"/api/cart/items/{ids[0]}", new SetQuantity(1));
        var checkout = await client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(null));
        var orders = await client.GetFromJsonAsync<List<OrderDto>>("/api/orders");

        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
        var order = Assert.Single(orders!);
        Assert.Equal("moje@example.com", order.Email);
        Assert.Equal("PendingPayment", order.Status);
        Assert.StartsWith("PJ-", order.Number);
    }
}
