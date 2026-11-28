const { decode, isJwt } = require("./jwt");

const DEFAULT_IGNORE_KEYS = ["createdon", "modifiedon", "fetchedon", "stack"];
const RANDOM_QUERY_KEYS = ["state", "nonce", "client-request-id", "code_challenge", "x-client-SKU", "x-client-VER", "x-client-OS", "x-client-CPU", "x-client-current-telemetry", "x-client-last-telemetry"];
const OBJECT_ID = /^[0-9a-f]{24}$/;

function pathMatches(pattern, path) {
  const p = pattern.split(".");
  const a = path.split(".");
  if (p.length !== a.length) {
    return false;
  }
  return p.every((seg, i) => seg === "*" || seg === a[i]);
}

function normalizeUrl(value, ctx) {
  let url;
  try {
    url = new URL(value, "http://placeholder.local");
  } catch {
    return value;
  }
  for (const key of [...url.searchParams.keys()]) {
    const v = url.searchParams.get(key);
    if (RANDOM_QUERY_KEYS.includes(key)) {
      url.searchParams.set(key, "<random>");
    } else if (isJwt(v)) {
      url.searchParams.set(key, normalizeString(v, ctx));
    }
  }
  const text = url.toString().replace(/%3C/g, "<").replace(/%3E/g, ">").replace(/%3A/g, ":").replace(/%2C/g, ",");
  return value.startsWith("http") ? text : text.replace("http://placeholder.local", "");
}

function normalizeString(value, ctx) {
  if (isJwt(value)) {
    const claims = decode(value) || {};
    const keys = Object.keys(claims).filter((k) => k !== "iat" && k !== "exp").sort();
    const life = claims.exp && claims.iat ? claims.exp - claims.iat : "?";
    return `<jwt:${keys.join(",")}:${life}s>`;
  }
  if (ctx.varsByValue.has(value)) {
    return `{{${ctx.varsByValue.get(value)}}}`;
  }
  if (OBJECT_ID.test(value)) {
    return "<oid>";
  }
  return value;
}

function normalize(value, ctx, path = "") {
  if (Array.isArray(value)) {
    return value.map((v, i) => normalize(v, ctx, path ? `${path}.${i}` : String(i)));
  }
  if (value && typeof value === "object") {
    const out = {};
    for (const key of Object.keys(value).sort()) {
      const childPath = path ? `${path}.${key}` : key;
      if (ctx.ignoreKeys.includes(key) || ctx.ignorePaths.some((p) => pathMatches(p, childPath))) {
        out[key] = "<ignored>";
        continue;
      }
      out[key] = normalize(value[key], ctx, childPath);
    }
    return out;
  }
  if (typeof value === "string") {
    return normalizeString(value, ctx);
  }
  return value;
}

function diff(a, b, path = "$", out = []) {
  if (out.length >= 200) {
    return out;
  }
  const ta = Array.isArray(a) ? "array" : a === null ? "null" : typeof a;
  const tb = Array.isArray(b) ? "array" : b === null ? "null" : typeof b;
  if (ta !== tb) {
    out.push({ path, node: a, net: b });
    return out;
  }
  if (ta === "array") {
    if (a.length !== b.length) {
      out.push({ path: `${path}.length`, node: a.length, net: b.length });
    }
    for (let i = 0; i < Math.min(a.length, b.length); i++) {
      diff(a[i], b[i], `${path}[${i}]`, out);
    }
    return out;
  }
  if (ta === "object") {
    const keys = new Set([...Object.keys(a), ...Object.keys(b)]);
    for (const key of [...keys].sort()) {
      if (!(key in a)) {
        out.push({ path: `${path}.${key}`, node: "<missing>", net: b[key] });
      } else if (!(key in b)) {
        out.push({ path: `${path}.${key}`, node: a[key], net: "<missing>" });
      } else {
        diff(a[key], b[key], `${path}.${key}`, out);
      }
    }
    return out;
  }
  if (a !== b) {
    out.push({ path, node: a, net: b });
  }
  return out;
}

function buildContext(vars, testCase) {
  const varsByValue = new Map();
  for (const [name, value] of Object.entries(vars)) {
    if (typeof value === "string" && value.length >= 8) {
      varsByValue.set(value, name);
    }
  }
  return {
    varsByValue,
    ignoreKeys: [...DEFAULT_IGNORE_KEYS, ...(testCase.ignoreKeys || [])],
    ignorePaths: testCase.ignorePaths || [],
  };
}

function snapshot(result, vars, testCase) {
  const ctx = buildContext(vars, testCase);
  const headers = {};
  for (const name of result.comparedHeaders) {
    const value = result.headers[name];
    if (value === undefined) {
      continue;
    }
    if (name === "location") {
      headers[name] = normalizeUrl(value, ctx);
    } else if (name === "content-type") {
      headers[name] = String(value).split(";")[0].trim().toLowerCase();
    } else {
      headers[name] = value;
    }
  }
  return {
    status: result.status,
    headers,
    body: testCase.compareBody === false ? "<not compared>" : normalize(result.body, ctx),
  };
}

module.exports = { normalize, diff, snapshot };
