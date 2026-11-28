const { loadEnv } = require("./lib/env");
const { tokenSet } = require("./lib/jwt");

const env = loadEnv();
const userId = process.argv[2] || env.PARITY_USER_ID;
const kind = process.argv[3] || "access";

if (!env.JWT_SECRET) {
  console.error("JWT_SECRET is not set (server/.env or tools/parity/local.env).");
  process.exit(1);
}
if (!/^[0-9a-f]{24}$/.test(userId || "")) {
  console.error("Usage: node tools/parity/mint-token.js <userId> [access|refresh|expired|invalid]");
  process.exit(1);
}

const tokens = tokenSet(env.JWT_SECRET, userId);
if (!tokens[kind]) {
  console.error(`Unknown token kind ${kind}`);
  process.exit(1);
}
process.stdout.write(tokens[kind] + "\n");
