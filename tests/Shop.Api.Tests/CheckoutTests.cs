using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Checkout;
using Shop.Api.Orders;

namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class CheckoutTests(ApiFactory factory)
{
    const string Email = "kupac@example.com";

    // Each test takes its own seeded variant (counted from the end) and sets its stock,
    // so tests don't share stock and the catalog counts stay as seeded.
    Task<int> PrepareVariant(int fromEnd, int stock) => factory.WithDb(async db =>
    {
        var id = await db.ProductVariants.OrderByDescending(v => v.Id).Skip(fromEnd).Select(v => v.Id).FirstAsync();
        await db.ProductVariants.Where(v => v.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Stock, stock).SetProperty(v => v.Reserved, 0));
        return id;
    });

    Task<(int Stock, int Reserved)> StockOf(int variantId) => factory.WithDb(db =>
        db.ProductVariants.Where(v => v.Id == variantId).Select(v => ValueTuple.Create(v.Stock, v.Reserved)).SingleAsync());

    Task<Order> OrderBySession(string sessionId) => factory.WithDb(db =>
        db.Orders.AsNoTracking().SingleAsync(o => o.StripeSessionId == sessionId));

    static async Task<HttpResponseMessage> AddAndCheckout(HttpClient client, int variantId, int quantity)
    {
        (await client.PutAsJsonAsync($"/api/cart/items/{variantId}", new SetQuantity(quantity))).EnsureSuccessStatusCode();
        return await client.PostAsJsonAsync("/api/checkout", new CheckoutRequest(Email));
    }

    static async Task<string> SessionId(HttpResponseMessage checkout)
    {
        checkout.EnsureSuccessStatusCode();
        var url = (await checkout.Content.ReadFromJsonAsync<CheckoutResponse>())!.Url;
        return url[(url.LastIndexOf('/') + 1)..];
    }

    Task<HttpResponseMessage> SendWebhook(string eventId, string type, Order order, string? signature = null)
    {
        var json = $$"""
            {"id":"{{eventId}}","object":"event","type":"{{type}}","api_version":"2025-01-01","created":1765000000,"livemode":false,
             "data":{"object":{"id":"{{order.StripeSessionId}}","object":"checkout.session",
                               "client_reference_id":"{{order.PublicId}}","payment_status":"paid"} } }
            """;
        var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/stripe")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", signature ?? ApiFactory.StripeSignature(json));
        return factory.CreateClient().SendAsync(request);
    }

    [Fact]
    public async Task Twenty_parallel_checkouts_for_stock_5_reserve_exactly_5()
    {
        var variantId = await PrepareVariant(0, stock: 5);
        var clients = Enumerable.Range(0, 20).Select(_ => factory.CreateClient()).ToList();

        var responses = await Task.WhenAll(clients.Select(c => AddAndCheckout(c, variantId, 1)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(15, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal((5, 5), await StockOf(variantId));

        var conflict = await responses.First(r => r.StatusCode == HttpStatusCode.Conflict).Content.ReadFromJsonAsync<OutOfStock>();
        Assert.Equal(0, conflict!.Available);
    }

    [Fact]
    public async Task Same_completed_event_twice_is_processed_once()
    {
        var variantId = await PrepareVariant(1, stock: 5);
        var client = factory.CreateClient();
        var order = await OrderBySession(await SessionId(await AddAndCheckout(client, variantId, 2)));

        var first = await SendWebhook("evt_completed_1", "checkout.session.completed", order);
        var second = await SendWebhook("evt_completed_1", "checkout.session.completed", order);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((3, 0), await StockOf(variantId));
        Assert.Equal(OrderStatus.Paid, (await OrderBySession(order.StripeSessionId!)).Status);
        Assert.Empty((await client.GetFromJsonAsync<CartDto>("/api/cart"))!.Lines);
    }

    [Fact]
    public async Task Expired_session_releases_stock_and_a_late_completion_changes_nothing()
    {
        var variantId = await PrepareVariant(2, stock: 5);
        var order = await OrderBySession(await SessionId(await AddAndCheckout(factory.CreateClient(), variantId, 2)));
        Assert.Equal((5, 2), await StockOf(variantId));

        await SendWebhook("evt_expired_1", "checkout.session.expired", order);
        await SendWebhook("evt_completed_late", "checkout.session.completed", order);

        Assert.Equal((5, 0), await StockOf(variantId));
        Assert.Equal(OrderStatus.Cancelled, (await OrderBySession(order.StripeSessionId!)).Status);
    }

    [Fact]
    public async Task Webhook_with_bad_signature_is_rejected()
    {
        var variantId = await PrepareVariant(3, stock: 5);
        var order = await OrderBySession(await SessionId(await AddAndCheckout(factory.CreateClient(), variantId, 1)));

        var response = await SendWebhook("evt_forged", "checkout.session.completed", order,
            signature: ApiFactory.StripeSignature("something else"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(OrderStatus.PendingPayment, (await OrderBySession(order.StripeSessionId!)).Status);
    }

    [Fact]
    public async Task Expiry_job_releases_old_unpaid_orders()
    {
        var variantId = await PrepareVariant(4, stock: 5);
        var order = await OrderBySession(await SessionId(await AddAndCheckout(factory.CreateClient(), variantId, 3)));

        var released = await factory.WithDb(db => ExpireUnpaidOrders.Run(db, createdBefore: DateTime.UtcNow.AddMinutes(1)));

        Assert.True(released >= 1);
        Assert.Equal((5, 0), await StockOf(variantId));
        Assert.Equal(OrderStatus.Cancelled, (await OrderBySession(order.StripeSessionId!)).Status);
    }

    [Fact]
    public async Task Stripe_failure_releases_the_reservation()
    {
        var variantId = await PrepareVariant(5, stock: 5);
        factory.StripeFails = true;
        try
        {
            var response = await AddAndCheckout(factory.CreateClient(), variantId, 2);

            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
            Assert.Equal((5, 0), await StockOf(variantId));
        }
        finally
        {
            factory.StripeFails = false;
        }
    }

    [Fact]
    public async Task Without_a_Stripe_key_the_demo_payment_pays_the_order_once()
    {
        var variantId = await PrepareVariant(7, stock: 5);
        using var demo = factory.WithWebHostBuilder(b => b.UseSetting("Stripe:SecretKey", ""));
        var client = demo.CreateClient();

        var checkout = await AddAndCheckout(client, variantId, 2);
        checkout.EnsureSuccessStatusCode();
        var url = (await checkout.Content.ReadFromJsonAsync<CheckoutResponse>())!.Url;
        Assert.StartsWith("/order/", url);
        var publicId = url["/order/".Length..url.IndexOf('?')];
        Assert.Equal((5, 2), await StockOf(variantId));

        var first = await client.PostAsync($"/api/orders/{publicId}/demo-pay", null);
        var second = await client.PostAsync($"/api/orders/{publicId}/demo-pay", null);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal((3, 0), await StockOf(variantId));
        Assert.Empty((await client.GetFromJsonAsync<CartDto>("/api/cart"))!.Lines);
    }

    [Fact]
    public async Task Demo_payment_is_off_when_Stripe_is_configured()
    {
        var variantId = await PrepareVariant(8, stock: 5);
        var order = await OrderBySession(await SessionId(await AddAndCheckout(factory.CreateClient(), variantId, 1)));

        var response = await factory.CreateClient().PostAsync($"/api/orders/{order.PublicId}/demo-pay", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(OrderStatus.PendingPayment, (await OrderBySession(order.StripeSessionId!)).Status);
    }

    [Fact]
    public async Task Guest_checkout_requires_an_email()
    {
        var variantId = await PrepareVariant(6, stock: 5);
        var client = factory.CreateClient();
        await client.PutAsJsonAsync($"/api/cart/items/{variantId}", new SetQuantity(1));

        var response = await client.PostAsJsonAsync("/api/checkout", new CheckoutRequest("not-an-email"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal((5, 0), await StockOf(variantId));
    }
}
