# API parity tools

Scripts used during the Node to .NET API migration. They send the same requests to both servers and diff the JSON, export sample MongoDB documents for serialization tests, and capture raw NSE payloads for offline provider tests.

No npm packages are added. Scripts use Node 18+ built-ins (`fetch`, `FormData`, `crypto`) and borrow `mongodb` from `server/node_modules`.

## Setup

```bash
cd papertrade
cp tools/parity/local.env.sample tools/parity/local.env
```

`local.env` is gitignored. Values in `server/.env` (`JWT_SECRET`, `DBCONNECTIONSTRING`, `MASTERDATA_*`, `NSE_*`) are read automatically; `local.env` overrides them.

| Variable | Purpose |
|----------|---------|
| `PARITY_NODE_URL` | Node API, default `http://localhost:9090` |
| `PARITY_NET_URL` | .NET API, default `http://localhost:9091` |
| `PARITY_USER_ID` | `_id` of a dedicated test user. CRUD cases create and soft delete data for this user |
| `PARITY_IMPORT_DIR` | Folder with import sample files |
| `PARITY_VAR_niftyExpiry` | NIFTY expiry `YYYY-MM-DD` for live cases |
| `PARITY_VAR_niftyStrike` | A listed NIFTY strike for that expiry |
| `PARITY_VAR_equityExpiry`, `PARITY_VAR_equityStrike` | INFY option expiry and strike |
| `PARITY_VAR_currencyExpiry` | USDINR futures expiry `YYYY-MM-DD` |

Any `PARITY_VAR_<name>` becomes `{{name}}` in `cases.json` (`{{num:name}}` sends it as a number).

## Parity runs

```bash
node tools/parity/parity.js record                     # Node only, saves out/baseline
node tools/parity/parity.js compare                    # Node then .NET, diffs live
node tools/parity/parity.js check                      # .NET vs saved baseline
node tools/parity/parity.js compare --groups static,auth
node tools/parity/parity.js compare --groups data,live # market hours
node tools/parity/parity.js compare --groups import,ai
node tools/parity/parity.js compare --only portfolio.create,portfolio.find.byid
```

Groups: `static`, `auth`, `crud`, `data`, `import` run by default. `live` (NSE) and `ai` (Document Intelligence and Azure AI extraction) only run when listed. A case runs only if all of its groups are selected.

How diffs are normalized:
- `createdon`, `modifiedon`, `fetchedon` and per-case `ignoreKeys` are masked.
- Captured ids (`{{pid}}`, `{{sid}}`, ...) and the test user id become placeholders, other ObjectIds become `<oid>`.
- JWTs become `<jwt:claims:lifetime>` so claim sets and expiry are still compared.
- Redirect `Location` headers are compared with random OAuth query values masked.
- Arrays are compared in order, so sort order is part of parity.

Each target runs the full CRUD sequence against its own data; every created portfolio, strategy and plan is soft deleted at the end, so list responses match between runs. Cases marked `knownDiff` (for example `auth.refreshasbearer`, decision D1) report as `expected-diff`.

Reports are written to `out/reports/`. Exit code is non-zero when any case differs or errors.

## Fixtures

```bash
node tools/parity/export-fixtures.js
```

Writes to `out/fixtures/`:
- `<collection>.ejson.json`: canonical Extended JSON samples for `users` (anonymized), `portfolios`, `strategies`, `splitplans`, scoped to `PARITY_USER_ID` when set, plus edge documents (Mixed `buyorsell`/`tradetype`, missing defaults, inactive).
- `schema-survey.json`: every field path with BSON type counts across all documents (no values).
- `indexes.json`: index definitions.
- `datasets.ejson.json`: master data datasets, first 20 rows each.

## NSE captures

```bash
node tools/parity/capture-nse.js
```

Runs the Node NSE provider in-process for sample strategies (equity, basket, and indices, equity options and currency when the `PARITY_VAR_*` values are set). Writes raw NSE payloads to `out/nse/raw/` and input, output and payload mapping to `out/nse/cases/`. Phase 5 tests replay these without network.

## Mongoose oracle

```bash
TZ=UTC node tools/parity/hydrate-oracle.js <fixtures-dir> <output-dir>
```

Loads the real Mongoose models from `server/src/models` without a database. For each `<collection>.ejson.json` it writes `<collection>.oracle.json` with the raw JSON (aggregate routes) and the hydrated JSON (`find` and `save` routes). For `writes.json` it records `new Model(input)` or `$set` cast results and validation errors. It also writes `saves.oracle.json` (the `updateOne` call and resulting document of `doc.save()` on a stubbed collection, from `saves.json`), `jsvalues.oracle.json` (JS conversions and symbol helpers, from `jsvalues.json`), `jwt.oracle.json` (tokens minted and verified by `jsonwebtoken`, from `jwt.json`), `data.oracle.json` (`masterData.getLotSize`, `nse.buildSymbols`, `nse.getTradeTypes`, and `/data` router responses and errors, from `data.json`), `nse.oracle.json` (NSE cookie merging, quote normalization, `getEquityQuotes`, and `nse.Get` live payload bindings, from `nse.json`), and `authroutes.oracle.json` (B2C and CIAM login, logout, reset password, callback user creation/re-linking, Graph sync, and token refresh, from `authroutes.json`), and `import.oracle.json` (import capabilities, document reading, splitplan/papertrade builders, and `/import` router guard and multer limits, from `import.json`). Pass `--only <section>` to regenerate one oracle file without touching timestamps in others. The .NET tests in `api/PaperTrade.Api.Tests` compare against these files; set `PARITY_FIXTURES_DIR` to include exported real fixtures.

## Import samples

```bash
node tools/parity/make-import-samples.js
```

Writes synthetic `holdings.csv`, `positions.csv`, `unsupported.bin` and an oversized `toolarge.csv` to `PARITY_IMPORT_DIR`. Add `holdings.xlsx`, `holdings.pdf`, `positions.pdf` and a password-protected `protected.pdf` by hand.

## Dev token

```bash
node tools/parity/mint-token.js <userId> [access|refresh|expired|invalid]
```

`out/` contains real data and tokens. It is gitignored; do not share it.
