const path = require("path");
const crypto = require("crypto");
const { OUT_DIR, loadEnv, writeJson, requireFromServer } = require("./lib/env");

const APP_COLLECTIONS = ["users", "portfolios", "strategies", "splitplans"];
const SAMPLE = Number(process.env.PARITY_FIXTURE_SAMPLE || 5);
const DATASET_ROWS = 20;
const FIXTURE_DIR = path.join(OUT_DIR, "fixtures");

function bsonType(value, bson) {
  if (value === null) return "null";
  if (value === undefined) return "undefined";
  if (Array.isArray(value)) return "array";
  if (value instanceof Date) return "date";
  if (value instanceof bson.ObjectId) return "objectId";
  if (value instanceof bson.Decimal128) return "decimal";
  if (value instanceof bson.Long) return "long";
  if (value instanceof bson.Double) return "double";
  if (value instanceof bson.Int32) return "int";
  if (typeof value === "number") return Number.isInteger(value) ? "int" : "double";
  if (typeof value === "object") return "object";
  return typeof value;
}

function survey(doc, bson, stats, prefix = "") {
  for (const [key, value] of Object.entries(doc)) {
    const p = prefix ? `${prefix}.${key}` : key;
    const type = bsonType(value, bson);
    stats[p] = stats[p] || {};
    stats[p][type] = (stats[p][type] || 0) + 1;
    if (type === "object") {
      survey(value, bson, stats, p);
    } else if (type === "array") {
      for (const item of value) {
        const itemType = bsonType(item, bson);
        const ip = `${p}[]`;
        stats[ip] = stats[ip] || {};
        stats[ip][itemType] = (stats[ip][itemType] || 0) + 1;
        if (itemType === "object") {
          survey(item, bson, stats, ip);
        }
      }
    }
  }
}

function pseudo(value) {
  return crypto.createHash("sha256").update(String(value)).digest("hex").slice(0, 10);
}

function anonymizeUser(user, index) {
  const copy = { ...user };
  if ("email" in copy) copy.email = `user${index}@example.test`;
  if ("username" in copy) copy.username = `user${index}`;
  if ("firstName" in copy) copy.firstName = `First${index}`;
  if ("lastName" in copy) copy.lastName = `Last${index}`;
  if ("ssoId" in copy) copy.ssoId = `sso-${pseudo(copy.ssoId)}`;
  if ("password" in copy) copy.password = "<redacted>";
  return copy;
}

async function sampleCollection(db, name, userFilter) {
  const col = db.collection(name);
  const filter = name === "users" ? {} : userFilter;
  const recent = await col.find(filter).sort({ _id: -1 }).limit(SAMPLE).toArray();
  const extra = [];
  if (name === "strategies") {
    for (const type of ["string", "number", "object", "null"]) {
      for (const field of ["trades.buyorsell", "trades.tradetype"]) {
        const doc = await col.findOne({ ...filter, [field]: { $type: type } });
        if (doc) extra.push(doc);
      }
    }
    const archived = await col.findOne({ ...filter, isactive: false });
    if (archived) extra.push(archived);
    const noFlags = await col.findOne({ ...filter, hidechart: { $exists: false } });
    if (noFlags) extra.push(noFlags);
  }
  if (name === "portfolios") {
    const noOrder = await col.findOne({ ...filter, order: { $exists: false } });
    if (noOrder) extra.push(noOrder);
  }
  const seen = new Set();
  return [...recent, ...extra].filter((d) => {
    const id = String(d._id);
    if (seen.has(id)) return false;
    seen.add(id);
    return true;
  });
}

async function surveyCollection(db, name, bson) {
  const stats = {};
  let count = 0;
  const cursor = db.collection(name).find({});
  for await (const doc of cursor) {
    survey(doc, bson, stats);
    count++;
  }
  return { count, fields: stats };
}

async function exportApp(env, mongodb) {
  const client = new mongodb.MongoClient(env.DBCONNECTIONSTRING, { serverSelectionTimeoutMS: 10000 });
  await client.connect();
  try {
    const db = client.db();
    const userFilter = /^[0-9a-f]{24}$/.test(env.PARITY_USER_ID || "") ? { userId: new mongodb.ObjectId(env.PARITY_USER_ID) } : {};
    const surveyResult = {};
    for (const name of APP_COLLECTIONS) {
      surveyResult[name] = await surveyCollection(db, name, mongodb.BSON);
      let docs = await sampleCollection(db, name, userFilter);
      if (name === "users") {
        docs = docs.map(anonymizeUser);
      }
      writeJson(path.join(FIXTURE_DIR, `${name}.ejson.json`), JSON.parse(mongodb.BSON.EJSON.stringify(docs, { relaxed: false })));
      console.log(`${name}: ${docs.length} sample docs, ${surveyResult[name].count} surveyed`);
    }
    const indexes = {};
    for (const name of APP_COLLECTIONS) {
      indexes[name] = await db.collection(name).indexes();
    }
    writeJson(path.join(FIXTURE_DIR, "schema-survey.json"), surveyResult);
    writeJson(path.join(FIXTURE_DIR, "indexes.json"), indexes);
  } finally {
    await client.close();
  }
}

async function exportMaster(env, mongodb) {
  if (!env.MASTERDATA_DBCONNECTIONSTRING) {
    console.log("MASTERDATA_DBCONNECTIONSTRING not set, skipping datasets");
    return;
  }
  const client = new mongodb.MongoClient(env.MASTERDATA_DBCONNECTIONSTRING, { serverSelectionTimeoutMS: 10000 });
  await client.connect();
  try {
    const db = client.db(env.MASTERDATA_DBNAME || "papertrade_master");
    const docs = await db.collection("datasets").find({}).toArray();
    const trimmed = docs.map((d) => ({
      ...d,
      data: Array.isArray(d.data) ? d.data.slice(0, DATASET_ROWS) : d.data,
      totalRows: Array.isArray(d.data) ? d.data.length : null,
    }));
    writeJson(path.join(FIXTURE_DIR, "datasets.ejson.json"), JSON.parse(mongodb.BSON.EJSON.stringify(trimmed, { relaxed: false })));
    console.log(`datasets: ${docs.length} docs (first ${DATASET_ROWS} rows each)`);
  } finally {
    await client.close();
  }
}

async function main() {
  const env = loadEnv();
  if (!env.DBCONNECTIONSTRING) {
    console.error("DBCONNECTIONSTRING is not set (server/.env or tools/parity/local.env).");
    process.exit(1);
  }
  const mongodb = requireFromServer("mongodb");
  await exportApp(env, mongodb);
  await exportMaster(env, mongodb);
  console.log(`Fixtures written to ${FIXTURE_DIR}`);
}

main().catch((error) => {
  console.error(error.message);
  process.exit(1);
});
