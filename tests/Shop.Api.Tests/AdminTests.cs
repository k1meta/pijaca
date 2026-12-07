using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Admin;
using Shop.Api.Cart;
using Shop.Api.Catalog;
using Shop.Api.Checkout;
using Shop.Api.Orders;

namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class AdminTests(ApiFactory factory)
{
    // Variants 10+ from the end of the seed; CheckoutTests uses 0-8.
    Task<int> PrepareVariant(int fromEnd, int stock) => factory.WithDb(async db =>
    {
        var id = await db.ProductVariants.OrderByDescending(v => v.Id).Skip(fromEnd).Select(v => v.Id).FirstAsync();
        await db.ProductVariants.Where(v => v.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Stock, stock).SetProperty(v => v.Reserved, 0));
        return id;
    });

    Task<(int Stock, int Reserved)> StockOf(int variantId) => factory.WithDb(db =>
        db.ProductVariants.Where(v => v.Id == variantId).Select(v => ValueTuple.Create(v.Stock, v.Reserved)).SingleAsync());

    static async Task Login(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email, password });
        response.EnsureSuccessStatusCode();
    }

    async Task<HttpClient> AdminClient()
    {
        var client = factory.CreateClient();
        await Login(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        return client;
    }

    /// <summary>A Stripe checkout for one variant; returns the order (still PendingPayment).</summary>
    async Task<Order> Checkout(int variantId, int quantity)
    {
        var client = factory.CreateClient();
        (await client.PutAsJsonAsync($"/api/cart/items/{variantId}", new SetQuantity(quantity))).EnsureSuccessStatusCode();
        var checkout = await client.PostAsJsonAsync("/api/checkout", new CheckoutRequest("kupac@example.com"));
        checkout.EnsureSuccessStatusCode();
        var url = (await checkout.Content.ReadFromJsonAsync<CheckoutResponse>())!.Url;
        var sessionId = url[(url.LastIndexOf('/') + 1)..];
        return await factory.WithDb(db => db.Orders.AsNoTracking().SingleAsync(o => o.StripeSessionId == sessionId));
    }

    async Task PayByWebhook(Order order)
    {
        var json = $$"""
            {"id":"evt_paid_{{order.Id}}","object":"event","type":"checkout.session.completed","api_version":"2025-01-01",
             "created":1765000000,"livemode":false,
             "data":{"object":{"id":"{{order.StripeSessionId}}","object":"checkout.session","client_reference_id":"{{order.PublicId}}",
                               "payment_intent":"pi_test_{{order.Id}}","payment_status":"paid"} } }
            """;
        var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", ApiFactory.StripeSignature(json));
        (await factory.CreateClient().SendAsync(request)).EnsureSuccessStatusCode();
    }

    static async Task<AdminOrderDetail> Act(HttpClient admin, int orderId, string action)
    {
        var response = await admin.PostAsync($"/api/admin/orders/{orderId}/{action}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AdminOrderDetail>())!;
    }

    [Fact]
    public async Task Admin_area_requires_the_admin_role()
    {
        var customer = factory.CreateClient();
        (await customer.PostAsJsonAsync("/api/auth/register", new { email = "not-admin@example.com", password = "Pijaca-Test-1" }))
            .EnsureSuccessStatusCode();
        await Login(customer, "not-admin@example.com", "Pijaca-Test-1");

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/admin/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/admin/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await AdminClient()).GetAsync("/api/admin/orders")).StatusCode);
    }

    [Fact]
    public async Task Admin_runs_an_order_through_its_full_life_cycle()
    {
        var variantId = await PrepareVariant(10, stock: 5);
        var order = await Checkout(variantId, 2);
        await PayByWebhook(order);
        var admin = await AdminClient();

        Assert.Equal(["refund"], (await admin.GetFromJsonAsync<AdminOrderDetail>($"/api/admin/orders/{order.Id}"))!.Actions);

        // The courier reports shipping and delivery; the admin has no buttons for those.
        var number = Order.FormatNumber(order.Id);
        foreach (var status in new[] { "InTransit", "Delivered" })
            (await factory.SendErpWebhook(new { id = $"ship-{order.Id}-{status}", type = "shipment.status", orderNumber = number, status }))
                .EnsureSuccessStatusCode();
        Assert.Equal("Delivered", (await admin.GetFromJsonAsync<AdminOrderDetail>($"/api/admin/orders/{order.Id}"))!.Status);

        var refunded = await Act(admin, order.Id, "refund");

        Assert.Equal("Refunded", refunded.Status);
        Assert.Empty(refunded.Actions);
        Assert.Equal(["Paid", "Shipped", "Delivered", "Refunded"], refunded.History.Select(h => h.To));
        Assert.Equal(["stripe-webhook", "courier-webhook", "courier-webhook", ApiFactory.AdminEmail],
            refunded.History.Select(h => h.ChangedBy));
        Assert.Contains($"pi_test_{order.Id}", factory.StripeRefunds);
        Assert.Equal((3, 0), await StockOf(variantId)); // a return after delivery doesn't restock
    }

    [Fact]
    public async Task Refund_before_shipping_restocks()
    {
        var variantId = await PrepareVariant(11, stock: 5);
        var order = await Checkout(variantId, 2);
        await PayByWebhook(order);
        Assert.Equal((3, 0), await StockOf(variantId));

        var refunded = await Act(await AdminClient(), order.Id, "refund");

        Assert.Equal("Refunded", refunded.Status);
        Assert.Contains($"pi_test_{order.Id}", factory.StripeRefunds);
        Assert.Equal((5, 0), await StockOf(variantId));
    }

    [Fact]
    public async Task Illegal_moves_are_rejected()
    {
        var variantId = await PrepareVariant(12, stock: 5);
        var order = await Checkout(variantId, 1);
        var admin = await AdminClient();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/orders/{order.Id}/refund", null)).StatusCode);
        Assert.Equal(OrderStatus.PendingPayment, await factory.WithDb(db => db.Orders.Where(o => o.Id == order.Id).Select(o => o.Status).SingleAsync()));
    }

    [Fact]
    public async Task Payment_after_expiry_is_flagged_and_refunded_without_restock()
    {
        var variantId = await PrepareVariant(13, stock: 5);
        var order = await Checkout(variantId, 2);
        await factory.WithDb(db => ExpireUnpaidOrders.Run(db, createdBefore: DateTime.UtcNow.AddMinutes(1)));
        await PayByWebhook(order);
        var admin = await AdminClient();

        var flagged = await admin.GetFromJsonAsync<PagedResult<AdminOrderListItem>>("/api/admin/orders?needsRefund=true");
        var item = Assert.Single(flagged!.Items, i => i.Id == order.Id);
        Assert.Equal("Cancelled", item.Status);
        Assert.Equal((5, 0), await StockOf(variantId));

        var refunded = await Act(admin, order.Id, "refund");

        Assert.Equal("Refunded", refunded.Status);
        Assert.False(refunded.NeedsRefund);
        Assert.Contains($"pi_test_{order.Id}", factory.StripeRefunds);
        Assert.Equal((5, 0), await StockOf(variantId));
    }

    [Fact]
    public async Task Admin_creates_edits_and_hides_a_product()
    {
        var admin = await AdminClient();
        var body = new AdminProduct(
            null, "admin-test-kapa", "oprema", "Test kapa", "Test cap", "Opis kape.", "Cap description.", 2500, false,
            ["/img/placeholder.svg"], [new AdminVariant(null, "PJ-TEST-CAP", null, "black", null, 4, 0)]);

        var created = await admin.PostAsJsonAsync("/api/admin/products", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = (await created.Content.ReadFromJsonAsync<AdminProduct>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/admin/products", body)).StatusCode); // same slug
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/api/products/admin-test-kapa")).StatusCode);

        // The ERP owns stock and prices: on an existing product they are ignored, the rest is saved.
        var edited = product with
        {
            NameEn = "Test beanie", PriceFening = 3000, Variants = [product.Variants[0] with { Stock = 9, PriceOverrideFening = 100 }],
        };
        var updated = (await (await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}", edited)).Content.ReadFromJsonAsync<AdminProduct>())!;
        Assert.Equal("Test beanie", updated.NameEn);
        Assert.Equal(2500, updated.PriceFening);
        Assert.Equal(4, updated.Variants[0].Stock);
        Assert.Null(updated.Variants[0].PriceOverrideFening);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/admin/products/{product.Id}", edited with { Variants = [] })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/admin/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/products/admin-test-kapa")).StatusCode);
        var cart = await factory.CreateClient().PutAsJsonAsync($"/api/cart/items/{updated.Variants[0].Id}", new SetQuantity(1));
        Assert.Equal(HttpStatusCode.NotFound, cart.StatusCode);
    }
}
