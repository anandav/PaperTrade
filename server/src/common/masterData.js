const mongoose = require("mongoose");
const logger = require("./logs");
const seed = require("../data/masterdata.seed.json");

const EXCHANGE = "NSE";
const KINDS = ["indices", "fo_stocks", "currency", "lotsizes", "equities"];
const CACHE_TTL_MS = 6 * 60 * 60 * 1000;
const RETRY_AFTER_FAILURE_MS = 10 * 60 * 1000;
const CONNECT_TIMEOUT_MS = 10000;

const cache = new Map();
const lotSizeIndex = { source: null, map: new Map() };
let connection = null;
let Dataset = null;
let refreshing = null;
let lastAttemptAt = 0;
let lastFailedAt = 0;
let warnedNoStore = false;

function seedEntry(kind) {
  const data = (seed.datasets && seed.datasets[kind]) || [];
  return { data, fetchedon: seed.generatedon || null, source: "seed" };
}

function connectionString() {
  return String((global.appConfig && global.appConfig.masterDataDbConnectionString) || "").trim();
}

function databaseName() {
  return String((global.appConfig && global.appConfig.masterDataDbName) || "papertrade_master").trim();
}

function getModel() {
  if (Dataset) {
    return Dataset;
  }
  connection = mongoose.createConnection(connectionString(), {
    dbName: databaseName(),
    serverSelectionTimeoutMS: CONNECT_TIMEOUT_MS,
  });
  connection.on("error", (err) => {
    logger.warn("Master data store connection error", { message: err && err.message });
  });
  const schema = new mongoose.Schema(
    { _id: String, exchange: String, kind: String, data: mongoose.Schema.Types.Mixed, count: Number, fetchedon: Date, version: Number },
    { collection: "datasets", strict: false, versionKey: false }
  );
  Dataset = connection.model("MasterDataset", schema);
  return Dataset;
}

async function loadFromStore() {
  if (!connectionString()) {
    if (!warnedNoStore) {
      warnedNoStore = true;
      logger.warn("MASTERDATA_DBCONNECTIONSTRING is not set. Using bundled master data seed", { generatedon: seed.generatedon });
    }
    return;
  }
  lastAttemptAt = Date.now();
  try {
    const ids = KINDS.map((kind) => `${EXCHANGE}:${kind}`);
    const docs = await getModel().find({ _id: { $in: ids } }).lean();
    const loadedAt = Date.now();
    docs.forEach((doc) => {
      if (Array.isArray(doc.data) && doc.data.length) {
        cache.set(doc.kind, { data: doc.data, fetchedon: doc.fetchedon, version: doc.version, source: "store", loadedAt });
      }
    });
    lastFailedAt = 0;
    logger.info("Master data loaded from store", {
      datasets: docs.map((d) => `${d.kind}:${Array.isArray(d.data) ? d.data.length : 0}`),
      missing: KINDS.filter((kind) => !docs.some((d) => d.kind === kind)),
    });
  } catch (err) {
    lastFailedAt = Date.now();
    logger.warn("Master data store read failed. Serving cached or seed data", { message: err && err.message });
  }
}

function isStale() {
  if (!connectionString()) {
    return false;
  }
  if (lastFailedAt && Date.now() - lastFailedAt < RETRY_AFTER_FAILURE_MS) {
    return false;
  }
  if (!lastAttemptAt) {
    return true;
  }
  return KINDS.some((kind) => {
    const entry = cache.get(kind);
    return !entry || Date.now() - entry.loadedAt > CACHE_TTL_MS;
  }) && Date.now() - lastAttemptAt > RETRY_AFTER_FAILURE_MS;
}

function refreshInBackground() {
  if (refreshing || !isStale()) {
    return refreshing;
  }
  refreshing = loadFromStore().finally(() => {
    refreshing = null;
  });
  return refreshing;
}

function getDataset(kind) {
  refreshInBackground();
  return cache.get(kind) || seedEntry(kind);
}

function getLotSize(symbol, expiry) {
  const entry = getDataset("lotsizes");
  if (lotSizeIndex.source !== entry.data) {
    lotSizeIndex.source = entry.data;
    lotSizeIndex.map = new Map(entry.data.map((item) => [String(item.symbol || "").toUpperCase(), item]));
  }
  const item = lotSizeIndex.map.get(String(symbol || "").toUpperCase().trim());
  if (!item) {
    return 0;
  }
  const match = /^(\d{4})-(\d{2})/.exec(expiry || "");
  if (match && item.bymonth) {
    const months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
    const key = `${months[Number(match[2]) - 1]}-${match[1].slice(2)}`;
    if (item.bymonth[key]) {
      return item.bymonth[key];
    }
  }
  return item.lotsize || 0;
}

function status() {
  return KINDS.map((kind) => {
    const entry = cache.get(kind) || seedEntry(kind);
    return { kind, source: entry.source, count: entry.data.length, fetchedon: entry.fetchedon };
  });
}

async function start() {
  if (connectionString()) {
    await refreshInBackground();
  } else {
    await loadFromStore();
  }
  logger.info("Master data ready", { datasets: status().map((s) => `${s.kind}:${s.count}:${s.source}`) });
}

module.exports = { start, getDataset, getLotSize, status };
