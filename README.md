# Pijaca

E-commerce platform with ERP sync and an AI layer (.NET 10, Angular, Azure). Work in progress; see [PLAN.md](PLAN.md).

## Run locally

```
docker compose up --build        # SQL Server, Shop.Api on :5080, Erp.Mock on :5090
cd src/Shop.Web && npm ci && npx ng serve   # http://localhost:4200, proxies /api to :5080
```

The API applies EF Core migrations and seeds the demo catalog (40 products, 5 categories) on startup
when `Database:MigrateOnStartup` is true (compose and Development).

To run the API outside Docker: `docker compose up -d sql`, then `dotnet run --project src/Shop.Api` (also on :5080).

## Tests

```
dotnet test    # needs Docker: integration tests start their own SQL Server container (Testcontainers)
```

## Notes

- Money is stored as integer fening (`long`), prices include 17% PDV.
- Catalog search is accent-insensitive (`hlace` finds `Hlače`) through a column collation.
