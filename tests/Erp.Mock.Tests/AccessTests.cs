using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Erp.Mock.Tests;

// Who may do what: the control page needs Basic auth (and a fetch header for writes), the shop's orders need a signature.
public class AccessTests : IDisposable
{
    const string Secret = "shared_test_secret";
    const string Password = "control-test-password";
    readonly string _db = Path.Combine(Path.GetTempPath(), $"erp-test-{Guid.NewGuid():N}.db");

    WebApplicationFactory<Program> Erp(string? password = Password) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.UseSetting("ConnectionStrings:Erp", $"Data Source={_db};Pooling=false");
        b.UseSetting("Shop:WebhookSecret", Secret);
        b.UseSetting("Shop:BaseUrl", "http://127.0.0.1:9"); // nothing listens: webhooks to the shop fail fast
        b.UseSetting("Erp:ControlPassword", password ?? "");
    });

    static AuthenticationHeaderValue Basic(string user, string password) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));

    static HttpRequestMessage Order(string? secret)
    {
        var json = """{"orderNumber":"PJ-000001","email":"a@example.com","totalFening":100,"lines":[{"sku":"X","quantity":1,"unitPriceFening":100}]}""";
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (secret is not null)
            request.Headers.Add("X-Signature",
                "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(json))));
        return request;
    }

    static HttpRequestMessage SkuChange(AuthenticationHeaderValue? auth, bool fetchHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/skus/X") { Content = new StringContent("""{"stock":3}""", Encoding.UTF8, "application/json") };
        request.Headers.Authorization = auth;
        if (fetchHeader) request.Headers.Add("X-Requested-With", "fetch");
        return request;
    }

    [Fact]
    public async Task Control_page_and_api_need_the_control_password()
    {
        using var erp = Erp();
        var client = erp.CreateClient();

        var page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Unauthorized, page.StatusCode);
        Assert.Equal("Basic", page.Headers.WwwAuthenticate.Single().Scheme);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/orders")).StatusCode); // customer emails
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(SkuChange(Basic("erp", "wrong"), true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);

        client.DefaultRequestHeaders.Authorization = Basic("erp", Password);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/orders")).StatusCode);
    }

    [Fact]
    public async Task Writes_need_the_fetch_header_against_csrf()
    {
        using var erp = Erp();
        var client = erp.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(SkuChange(Basic("erp", Password), fetchHeader: false))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(SkuChange(Basic("erp", Password), fetchHeader: true))).StatusCode);
    }

    [Fact]
    public async Task Without_a_configured_password_nobody_gets_in()
    {
        using var erp = Erp(password: null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await erp.CreateClient().SendAsync(SkuChange(Basic("erp", ""), true))).StatusCode);
    }

    [Fact]
    public async Task Orders_need_the_shop_signature()
    {
        using var erp = Erp();
        var client = erp.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Order(secret: null))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Order("wrong-secret"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Order(Secret))).StatusCode);
    }

    public void Dispose() => File.Delete(_db);
}
