using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// Simulates the client's ERP (owns stock and prices, receives orders) and a courier (shipment status).
// Changes are pushed to the shop as webhooks signed with HMAC-SHA256 over the body; the shop signs its orders the same
// way with the same shared secret. The control page and its endpoints need Basic auth (Erp:ControlUser/ControlPassword).
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
// ponytail: SQLite in the temp folder; the mock's data may vanish on restart, the shop's is what matters.
builder.Services.AddDbContext<ErpDb>(o => o.UseSqlite(
    builder.Configuration.GetConnectionString("Erp") ?? $"Data Source={Path.Combine(Path.GetTempPath(), "pijaca-erp.db")}"));
builder.Services.AddHttpClient("shop", c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Shop:BaseUrl"] ?? "http://localhost:5080");
    c.Timeout = TimeSpan.FromSeconds(10);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<ErpDb>().Database.EnsureCreated();

// Everything except /health and the shop's signed POST /orders is the control page and its API: Basic auth,
// and writes must come from the page's fetch (a custom header a cross-site form can't send), against CSRF.
// Fails closed: with no control password or shared secret configured, nothing gets in.
app.Use(async (context, next) =>
{
    var request = context.Request;
    var config = app.Configuration;
    if (request.Path.StartsWithSegments("/health"))
    {
        await next();
        return;
    }

    if (HttpMethods.IsPost(request.Method) && request.Path == "/orders")
    {
        request.EnableBuffering();
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer);
        request.Body.Position = 0;
        if (Hmac.Valid(buffer.ToArray(), request.Headers["X-Signature"], config["Shop:WebhookSecret"]))
            await next();
        else
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    // ponytail: no lockout or rate limit on wrong passwords; use a long random ControlPassword outside local dev.
    if (!Control.Authorized(request.Headers.Authorization, config["Erp:ControlUser"] ?? "erp", config["Erp:ControlPassword"]))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"ERP mock\", charset=\"UTF-8\"";
        return;
    }
    if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && request.Headers["X-Requested-With"] != "fetch")
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.UseDefaultFiles(); // wwwroot/index.html: the control page for demos
app.UseStaticFiles();
app.MapHealthChecks("/health");

// Orders from the shop. Erp:FailureRate makes some calls fail: half of them with a 500 before saving,
// half by saving and then answering too late for the client. The second kind is why the ERP dedupes on order number.
app.MapPost("/orders", async (OrderIn body, ErpDb db, IConfiguration config, ILogger<ErpDb> log, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(body.OrderNumber) || body.Lines is not { Count: > 0 })
        return Results.BadRequest("orderNumber and lines are required.");

    var failureRate = config.GetValue<double>("Erp:FailureRate");
    var roll = Random.Shared.NextDouble();
    if (roll < failureRate / 2)
    {
        log.LogWarning("Simulated outage for order {OrderNumber}", body.OrderNumber);
        return Results.Problem("Simulated ERP outage.", statusCode: StatusCodes.Status500InternalServerError);
    }

    // A repeat delivery only counts the attempt; the order is stored once.
    var repeated = await db.Orders.Where(o => o.OrderNumber == body.OrderNumber)
        .ExecuteUpdateAsync(s => s.SetProperty(o => o.Deliveries, o => o.Deliveries + 1), ct);
    if (repeated == 0)
    {
        db.Orders.Add(new ErpOrder
        {
            OrderNumber = body.OrderNumber, Email = body.Email, TotalFening = body.TotalFening,
            LinesJson = JsonSerializer.Serialize(body.Lines, JsonSerializerOptions.Web), ReceivedAt = DateTime.UtcNow, Deliveries = 1,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            // The sold items leave the ERP's stock too (the shop already took them off its own).
            foreach (var line in body.Lines)
                await db.Skus.Where(s => s.Code == line.Sku).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Stock, x => x.Stock > line.Quantity ? x.Stock - line.Quantity : 0), ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery of the same order saved it first (primary key).
        }
    }

    if (roll < failureRate)
    {
        log.LogWarning("Simulated slow answer for order {OrderNumber} (already saved)", body.OrderNumber);
        await Task.Delay(TimeSpan.FromSeconds(config.GetValue("Erp:SlowSeconds", 30)), ct); // the client gives up first
    }
    return Results.Ok();
});

app.MapGet("/orders", (ErpDb db) => db.Orders.OrderByDescending(o => o.ReceivedAt).Take(100).ToListAsync());

app.MapGet("/skus", (ErpDb db) => db.Skus.OrderBy(s => s.Code).ToListAsync());

