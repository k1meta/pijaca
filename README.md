# Pijaca

E-commerce platform with ERP sync and an AI layer (.NET 10, Angular, Azure). Work in progress; see [PLAN.md](PLAN.md).

## Run locally

```
docker compose up --build        # SQL Server, Shop.Api on :5080, Erp.Mock on :5090
cd src/Shop.Web && npm ci && npx ng serve
```
