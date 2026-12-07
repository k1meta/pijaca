using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Polly.CircuitBreaker;
using Shop.Api.Data;
using Shop.Api.Orders;

namespace Shop.Api.Sync;

/// <summary>
/// Delivers outbox messages to the ERP. The HTTP client retries quickly (standard resilience handler);
/// on top of that a failed message is tried again later with a growing delay, and after Erp:MaxAttempts
/// rounds it is marked Failed for an admin to retry. The ERP dedupes on order number, so a retry after
/// a lost answer can't create the order twice. Requests are signed like the ERP's webhooks (Erp:WebhookSecret),
/// so the ERP accepts orders only from the shop.
/// </summary>
// ponytail: assumes one API instance. Several instances would need to claim rows (UPDLOCK, READPAST) before sending.
public class ErpOutbox(IServiceScopeFactory scopes, IConfiguration config, ILogger<ErpOutbox> log) : BackgroundService
{
    public const string ClientName = "erp";
    public const string OrderPaid = "order.paid";

    /// <summary>Queues a paid order for the ERP. Call inside the transaction that marks it Paid.</summary>
    // ponytail: only payments are reported; refunds and returns after payment don't reach the ERP yet.
    public static async Task Enqueue(ShopDbContext db, int orderId)
    {
        var order = await db.Orders.Where(o => o.Id == orderId)
            .Select(o => new
            {
                o.Email, o.TotalFening,
                Lines = o.Lines.OrderBy(l => l.Id).Select(l => new { l.Sku, l.Quantity, l.UnitPriceFening }).ToList(),
            })
            .SingleAsync();
        var number = Order.FormatNumber(orderId);
        var now = DateTime.UtcNow;
        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = OrderPaid, Key = number, CreatedAt = now, NextAttemptAt = now,
            Payload = JsonSerializer.Serialize(new { orderNumber = number, order.Email, order.TotalFening, order.Lines }, JsonSerializerOptions.Web),
        });
        await db.SaveChangesAsync();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var maxAttempts = config.GetValue("Erp:MaxAttempts", 5);
        var secret = config["Erp:WebhookSecret"] ?? "";
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("Erp:PollSeconds", 5)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var services = scope.ServiceProvider;
                await Run(services.GetRequiredService<ShopDbContext>(),
                    services.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName), secret, maxAttempts, DateTime.UtcNow, log, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Delivering outbox messages failed");
            }
        }
    }

    /// <summary>Sends the messages due at <paramref name="now"/>, oldest first. Returns how many were delivered.</summary>
    public static async Task<int> Run(
        ShopDbContext db, HttpClient erp, string secret, int maxAttempts, DateTime now, ILogger log, CancellationToken ct = default)
    {
        var due = await db.OutboxMessages
            .Where(m => m.Status == OutboxStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.Id).Take(20)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var message in due)
        {
            try
            {
                // order.paid is the only type so far.
                var body = Encoding.UTF8.GetBytes(message.Payload);
                using var request = new HttpRequestMessage(HttpMethod.Post, "/orders")
                {
                    Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } },
                };
                request.Headers.Add("X-Signature", "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)));
                using var response = await erp.SendAsync(request, ct);
                response.EnsureSuccessStatusCode();
                message.Status = OutboxStatus.Sent;
                message.SentAt = now;
                sent++;
            }
            catch (BrokenCircuitException)
            {
                break; // the ERP is known to be down; this round doesn't count against the messages
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                if (message.Attempts >= maxAttempts)
                    message.Status = OutboxStatus.Failed;
                else
                    message.NextAttemptAt = now + TimeSpan.FromSeconds(10 * Math.Pow(2, message.Attempts)); // 20 s, 40 s, 80 s, ...
                log.LogWarning(ex, "Outbox message {Id} ({Key}) failed, attempt {Attempts}", message.Id, message.Key, message.Attempts);
            }
            await db.SaveChangesAsync(ct);
        }
        return sent;
    }
}
