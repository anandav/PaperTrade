const fs = require("fs");
const path = require("path");
const { PARITY_DIR, OUT_DIR, loadEnv, writeJson, readJson } = require("./lib/env");
const { tokenSet } = require("./lib/jwt");
const { snapshot, diff } = require("./lib/compare");

const DEFAULT_GROUPS = ["static", "auth", "crud", "data", "import"];
const BASELINE_DIR = path.join(OUT_DIR, "baseline");

function parseArgs(argv) {
  const args = { mode: argv[0], groups: DEFAULT_GROUPS, only: null };
  for (let i = 1; i < argv.length; i++) {
    if (argv[i] === "--groups") {
      args.groups = argv[++i].split(",").map((s) => s.trim()).filter(Boolean);
    } else if (argv[i] === "--only") {
      args.only = argv[++i].split(",").map((s) => s.trim()).filter(Boolean);
    }
  }
  return args;
}

function usage() {
  console.log("Usage: node tools/parity/parity.js <record|compare|check> [--groups static,auth,crud,data,import,live,ai] [--only case1,case2]");
  console.log("  record   run cases against Node and save baseline snapshots");
  console.log("  compare  run cases against Node, then .NET, and diff the two");
  console.log("  check    run cases against .NET and diff with the saved baseline");
  process.exit(2);
}

function getPath(obj, dotted) {
  let cur = obj;
  for (const seg of dotted.split(".")) {
    if (cur == null) {
      return undefined;
    }
    if (Array.isArray(cur) && /^-?\d+$/.test(seg)) {
      const i = Number(seg);
      cur = cur[i < 0 ? cur.length + i : i];
    } else {
      cur = cur[seg];
    }
  }
  return cur;
}

function substitute(value, vars) {
  if (typeof value === "string") {
    const whole = value.match(/^\{\{(num:)?(\w+)\}\}$/);
    if (whole) {
      const v = vars[whole[2]];
      return whole[1] && v !== undefined ? Number(v) : v;
    }
    return value.replace(/\{\{(\w+)\}\}/g, (_, name) => (vars[name] === undefined ? "" : String(vars[name])));
  }
  if (Array.isArray(value)) {
    return value.map((v) => substitute(v, vars));
  }
  if (value && typeof value === "object") {
    const out = {};
    for (const [k, v] of Object.entries(value)) {
      out[k] = substitute(v, vars);
    }
    return out;
  }
  return value;
}

function selected(testCase, args) {
  if (args.only) {
    return args.only.includes(testCase.name);
  }
  return testCase.groups.every((g) => args.groups.includes(g));
}

function missingVars(testCase, vars) {
  const missing = (testCase.requires || []).filter((name) => vars[name] === undefined || vars[name] === "");
  if (!missing.length && testCase.multipart) {
    const file = substitute(testCase.multipart.file, vars);
    if (!file || !fs.existsSync(file)) {
      missing.push(`file ${file || testCase.multipart.file}`);
    }
  }
  return missing;
}

async function buildRequest(testCase, vars, tokens) {
  const headers = { ...(substitute(testCase.requestHeaders || {}, vars)) };
  if (testCase.auth && testCase.auth !== "none") {
    headers.Authorization = `Bearer ${tokens[testCase.auth]}`;
  }
  let body;
  if (testCase.multipart) {
    const form = new FormData();
    const file = substitute(testCase.multipart.file, vars);
    const bytes = fs.readFileSync(file);
    form.append(testCase.multipart.field || "file", new Blob([bytes]), path.basename(file));
    body = form;
  } else if (testCase.rawBody !== undefined) {
    headers["Content-Type"] = "application/json";
    body = testCase.rawBody;
  } else if (testCase.body !== undefined) {
    headers["Content-Type"] = "application/json";
    body = JSON.stringify(substitute(testCase.body, vars));
  }
  return { method: testCase.method || "GET", headers, body, redirect: "manual" };
}

async function execute(baseUrl, testCase, vars, tokens) {
  const url = baseUrl.replace(/\/$/, "") + substitute(testCase.path, vars);
  const started = Date.now();
  const request = await buildRequest(testCase, vars, tokens);
  const response = await fetch(url, request);
  const headers = {};
  response.headers.forEach((value, key) => {
    headers[key] = value;
  });
  const text = await response.text();
  let body = text;
  if ((headers["content-type"] || "").includes("json")) {
    try {
      body = JSON.parse(text);
    } catch {
      body = text;
    }
  } else if (text.length > 2000) {
    body = `${text.slice(0, 2000)}...<truncated ${text.length} chars>`;
  }
  return {
    url,
    status: response.status,
    headers,
    body,
    ms: Date.now() - started,
    comparedHeaders: ["content-type", "location", ...(testCase.headers || [])],
  };
}

function applyCaptures(testCase, result, vars) {
  for (const [name, dotted] of Object.entries(testCase.capture || {})) {
    const value = getPath({ body: result.body, headers: result.headers }, dotted);
    if (value !== undefined && value !== null) {
      vars[name] = String(value);
    }
  }
}

function baseVars(env) {
  const vars = {
    userId: env.PARITY_USER_ID || "",
    importDir: env.PARITY_IMPORT_DIR || "",
    runTag: env.PARITY_RUN_TAG || `parity-${Date.now()}`,
  };
  for (const [key, value] of Object.entries(env)) {
    if (key.startsWith("PARITY_VAR_") && value) {
      vars[key.slice("PARITY_VAR_".length)] = value;
    }
  }
  return vars;
}

