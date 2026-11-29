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
  console.error("Usage: node tools/parity/hydrate-oracle.js <fixtures-dir> <output-dir>");
  console.error("Reads <collection>.ejson.json (stored documents) and writes.json (write inputs), writes *.oracle.json with Node output.");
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

async function main() {
  const [inDir, outDir] = process.argv.slice(2);
  if (!inDir || !outDir) {
    usage();
  }
  const { EJSON } = requireFromServer("bson");
  fs.mkdirSync(outDir, { recursive: true });
  readOracle(EJSON, inDir, outDir);
  writeOracle(EJSON, inDir, outDir);
  await saveOracle(EJSON, inDir, outDir);
  jsValueOracle(inDir, outDir);
  jwtOracle(inDir, outDir);
  process.exit(0);
}

main();
