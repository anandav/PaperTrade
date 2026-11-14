const logger = require("./logs");

const DEFAULT_CONCURRENCY = 4;

async function fetchQuote(nse, symbol) {
  try {
    const data = await nse.GetEquitiyDetail(symbol);
    const lastPrice = data && data.priceInfo ? Number(data.priceInfo.lastPrice) : NaN;
    if (!Number.isFinite(lastPrice) || lastPrice <= 0) {
      return { symbol, lastPrice: null, error: "No NSE price found for this symbol." };
    }
    return {
      symbol,
      lastPrice,
      companyName: (data.info && data.info.companyName) || "",
    };
  } catch (err) {
    logger.warn("Equity quote failed", { symbol, message: err && err.message });
    return { symbol, lastPrice: null, error: "Could not reach NSE for this symbol." };
  }
}

async function getEquityQuotes(symbols, options) {
  const nse = require("../dataprovidercontroller/nse");
  const concurrency = (options && options.concurrency) || DEFAULT_CONCURRENCY;
  const quotes = [];
  for (let i = 0; i < symbols.length; i += concurrency) {
    const batch = symbols.slice(i, i + concurrency);
    quotes.push(...(await Promise.all(batch.map((s) => fetchQuote(nse, s)))));
  }
  return quotes;
}

module.exports = { getEquityQuotes };
