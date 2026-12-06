using Microsoft.EntityFrameworkCore;
using Shop.Api.Catalog;
using Shop.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<ShopDbContext>(o => o
    .UseSqlServer(builder.Configuration.GetConnectionString("Shop"))
    .UseSeeding((db, _) => SeedData.Seed(db))
    .UseAsyncSeeding((db, _, ct) => SeedData.SeedAsync(db, ct)));

var app = builder.Build();

// ponytail: migrate on startup for local dev and tests only; production runs an EF migration bundle from CI (Phase 6).
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// ponytail: no UseHttpsRedirection; TLS terminates at the App Service front end / dev proxy.
app.MapHealthChecks("/health");
app.MapCatalog();

app.Run();
