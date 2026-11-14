const axios = require("axios").default;
const jmespath = require("jmespath");
const logger = require("../common/logs");
const ttlCache = require("../common/ttlCache");
const { SYMBOL_PATTERN, normalizeSymbol, basketMaxSymbols } = require("../common/symbols");
const { getEquityQuotes } = require("../common/equityQuotes");

let currencyFutList = null;
let equityFutList = null;
let indicesFutList = null;
let mktLots = null;
let mktLotsFetchedAt = 0;
const MKT_LOTS_TTL_MS = 24 * 60 * 60 * 1000;
let lastupdated = null;
let nseCookies = null;
let nseCookieFetchedAt = 0;
const NSE_HOME = "https://www.nseindia.com/";
const COOKIE_TTL_MS = 10 * 60 * 1000;
const NSE_REQUEST_TIMEOUT_MS = 15000;
const NSE_MAX_ATTEMPTS = 3;
const NSE_RETRY_BASE_DELAY_MS = 750;
const NSE_RETRIABLE_CODES = new Set([
  "ECONNABORTED",
  "ETIMEDOUT",
  "ECONNRESET",
  "ECONNREFUSED",
  "EPIPE",
  "ENOTFOUND",
  "EAI_AGAIN",
  "EPROTO",
  "ERR_NETWORK",
]);

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function clearNseSession() {
  nseCookies = null;
  nseCookieFetchedAt = 0;
}

function isRetriableAxiosError(error) {
  if (!error) {
    return false;
  }
  if (NSE_RETRIABLE_CODES.has(error.code)) {
    return true;
  }
  if (/timeout/i.test(error.message || "")) {
    return true;
  }
  const status = error?.response?.status;
  return status === 403 || status === 429 || (status >= 500 && status < 600);
}

const BROWSER_HEADERS = {
  "User-Agent":
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36",
  "Accept-Language": "en-US,en;q=0.9",
  "Accept-Encoding": "gzip, deflate, br",
  Connection: "keep-alive",
  "Upgrade-Insecure-Requests": "1",
  "Sec-Fetch-Dest": "document",
  "Sec-Fetch-Mode": "navigate",
  "Sec-Fetch-Site": "none",
  "Sec-Fetch-User": "?1",
  "sec-ch-ua":
    '"Chromium";v="122", "Not(A:Brand";v="24", "Google Chrome";v="122"',
  "sec-ch-ua-mobile": "?0",
  "sec-ch-ua-platform": '"Windows"',
};



