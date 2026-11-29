const fs = require("fs");
const path = require("path");
const { SERVER_DIR, requireFromServer } = require("./lib/env");

const MODELS = {
  users: "user.js",
  portfolios: "portfolio.js",
  strategies: "strategy.js",
  splitplans: "splitplan.js",
};

function usage() {
  console.error("Usage: node tools/parity/hydrate-oracle.js <fixtures-dir> <output-dir>");
  console.error("Reads <collection>.ejson.json (stored documents) and writes.json (write inputs), writes *.oracle.json with Node output.");
  process.exit(2);
}

function loadModel(collection) {
  return require(path.join(SERVER_DIR, "src", "models", MODELS[collection]));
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

function main() {
  const [inDir, outDir] = process.argv.slice(2);
  if (!inDir || !outDir) {
    usage();
  }
  const { EJSON } = requireFromServer("bson");
  fs.mkdirSync(outDir, { recursive: true });
  readOracle(EJSON, inDir, outDir);
  writeOracle(EJSON, inDir, outDir);
  process.exit(0);
}

main();
