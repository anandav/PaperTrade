const fs = require("fs");
const path = require("path");
const { SERVER_DIR, requireFromServer } = require("./lib/env");

const MODELS = {
  users: "user.js",
  portfolios: "portfolio.js",
  strategies: "strategy.js",
  splitplans: "splitplan.js",
};

const EXTRA_MODELS = {
  trades: "trade.js",
};

function usage() {
  console.error("Usage: node tools/parity/hydrate-oracle.js <fixtures-dir> <output-dir> [--only read,writes,saves,jsvalues,jwt,data,nse]");
  console.error("Reads <collection>.ejson.json (stored documents) and *.json inputs, writes *.oracle.json with Node output.");
  process.exit(2);
}

function loadModel(collection) {
  return require(path.join(SERVER_DIR, "src", "models", MODELS[collection] || EXTRA_MODELS[collection]));
}

function readOracle(EJSON, inDir, outDir) {
  for (const collection of Object.keys(MODELS)) {
    const source = path.join(inDir, `${collection}.ejson.json`);
    if (!fs.existsSync(source)) {
      continue;
    }
    const Model = loadModel(collection);
    const text = fs.readFileSync(source, "utf8");
    const output = EJSON.parse(text, { relaxed: true }).map((raw) => ({
      _id: String(raw._id),
      raw: JSON.parse(JSON.stringify(raw)),
      hydrated: JSON.parse(JSON.stringify(Model.hydrate(raw))),
    }));
    const target = path.join(outDir, `${collection}.oracle.json`);
    fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
    console.log(`${collection}: ${output.length} docs -> ${target}`);
  }
}