module.exports = {
  Maps: {
    getAllTradeType: "trades[?!isexit].tradetype",
  },
  Get: async function (portfolio, startegy, action) {
    this.setCacheObject(`"action"`, action);
    if (action == "init") {
      if (!lastupdated) {
        lastupdated = new Date();
      } else {
        lastupdated = new Date(lastupdated);
      }
      let now = Date.now();
      let totalHourDiff = Math.abs(now - lastupdated) / 36e5;

      //||      totalHourDiff > 24
      if (
        !equityFutList ||
        !indicesFutList ||
        !currencyFutList
      ) {
        if (!indicesFutList) {
          logger.info(`Getting Indices List`);
          indicesFutList = await this.GetIndicesList();
        }
        if (!currencyFutList) {
          logger.info(`Getting Currency Futures`);
          currencyFutList = await this.GetCurrencyFuture();
        }
        if (!equityFutList) {
          logger.info(`Getting Equity Futures`);
          equityFutList = await this.GetEquitiesFuturesList();
          logger.info(`Got Equity Futures`);
        }
        lastupdated = now;
      }
      await this.ensureMktLots();
      let result = [];
      const indices = [
        { name: "NIFTY", lotsize: 65 },
        { name: "BANKNIFTY", lotsize: 30 },
        { name: "FINNIFTY", lotsize: 60 },
      ];
      indices.forEach((item) => {
        result.push({
          ...item,
          lotsize: this.getLotSize(item.name) || item.lotsize,
          symboltype: "Indices",
          istradeble: true,
        });
      });
      if (equityFutList) {
        equityFutList.forEach((item) => {
          result.push({
            name: item,
            lotsize: this.getLotSize(item) || 0,
            symboltype: "Equity",
            istradeble: true,
          });
        });
      }
      if (currencyFutList) {
        currencyFutList.data.forEach((item) => {
          result.push({
            name: `${item.unit}INR`,
            lotsize: 1000,
            symboltype: "Currency",
            istradeble: true,
          });
        });
      }
      return result;
    } else {
      let symboltype = (startegy.symboltype || "").toLowerCase().trim();
      if (symboltype == "equity" && startegy.ismultiplesymbol) {
        return this.refreshBasket(startegy, action);
      }
      let symbol = this.resolveSymbol(startegy);
      let allTradeType = this.getTradeTypes(startegy) || [];
      let hasEquity =
        allTradeType.includes("Equity") || allTradeType.includes("Stock");
      let hasFutures = allTradeType.includes("Future");
      let hasOptions =
        allTradeType.includes("Call") || allTradeType.includes("Put");

      logger.info("NSE quote request", {
        action,
        symboltype,
        symbol: symbol || "(empty)",
        strategyId: startegy?._id,
        strategyName: startegy?.name,
        tradeCount: Array.isArray(startegy?.trades) ? startegy.trades.length : 0,
        tradeTypes: allTradeType,
        hasEquity,
        hasFutures,
        hasOptions,
        expiry: startegy?.expiry || null,
      });

      if (!symbol) {
        logger.warn(
          "NSE skip: strategy has no symbol. Set Symbol Type and Symbol before refreshing LTP.",
          {
            action,
            symboltype,
            strategyId: startegy?._id,
            strategyName: startegy?.name,
          }
        );
        return startegy;
      }

      if (symboltype == "equity") {
        let equityData = null;
        if (hasEquity) {
          equityData = await this.GetEquitiyDetail(symbol);
          if (!equityData) {
            logger.warn("NSE equity quote returned no data", { symbol, action });
          }
          startegy = this.bindEquityData(startegy, equityData, action);
        }
        if (hasFutures) {
          equityData = await this.GetEquityFuture(symbol);
          logger.debug("equityData Futures:", equityData ? "present" : "null");
        }
        if (hasOptions) {
          equityData = await this.GetEquityOptionChain(symbol);
          logger.debug("equityData Option:", equityData ? "present" : "null");
          startegy = this.bindOptionData(startegy, equityData, action);
        }
        return startegy;
      }

      if (symboltype == "indices") {
        let nseData = null;
        if (hasFutures) {
          const futuresData = await this.GetIndicesFutures(symbol);
          const quote = this.bindIndexFutureData(startegy, futuresData, action, symbol);
          if (!quote && ["updateltp", "updateexit", "updateall"].includes(action)) {
            startegy.quoteError = `Could not refresh ${symbol} futures for expiry ${startegy.expiry || "not set"}. Existing prices were kept.`;
          }
        }
        if (hasOptions) {
          nseData = await this.GetIndicesOptionChain(
            symbol,
            this.formatDate(startegy.expiry)
          );
          startegy = this.bindOptionData(startegy, nseData, action);
          if (action == "getexpiries") {
            startegy = this.bindExpiriesData(startegy, nseData);
          }
        }
        return startegy;
      }

      if (symboltype == "currency") {
        if (hasFutures) {
          let currencyData = await this.GetCurrencyFuture();
          startegy = this.bindCurrencyData(startegy, currencyData, action, symbol);
        }
        if (hasOptions) {
          let nseData = await this.GetCurrencyOptionChain(symbol);
          startegy = this.bindOptionData(startegy, nseData, action);
        }
        return startegy;
      }

      logger.warn("NSE skip: unsupported symboltype", {
        symboltype,
        symbol,
        action,
      });
      return startegy;
    }
  },
  resolveSymbol: function (startegy) {
    const direct = (startegy?.symbol || "").toString().trim();
    if (direct) {
      return direct;
    }
    const trades = Array.isArray(startegy?.trades) ? startegy.trades : [];
    for (const trade of trades) {
      if (trade?.isexit) {
        continue;
      }
      const fromTrade = (trade.symbol || "").toString().trim();
      if (fromTrade) {
        logger.info("NSE symbol resolved from trade", {
          symbol: fromTrade,
          tradetype: trade.tradetype,
          tradeId: trade._id,
        });
        return fromTrade;
      }
    }
    return "";
  },
  buildNseUrl: function (template, equity) {
    if (!template) {
      logger.error("NSE URL template missing from config");
      return null;
    }
    if (!equity || !String(equity).trim()) {
      logger.error("NSE URL build skipped: empty symbol parameter", {
        template,
      });
      return null;
    }
    const encoded = encodeURIComponent(String(equity).trim().toUpperCase());
    return template.replace("PARAMETER", encoded);
  },
  GetEquitiyDetail: async function (equity) {
    const symbol = String(equity || "").trim().toUpperCase();
    if (!symbol) {
      logger.error("GetEquitiyDetail skipped: empty equity symbol");
      return null;
    }
    const url = this.buildNseUrl(global.appConfig.nseEquitiesApi, symbol);
    const raw = await this.getData(url, {
      referer: `https://www.nseindia.com/get-quotes/equity?symbol=${encodeURIComponent(symbol)}`,
      warmPath: `/get-quotes/equity?symbol=${encodeURIComponent(symbol)}`,
    });
    return this.normalizeEquityQuote(raw, symbol);
  },
  normalizeEquityQuote: function (data, symbol) {
    if (!data) {
      return null;
    }
    if (data.priceInfo && data.priceInfo.lastPrice != null) {
      return data;
    }
    const row = Array.isArray(data.equityResponse)
      ? data.equityResponse[0]
      : null;
    if (!row) {
      logger.warn("NSE equity quote: unexpected payload shape", {
        symbol,
        keys: Object.keys(data),
      });
      return data;
    }
    const lastPrice =
      row.orderBook?.lastPrice ??
      row.tradeInfo?.lastPrice ??
      row.metaData?.closePrice ??
      row.metaData?.previousClose ??
      row.priceInfo?.lastPrice;
    if (lastPrice == null || Number.isNaN(Number(lastPrice))) {
      logger.warn("NSE equity quote: lastPrice missing in NextApi payload", {
        symbol,
        hasOrderBook: !!row.orderBook,
        hasTradeInfo: !!row.tradeInfo,
      });
    } else {
      logger.info("NSE equity quote ok", {
        symbol,
        lastPrice: Number(lastPrice),
        company: row.metaData?.companyName,
      });
    }
    return {
      ...data,
      priceInfo: {
        ...(row.priceInfo || {}),
        lastPrice: lastPrice != null ? Number(lastPrice) : null,
        open: row.metaData?.open,
        previousClose: row.metaData?.previousClose,
        close: row.metaData?.closePrice,
        dayHigh: row.metaData?.dayHigh,
        dayLow: row.metaData?.dayLow,
      },
      info: row.metaData || { symbol },
    };
  },
  GetMRKTLot: async function () {
    return this.getData(global.appConfig.nseMktLots);
  },
  parseMktLots: function (csv) {
    if (typeof csv !== "string" || !csv.trim()) {
      return null;
    }
    const lines = csv.split(/\r?\n/).map((l) => l.split(",").map((c) => c.trim()));
    const headerIndex = lines.findIndex((c) => (c[1] || "").toUpperCase() === "SYMBOL");
    if (headerIndex < 0) {
      return null;
    }
    const months = lines[headerIndex].slice(2);
    const result = {};
    lines.slice(headerIndex + 1).forEach((cells) => {
      const symbol = (cells[1] || "").toUpperCase();
      if (!symbol || symbol === "SYMBOL") {
        return;
      }
      const byMonth = {};
      let lotsize = 0;
      months.forEach((month, i) => {
        const value = Number(cells[i + 2]);
        if (month && value > 0) {
          byMonth[month.toUpperCase()] = value;
          if (!lotsize) {
            lotsize = value;
          }
        }
      });
      if (lotsize) {
        result[symbol] = { lotsize, byMonth };
      }
    });
    return Object.keys(result).length ? result : null;
  },
  ensureMktLots: async function () {
    if (mktLots && Date.now() - mktLotsFetchedAt < MKT_LOTS_TTL_MS) {
      return mktLots;
    }
    if (!global.appConfig?.nseMktLots) {
      return mktLots;
    }
    try {
      logger.info("Getting Lot size");
      const parsed = this.parseMktLots(await this.GetMRKTLot());
      if (parsed) {
        mktLots = parsed;
        mktLotsFetchedAt = Date.now();
        logger.info("Got Lot size", { symbols: Object.keys(parsed).length });
      } else {
        logger.warn("Lot size file returned no usable rows");
      }
    } catch (error) {
      logger.warn("Lot size fetch failed", { message: error.message });
    }
    return mktLots;
  },
  getLotSize: function (symbol, expiry) {
    const entry = mktLots?.[(symbol || "").toUpperCase().trim()];
    if (!entry) {
      return 0;
    }
    const match = /^(\d{4})-(\d{2})/.exec(expiry || "");
    if (match) {
      const months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
      const key = `${months[Number(match[2]) - 1]}-${match[1].slice(2)}`;
      if (entry.byMonth[key]) {
        return entry.byMonth[key];
      }
    }
    return entry.lotsize;
  },
  GetIndicesList: async function () {
    const url = global.appConfig.nseIndicesListApi;
    return this.getData(url);
  },
  GetIndicesFutures: async function (indices) {
    const symbol = encodeURIComponent(indices);
    const url = `https://www.nseindia.com/api/NextApi/apiClient/GetQuoteApi?functionName=getSymbolDerivativesData&symbol=${symbol}`;
    return this.getData(url, { warmPath: `/get-quotes/derivatives?symbol=${symbol}` });
  },
  GetIndicesOptionChain: async function (indices, date) {
    const base = this.buildNseUrl(
      global.appConfig.nseIndicesOptionsApi,
      indices
    );
    if (!base) {
      return null;
    }
    const url = base.replace("DATE", date ?? "");
    return this.getData(url);
  },
  GetEquitiesFuturesList: async function () {
    return this.getData(global.appConfig.nseEquitiesFuturesListApi);
  },
  GetEquityFuture: async function (equity) {
    const url = this.buildNseUrl(
      global.appConfig.nseEquitiesFuturesApi,
      equity
    );
    return this.getData(url);
  },
  GetEquityOptionChain: async function (equity) {
    const url = this.buildNseUrl(
      global.appConfig.nseEquitiesOptionsApi,
      equity
    );
    return this.getData(url);
  },
  GetCurrencyFuture: async function () {
    const url = global.appConfig.nseCurrencyFuturesListApi2;
    return this.getData(url);
  },
  GetCurrencyOptionChain: async function (symbol) {
    const url = this.buildNseUrl(
      global.appConfig.nseCurrencyOptionsApi,
      symbol
    );
    return this.getData(url);
  },
  bindIndexFutureData(startegy, inputData, action, symbol) {
    const expiry = /^\d{4}-\d{2}-\d{2}$/.test(startegy.expiry || "")
      ? this.formatDate(startegy.expiry)
      : null;
    const quote = expiry && Array.isArray(inputData?.data)
      ? inputData.data.find((item) =>
          item.instrumentType === "FUTIDX" &&
          String(item.underlying || "").toUpperCase() === symbol.toUpperCase() &&
          String(item.expiryDate || "").toLowerCase() === expiry.toLowerCase() &&
          item.lastPrice != null && Number.isFinite(Number(item.lastPrice)) && Number(item.lastPrice) > 0
        )
      : null;
    if (!quote) return false;
    const price = Number(quote.lastPrice);
    startegy.trades.forEach((trade) => {
      if (trade.tradetype !== "Future") return;
      if (action === "updateltp" || action === "updateexit" || action === "updateall") {
        trade.lasttradedprice = price;
        if (action === "updateall" || (action === "updateexit" && trade.isexit)) {
          trade.price = price;
        }
      }
    });
    return true;
  },
  bindEquityData(startegy, inputData, action) {
    if (!inputData) {
      logger.warn("bindEquityData skipped: no NSE payload");
      return startegy;
    }
    startegy.trades.forEach((trade) => {
      let selector = "priceInfo";
      let nseDataSelected = this.getObject(inputData, selector);
      if (nseDataSelected) {
        if (action == "updateltp") {
          trade.lasttradedprice = nseDataSelected.lastPrice;
        } else if (action == "updateexit") {
          trade.lasttradedprice = nseDataSelected.lastPrice;
          if (trade.isexit) {
            trade.price = nseDataSelected.lastPrice;
          }
        } else if (action == "updateall") {
          trade.price = trade.lasttradedprice = nseDataSelected.lastPrice;
        }
      } else {
        logger.debug("bindEquityData: priceInfo missing for trade", {
          tradeId: trade._id,
          tradetype: trade.tradetype,
        });
      }
    });
    return startegy;
  },
  refreshBasket: async function (startegy, action) {
    const trades = Array.isArray(startegy?.trades) ? startegy.trades : [];
    const symbols = [];
    const seen = new Set();
    const invalid = [];
    trades.forEach((trade) => {
      const symbol = normalizeSymbol(trade.symbol);
      if (!symbol || seen.has(symbol)) {
        return;
      }
      seen.add(symbol);
      if (SYMBOL_PATTERN.test(symbol)) {
        symbols.push(symbol);
      } else {
        invalid.push(symbol);
      }
    });
    const limit = basketMaxSymbols();
    logger.info("NSE basket quote request", {
      action,
      strategyId: startegy?._id,
      strategyName: startegy?.name,
      tradeCount: trades.length,
      symbolCount: symbols.length,
    });
    if (!symbols.length) {
      startegy.quoteError = "Add stocks to this basket before refreshing prices.";
      return startegy;
    }
    if (symbols.length > limit) {
      startegy.quoteError = `This basket has ${symbols.length} stocks. Prices refresh for at most ${limit} at a time.`;
      return startegy;
    }
    const quotes = await getEquityQuotes(symbols);
    const priceMap = {};
    const missing = [...invalid];
    quotes.forEach((q) => {
      if (q.lastPrice) {
        priceMap[q.symbol] = q.lastPrice;
      } else {
        missing.push(q.symbol);
      }
    });
    startegy = this.bindBasketEquityData(startegy, priceMap, action);
    if (missing.length) {
      startegy.quoteError = `No NSE price for ${missing.length} of ${symbols.length + invalid.length} stocks: ${missing.join(", ")}. Their existing prices were kept.`;
    }
    return startegy;
  },
  bindBasketEquityData(startegy, priceMap, action) {
    startegy.trades.forEach((trade) => {
      const lastPrice = priceMap[normalizeSymbol(trade.symbol)];
      if (!lastPrice) {
        return;
      }
      if (action == "updateltp") {
        trade.lasttradedprice = lastPrice;
      } else if (action == "updateexit") {
        trade.lasttradedprice = lastPrice;
        if (trade.isexit) {
          trade.price = lastPrice;
        }
      } else if (action == "updateall") {
        trade.price = trade.lasttradedprice = lastPrice;
      }
    });
    return startegy;
  },
  bindCurrencyData(startegy, inputData, action, symbol) {
    if (!inputData?.data) {
      logger.warn("bindCurrencyData skipped: no NSE payload", { symbol });
      return startegy;
    }
    const unit = String(symbol || "").trim().toUpperCase().replace(/INR$/, "");
    const row = inputData.data.find(
      (item) => (item.unit || "").toUpperCase() === unit
    );
    if (!row || row.rate == null || Number.isNaN(Number(row.rate))) {
      logger.warn("NSE currency quote: rate missing", { symbol, unit });
      return startegy;
    }
    const lastPrice = Number(row.rate);
    startegy.trades.forEach((trade) => {
      if (action == "updateltp") {
        trade.lasttradedprice = lastPrice;
      } else if (action == "updateexit") {
        trade.lasttradedprice = lastPrice;
        if (trade.isexit) {
          trade.price = lastPrice;
        }
      } else if (action == "updateall") {
        trade.price = trade.lasttradedprice = lastPrice;
      }
    });
    return startegy;
  },
  bindOptionData(startegy, inputData, action) {
    if (!inputData) {
      logger.warn("bindOptionData skipped: no NSE payload", {
        strategyId: startegy?._id,
        symbol: startegy?.symbol,
      });
      return startegy;
    }
    startegy.trades.forEach((trade) => {
      if (trade.tradetype !== "Call" && trade.tradetype !== "Put") return;
      logger.debug("bindOptionData", {
        expiryRaw: startegy.expiry,
        expiryFormatted: this.formatDate(startegy.expiry),
        strike: trade.selectedstrike,
        tradetype: trade.tradetype,
      });
      const expiry = this.formatDate(startegy.expiry);
      let selector =
        "records.data[? (expiryDate==`" +
        expiry +
        "` || expiryDates==`" +
        expiry +
        "`) && strikePrice == `" +
        trade.selectedstrike +
        "`]." +
        (trade.tradetype == "Call" ? "CE" : "PE");
      logger.debug("JMESPath selector:", selector);
      let nseDataSelected = this.getObject(inputData, selector);
      if (nseDataSelected && nseDataSelected[0]?.lastPrice) {
        if (action == "updateltp") {
          trade.lasttradedprice = nseDataSelected[0].lastPrice;
        } else if (action == "updateexit") {
          trade.lasttradedprice = nseDataSelected[0].lastPrice;
          if (trade.isexit) {
            trade.price = nseDataSelected[0].lastPrice;
          }
        } else if (action == "updateall") {
          trade.price = trade.lasttradedprice = nseDataSelected[0].lastPrice;
        }
      }
    });
    return startegy;
  },
  bindExpiriesData(startegy, inputData) {
    let selector = 'records.expiryDates[*].{"name": @ }';
    let nseDataSelected = this.getObject(inputData, selector);
    startegy.expiries = nseDataSelected;
    return startegy;
  },


  parseSetCookieHeader: function (setCookie) {
    if (!setCookie || !setCookie.length) {
      return "";
    }
    return setCookie
      .map((c) => String(c).split(";")[0].trim())
      .filter(Boolean)
      .join("; ");
  },

  mergeCookies: function (existing, setCookie) {
    const map = {};
    String(existing || "")
      .split(";")
      .map((p) => p.trim())
      .filter(Boolean)
      .forEach((pair) => {
        const i = pair.indexOf("=");
        if (i > 0) {
          map[pair.slice(0, i)] = pair.slice(i + 1);
        }
      });
    this.parseSetCookieHeader(setCookie)
      .split(";")
      .map((p) => p.trim())
      .filter(Boolean)
      .forEach((pair) => {
        const i = pair.indexOf("=");
        if (i > 0) {
          map[pair.slice(0, i)] = pair.slice(i + 1);
        }
      });
    return Object.keys(map)
      .map((k) => `${k}=${map[k]}`)
      .join("; ");
  },

  ensureNseSession: async function (warmPath) {
    const now = Date.now();
    if (nseCookies && now - nseCookieFetchedAt < COOKIE_TTL_MS) {
      logger.debug("NSE session: using cached cookies");
      return nseCookies;
    }
    try {
      logger.info("NSE session: warming home page");
      const home = await axios.get(NSE_HOME, {
        timeout: NSE_REQUEST_TIMEOUT_MS,
        headers: {
          ...BROWSER_HEADERS,
          Accept:
            "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8",
        },
        validateStatus: () => true,
        maxRedirects: 5,
      });
      logger.info("NSE session home status", {
        status: home.status,
        cookieCount: (home.headers["set-cookie"] || []).length,
      });
      let cookie = this.parseSetCookieHeader(home.headers["set-cookie"]);

      if (warmPath) {
        const warmUrl = warmPath.startsWith("http")
          ? warmPath
          : `https://www.nseindia.com${warmPath}`;
        logger.info("NSE session: warming quote page", { warmUrl });
        const warm = await axios.get(warmUrl, {
          timeout: NSE_REQUEST_TIMEOUT_MS,
          headers: {
            ...BROWSER_HEADERS,
            Accept:
              "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            Referer: NSE_HOME,
            Cookie: cookie,
            "Sec-Fetch-Site": "same-origin",
          },
          validateStatus: () => true,
          maxRedirects: 5,
        });
        cookie = this.mergeCookies(cookie, warm.headers["set-cookie"]);
        logger.info("NSE session warm status", {
          status: warm.status,
          cookieCount: cookie ? cookie.split(";").length : 0,
        });
      }

      if (!cookie) {
        logger.warn("NSE session: no usable cookies after warm-up");
        return null;
      }
      nseCookies = cookie;
      nseCookieFetchedAt = now;
      logger.info("NSE session: cookies ready", {
        names: cookie
          .split(";")
          .map((p) => p.split("=")[0].trim())
          .filter(Boolean),
      });
      return nseCookies;
    } catch (error) {
      logger.error("NSE session warm-up failed", {
        status: error?.response?.status,
        message: error?.message,
      });
      return null;
    }
  },

  getData: async function (url, options) {
    if (!url) {
      logger.error("NSE getData skipped: url is empty or null");
      return null;
    }
    if (/symbol=$|symbol=&/.test(url) || url.includes("symbol=%20")) {
      logger.error("NSE getData skipped: empty symbol in url", { url });
      return null;
    }

    const self = this;
    return ttlCache.getOrFetch(url, async () => {
      logger.info("NSE fetch:", url);
      return self.fetchFromNse(url, 0, options || {});
    });
  },

  fetchFromNse: async function (url, attempt, options) {
    options = options || {};
    const attemptNo = Number.isInteger(attempt) ? attempt : attempt ? 1 : 0;
    try {
      const cookies = await this.ensureNseSession(options.warmPath);
      const headers = {
        ...BROWSER_HEADERS,
        Accept: "application/json, text/plain, */*",
        Referer: options.referer || NSE_HOME,
        "Sec-Fetch-Dest": "empty",
        "Sec-Fetch-Mode": "cors",
        "Sec-Fetch-Site": "same-origin",
        "X-Requested-With": "XMLHttpRequest",
      };
      if (cookies) {
        headers.Cookie = cookies;
      }

      const response = await axios.get(url, {
        timeout: NSE_REQUEST_TIMEOUT_MS,
        headers,
        validateStatus: () => true,
        maxRedirects: 5,
      });

      if (response.headers["set-cookie"]) {
        nseCookies = this.mergeCookies(
          nseCookies,
          response.headers["set-cookie"]
        );
        nseCookieFetchedAt = Date.now();
      }

      if (response.status >= 200 && response.status < 300) {
        if (attemptNo > 0) {
          logger.info("NSE fetch ok after retry", {
            url,
            status: response.status,
            attempt: attemptNo + 1,
          });
        } else {
          logger.debug("NSE fetch ok", {
            url,
            status: response.status,
            hasData: !!response.data,
          });
        }
        return response.data;
      }

      const retriableStatus =
        response.status === 403 ||
        response.status === 429 ||
        (response.status >= 500 && response.status < 600);

      logger.error("NSE fetch failed", {
        url,
        status: response.status,
        attempt: attemptNo + 1,
        maxAttempts: NSE_MAX_ATTEMPTS,
        retriable: retriableStatus,
        data:
          typeof response.data === "string"
            ? response.data.slice(0, 220)
            : response.data,
      });

      if (retriableStatus && attemptNo < NSE_MAX_ATTEMPTS - 1) {
        if (response.status === 403 || response.status === 429) {
          clearNseSession();
        }
        const delay = NSE_RETRY_BASE_DELAY_MS * (attemptNo + 1);
        logger.warn("NSE retrying after HTTP error", {
          url,
          status: response.status,
          nextAttempt: attemptNo + 2,
          delayMs: delay,
        });
        await sleep(delay);
        return this.fetchFromNse(url, attemptNo + 1, options);
      }
      return null;
    } catch (e) {
      const retriable = isRetriableAxiosError(e);
      logger.error("NSE fetch exception", {
        url,
        status: e?.response?.status,
        code: e?.code,
        message: e?.message,
        attempt: attemptNo + 1,
        maxAttempts: NSE_MAX_ATTEMPTS,
        retriable,
      });
      if (retriable && attemptNo < NSE_MAX_ATTEMPTS - 1) {
        const isTimeout =
          e?.code === "ECONNABORTED" ||
          e?.code === "ETIMEDOUT" ||
          /timeout/i.test(e?.message || "");
        if (isTimeout || e?.response?.status === 403) {
          clearNseSession();
        }
        const delay = NSE_RETRY_BASE_DELAY_MS * (attemptNo + 1);
        logger.warn("NSE retrying after exception", {
          url,
          message: e?.message,
          nextAttempt: attemptNo + 2,
          delayMs: delay,
          sessionCleared: isTimeout || e?.response?.status === 403,
        });
        await sleep(delay);
        return this.fetchFromNse(url, attemptNo + 1, options);
      }
      return null;
    }
  },
  getTradeTypes: function (startegy) {
    var _result = this.getObject(startegy, this.Maps.getAllTradeType);
    logger.debug("GetTradeTypes:", _result);
    return Array.isArray(_result) ? _result : [];
  },
  getObject: function (inputData, selector) {
    return jmespath.search(inputData, selector);
  },
  setCacheObject: (key, value) => {
    logger.info("Setting cache value for:", key, "and value is:", value);
  },
  GetLastThursdayOfMonth: (year, month) => {
    if (!year) {
      var _curretDate = new Date();
      year = _curretDate.getFullYear();
      month = _curretDate.getMonth() + 1;
    }
    var lastDay = new Date(year, month, 0);
    if (lastDay.getDay() < 4) {
      lastDay.setDate(lastDay.getDate() - 6);
    }
    lastDay.setDate(lastDay.getDate() - (lastDay.getDay() - 4));
    return lastDay;
  },
  formatDate: (dateString) => {
    logger.info("dateString:>>", dateString);
    if (!dateString) {
      dateString = this.GetLastThursdayOfMonth(null, null);
    }
    var dateArray = dateString.split("-");
    var year = dateArray[0];
    var month = dateArray[1];
    var day = dateArray[2];

    var months = [
      "Jan", "Feb", "Mar", "Apr",
      "May", "Jun", "Jul", "Aug",
      "Sep", "Oct", "Nov", "Dec"
    ];

    return day + "-" + months[Number(month) - 1] + "-" + year;
  },
  getCacheObject: (key) => {

  },







};
