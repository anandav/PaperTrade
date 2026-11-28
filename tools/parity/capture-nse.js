const path = require("path");
const { OUT_DIR, SERVER_DIR, loadEnv, writeJson } = require("./lib/env");

const NSE_DIR = path.join(OUT_DIR, "nse");

function slug(url) {
  return url.replace(/^https?:\/\/[^/]+\//, "").replace(/[^A-Za-z0-9]+/g, "_").slice(0, 120);
}

function sampleStrategies(env) {
  const nifty = env.PARITY_VAR_niftyExpiry;
  const niftyStrike = Number(env.PARITY_VAR_niftyStrike || 0);
  const eqExpiry = env.PARITY_VAR_equityExpiry;
  const eqStrike = Number(env.PARITY_VAR_equityStrike || 0);
  const cur = env.PARITY_VAR_currencyExpiry;
  const leg = (extra) => ({ buyorsell: "Buy", quantity: 1, price: 0, lasttradedprice: 0, isexit: false, ...extra });
  const list = [
    { name: "equity-quote", action: "updateall", strategy: { symbol: "INFY", symboltype: "Equity", trades: [leg({ symbol: "INFY", tradetype: "Equity" })] } },
    { name: "equity-basket", action: "updateltp", strategy: { symboltype: "Equity", ismultiplesymbol: true, trades: [leg({ symbol: "INFY", tradetype: "Equity" }), leg({ symbol: "TCS", tradetype: "Equity" }), leg({ symbol: "NOTAREALSYM", tradetype: "Equity" })] } },
  ];
  if (nifty) {
    list.push({ name: "indices-futures", action: "updateltp", strategy: { symbol: "NIFTY", symboltype: "Indices", expiry: nifty, trades: [leg({ symbol: "NIFTY", tradetype: "Future" })] } });
  }
  if (nifty && niftyStrike) {
    list.push({ name: "indices-options", action: "updateexit", strategy: { symbol: "NIFTY", symboltype: "Indices", expiry: nifty, trades: [leg({ tradetype: "Call", selectedstrike: niftyStrike }), leg({ tradetype: "Put", selectedstrike: niftyStrike, isexit: true })] } });
    list.push({ name: "indices-expiries", action: "getexpiries", strategy: { symbol: "NIFTY", symboltype: "Indices", expiry: nifty, trades: [leg({ tradetype: "Call", selectedstrike: niftyStrike })] } });
  }
  if (eqExpiry && eqStrike) {
    list.push({ name: "equity-options", action: "updateltp", strategy: { symbol: "INFY", symboltype: "Equity", expiry: eqExpiry, trades: [leg({ tradetype: "Call", selectedstrike: eqStrike }), leg({ tradetype: "Future" })] } });
  }
  if (cur) {
    list.push({ name: "currency-futures", action: "updateltp", strategy: { symbol: "USDINR", symboltype: "Currency", expiry: cur, trades: [leg({ symbol: "USDINR", tradetype: "Future" })] } });
  }
  return list;
}

async function main() {
  const env = loadEnv();
  if (!env.LOG_LEVEL) {
    process.env.LOG_LEVEL = "warn";
  }
  const ConfigLoader = require(path.join(SERVER_DIR, "src", "configLoader.js"));
  const loader = new ConfigLoader();
  loader.loadFromEnv();
  global.appConfig = { ...loader.config, cacheDuration: 600, logLevel: process.env.LOG_LEVEL };

  const nse = require(path.join(SERVER_DIR, "src", "dataprovidercontroller", "nse.js"));
  const masterData = require(path.join(SERVER_DIR, "src", "common", "masterData.js"));
  await masterData.start();

  const originalGetData = nse.getData.bind(nse);
  let calls = [];
  nse.getData = async function (url, options) {
    const data = await originalGetData(url, options);
    calls.push({ url, options: options || null, data });
    return data;
  };

  const index = [];
  for (const sample of sampleStrategies(env)) {
    calls = [];
    const input = JSON.parse(JSON.stringify(sample.strategy));
    let output = null;
    let error = null;
    try {
      output = await nse.Get({ exchange: "NSE" }, JSON.parse(JSON.stringify(sample.strategy)), sample.action);
    } catch (e) {
      error = e.message;
    }
    const payloads = calls.map((c) => {
      const file = `${sample.name}__${slug(c.url)}.json`;
      writeJson(path.join(NSE_DIR, "raw", file), c.data);
      return { url: c.url, options: c.options, file, empty: c.data == null };
    });
    writeJson(path.join(NSE_DIR, "cases", `${sample.name}.json`), { name: sample.name, action: sample.action, input, output, error, payloads });
    index.push({ name: sample.name, action: sample.action, payloads: payloads.length, error });
    console.log(`${sample.name.padEnd(18)} payloads=${payloads.length}${error ? ` error=${error}` : ""}`);
  }

  calls = [];
  const quote = await nse.GetEquitiyDetail("INFY");
  writeJson(path.join(NSE_DIR, "cases", "equity-detail-normalized.json"), { symbol: "INFY", raw: calls[0] ? calls[0].data : null, normalized: quote });

  writeJson(path.join(NSE_DIR, "index.json"), { capturedon: new Date().toISOString(), cases: index });
  console.log(`NSE captures written to ${NSE_DIR}`);
  process.exit(0);
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
