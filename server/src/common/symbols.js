const SYMBOL_PATTERN = /^[A-Z0-9&_.-]{1,20}$/;
const DEFAULT_SPLITPLAN_MAX_ITEMS = 32;
const DEFAULT_BASKET_MAX_SYMBOLS = 200;

function normalizeSymbol(value) {
  return String(value || "")
    .trim()
    .toUpperCase()
    .replace(/^(NSE|BSE):/, "")
    .replace(/\.(NS|BO)$/, "")
    .replace(/-(EQ|BE|BZ|SM|ST)$/, "");
}

function positiveOrZero(value) {
  const n = Number(value);
  return Number.isFinite(n) && n > 0 ? n : 0;
}

function splitPlanMaxItems() {
  const n = Number(global.appConfig && global.appConfig.splitPlanMaxItems);
  return Number.isInteger(n) && n > 0 ? n : DEFAULT_SPLITPLAN_MAX_ITEMS;
}

function basketMaxSymbols() {
  const n = Number(global.appConfig && global.appConfig.basketMaxSymbols);
  return Number.isInteger(n) && n > 0 ? n : DEFAULT_BASKET_MAX_SYMBOLS;
}

module.exports = { SYMBOL_PATTERN, normalizeSymbol, positiveOrZero, splitPlanMaxItems, basketMaxSymbols };
