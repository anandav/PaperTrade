const crypto = require("crypto");
const fs = require("fs");
const http = require("http");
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
  console.error("Usage: node tools/parity/hydrate-oracle.js <fixtures-dir> <output-dir> [--only read,writes,saves,jsvalues,jwt,data,nse,authroutes,import]");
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

async function authRoutesOracle(inDir, outDir) {
  const source = path.join(inDir, "authroutes.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const spec = JSON.parse(fs.readFileSync(source, "utf8"));
  const jwt = requireFromServer("jsonwebtoken");
  const axios = requireFromServer("axios");
  const { ObjectId } = requireFromServer("bson");
  const User = loadModel("users");
  const errorHandler = require(path.join(SERVER_DIR, "src", "middleware", "errorHandler.js"));

  const b2cConfigPath = require.resolve(path.join(SERVER_DIR, "src", "authConfig.js"));
  const ciamConfigPath = require.resolve(path.join(SERVER_DIR, "src", "ciamAuthConfig.js"));

  let currentCase = null;
  let msalCalls = [];
  let graphCalls = [];

  const makePca = (provider) => ({
    async getAuthCodeUrl(params) {
      msalCalls.push({ provider, op: "getAuthCodeUrl", params: JSON.parse(JSON.stringify(params)) });
      if (currentCase.msalError) {
        throw new Error(currentCase.msalError);
      }
      return currentCase.msalAuthUrl;
    },
    async acquireTokenByCode(params) {
      msalCalls.push({ provider, op: "acquireTokenByCode", params: JSON.parse(JSON.stringify(params)) });
      if (currentCase.msalError) {
        throw new Error(currentCase.msalError);
      }
      return currentCase.msalTokenResult ? JSON.parse(JSON.stringify(currentCase.msalTokenResult)) : null;
    },
  });

  require.cache[b2cConfigPath] = {
    id: b2cConfigPath,
    filename: b2cConfigPath,
    loaded: true,
    exports: {
      get pca() {
        return makePca("b2c");
      },
      getAuthority(policyName) {
        const cfg = global.appConfig;
        return `https://${cfg.b2cTenantName}.b2clogin.com/${cfg.b2cTenantName}.onmicrosoft.com/${policyName || cfg.b2cSigninPolicyName}`;
      },
    },
  };
  require.cache[ciamConfigPath] = {
    id: ciamConfigPath,
    filename: ciamConfigPath,
    loaded: true,
    exports: {
      get pca() {
        return makePca("ciam");
      },
      getAuthority() {
        const cfg = global.appConfig;
        return `https://${cfg.ciamTenantName}.ciamlogin.com/${cfg.ciamTenantName}.onmicrosoft.com/v2.0`;
      },
    },
  };

  delete require.cache[require.resolve(path.join(SERVER_DIR, "src", "controller", "b2cauthcontroller.js"))];
  delete require.cache[require.resolve(path.join(SERVER_DIR, "src", "controller", "ciamauthcontroller.js"))];
  delete require.cache[require.resolve(path.join(SERVER_DIR, "src", "routes", "b2cauth.js"))];
  delete require.cache[require.resolve(path.join(SERVER_DIR, "src", "routes", "ciamauth.js"))];

  const b2cRoutes = require(path.join(SERVER_DIR, "src", "routes", "b2cauth.js"));
  const ciamRoutes = require(path.join(SERVER_DIR, "src", "routes", "ciamauth.js"));

  const origAxiosGet = axios.get;
  const origAxiosPatch = axios.patch;
  const origFindOne = User.findOne;
  const origInsertOne = User.collection.insertOne;
  const origUpdateOne = User.collection.updateOne;
  const prevConfig = global.appConfig;

  function summarizeJwt(token) {
    const decoded = jwt.decode(token);
    const lifetime = decoded.exp - decoded.iat;
    const claims = { ...decoded };
    delete claims.iat;
    delete claims.exp;
    return { claims, lifetime };
  }

  function normalizeRedirect(loc, generatedIds) {
    if (!loc) return null;
    const idx = loc.indexOf("?token=");
    if (idx < 0) return { raw: loc, tokens: null };
    const prefix = loc.slice(0, idx);
    const sp = new URLSearchParams(loc.slice(idx + 1));
    const access = summarizeJwt(sp.get("token"));
    const refresh = summarizeJwt(sp.get("refreshToken"));
    if (generatedIds.has(access.claims._id)) access.claims._id = "<new-uid>";
    if (generatedIds.has(refresh.claims._id)) refresh.claims._id = "<new-uid>";
    return { prefix, keys: [...sp.keys()], tokens: { access, refresh } };
  }

  const results = [];
  try {
    axios.get = async function (url, cfg) {
      graphCalls.push({ method: "GET", url, params: cfg?.params || null, auth: cfg?.headers?.Authorization || null });
      if (currentCase.graphError) {
        throw new Error(currentCase.graphError);
      }
      return { data: JSON.parse(JSON.stringify(currentCase.graphMe || {})) };
    };
    axios.patch = async function (url, data, cfg) {
      graphCalls.push({ method: "PATCH", url, body: data, auth: cfg?.headers?.Authorization || null });
      return { data: {} };
    };

    for (const c of spec.cases) {
      currentCase = c;
      msalCalls = [];
      graphCalls = [];
      global.appConfig = {
        ...spec.baseConfig,
        jwtSecret: spec.jwtSecret,
        nodeEnv: "production",
        ...(c.configOverride || {}),
      };

      const store = (c.initialUsers || []).map((u) => ({
        ...JSON.parse(JSON.stringify(u)),
        _id: new ObjectId(u._id),
      }));
      const generatedIds = new Set();

      User.findOne = async function (filter) {
        if ("_id" in filter) {
          let target;
          try {
            target = new ObjectId(filter._id);
          } catch {
            const err = new Error(`Cast to ObjectId failed for value "${filter._id}"`);
            err.name = "CastError";
            throw err;
          }
          const found = store.find((u) => u._id.equals(target));
          return found ? User.hydrate(found) : null;
        }
        if ("ssoId" in filter) {
          const found = store.find((u) => u.ssoId === filter.ssoId);
          return found ? User.hydrate(found) : null;
        }
        if ("email" in filter) {
          const trimmed = String(filter.email || "").trim();
          const found = store.find((u) => u.email === trimmed);
          return found ? User.hydrate(found) : null;
        }
        return null;
      };

      User.collection.insertOne = async function (doc) {
        if (c.simulate11000User) {
          const sim = c.simulate11000User;
          if (!store.some((u) => u.ssoId === sim.ssoId)) {
            store.push({ ...JSON.parse(JSON.stringify(sim)), _id: new ObjectId(sim._id) });
          }
          const dup = new Error("E11000 duplicate key error");
          dup.code = 11000;
          throw dup;
        }
        generatedIds.add(String(doc._id));
        store.push({ ...JSON.parse(JSON.stringify(doc)), _id: doc._id });
        return { acknowledged: true, insertedId: doc._id };
      };

      User.collection.updateOne = async function (where, update) {
        const target = store.find((u) => u._id.equals(where._id));
        if (target && update.$set) {
          Object.assign(target, JSON.parse(JSON.stringify(update.$set)));
        }
        return { acknowledged: true, matchedCount: target ? 1 : 0, modifiedCount: target ? 1 : 0 };
      };

      let reqBody = c.body ? JSON.parse(JSON.stringify(c.body)) : {};
      if (c.mintToken) {
        reqBody = { refreshToken: jwt.sign(c.mintToken.payload, spec.jwtSecret, { expiresIn: c.mintToken.expiresIn }) };
      }

      const parsedUrl = new URL(c.path, "http://localhost");
      const query = {};
      for (const key of new Set(parsedUrl.searchParams.keys())) {
        const all = parsedUrl.searchParams.getAll(key);
        query[key] = all.length > 1 ? all : all[0];
      }

      const response = await new Promise((resolve) => {
        const resObj = {
          statusCode: 200,
          location: null,
          status(code) {
            this.statusCode = code;
            return this;
          },
          redirect(url) {
            this.statusCode = 302;
            this.location = url;
            resolve({ status: 302, location: url, body: null });
          },
          json(val) {
            resolve({ status: this.statusCode, location: null, body: JSON.parse(JSON.stringify(val)) });
          },
        };
        const reqObj = {
          method: c.method,
          url: null,
          query,
          body: reqBody,
        };
        const nextFn = (err) => {
          if (err) {
            errorHandler(err, reqObj, resObj, () => {});
          } else {
            resolve({ status: 404, location: null, body: { message: "Not Found" } });
          }
        };
        if (parsedUrl.pathname.startsWith("/auth/b2c")) {
          reqObj.url = parsedUrl.pathname.slice("/auth/b2c".length) || "/";
          b2cRoutes(reqObj, resObj, nextFn);
        } else if (parsedUrl.pathname.startsWith("/auth/ciam")) {
          reqObj.url = parsedUrl.pathname.slice("/auth/ciam".length) || "/";
          ciamRoutes(reqObj, resObj, nextFn);
        } else {
          nextFn();
        }
      });

      let normalizedBody = response.body;
      if (normalizedBody && normalizedBody.token && normalizedBody.refreshToken) {
        normalizedBody = {
          token: summarizeJwt(normalizedBody.token),
          refreshToken: summarizeJwt(normalizedBody.refreshToken),
        };
      }

      const usersAfter = store.map((u) => {
        const copy = JSON.parse(JSON.stringify(u));
        copy._id = generatedIds.has(String(u._id)) ? "<new-uid>" : String(u._id);
        return copy;
      });

      results.push({
        name: c.name,
        status: response.status,
        redirect: normalizeRedirect(response.location, generatedIds),
        body: normalizedBody,
        msalCalls,
        graphCalls,
        usersAfter,
      });
    }

    const target = path.join(outDir, "authroutes.oracle.json");
    fs.writeFileSync(target, JSON.stringify(results, null, 2) + "\n");
    console.log(`authroutes: ${results.length} cases -> ${target}`);
  } finally {
    axios.get = origAxiosGet;
    axios.patch = origAxiosPatch;
    User.findOne = origFindOne;
    User.collection.insertOne = origInsertOne;
    User.collection.updateOne = origUpdateOne;
    global.appConfig = prevConfig;
  }
}

async function importOracle(inDir, outDir) {
  const source = path.join(inDir, "import.json");
  if (!fs.existsSync(source)) {
    return;
  }
  const spec = JSON.parse(fs.readFileSync(source, "utf8"));
  requireFromServer("express-async-errors");
  const express = requireFromServer("express");
  const errorHandler = require(path.join(SERVER_DIR, "src", "middleware", "errorHandler.js"));

  const docIntelPath = require.resolve(path.join(SERVER_DIR, "src", "common", "docIntel.js"));
  const aiClientPath = require.resolve(path.join(SERVER_DIR, "src", "common", "aiClient.js"));
  const docReaderPath = require.resolve(path.join(SERVER_DIR, "src", "common", "docReader.js"));
  const importControllerPath = require.resolve(path.join(SERVER_DIR, "src", "controller", "importcontroller.js"));

  const prevDocIntelCache = require.cache[docIntelPath];
  const prevAiClientCache = require.cache[aiClientPath];
  const prevDocReaderCache = require.cache[docReaderPath];
  const prevImportControllerCache = require.cache[importControllerPath];
  const prevConfig = global.appConfig;
  const prevNodeEnv = process.env.NODE_ENV;

  let currentDocIntelResult = "";
  let currentAiResult = {};
  let docIntelCalls = [];
  let aiCalls = [];

  require.cache[docIntelPath] = {
    id: docIntelPath,
    filename: docIntelPath,
    loaded: true,
    exports: {
      async analyzeLayout(buffer) {
        docIntelCalls.push({
          length: buffer.length,
          sha256: crypto.createHash("sha256").update(buffer).digest("hex"),
        });
        return currentDocIntelResult;
      },
    },
  };

  require.cache[aiClientPath] = {
    id: aiClientPath,
    filename: aiClientPath,
    loaded: true,
    exports: {
      async extract(params) {
        aiCalls.push(JSON.parse(JSON.stringify(params)));
        return JSON.parse(JSON.stringify(currentAiResult));
      },
    },
  };

  delete require.cache[docReaderPath];
  delete require.cache[importControllerPath];

  const { getImportCapabilities } = require(path.join(SERVER_DIR, "src", "common", "importCapabilities.js"));
  const { readDocument } = require(docReaderPath);
  const importController = require(importControllerPath);

  const app = express();
  app.use("/import", importController);
  app.use((req, res, next) => {
    const err = new Error("Not Found");
    err.statusCode = 404;
    Object.setPrototypeOf(err, require(path.join(SERVER_DIR, "src", "common", "ApiError.js")).prototype);
    next(err);
  });
  app.use(errorHandler);

  function resolveBytes(specObj) {
    if (specObj.base64 !== undefined) {
      return Buffer.from(specObj.base64, "base64");
    }
    if (specObj.repeatText !== undefined) {
      return Buffer.from(specObj.repeatText.repeat(specObj.repeatCount || 1), "utf8");
    }
    return Buffer.from(specObj.text || "", "utf8");
  }

  function resolveDocIntelResult(c) {
    if (c.docIntelRepeat) {
      return c.docIntelRepeat.text.repeat(c.docIntelRepeat.count);
    }
    return c.docIntelResult || "";
  }

  function buildMultipart(multipart) {
    const boundary = "----oracleBoundary7";
    const parts = [];
    for (const f of multipart.fields || []) {
      parts.push(Buffer.from(`--${boundary}\r\nContent-Disposition: form-data; name="${f.name}"\r\n\r\n${f.value}\r\n`, "utf8"));
    }
    for (const file of multipart.files || []) {
      const ct = file.contentType || "application/octet-stream";
      parts.push(Buffer.from(`--${boundary}\r\nContent-Disposition: form-data; name="${file.fieldName}"; filename="${file.filename}"\r\nContent-Type: ${ct}\r\n\r\n`, "utf8"));
      parts.push(resolveBytes(file));
      parts.push(Buffer.from("\r\n", "utf8"));
    }
    parts.push(Buffer.from(`--${boundary}--\r\n`, "utf8"));
    return { boundary, body: Buffer.concat(parts) };
  }

  function invokeExpress(method, reqPath, headers, bodyBuffer) {
    return new Promise((resolve, reject) => {
      let settled = false;
      const req = new http.IncomingMessage({ readable: true, on() {}, removeListener() {}, destroy() {} });
      req.method = method;
      req.url = reqPath;
      req.headers = headers;
      req.complete = true;
      req._readableState.autoDestroy = false;
      const chunks = [];
      const res = new http.ServerResponse(req);
      res.write = (chunk, encoding, cb) => {
        if (chunk) {
          chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk, typeof encoding === "string" ? encoding : "utf8"));
        }
        if (typeof encoding === "function") encoding();
        else if (typeof cb === "function") cb();
        return true;
      };
      res.end = (chunk, encoding, cb) => {
        if (chunk) {
          chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk, typeof encoding === "string" ? encoding : "utf8"));
        }
        if (typeof encoding === "function") encoding();
        else if (typeof cb === "function") cb();
        if (!settled) {
          settled = true;
          const text = Buffer.concat(chunks).toString("utf8");
          let parsed = null;
          try {
            parsed = text ? JSON.parse(text) : null;
          } catch {
            parsed = text;
          }
          resolve({ status: res.statusCode, body: parsed });
        }
      };
      res.on("error", (err) => {
        if (!settled) {
          settled = true;
          reject(err);
        }
      });
      app(req, res);
      if (bodyBuffer && bodyBuffer.length > 0) {
        req.push(bodyBuffer);
      }
      req.push(null);
    });
  }

  try {
    process.env.NODE_ENV = "production";

    const capabilitiesCases = spec.capabilitiesCases.map((c) => ({
      name: c.name,
      result: getImportCapabilities("config" in c ? c.config : undefined),
    }));

    const readDocumentCases = [];
    for (const c of spec.readDocumentCases) {
      global.appConfig = { ...(c.config || {}) };
      docIntelCalls = [];
      currentDocIntelResult = resolveDocIntelResult(c);
      const fileArg = c.file
        ? { originalname: c.file.originalname, buffer: resolveBytes(c.file) }
        : null;
      try {
        const result = await readDocument(fileArg);
        readDocumentCases.push({ name: c.name, status: 200, error: null, result, docIntelCalls });
      } catch (err) {
        readDocumentCases.push({ name: c.name, status: err.statusCode || 500, error: err.message, result: null, docIntelCalls });
      }
    }

    const routerCases = [];
    for (const c of spec.routerCases) {
      global.appConfig = { ...(c.config || {}) };
      docIntelCalls = [];
      aiCalls = [];
      currentDocIntelResult = resolveDocIntelResult(c);
      currentAiResult = c.aiResult || {};

      let headers = {};
      let bodyBuffer = null;
      if (c.multipart) {
        const mp = buildMultipart(c.multipart);
        headers = {
          "content-type": `multipart/form-data; boundary=${mp.boundary}`,
          "content-length": String(mp.body.length),
        };
        bodyBuffer = mp.body;
      } else if (c.method === "POST") {
        bodyBuffer = Buffer.from("{}", "utf8");
        headers = {
          "content-type": "application/json",
          "content-length": String(bodyBuffer.length),
        };
      }

      const res = await invokeExpress(c.method, c.path, headers, bodyBuffer);
      routerCases.push({
        name: c.name,
        status: res.status,
        body: res.body,
        docIntelCalls,
        aiCalls,
      });
    }

    const output = { capabilitiesCases, readDocumentCases, routerCases };
    const target = path.join(outDir, "import.oracle.json");
    fs.writeFileSync(target, JSON.stringify(output, null, 2) + "\n");
    console.log(`import: ${capabilitiesCases.length} capabilities + ${readDocumentCases.length} readDocument + ${routerCases.length} router cases -> ${target}`);
  } finally {
    global.appConfig = prevConfig;
    if (prevNodeEnv === undefined) {
      delete process.env.NODE_ENV;
    } else {
      process.env.NODE_ENV = prevNodeEnv;
    }
    if (prevDocIntelCache) require.cache[docIntelPath] = prevDocIntelCache;
    else delete require.cache[docIntelPath];
    if (prevAiClientCache) require.cache[aiClientPath] = prevAiClientCache;
    else delete require.cache[aiClientPath];
    if (prevDocReaderCache) require.cache[docReaderPath] = prevDocReaderCache;
    else delete require.cache[docReaderPath];
    if (prevImportControllerCache) require.cache[importControllerPath] = prevImportControllerCache;
    else delete require.cache[importControllerPath];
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
  if (run("authroutes")) await authRoutesOracle(inDir, outDir);
  if (run("import")) await importOracle(inDir, outDir);
  process.exit(0);
}

main();
