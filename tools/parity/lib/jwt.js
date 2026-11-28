const crypto = require("crypto");

function b64url(input) {
  return Buffer.from(input).toString("base64").replace(/=+$/, "").replace(/\+/g, "-").replace(/\//g, "_");
}

function sign(payload, secret, expiresInSec) {
  const now = Math.floor(Date.now() / 1000);
  const body = { ...payload, iat: now, exp: now + expiresInSec };
  const header = b64url(JSON.stringify({ alg: "HS256", typ: "JWT" }));
  const claims = b64url(JSON.stringify(body));
  const signature = crypto.createHmac("sha256", secret).update(`${header}.${claims}`).digest("base64")
    .replace(/=+$/, "").replace(/\+/g, "-").replace(/\//g, "_");
  return `${header}.${claims}.${signature}`;
}

function decode(token) {
  const parts = String(token || "").split(".");
  if (parts.length !== 3) {
    return null;
  }
  try {
    return JSON.parse(Buffer.from(parts[1].replace(/-/g, "+").replace(/_/g, "/"), "base64").toString("utf8"));
  } catch {
    return null;
  }
}

function isJwt(value) {
  return typeof value === "string" && /^eyJ[A-Za-z0-9_-]+\.eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+$/.test(value);
}

function tokenSet(secret, userId) {
  return {
    access: sign({ _id: userId }, secret, 3600),
    refresh: sign({ _id: userId, type: "refresh" }, secret, 7 * 24 * 3600),
    expired: sign({ _id: userId }, secret, -60),
    invalid: sign({ _id: userId }, `${secret}-wrong`, 3600),
    unknownUser: sign({ _id: "000000000000000000000000" }, secret, 3600),
  };
}

module.exports = { sign, decode, isJwt, tokenSet };
