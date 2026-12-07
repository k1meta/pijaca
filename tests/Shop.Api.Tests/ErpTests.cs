using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Api.Admin;
using Shop.Api.Checkout;
using Shop.Api.Orders;
using Shop.Api.Sync;

namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class ErpTests(ApiFactory factory)
{
    /// <summary>A paid order for one item of the variant 14+ from the end of the seed (other tests use 0-13).</summary>
    Task<(int OrderId, string Sku)> PaidOrder(int fromEnd) => factory.WithDb(async db =>
    {
        var variant = await db.ProductVariants.OrderByDescending(v => v.Id).Skip(fromEnd).FirstAsync();
        await db.ProductVariants.Where(v => v.Id == variant.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Stock, 5).SetProperty(v => v.Reserved, 1));
        var order = new Order
        {
            PublicId = Guid.NewGuid(), Status = OrderStatus.PendingPayment, Email = "erp@example.com", CreatedAt = DateTime.UtcNow,
            TotalFening = 1000, VatFening = Money.VatFromGross(1000),
            Lines = [new OrderLine { VariantId = variant.Id, Sku = variant.Sku, NameBs = "x", NameEn = "x", UnitPriceFening = 1000, Quantity = 1 }],
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        Assert.True(await Reservations.MarkPaid(db, order.Id, "test"));
        return (order.Id, variant.Sku);
    });

    Task<int> RunOutbox(DateTime now, int maxAttempts = 5, string secret = ApiFactory.ErpSecret) => factory.WithDb(db => ErpOutbox.Run(
        db, factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient(ErpOutbox.ClientName),
        secret, maxAttempts, now, NullLogger.Instance));

    Task<OutboxMessage> Message(int orderId) => factory.WithDb(db =>
        db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Key == Order.FormatNumber(orderId)));

    Task<(int Stock, long? Price, long Version)> VariantState(string sku) => factory.WithDb(db =>
        db.ProductVariants.Where(v => v.Sku == sku).Select(v => ValueTuple.Create(v.Stock, v.PriceOverrideFening, v.ErpVersion)).SingleAsync());

    Task<List<InboundWebhook>> Logged(string eventId) => factory.WithDb(db =>
        db.InboundWebhooks.AsNoTracking().Where(w => w.EventId == eventId).ToListAsync());

    [Fact]
    public async Task Paying_an_order_queues_it_for_the_erp()
    {
        var (orderId, sku) = await PaidOrder(14);

        var message = await Message(orderId);
        Assert.Equal(OutboxStatus.Pending, message.Status);
        Assert.Equal(ErpOutbox.OrderPaid, message.Type);
        Assert.Contains($"\"orderNumber\":\"{Order.FormatNumber(orderId)}\"", message.Payload);
        Assert.Contains($"\"sku\":\"{sku}\"", message.Payload);
    }

    [Fact]
    public async Task Outbox_message_is_retried_and_delivered_after_transient_failures()
    {
        var (orderId, _) = await PaidOrder(15);
        var number = Order.FormatNumber(orderId);
        // The client tries 4 times per round (1 + 3 quick retries), so 5 failures outlast the first round.
        factory.Erp.FailNext(number, 5);
        var now = DateTime.UtcNow;

        await RunOutbox(now);
        var failedOnce = await Message(orderId);
        Assert.Equal((OutboxStatus.Pending, 1), (failedOnce.Status, failedOnce.Attempts));
        Assert.NotNull(failedOnce.LastError);
        Assert.True(failedOnce.NextAttemptAt > now);

        await RunOutbox(now.AddMinutes(1)); // the retry is due
        await RunOutbox(now.AddMinutes(2)); // already sent: nothing more goes out

        Assert.Equal(OutboxStatus.Sent, (await Message(orderId)).Status);
        Assert.Equal(1, factory.Erp.Received[number]);
    }

    [Fact]
    public async Task Message_that_keeps_failing_is_marked_failed_and_an_admin_can_retry_it()
    {
        var (orderId, _) = await PaidOrder(16);
        var number = Order.FormatNumber(orderId);
        factory.Erp.FailNext(number, 1000);
        var now = DateTime.UtcNow;

        await RunOutbox(now, maxAttempts: 2);
        await RunOutbox(now.AddHours(1), maxAttempts: 2);
        var message = await Message(orderId);
        Assert.Equal(OutboxStatus.Failed, message.Status);

        var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/auth/login?useCookies=true", new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword }))
            .EnsureSuccessStatusCode();
        var log = await admin.GetFromJsonAsync<IntegrationLog>("/api/admin/integration");
        Assert.Contains(log!.Outbox, m => m.Id == message.Id && m.Status == "Failed");

        factory.Erp.FailNext(number, 0); // the ERP is back
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/integration/outbox/{message.Id}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/integration/outbox/{message.Id}/retry", null)).StatusCode);
        await RunOutbox(DateTime.UtcNow.AddSeconds(1));

        Assert.Equal(OutboxStatus.Sent, (await Message(orderId)).Status);
        Assert.Equal(1, factory.Erp.Received[number]);
    }

    [Fact]
    public async Task Orders_to_the_erp_are_signed()
    {
        var (orderId, _) = await PaidOrder(21);

        await RunOutbox(DateTime.UtcNow, secret: "wrong-secret");

        var message = await Message(orderId);
        Assert.Equal(1, message.Attempts);
        Assert.Contains("401", message.LastError);
        Assert.False(factory.Erp.Received.ContainsKey(Order.FormatNumber(orderId)));
    }

    [Fact]
    public async Task Invalid_signature_is_rejected_with_401()
    {
        var evt = new { id = "evt-bad-signature", type = "sku.updated", sku = "nope", stock = 1, version = 1 };
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.SendErpWebhook(evt, secret: "wrong-secret")).StatusCode);

        var unsigned = await factory.CreateClient().PostAsync("/webhooks/erp",
            new StringContent("""{"id":"evt-unsigned","type":"sku.updated"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);

        Assert.Empty(await Logged("evt-bad-signature"));
    }

    [Fact]
    public async Task Sku_update_sets_stock_and_price_but_never_below_reserved()
    {
        var (_, sku) = await PaidOrder(17); // stock 5 → 4, reserved 0
        await factory.WithDb(db => db.ProductVariants.Where(v => v.Sku == sku).ExecuteUpdateAsync(s => s.SetProperty(v => v.Reserved, 2)));

        (await factory.SendErpWebhook(new { id = "evt-sku-1", type = "sku.updated", sku, stock = 1, priceFening = 4200, version = 1 }))
            .EnsureSuccessStatusCode();

        Assert.Equal((2, 4200L, 1L), await VariantState(sku)); // 2 reserved items stay promised
        Assert.Equal(InboundStatus.Processed, Assert.Single(await Logged("evt-sku-1")).Status);
    }

    [Fact]
    public async Task Duplicate_inbound_webhook_is_ignored()
    {
        var (_, sku) = await PaidOrder(18);
        var evt = new { id = "evt-dup", type = "sku.updated", sku, stock = 7, version = 1 };
        (await factory.SendErpWebhook(evt)).EnsureSuccessStatusCode();
        Assert.Equal(7, (await VariantState(sku)).Stock);

        // Undo the effect behind the shop's back, including the version, so only the event ID can stop a second run.
        await factory.WithDb(db => db.ProductVariants.Where(v => v.Sku == sku)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Stock, 3).SetProperty(v => v.ErpVersion, 0)));
        Assert.Equal(HttpStatusCode.OK, (await factory.SendErpWebhook(evt)).StatusCode);

        Assert.Equal(3, (await VariantState(sku)).Stock);
        Assert.Single(await Logged("evt-dup"));
    }

    [Fact]
    public async Task Older_sku_update_arriving_late_is_ignored()
    {
        var (_, sku) = await PaidOrder(19);
        (await factory.SendErpWebhook(new { id = "evt-v2", type = "sku.updated", sku, stock = 10, version = 2 })).EnsureSuccessStatusCode();
        (await factory.SendErpWebhook(new { id = "evt-v1", type = "sku.updated", sku, stock = 2, version = 1 })).EnsureSuccessStatusCode();

        Assert.Equal((10, 2L), ((await VariantState(sku)).Stock, (await VariantState(sku)).Version));
        var stale = Assert.Single(await Logged("evt-v1"));
        Assert.Equal(InboundStatus.Rejected, stale.Status);
        Assert.StartsWith("Stale", stale.Error);
    }

    [Fact]
    public async Task Unknown_sku_is_logged_as_rejected()
    {
        var response = await factory.SendErpWebhook(new { id = "evt-unknown-sku", type = "sku.updated", sku = "NO-SUCH-SKU", stock = 1, version = 1 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = Assert.Single(await Logged("evt-unknown-sku"));
        Assert.Equal((InboundStatus.Rejected, "Unknown SKU 'NO-SUCH-SKU'."), (row.Status, row.Error));
    }

    [Fact]
    public async Task Delivered_without_in_transit_still_ships_then_delivers()
    {
        var (orderId, _) = await PaidOrder(20);

        (await factory.SendErpWebhook(new { id = $"evt-delivered-{orderId}", type = "shipment.status", orderNumber = Order.FormatNumber(orderId), status = "Delivered" }))
            .EnsureSuccessStatusCode();

        var history = await factory.WithDb(db => db.OrderStatusChanges.Where(h => h.OrderId == orderId).OrderBy(h => h.Id).ToListAsync());
        Assert.Equal([OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Delivered], history.Select(h => h.To));
        Assert.Equal("courier-webhook", history[^1].ChangedBy);
    }
}
