var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// ponytail: no UseHttpsRedirection; TLS terminates at the App Service front end / dev proxy.
app.MapHealthChecks("/health");

app.Run();