function writeOracle(EJSON, inDir, outDir) {
  const source = path.join(inDir, "writes.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const cases = JSON.parse(fs.readFileSync(source, "utf8"));
  const output = cases.map((c) => {
    const Model = loadModel(c.collection);
    try {
      if (c.mode === "lenient") {
        return { name: c.name, error: null, result: JSON.parse(JSON.stringify(new Model(c.input))) };
      }
      if (c.mode === "insert") {
        const doc = new Model(c.input);
        const error = doc.validateSync();
        return { name: c.name, error: error ? error.message : null, result: error ? null : JSON.parse(JSON.stringify(doc)) };
      }
      const query = Model.updateOne({}, { $set: c.input });
      const cast = query._castUpdate(query.getUpdate());
      return { name: c.name, error: null, result: JSON.parse(JSON.stringify(cast.$set || {})) };
    } catch (error) {
      return { name: c.name, error: error.message, result: null };
    }
  });
  const target = path.join(outDir, "writes.oracle.json");
  fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
  console.log(`writes: ${output.length} cases -> ${target}`);
}

async function saveOracle(EJSON, inDir, outDir) {
  const source = path.join(inDir, "saves.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const Trade = loadModel("trades");
  const cases = EJSON.parse(fs.readFileSync(source, "utf8"), { relaxed: true });
  const output = [];
  for (const c of cases) {
    const Model = loadModel(c.collection);
    const calls = [];
    Model.collection.updateOne = async (where, update) => {
      calls.push({ where: JSON.parse(JSON.stringify(where)), update: JSON.parse(JSON.stringify(update)) });
      return { acknowledged: true, matchedCount: 1, modifiedCount: 1 };
    };
    try {
      const doc = Model.hydrate(c.stored);
      for (const op of c.ops) {
        if (op.push) {
          doc[op.push].push(new Trade(op.trade));
        } else if (op.unset) {
          doc[op.unset] = undefined;
        } else {
          doc[op.set] = op.value;
        }
      }
      await doc.save();
      output.push({ name: c.name, error: null, call: calls[0] || null, result: JSON.parse(JSON.stringify(doc)) });
    } catch (error) {
      output.push({ name: c.name, error: error.message, call: null, result: null });
    }
  }
  const target = path.join(outDir, "saves.oracle.json");
  fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
  console.log(`saves: ${output.length} cases -> ${target}`);
}

function jsValueOracle(inDir, outDir) {
  const source = path.join(inDir, "jsvalues.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const { normalizeSymbol, positiveOrZero } = require(path.join(SERVER_DIR, "src", "common", "symbols.js"));
  const fns = {
    number: (v) => String(Number(v)),
    string: (v) => String(v),
    truthy: (v) => String(!!v),
    trim: (v) => v.trim(),
    normalizeSymbol: (v) => normalizeSymbol(v),
    positiveOrZero: (v) => String(positiveOrZero(v)),
  };
  const cases = JSON.parse(fs.readFileSync(source, "utf8"));
  const output = cases.map((c) => ({ fn: c.fn, result: fns[c.fn]("input" in c ? c.input : undefined) }));
  const target = path.join(outDir, "jsvalues.oracle.json");
  fs.writeFileSync(target, JSON.stringify(output, null, 1) + "\n");
  console.log(`jsvalues: ${output.length} cases -> ${target}`);
}

function jwtOracle(inDir, outDir) {
  const source = path.join(inDir, "jwt.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const jwt = requireFromServer("jsonwebtoken");
  const { secret, cases } = JSON.parse(fs.readFileSync(source, "utf8"));
  const output = cases.map((c) => {
    let token = c.token;
    if (!token) {
      token = jwt.sign(c.payload, c.secret || secret, c.options);
      if (c.tamper) {
        const parts = token.split(".");
        const claims = JSON.parse(Buffer.from(parts[1], "base64url").toString("utf8"));
        claims._id = "64b000000000000000000002";
        token = [parts[0], Buffer.from(JSON.stringify(claims)).toString("base64url"), parts[2]].join(".");
      }
    }
    let valid = true;
    let decoded = null;
    try {
      decoded = jwt.verify(token, secret);
      if (decoded.exp * 1000 < Date.now()) {
        valid = false;
      }
    } catch {
      valid = false;
    }
    return { name: c.name, token, valid, decoded };
  });
  const target = path.join(outDir, "jwt.oracle.json");
  fs.writeFileSync(target, JSON.stringify(output, null, 1) + "\n");
  console.log(`jwt: ${output.length} cases -> ${target}`);
}

async function dataOracle(inDir, outDir) {
  const source = path.join(inDir, "data.json");
  if (!fs.existsSync(source)) {
    return;
  }
  requireFromServer("express-async-errors");
  const spec = JSON.parse(fs.readFileSync(source, "utf8"));
  const prevConfig = global.appConfig;
  global.appConfig = { basketMaxSymbols: spec.basketMaxSymbols };
  const seed = require(path.join(SERVER_DIR, "src", "data", "masterdata.seed.json"));
  const masterData = require(path.join(SERVER_DIR, "src", "common", "masterData.js"));
  const nse = require(path.join(SERVER_DIR, "src", "dataprovidercontroller", "nse.js"));
  const router = require(path.join(SERVER_DIR, "src", "dataprovidercontroller", "index.js"));

  function invokeRouter(body) {
    const cloned = JSON.parse(JSON.stringify(body));
    return new Promise((resolve) => {
      router(
        { method: "POST", url: "/", body: cloned },
        {
          json(val) {
            resolve({ error: null, result: JSON.parse(JSON.stringify(val)) });
          },
        },
        (err) => {
          resolve({ error: err ? err.message : "unhandled", result: null });
        }
      );
    });
  }

  try {
    const lotSizeCases = spec.lotSizeCases.map((c) => ({
      name: c.name,
      result: masterData.getLotSize("symbol" in c ? c.symbol : undefined, "expiry" in c ? c.expiry : undefined),
    }));

    const tradeTypeCases = spec.tradeTypeCases.map((c) => ({
      name: c.name,
      result: JSON.parse(JSON.stringify(nse.getTradeTypes(c.strategy))),
    }));

    const routerCases = [];
    for (const c of spec.routerCases) {
      const res = await invokeRouter(c.body);
      routerCases.push({ name: c.name, ...res });
    }

    let customSeedSymbols;
    const origDatasets = seed.datasets;
    try {
      seed.datasets = spec.customSeed.datasets;
      customSeedSymbols = JSON.parse(JSON.stringify(nse.buildSymbols()));
    } finally {
      seed.datasets = origDatasets;
    }

    const output = { lotSizeCases, customSeedSymbols, tradeTypeCases, routerCases };
    const target = path.join(outDir, "data.oracle.json");
    fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
    console.log(`data: ${routerCases.length} router + ${lotSizeCases.length} lotsize + ${tradeTypeCases.length} tradetype cases -> ${target}`);
  } finally {
    global.appConfig = prevConfig;
  }
}

async function nseOracle(inDir, outDir) {
  const source = path.join(inDir, "nse.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const spec = JSON.parse(fs.readFileSync(source, "utf8"));
  const prevConfig = global.appConfig;
  global.appConfig = { ...spec.config };

  const nse = require(path.join(SERVER_DIR, "src", "dataprovidercontroller", "nse.js"));
  const { getEquityQuotes } = require(path.join(SERVER_DIR, "src", "common", "equityQuotes.js"));
  const origGetData = nse.getData;

  try {
    const cookieCases = spec.cookieCases.map((c) => ({
      name: c.name,
      parsed: nse.parseSetCookieHeader(c.setCookie),
      merged: nse.mergeCookies(c.existing, c.setCookie),
    }));

    const formatDateCases = spec.formatDateCases.map((input) => ({
      input,
      result: nse.formatDate(input),
    }));

    const encodeUriCases = spec.encodeUriCases.map((input) => ({
      input,
      result: encodeURIComponent(input),
    }));

    const normalizeEquityCases = spec.normalizeEquityCases.map((c) => ({
      name: c.name,
      result: JSON.parse(JSON.stringify(nse.normalizeEquityQuote(c.raw ? JSON.parse(JSON.stringify(c.raw)) : c.raw, c.symbol))),
    }));

    nse.getData = async function (url) {
      const m = /[?&]symbol=([^&]+)/.exec(url || "");
      const sym = m ? decodeURIComponent(m[1]) : "";
      const mock = spec.equityQuoteMock[sym];
      if (mock === "__THROW__") {
        throw new Error("simulated network failure");
      }
      return mock ? JSON.parse(JSON.stringify(mock)) : null;
    };
    const equityQuotesResult = JSON.parse(JSON.stringify(await getEquityQuotes(spec.equityQuoteSymbols, { concurrency: 2 })));

    const getCases = [];
    for (const c of spec.getCases) {
      const calls = [];
      nse.getData = async function (url, options) {
        calls.push({ url, options: options || null });
        const payload = Object.prototype.hasOwnProperty.call(spec.payloads, url) ? spec.payloads[url] : null;
        return payload ? JSON.parse(JSON.stringify(payload)) : null;
      };
      try {
        const result = await nse.Get({ exchange: "NSE" }, JSON.parse(JSON.stringify(c.strategy)), c.action);
        getCases.push({ name: c.name, error: null, calls, result: JSON.parse(JSON.stringify(result)) });
      } catch (err) {
        getCases.push({ name: c.name, error: err.message, calls, result: null });
      }
    }

    nse.getData = origGetData;
    const axios = requireFromServer("axios").default;
    const origAxiosGet = axios.get;
    const origSetTimeout = global.setTimeout;
    const httpRequests = [];
    let apiAttempt = 0;
    let reqCounter = 0;
    global.setTimeout = (fn) => {
      fn();
      return 0;
    };
    axios.get = async function (url, cfg) {
      reqCounter++;
      httpRequests.push({
        url,
        headers: Object.entries(cfg.headers || {}),
      });
      if (url === "https://www.nseindia.com/") {
        return {
          status: 200,
          headers: { "set-cookie": [`nsit=home${reqCounter}; Path=/; HttpOnly`, "ak=1; Secure"] },
          data: "<html></html>",
        };
      }
      if (url.includes("/get-quotes/equity")) {
        return {
          status: 200,
          headers: { "set-cookie": ["ak=2; Path=/", "warm=ok; Path=/"] },
          data: "<html></html>",
        };
      }
      apiAttempt++;
      if (apiAttempt === 1) {
        return { status: 403, headers: {}, data: "Forbidden" };
      }
      if (apiAttempt === 2) {
        return { status: 503, headers: {}, data: "Unavailable" };
      }
      return {
        status: 200,
        headers: { "set-cookie": ["api=done; Path=/"] },
        data: { priceInfo: { lastPrice: 1500 } },
      };
    };

    let httpFlow;
    try {
      const r1 = await nse.getData("https://www.nseindia.com/api/quote?symbol=INFY", {
        referer: "https://www.nseindia.com/get-quotes/equity?symbol=INFY",
        warmPath: "/get-quotes/equity?symbol=INFY",
      });
      const r2 = await nse.getData("https://www.nseindia.com/api/quote?symbol=INFY", {
        referer: "https://www.nseindia.com/get-quotes/equity?symbol=INFY",
        warmPath: "/get-quotes/equity?symbol=INFY",
      });
      const r3 = await nse.getData("https://www.nseindia.com/api/quote?symbol=TCS");
      httpFlow = { requests: httpRequests, first: r1, cachedHit: r2, secondSymbol: r3 };
    } finally {
      axios.get = origAxiosGet;
      global.setTimeout = origSetTimeout;
    }

    const output = { cookieCases, formatDateCases, encodeUriCases, normalizeEquityCases, equityQuotesResult, getCases, httpFlow };
    const target = path.join(outDir, "nse.oracle.json");
    fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
    console.log(`nse: ${getCases.length} get + ${normalizeEquityCases.length} normalize + ${cookieCases.length} cookie cases -> ${target}`);
  } finally {
    nse.getData = origGetData;
    global.appConfig = prevConfig;
  }
}

async function main() {
  const args = process.argv.slice(2);
  const [inDir, outDir] = args;
  if (!inDir || !outDir) {
    usage();
  }
  let only = null;
  for (let i = 2; i < args.length; i++) {
    if (args[i] === "--only" && args[i + 1]) {
      only = new Set(args[++i].split(",").map((s) => s.trim()).filter(Boolean));
    }
  }
  const run = (name) => !only || only.has(name);
  const { EJSON } = requireFromServer("bson");
  fs.mkdirSync(outDir, { recursive: true });
  if (run("read")) readOracle(EJSON, inDir, outDir);
  if (run("writes")) writeOracle(EJSON, inDir, outDir);
  if (run("saves")) await saveOracle(EJSON, inDir, outDir);
  if (run("jsvalues")) jsValueOracle(inDir, outDir);
  if (run("jwt")) jwtOracle(inDir, outDir);
  if (run("data")) await dataOracle(inDir, outDir);
  if (run("nse")) await nseOracle(inDir, outDir);
  process.exit(0);
}

main();
