const fs = require("fs");
const path = require("path");

const PARITY_DIR = path.resolve(__dirname, "..");
const REPO_DIR = path.resolve(PARITY_DIR, "..", "..");
const SERVER_DIR = path.join(REPO_DIR, "server");
const API_DIR = path.join(REPO_DIR, "api", "PaperTrade.Api");
const OUT_DIR = path.join(PARITY_DIR, "out");

function parseEnvFile(file) {
  if (!fs.existsSync(file)) {
    return {};
  }
  const result = {};
  for (const raw of fs.readFileSync(file, "utf8").split(/\r?\n/)) {
    const line = raw.trim();
    if (!line || line.startsWith("#")) {
      continue;
    }
    const i = line.indexOf("=");
    if (i <= 0) {
      continue;
    }
    const key = line.slice(0, i).trim();
    let value = line.slice(i + 1).trim();
    if ((value.startsWith('"') && value.endsWith('"')) || (value.startsWith("'") && value.endsWith("'"))) {
      value = value.slice(1, -1);
    }
    result[key] = value;
  }
  return result;
}

function loadEnv() {
  const api = parseEnvFile(path.join(API_DIR, ".env"));
  const server = parseEnvFile(path.join(SERVER_DIR, ".env"));
  const local = parseEnvFile(path.join(PARITY_DIR, "local.env"));
  const merged = { ...api, ...server, ...local };
  for (const [key, value] of Object.entries(merged)) {
    if (process.env[key] === undefined) {
      process.env[key] = value;
    }
  }
  return process.env;
}

function ensureDir(dir) {
  fs.mkdirSync(dir, { recursive: true });
  return dir;
}

function writeJson(file, data) {
  ensureDir(path.dirname(file));
  fs.writeFileSync(file, JSON.stringify(data, null, 2) + "\n");
}

function readJson(file) {
  return JSON.parse(fs.readFileSync(file, "utf8"));
}

function requireFromServer(name) {
  const { createRequire } = require("module");
  return createRequire(path.join(SERVER_DIR, "package.json"))(name);
}

module.exports = {
  PARITY_DIR,
  REPO_DIR,
  SERVER_DIR,
  OUT_DIR,
  loadEnv,
  ensureDir,
  writeJson,
  readJson,
  requireFromServer,
};
