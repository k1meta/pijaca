using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Shop.Api.Orders;

namespace Shop.Api.Sync;

// One flat shape for every event type; each type reads its own fields.
public record ErpEvent(
    string? Id, string? Type,
    string? Sku, int? Stock, long? PriceFening, long? Version, // sku.updated
    string? OrderNumber, string? Status);                      // shipment.status

/// <summary>
/// Webhooks from the ERP (stock and price per SKU) and the courier (shipment status), signed with
/// X-Signature: sha256=hex(HMAC-SHA256(Erp:WebhookSecret, body)).
/// </summary>
// ponytail: one endpoint and secret for ERP and courier because one mock plays both; a real courier gets its own.
public static class ErpWebhook
{
    const string Actor = "courier-webhook";

    public static void MapErpWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/erp", async (HttpRequest request, ShopDbContext db, IConfiguration config) =>
        {
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer);
            var body = buffer.ToArray();
            if (!SignatureValid(body, request.Headers["X-Signature"].ToString(), config["Erp:WebhookSecret"]))
                return Results.Unauthorized();

            ErpEvent? evt;
            try
            {
                evt = JsonSerializer.Deserialize<ErpEvent>(body, JsonSerializerOptions.Web);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }
            if (evt is not { Id.Length: > 0 and <= 255, Type.Length: > 0 and <= 50 }) return Results.BadRequest();

            var row = new InboundWebhook
            {
                EventId = evt.Id, Type = evt.Type, Payload = Encoding.UTF8.GetString(body),
                Status = InboundStatus.Processed, ReceivedAt = DateTime.UtcNow,
            };

            // Idempotency: the event ID goes in with the change it causes; a duplicate key means it was handled before.
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                db.InboundWebhooks.Add(row);
                if (!await SaveUnlessDuplicate(db)) return Results.Ok();

                row.Error = await Apply(db, evt);
                if (row.Error is null)
                {
                    await tx.CommitAsync();
                    return Results.Ok();
                }
            }

            // Rejected (unknown SKU, stale version, order not in the right status): the change was rolled back,
            // the event is logged for the admin. 200, because sending it again won't change the answer.
            db.ChangeTracker.Clear();
            row.Id = 0;
            row.Status = InboundStatus.Rejected;
            if (row.Error!.Length > 500) row.Error = row.Error[..500];
            db.InboundWebhooks.Add(row);
            await SaveUnlessDuplicate(db);
            return Results.Ok();
        });
    }

    public static bool SignatureValid(byte[] body, string? header, string? secret)
    {
        // No secret configured means no webhook can be trusted (an empty HMAC key is no secret).
        if (string.IsNullOrEmpty(secret) || header is null || !header.StartsWith("sha256=", StringComparison.Ordinal)) return false;
        byte[] given;
        try
        {
            given = Convert.FromHexString(header.AsSpan(7));
        }
        catch (FormatException)
        {
            return false;
        }
        return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body), given);
    }

    static async Task<bool> SaveUnlessDuplicate(ShopDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            return false;
        }
    }

    /// <summary>Applies the event. Returns null on success, or why it was rejected.</summary>
    static Task<string?> Apply(ShopDbContext db, ErpEvent e) => e.Type switch
    {
        "sku.updated" => ApplySku(db, e),
        "shipment.status" => ApplyShipment(db, e),
        _ => Task.FromResult<string?>($"Unknown event type '{e.Type}'."),
    };

    // The ERP sends the SKU's full state with a version that grows per SKU, so a late, older update is dropped.
    static async Task<string?> ApplySku(ShopDbContext db, ErpEvent e)
    {
        if (e is not { Sku: not null, Stock: >= 0, Version: > 0 } || e.PriceFening <= 0)
            return "sku.updated needs sku, stock >= 0, version > 0, and a positive price or none.";

        var stock = e.Stock.Value;
        // ponytail: stock never drops below what open checkouts reserved (CK_ProductVariants_Stock); those items are
        // already promised, so the shop keeps them and the next ERP update corrects the rest.
        var updated = await db.ProductVariants
            .Where(v => v.Sku == e.Sku && v.ErpVersion < e.Version)
            .ExecuteUpdateAsync(s => s
                .SetProperty(v => v.Stock, v => v.Reserved > stock ? v.Reserved : stock)
                .SetProperty(v => v.PriceOverrideFening, v => e.PriceFening ?? v.PriceOverrideFening) // no ERP price: keep the shop's
                .SetProperty(v => v.ErpVersion, e.Version.Value));
        if (updated == 1) return null;

        return await db.ProductVariants.AnyAsync(v => v.Sku == e.Sku)
            ? $"Stale: version {e.Version} is not newer than the one already applied."
            : $"Unknown SKU '{e.Sku}'.";
    }

    static async Task<string?> ApplyShipment(ShopDbContext db, ErpEvent e)
    {
        var orderId = e.OrderNumber is null ? null : Order.ParseNumber(e.OrderNumber);
        if (orderId is not { } id || e.Status is not ("InTransit" or "Delivered"))
            return "shipment.status needs orderNumber and status InTransit or Delivered.";

        if (e.Status == "InTransit")
            return await Transitions.Move(db, id, OrderStatus.Paid, OrderStatus.Shipped, Actor) ? null : $"Order {e.OrderNumber} is not Paid.";

        // The courier's webhooks aren't retried, so InTransit may never have arrived: delivered implies shipped.
        await Transitions.Move(db, id, OrderStatus.Paid, OrderStatus.Shipped, Actor, "Delivered before an InTransit update arrived.");
        return await Transitions.Move(db, id, OrderStatus.Shipped, OrderStatus.Delivered, Actor) ? null : $"Order {e.OrderNumber} is not Shipped.";
    }
}