// The ERP user changes stock and/or price; the shop hears about it through a webhook carrying the SKU's full state.
app.MapPut("/skus/{code}", async (string code, SkuChange body, ErpDb db, IHttpClientFactory http, IConfiguration config, ILogger<ErpDb> log) =>
{
    if (body.Stock is null && body.PriceFening is null) return Results.BadRequest("Give stock, priceFening or both.");
    if (body.Stock < 0 || body.PriceFening <= 0) return Results.BadRequest("Stock can't be negative; price must be positive.");

    var sku = await db.Skus.FindAsync(code);
    if (sku is null)
    {
        if (body.Stock is null) return Results.BadRequest("A SKU new to the ERP needs a stock level.");
        db.Skus.Add(sku = new ErpSku { Code = code });
    }
    sku.Stock = body.Stock ?? sku.Stock;
    sku.PriceFening = body.PriceFening ?? sku.PriceFening;
    // The shop ignores an update older than the last one it applied. Clock-based, so the version keeps growing
    // when this mock's temp database is wiped (restart, redeploy) and a counter would start again at 1.
    sku.Version = Math.Max(sku.Version + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    await db.SaveChangesAsync();

    var delivered = await Webhook.Send(http, config, log, new
    {
        id = Guid.NewGuid().ToString(), type = "sku.updated", sku = code, stock = sku.Stock, priceFening = sku.PriceFening, version = sku.Version,
    });
    return Results.Ok(new { sku, webhookDelivered = delivered });
});

// The courier moves a shipment along: received → InTransit → Delivered.
app.MapPost("/shipments/{orderNumber}/advance", async (string orderNumber, ErpDb db, IHttpClientFactory http, IConfiguration config, ILogger<ErpDb> log) =>
{
    var order = await db.Orders.FindAsync(orderNumber);
    if (order is null) return Results.NotFound();
    var next = order.ShipmentStatus switch
    {
        null => "InTransit",
        "InTransit" => "Delivered",
        _ => null,
    };
    if (next is null) return Results.Conflict("Already delivered.");
    order.ShipmentStatus = next;
    await db.SaveChangesAsync();

    var delivered = await Webhook.Send(http, config, log, new
    {
        id = Guid.NewGuid().ToString(), type = "shipment.status", orderNumber, status = next,
    });
    return Results.Ok(new { order, webhookDelivered = delivered });
});

app.Run();

static class Webhook
{
    /// <summary>Posts the event to the shop, signed: X-Signature: sha256=hex(HMAC-SHA256(secret, body)).</summary>
    // ponytail: fire once; a real ERP queues and retries undelivered webhooks.
    public static async Task<bool> Send(IHttpClientFactory http, IConfiguration config, ILogger log, object evt)
    {
        var json = JsonSerializer.Serialize(evt, JsonSerializerOptions.Web);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/erp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Signature", Hmac.Sign(Encoding.UTF8.GetBytes(json), config["Shop:WebhookSecret"] ?? ""));
        try
        {
            using var response = await http.CreateClient("shop").SendAsync(request);
            if (!response.IsSuccessStatusCode) log.LogWarning("Shop answered {Status} to webhook {Body}", (int)response.StatusCode, json);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Webhook {Body} not delivered", json);
            return false;
        }
    }
}

/// <summary>X-Signature: sha256=hex(HMAC-SHA256(secret, body)), the same scheme in both directions.</summary>
static class Hmac
{
    public static string Sign(byte[] body, string secret) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    public static bool Valid(byte[] body, string? header, string? secret)
    {
        // An empty key is no secret: without one configured, nothing is trusted.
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
}

static class Control
{
    /// <summary>Checks an "Authorization: Basic ..." header in constant time. No password configured: always false.</summary>
    public static bool Authorized(string? header, string user, string? password)
    {
        if (string.IsNullOrEmpty(password) || header is null || !header.StartsWith("Basic ", StringComparison.Ordinal)) return false;
        string given;
        try
        {
            given = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..]));
        }
        catch (FormatException)
        {
            return false;
        }
        // Hashing first makes both sides the same length, so the comparison time says nothing about the password.
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes($"{user}:{password}")));
    }
}

record OrderIn(string OrderNumber, string Email, long TotalFening, List<OrderLineIn> Lines);
record OrderLineIn(string Sku, int Quantity, long UnitPriceFening);
record SkuChange(int? Stock, long? PriceFening);

class ErpOrder
{
    public required string OrderNumber { get; set; }
    public required string Email { get; set; }
    public long TotalFening { get; set; }
    public required string LinesJson { get; set; }
    public DateTime ReceivedAt { get; set; }

    // How many times the shop sent this order; above 1 means a retry was deduplicated here.
    public int Deliveries { get; set; }

    public string? ShipmentStatus { get; set; }
}

class ErpSku
{
    public required string Code { get; set; }
    public int Stock { get; set; }
    // Null: the shop's base price for the product applies.
    public long? PriceFening { get; set; }
    public long Version { get; set; }
}

class ErpDb(DbContextOptions<ErpDb> options) : DbContext(options)
{
    public DbSet<ErpOrder> Orders => Set<ErpOrder>();
    public DbSet<ErpSku> Skus => Set<ErpSku>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ErpOrder>().HasKey(o => o.OrderNumber);
        b.Entity<ErpSku>().HasKey(s => s.Code);
    }
}

// For WebApplicationFactory in tests/Erp.Mock.Tests.
public partial class Program;
