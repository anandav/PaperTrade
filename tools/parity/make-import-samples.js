const fs = require("fs");
const path = require("path");
const { loadEnv, ensureDir } = require("./lib/env");

const env = loadEnv();
const dir = env.PARITY_IMPORT_DIR;
if (!dir) {
  console.error("Set PARITY_IMPORT_DIR in tools/parity/local.env first.");
  process.exit(1);
}
ensureDir(dir);

const maxMb = Number(env.DOCIMPORT_MAX_MB || 5);

const holdings = [
  "Instrument,Qty.,Avg. cost,LTP,Cur. val,P&L",
  "INFY,10,1450.50,1510.20,15102.00,597.00",
  "TCS,4,3500.00,3620.10,14480.40,480.40",
  "INFY,5,1480.00,1510.20,7551.00,151.00",
  "HDFCBANK,12,1600.25,1655.00,19860.00,657.00",
  "M&M,3,2800.00,2950.00,8850.00,450.00",
].join("\n");

const positions = [
  "Product,Instrument,Qty.,Avg.,LTP,P&L",
  "NRML,NIFTY26DEC25000CE,75,120.50,135.00,1087.50",
  "NRML,NIFTY26DEC24500PE,-75,80.00,70.00,750.00",
  "NRML,BANKNIFTY26DECFUT,30,53000.00,53250.00,7500.00",
  "CNC,INFY,10,1450.50,1510.20,597.00",
].join("\n");

const files = {
  "holdings.csv": holdings,
  "positions.csv": positions,
  "unsupported.bin": Buffer.from([0x00, 0x01, 0x02, 0x03, 0xff, 0xfe, 0x00, 0x00, 0x10, 0x20]),
  "toolarge.csv": Buffer.alloc((maxMb + 1) * 1024 * 1024, "A,1\n"),
};

for (const [name, content] of Object.entries(files)) {
  fs.writeFileSync(path.join(dir, name), content);
  console.log(`wrote ${path.join(dir, name)}`);
}
console.log("Add holdings.xlsx, holdings.pdf, positions.pdf and protected.pdf by hand (exported from a broker, password-protected for protected.pdf).");
