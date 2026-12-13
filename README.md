# PaperTrade

Trading simulator for rehearsing multi-leg NSE option strategies, equity baskets, and broker statement imports without risking real capital.

## API (`api/PaperTrade.Api`)

ASP.NET Core (.NET 10) API running on port `9090` by default (`launchSettings.json`).

- Build: `cd api && dotnet build`
- Test: `cd api && dotnet test`
- Run: `cd api/PaperTrade.Api && dotnet run`
- Config: Copy `api/PaperTrade.Api/.env.sample` to `api/PaperTrade.Api/.env` and fill in your MongoDB Atlas connection string, `JWT_SECRET`, auth settings, and NSE endpoints. In production (`NODE_ENV=production` with `AZURE_KEY_VAULT_URL`), secrets are loaded from Azure Key Vault.

## Client (`client/`)

Vue 3 SPA running on port `8080`.

- Install: `cd client && npm install`
- Dev: `cd client && npm run dev`
- Build: `cd client && npm run build`
- Lint: `cd client && npm run lint`

## Master Data Functions (`masterdata/MasterData.Functions`)

.NET 10 isolated Azure Functions timer job that refreshes static NSE datasets (`indices`, `fo_stocks`, `currency`, `lotsizes`, `equities`) into Cosmos DB for MongoDB.

- Build: `cd masterdata/MasterData.Functions && dotnet build`
- Config: Copy `local.settings.sample.json` to `local.settings.json`

## Docker Compose

```bash
docker compose up
```

Exposes `client` on port `8080` and `api` on port `9090` (reading `api/PaperTrade.Api/.env`).

## Legacy Node Server

The retired Node/Express `server/` implementation and its deployment workflow are archived on the Git branch `archive/node-server`.

## Screenshot

![Screenshot](https://gitlab.com/anandav/PaperTrade/-/raw/master/Screenshot.png "Screenshot")