async function runTarget(label, baseUrl, cases, args, env) {
  const vars = baseVars(env);
  const secret = env.JWT_SECRET || "";
  const tokens = secret && vars.userId ? tokenSet(secret, vars.userId) : {};
  vars.refreshToken = tokens.refresh;
  vars.accessToken = tokens.access;
  const results = {};
  for (const testCase of cases) {
    if (!selected(testCase, args)) {
      continue;
    }
    const missing = missingVars(testCase, vars);
    if (testCase.auth && testCase.auth !== "none" && !tokens[testCase.auth]) {
      missing.push("JWT_SECRET/PARITY_USER_ID");
    }
    if (missing.length) {
      results[testCase.name] = { skipped: `missing ${missing.join(", ")}` };
      continue;
    }
    try {
      const result = await execute(baseUrl, testCase, vars, tokens);
      applyCaptures(testCase, result, vars);
      const snap = snapshot(result, vars, testCase);
      const expectOk = testCase.expectStatus === undefined || testCase.expectStatus === result.status;
      results[testCase.name] = { snapshot: snap, raw: result, expectOk };
      const flag = expectOk ? "" : `  (expected ${testCase.expectStatus})`;
      console.log(`[${label}] ${testCase.name.padEnd(36)} ${result.status} ${String(result.ms).padStart(5)}ms${flag}`);
    } catch (error) {
      results[testCase.name] = { error: error.message };
      console.log(`[${label}] ${testCase.name.padEnd(36)} ERROR ${error.message}`);
    }
  }
  return results;
}

function compareResults(cases, left, right) {
  const report = [];
  for (const testCase of cases) {
    const a = left[testCase.name];
    const b = right[testCase.name];
    if (!a || !b) {
      continue;
    }
    if (a.skipped || b.skipped) {
      report.push({ name: testCase.name, outcome: "skipped", reason: a.skipped || b.skipped });
      continue;
    }
    if (a.error || b.error) {
      report.push({ name: testCase.name, outcome: "error", node: a.error, net: b.error });
      continue;
    }
    const differences = diff(a.snapshot, b.snapshot);
    if (!differences.length) {
      report.push({ name: testCase.name, outcome: "same" });
    } else if (testCase.knownDiff) {
      report.push({ name: testCase.name, outcome: "expected-diff", decision: testCase.knownDiff, differences });
    } else {
      report.push({ name: testCase.name, outcome: "diff", differences });
    }
  }
  return report;
}

function printReport(report) {
  const counts = {};
  for (const item of report) {
    counts[item.outcome] = (counts[item.outcome] || 0) + 1;
    if (item.outcome === "diff" || item.outcome === "error") {
      console.log(`\n${item.outcome.toUpperCase()} ${item.name}`);
      for (const d of (item.differences || []).slice(0, 10)) {
        console.log(`  ${d.path}\n    node: ${JSON.stringify(d.node)}\n    net:  ${JSON.stringify(d.net)}`);
      }
      if (item.outcome === "error") {
        console.log(`  node: ${item.node || "ok"}\n  net:  ${item.net || "ok"}`);
      }
    }
  }
  console.log(`\nSummary: ${Object.entries(counts).map(([k, v]) => `${k}=${v}`).join(" ")}`);
  return (counts.diff || 0) + (counts.error || 0);
}

function saveBaseline(results) {
  for (const [name, value] of Object.entries(results)) {
    writeJson(path.join(BASELINE_DIR, `${name}.json`), value);
  }
}

function loadBaseline(cases) {
  const results = {};
  for (const testCase of cases) {
    const file = path.join(BASELINE_DIR, `${testCase.name}.json`);
    if (fs.existsSync(file)) {
      results[testCase.name] = readJson(file);
    }
  }
  return results;
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (!["record", "compare", "check"].includes(args.mode)) {
    usage();
  }
  const env = loadEnv();
  const cases = readJson(path.join(PARITY_DIR, "cases.json")).cases;
  const nodeUrl = env.PARITY_NODE_URL || "http://localhost:9090";
  const netUrl = env.PARITY_NET_URL || "http://localhost:9091";
  const stamp = new Date().toISOString().replace(/[:.]/g, "-");

  if (args.mode === "record") {
    const results = await runTarget("node", nodeUrl, cases, args, env);
    saveBaseline(results);
    const failed = Object.entries(results).filter(([, r]) => r.error || r.expectOk === false).map(([n]) => n);
    console.log(`\nBaseline saved to ${BASELINE_DIR}`);
    if (failed.length) {
      console.log(`Unexpected status or errors: ${failed.join(", ")}`);
    }
    process.exit(failed.length ? 1 : 0);
  }

  const left = args.mode === "compare" ? await runTarget("node", nodeUrl, cases, args, env) : loadBaseline(cases);
  const right = await runTarget("net", netUrl, cases, args, env);
  const report = compareResults(cases, left, right);
  const file = path.join(OUT_DIR, "reports", `${args.mode}-${stamp}.json`);
  writeJson(file, report);
  const bad = printReport(report);
  console.log(`Report: ${file}`);
  process.exit(bad ? 1 : 0);
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
