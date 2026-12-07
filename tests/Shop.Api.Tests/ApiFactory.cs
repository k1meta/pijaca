using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Shop.Api.Data;
using Stripe;
using Testcontainers.MsSql;

namespace Shop.Api.Tests;

// One SQL Server container for the whole test run; the API migrates and seeds it on startup.
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string WebhookSecret = "whsec_test_secret";
    public const string AdminEmail = "admin@pijaca.test";
    public const string AdminPassword = "Admin-Test-1";

    readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest").Build();
    readonly FakeStripe _stripe = new();

    /// <summary>When true, every Stripe API call fails with a 500.</summary>
    public bool StripeFails { get => _stripe.Fail; set => _stripe.Fail = value; }

    /// <summary>Payment intents refunded through the fake Stripe API.</summary>
    public IReadOnlyCollection<string> StripeRefunds => _stripe.Refunds;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Shop", _sql.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Stripe:SecretKey", "sk_test_fake"); // the real client is replaced below; an empty key means demo mode
        builder.UseSetting("Stripe:WebhookSecret", WebhookSecret);
        builder.UseSetting("Frontend:BaseUrl", "http://shop.test");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.ConfigureTestServices(services => services.AddSingleton<IStripeClient>(
            new StripeClient("sk_test_fake", httpClient: new SystemNetHttpClient(new HttpClient(_stripe), maxNetworkRetries: 0))));
    }

    public async Task<T> WithDb<T>(Func<ShopDbContext, Task<T>> work)
    {
        using var scope = Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ShopDbContext>());
    }

    /// <summary>Signs a payload the way Stripe does: v1 = HMAC-SHA256(secret, "{timestamp}.{payload}").</summary>
    public static string StripeSignature(string payload, string secret = WebhookSecret)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexStringLower(mac)}";
    }

    public Task InitializeAsync() => _sql.StartAsync();

    Task IAsyncLifetime.DisposeAsync() => _sql.DisposeAsync().AsTask();

    // Answers "create checkout session" with a new session ID each time, and records refunds.
    class FakeStripe : HttpMessageHandler
    {
        int _sessions;
        public bool Fail { get; set; }
        public ConcurrentQueue<string> Refunds { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Fail)
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("""{"error":{"type":"api_error","message":"fake outage"}}"""),
                };

            if (request.RequestUri!.AbsolutePath == "/v1/refunds")
            {
                var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
                Refunds.Enqueue(form["payment_intent"]!);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"re_test","object":"refund","status":"succeeded"}"""),
                };
            }

            var id = $"cs_test_{Interlocked.Increment(ref _sessions)}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"id":"{{id}}","object":"checkout.session","url":"https://checkout.stripe.test/{{id}}"}"""),
            };
        }
    }
}

[CollectionDefinition(nameof(ApiCollection))]
public class ApiCollection : ICollectionFixture<ApiFactory>;
