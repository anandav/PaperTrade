const EPSILON = 1e-9;

export const BASKET_MAX_SYMBOLS = 200;

function num(value) {
  const n = Number(value);
  return Number.isFinite(n) ? n : 0;
}

function tradeOrder(a, b) {
  const oa = num(a.order);
  const ob = num(b.order);
  if (oa !== ob) {
    return oa - ob;
  }
  return new Date(a.createdon || 0) - new Date(b.createdon || 0);
}

export function basketSymbol(trade) {
  return String((trade && trade.symbol) || "").trim().toUpperCase();
}

function holdingFor(symbol, trades) {
  const sorted = [...trades].sort(tradeOrder);
  let position = 0;
  let avg = 0;
  let realized = 0;
  let buyQty = 0;
  let sellQty = 0;
  let ltp = 0;

  sorted.forEach((trade) => {
    const qty = Math.abs(num(trade.quantity));
    const price = num(trade.price);
    if (num(trade.lasttradedprice) > 0) {
      ltp = num(trade.lasttradedprice);
    }
    if (!qty) {
      return;
    }
    const signed = trade.buyorsell === "Sell" ? -qty : qty;
    if (signed > 0) {
      buyQty += qty;
    } else {
      sellQty += qty;
    }
    if (Math.abs(position) < EPSILON || Math.sign(position) === Math.sign(signed)) {
      const total = Math.abs(position) + qty;
      avg = (Math.abs(position) * avg + qty * price) / total;
      position += signed;
      return;
    }
    const closing = Math.min(qty, Math.abs(position));
    realized += closing * (price - avg) * Math.sign(position);
    position += signed;
    if (Math.abs(position) < EPSILON) {
      position = 0;
      avg = 0;
    } else if (Math.sign(position) === Math.sign(signed)) {
      avg = price;
    }
  });

  const openQty = position;
  const invested = Math.abs(openQty) * avg;
  const priced = ltp > 0 && openQty !== 0;
  const value = priced ? openQty * ltp : 0;
  const unrealized = priced ? openQty * (ltp - avg) : 0;
  const unrealizedPercent = priced && avg > 0 ? (unrealized / invested) * 100 : 0;

  return {
    symbol,
    trades: sorted,
    tradeCount: sorted.length,
    buyQty,
    sellQty,
    openQty,
    avg,
    ltp,
    invested,
    value,
    unrealized,
    unrealizedPercent,
    realized,
    pnl: realized + unrealized,
    isOpen: openQty !== 0,
  };
}

export function groupHoldings(trades) {
  const groups = new Map();
  (Array.isArray(trades) ? trades : []).forEach((trade) => {
    const symbol = basketSymbol(trade);
    if (!symbol) {
      return;
    }
    if (!groups.has(symbol)) {
      groups.set(symbol, []);
    }
    groups.get(symbol).push(trade);
  });
  return [...groups.entries()].map(([symbol, list]) => holdingFor(symbol, list));
}

export function basketTotals(rows, excluded) {
  const skip = excluded instanceof Set ? excluded : new Set(excluded || []);
  const totals = {
    stocks: 0,
    openStocks: 0,
    unpriced: 0,
    invested: 0,
    value: 0,
    unrealized: 0,
    realized: 0,
    pnl: 0,
    pnlPercent: 0,
  };
  rows.forEach((row) => {
    if (skip.has(row.symbol)) {
      return;
    }
    totals.stocks += 1;
    if (row.isOpen) {
      totals.openStocks += 1;
      if (row.ltp > 0) {
        totals.invested += row.invested;
        totals.value += row.value;
      } else {
        totals.unpriced += 1;
      }
    }
    totals.unrealized += row.unrealized;
    totals.realized += row.realized;
  });
  totals.pnl = totals.unrealized + totals.realized;
  totals.pnlPercent = totals.invested > 0 ? (totals.unrealized / totals.invested) * 100 : 0;
  return totals;
}

export function exitTrade(row, order) {
  if (!row.openQty) {
    return null;
  }
  const price = row.ltp > 0 ? row.ltp : row.avg;
  return {
    symbol: row.symbol,
    tradetype: "Equity",
    buyorsell: row.openQty > 0 ? "Sell" : "Buy",
    quantity: Math.abs(row.openQty),
    price,
    lasttradedprice: row.ltp,
    isexit: true,
    note: "Basket exit",
    order,
  };
}

export const BASKET_SORTS = [
  { key: "symbol", label: "Symbol" },
  { key: "openQty", label: "Qty" },
  { key: "avg", label: "Avg" },
  { key: "ltp", label: "LTP" },
  { key: "invested", label: "Invested" },
  { key: "value", label: "Value" },
  { key: "pnl", label: "P&L" },
  { key: "unrealizedPercent", label: "P&L %" },
];

export function sortHoldings(rows, key, dir) {
  const sign = dir === "desc" ? -1 : 1;
  return [...rows].sort((a, b) => {
    if (key === "symbol") {
      return sign * a.symbol.localeCompare(b.symbol);
    }
    const diff = num(a[key]) - num(b[key]);
    return diff ? sign * diff : a.symbol.localeCompare(b.symbol);
  });
}
