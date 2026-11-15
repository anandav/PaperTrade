<template>
  <div class="basket">
    <div class="basket-summary border-b border-gray-300 dark:border-gray-600" role="group" aria-label="Basket totals">
      <div class="sum-cell">
        <span class="sum-label">Stocks</span>
        <span class="sum-value">{{ totals.openStocks }} open / {{ holdings.length }}</span>
      </div>
      <div class="sum-cell">
        <span class="sum-label">Invested</span>
        <span class="sum-value">{{ money(totals.invested) }}</span>
      </div>
      <div class="sum-cell">
        <span class="sum-label">Current value</span>
        <span class="sum-value">{{ money(totals.value) }}</span>
      </div>
      <div class="sum-cell">
        <span class="sum-label">Unrealized</span>
        <span class="sum-value" :class="tone(totals.unrealized)">
          {{ money(totals.unrealized) }}
          <small>{{ percent(totals.pnlPercent) }}</small>
        </span>
      </div>
      <div class="sum-cell">
        <span class="sum-label">Realized</span>
        <span class="sum-value" :class="tone(totals.realized)">{{ money(totals.realized) }}</span>
      </div>
      <div class="sum-cell">
        <span class="sum-label">Total P&amp;L</span>
        <span class="sum-value sum-strong" :class="tone(totals.pnl)">{{ money(totals.pnl) }}</span>
      </div>
    </div>
    <p class="basket-note" v-if="totals.unpriced">
      {{ totals.unpriced }} open {{ totals.unpriced === 1 ? "stock has" : "stocks have" }} no last price yet,
      so {{ totals.unpriced === 1 ? "it is" : "they are" }} left out of invested and value. Refresh prices to include
      {{ totals.unpriced === 1 ? "it" : "them" }}.
    </p>

    <div class="basket-toolbar" v-if="!readonly">
      <form class="add-form" @submit.prevent="onAddStock">
        <input
          class="normal-edit add-symbol"
          v-model="addSymbol"
          placeholder="NSE symbol"
          aria-label="Stock symbol to add"
          autocomplete="off"
        />
        <input
          class="normal-edit add-num"
          v-model="addQty"
          type="number"
          min="1"
          step="1"
          aria-label="Quantity"
          placeholder="Qty"
        />
        <input
          class="normal-edit add-num"
          v-model="addPrice"
          type="number"
          min="0"
          step="0.05"
          aria-label="Buy price, leave empty to use the last price"
          placeholder="Price (LTP)"
        />
        <button class="btn btn-text dark:text-orange-400" type="submit" :disabled="busy">
          <i class="material-icons" aria-hidden="true">add</i>
          <span>Add stock</span>
        </button>
        <button
          class="btn btn-text dark:text-orange-400"
          type="button"
          :aria-expanded="showAddPanel ? 'true' : 'false'"
          @click="showAddPanel = !showAddPanel"
        >
          <i class="material-icons" aria-hidden="true">library_add</i>
          <span>Add many</span>
        </button>
      </form>
      <div class="toolbar-right">
        <input
          class="normal-edit search"
          v-model="search"
          type="search"
          placeholder="Search"
          aria-label="Search stocks"
        />
        <dropdown
          class="inline-block tooltip"
          Tooltip="Refresh prices (LTP)"
          TooltipLocation="bottom end"
          :Icon="busy ? 'hourglass_top' : 'currency_rupee'"
          :Items="LTPAction"
          :Type="`Menu`"
          :MinItem="2"
          @itemclicked="onRefresh"
        />
        <button
          class="btn tooltip"
          type="button"
          aria-label="Exit all open stocks"
          :disabled="busy || !totals.openStocks"
          @click="onExitAll"
        >
          <i class="material-icons" aria-hidden="true">exit_to_app</i>
          <tooltip Value="Exit all open stocks" Location="bottom end" />
        </button>
      </div>
    </div>
    <BasketAddPanel
      v-if="showAddPanel && !readonly"
      :PropStrategy="PropStrategy"
      :Holdings="holdings"
      @close="showAddPanel = false"
      @added="onBulkAdded"
    />
    <p
      v-if="message"
      class="basket-message"
      :class="messageIsError ? 'text-red-700 dark:text-red-400' : 'text-gray-700 dark:text-gray-300'"
      role="status"
    >
      {{ message }}
    </p>
    <p v-if="refreshedOn" class="basket-refreshed">
      Prices refreshed {{ refreshedOn }}
    </p>

    <div class="basket-empty" v-if="!holdings.length">
      No stocks yet. Add one NSE symbol above, or use Add many to paste a list or split an amount.
    </div>

    <div class="basket-scroll" v-else>
      <table class="basket-table w-full text-sm">
        <thead>
          <tr class="text-xs text-right">
            <th class="w-8 text-left">
              <input
                type="checkbox"
                class="mini-checkbox"
                aria-label="Include all stocks in totals"
                :checked="!excluded.length"
                @change="onToggleAll($event.target.checked)"
              />
            </th>
            <th
              v-for="col in columns"
              :key="col.key"
              :class="{ 'text-left': col.key === 'symbol' }"
              :aria-sort="sortKey === col.key ? (sortDir === 'asc' ? 'ascending' : 'descending') : 'none'"
            >
              <button
                type="button"
                class="sort-btn"
                :class="{ 'sort-active': sortKey === col.key }"
                @click="onSort(col.key)"
              >
                {{ col.label }}
                <i
                  v-if="sortKey === col.key"
                  class="material-icons sort-icon"
                  aria-hidden="true"
                >{{ sortDir === "asc" ? "arrow_upward" : "arrow_downward" }}</i>
              </button>
            </th>
            <th class="w-24"></th>
          </tr>
        </thead>
        <tbody v-for="row in visibleRows" :key="row.symbol">
          <tr
            class="holding-row text-right border-t border-gray-300 dark:border-gray-600"
            :class="{ 'is-closed': !row.isOpen, 'is-excluded': isExcluded(row.symbol) }"
          >
            <td class="text-left">
              <input
                type="checkbox"
                class="mini-checkbox"
                :aria-label="'Include ' + row.symbol + ' in totals'"
                :checked="!isExcluded(row.symbol)"
                @change="onToggle(row.symbol)"
              />
            </td>
            <td class="text-left">
              <button
                type="button"
                class="symbol-btn"
                :aria-expanded="expanded === row.symbol ? 'true' : 'false'"
                @click="onExpand(row.symbol)"
              >
                <i class="material-icons" aria-hidden="true">{{
                  expanded === row.symbol ? "expand_more" : "chevron_right"
                }}</i>
                <span class="font-semibold">{{ row.symbol }}</span>
                <span class="trade-count">{{ row.tradeCount }}</span>
              </button>
            </td>
            <td>{{ row.openQty }}</td>
            <td>{{ $filters.decimal2(row.avg) }}</td>
            <td>
              <span v-if="row.ltp > 0">{{ $filters.decimal2(row.ltp) }}</span>
              <span v-else class="muted">-</span>
            </td>
            <td>{{ row.isOpen ? money(row.invested) : "-" }}</td>
            <td>{{ row.isOpen && row.ltp > 0 ? money(row.value) : "-" }}</td>
            <td :class="tone(row.pnl)">
              {{ money(row.pnl) }}
              <small v-if="row.realized" class="realized">R {{ money(row.realized) }}</small>
            </td>
            <td :class="tone(row.unrealized)">
              {{ row.isOpen && row.ltp > 0 ? percent(row.unrealizedPercent) : "-" }}
            </td>
            <td>
              <div class="row-actions" v-if="!readonly">
                <button
                  class="btn-mini tooltip"
                  type="button"
                  :aria-label="'Add a trade for ' + row.symbol"
                  :disabled="busy"
                  @click="onAddTrade(row)"
                >
                  <i class="material-icons" aria-hidden="true">add_shopping_cart</i>
                  <tooltip Value="Add trade" Location="above end" />
                </button>
                <button
                  class="btn-mini tooltip"
                  type="button"
                  :aria-label="'Exit ' + row.symbol"
                  :disabled="busy || !row.isOpen"
                  @click="onExitStock(row)"
                >
                  <i class="material-icons" aria-hidden="true">logout</i>
                  <tooltip Value="Exit stock" Location="above end" />
                </button>
                <button
                  class="btn-mini tooltip text-red-600 dark:text-red-700"
                  type="button"
                  :aria-label="'Remove ' + row.symbol"
                  :disabled="busy"
                  @click="onRemoveStock(row)"
                >
                  <i class="material-icons" aria-hidden="true">delete_forever</i>
                  <tooltip Value="Remove stock" Location="above end" />
                </button>
              </div>
            </td>
          </tr>
          <tr v-if="expanded === row.symbol" class="detail-row">
            <td></td>
            <td colspan="9">
              <table class="detail-table w-full text-xs border-l-2 border-yellow-500">
                <thead>
                  <tr class="text-right">
                    <th class="text-left">Side</th>
                    <th>Qty</th>
                    <th>Price</th>
                    <th>LTP</th>
                    <th class="text-left">Note</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="trade in row.trades" :key="trade._id" class="text-right">
                    <template v-if="editTradeId === trade._id">
                      <td class="text-left">
                        <select class="detail-input bg-gray-100 dark:bg-gray-800 border border-gray-300 dark:border-gray-600" v-model="draft.buyorsell" aria-label="Buy or Sell">
                          <option value="Buy">Buy</option>
                          <option value="Sell">Sell</option>
                        </select>
                      </td>
                      <td>
                        <input
                          class="detail-input border border-gray-300 dark:border-gray-600 bg-transparent"
                          type="number"
                          min="1"
                          step="1"
                          v-model="draft.quantity"
                          aria-label="Quantity"
                          @keydown.enter="onSaveTrade(trade)"
                        />
                      </td>
                      <td>
                        <input
                          class="detail-input border border-gray-300 dark:border-gray-600 bg-transparent"
                          type="number"
                          min="0"
                          step="0.05"
                          v-model="draft.price"
                          aria-label="Price"
                          @keydown.enter="onSaveTrade(trade)"
                        />
                      </td>
                      <td>{{ $filters.decimal2(trade.lasttradedprice) }}</td>
                      <td class="text-left">
                        <input class="detail-input detail-note border border-gray-300 dark:border-gray-600 bg-transparent" v-model="draft.note" aria-label="Note" />
                      </td>
                      <td>
                        <div class="row-actions">
                          <button class="btn-mini" type="button" aria-label="Save trade" @click="onSaveTrade(trade)">
                            <i class="material-icons" aria-hidden="true">save</i>
                          </button>
                          <button class="btn-mini" type="button" aria-label="Cancel edit" @click="editTradeId = null">
                            <i class="material-icons" aria-hidden="true">close</i>
                          </button>
                        </div>
                      </td>
                    </template>
                    <template v-else>
                      <td
                        class="text-left"
                        :class="trade.buyorsell === 'Buy' ? 'text-green-700 dark:text-green-500' : 'text-red-700 dark:text-red-500'"
                      >
                        {{ trade.buyorsell }}<span v-if="trade.isexit" class="muted"> exit</span>
                      </td>
                      <td>{{ trade.quantity }}</td>
                      <td>{{ $filters.decimal2(trade.price) }}</td>
                      <td>{{ $filters.decimal2(trade.lasttradedprice) }}</td>
                      <td class="text-left muted">{{ trade.note }}</td>
                      <td>
                        <div class="row-actions" v-if="!readonly">
                          <button class="btn-mini" type="button" aria-label="Edit trade" :disabled="busy" @click="onEditTrade(trade)">
                            <i class="material-icons" aria-hidden="true">edit</i>
                          </button>
                          <button
                            class="btn-mini text-red-600 dark:text-red-700"
                            type="button"
                            aria-label="Delete trade"
                            :disabled="busy"
                            @click="onDeleteTrade(trade)"
                          >
                            <i class="material-icons" aria-hidden="true">delete_forever</i>
                          </button>
                        </div>
                      </td>
                    </template>
                  </tr>
                </tbody>
              </table>
            </td>
          </tr>
        </tbody>
      </table>
      <p v-if="search && !visibleRows.length" class="basket-empty">
        No stocks match "{{ search }}".
      </p>
    </div>
  </div>
</template>

<script>
import { mapActions, mapGetters } from "vuex";
import {
  groupHoldings,
  basketTotals,
  exitTrade,
  sortHoldings,
  basketSymbol,
  BASKET_SORTS,
} from "../../common/basket";
import { normalizeSymbol, SYMBOL_PATTERN } from "../../common/splitPlan";
import { confirmDelete, openConfirmDialog } from "../../shared/confirmDialog";
import BasketAddPanel from "./BasketAddPanel.vue";

const moneyFormat = new Intl.NumberFormat("en-IN", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

export default {
  name: "BasketHoldings",
  components: { BasketAddPanel },
  props: {
    PropStrategy: { type: Object, required: true },
  },
  data() {
    return {
      search: "",
      sortKey: "symbol",
      sortDir: "asc",
      expanded: null,
      excluded: [],
      editTradeId: null,
      draft: {},
      addSymbol: "",
      addQty: 1,
      addPrice: "",
      busy: false,
      showAddPanel: false,
      message: "",
      messageIsError: false,
      refreshedOn: "",
      columns: BASKET_SORTS,
      LTPAction: [
        { _id: "updateltp", name: "Refresh last prices", icon: "get_app" },
        { _id: "updateexit", name: "Refresh exit prices", icon: "vertical_align_bottom" },
        { _id: "updateall", name: "Refresh all prices", icon: "save_alt" },
      ],
    };
  },
  computed: {
    ...mapGetters({
      Portfolio: "portfolioModule/Portfolio",
    }),
    readonly() {
      return !!this.PropStrategy.isarchive;
    },
    holdings() {
      return groupHoldings(this.PropStrategy.trades);
    },
    totals() {
      return basketTotals(this.holdings, this.excluded);
    },
    visibleRows() {
      const term = this.search.trim().toUpperCase();
      const rows = term
        ? this.holdings.filter((row) => row.symbol.includes(term))
        : this.holdings;
      return sortHoldings(rows, this.sortKey, this.sortDir);
    },
  },
  methods: {
    ...mapActions({
      EditStrategy: "strategyModule/EditStrategy",
      AddEditTrade: "tradeModule/AddEditTrade",
      DeleteTrade: "tradeModule/DeleteTrade",
      GetLiveData: "dataModule/GetLiveData",
    }),
    money(value) {
      return moneyFormat.format(Number(value) || 0);
    },
    percent(value) {
      const n = Number(value) || 0;
      return (n > 0 ? "+" : "") + n.toFixed(2) + "%";
    },
    tone(value) {
      const n = Number(value) || 0;
      return {
        "text-green-700 dark:text-green-500": n > 0,
        "text-red-700 dark:text-red-500": n < 0,
      };
    },
    setMessage(text, isError) {
      this.message = text || "";
      this.messageIsError = !!isError;
    },
    errorText(err, fallback) {
      return (err && err.response && err.response.data && err.response.data.message) || fallback;
    },
    nextOrder() {
      const trades = this.PropStrategy.trades || [];
      return trades.reduce((max, t) => Math.max(max, Number(t.order) || 0), -1) + 1;
    },
    isExcluded(symbol) {
      return this.excluded.includes(symbol);
    },
    onToggle(symbol) {
      this.excluded = this.isExcluded(symbol)
        ? this.excluded.filter((s) => s !== symbol)
        : [...this.excluded, symbol];
    },
    onBulkAdded(text) {
      this.showAddPanel = false;
      this.setMessage(text, false);
    },
    onToggleAll(checked) {
      this.excluded = checked ? [] : this.holdings.map((row) => row.symbol);
    },
    onSort(key) {
      if (this.sortKey === key) {
        this.sortDir = this.sortDir === "asc" ? "desc" : "asc";
      } else {
        this.sortKey = key;
        this.sortDir = key === "symbol" ? "asc" : "desc";
      }
    },
    onExpand(symbol) {
      this.expanded = this.expanded === symbol ? null : symbol;
      this.editTradeId = null;
    },
    async saveTrades(trades, doneText) {
      this.busy = true;
      try {
        await this.EditStrategy({ ...this.PropStrategy, trades });
        this.setMessage(doneText, false);
      } catch (err) {
        this.setMessage(this.errorText(err, "Could not save the basket. Try again."), true);
      } finally {
        this.busy = false;
      }
    },
    async onRefresh(control, action) {
      if (!this.holdings.length) {
        return;
      }
      this.busy = true;
      this.setMessage(`Fetching NSE prices for ${this.holdings.length} stocks...`, false);
      try {
        const quoteError = await this.GetLiveData({
          portfolio: this.Portfolio,
          strategy: this.PropStrategy,
          action,
        });
        this.setMessage(quoteError || "", !!quoteError);
        this.refreshedOn = new Date().toLocaleTimeString("en-IN", { hour: "2-digit", minute: "2-digit" });
      } catch (err) {
        this.setMessage(this.errorText(err, "Could not refresh prices. Try again."), true);
      } finally {
        this.busy = false;
      }
    },
    async fetchLastPrice(symbol) {
      try {
        const quotes = await this.$store.dispatch("splitPlanModule/GetQuotes", [symbol]);
        const quote = quotes.find((q) => q.symbol === symbol);
        return quote && quote.lastPrice ? quote.lastPrice : 0;
      } catch (err) {
        return 0;
      }
    },
    async onAddStock() {
      const symbol = normalizeSymbol(this.addSymbol);
      const quantity = Math.floor(Number(this.addQty));
      if (!SYMBOL_PATTERN.test(symbol)) {
        this.setMessage("Enter a valid NSE symbol, for example TCS.", true);
        return;
      }
      if (!(quantity > 0)) {
        this.setMessage("Quantity must be 1 or more.", true);
        return;
      }
      this.busy = true;
      this.setMessage("", false);
      try {
        const ltp = await this.fetchLastPrice(symbol);
        const typed = Number(this.addPrice);
        const price = typed > 0 ? typed : ltp;
        if (!(price > 0)) {
          this.setMessage(`No NSE price found for ${symbol}. Enter a buy price to add it.`, true);
          return;
        }
        await this.AddEditTrade({
          sid: this.PropStrategy._id,
          symbol,
          tradetype: "Equity",
          buyorsell: "Buy",
          quantity,
          price,
          lasttradedprice: ltp,
          note: "",
          order: this.nextOrder(),
        });
        const known = this.holdings.filter((row) => row.symbol === symbol).length;
        this.setMessage(
          `${known ? "Bought more" : "Added"} ${symbol}: ${quantity} at ${this.money(price)}.`,
          false
        );
        this.addSymbol = "";
        this.addQty = 1;
        this.addPrice = "";
      } catch (err) {
        this.setMessage(this.errorText(err, `Could not add ${symbol}. Try again.`), true);
      } finally {
        this.busy = false;
      }
    },
    async onAddTrade(row) {
      this.busy = true;
      try {
        const price = row.ltp > 0 ? row.ltp : row.avg;
        const saved = await this.AddEditTrade({
          sid: this.PropStrategy._id,
          symbol: row.symbol,
          tradetype: "Equity",
          buyorsell: "Buy",
          quantity: 1,
          price,
          lasttradedprice: row.ltp,
          note: "",
          order: this.nextOrder(),
        });
        const trades = (saved && saved.trades) || [];
        const added = trades
          .filter((t) => basketSymbol(t) === row.symbol)
          .sort((a, b) => (Number(b.order) || 0) - (Number(a.order) || 0))[0];
        this.expanded = row.symbol;
        if (added) {
          this.onEditTrade(added);
        }
      } catch (err) {
        this.setMessage(this.errorText(err, "Could not add the trade. Try again."), true);
      } finally {
        this.busy = false;
      }
    },
    onEditTrade(trade) {
      this.editTradeId = trade._id;
      this.draft = {
        buyorsell: trade.buyorsell,
        quantity: trade.quantity,
        price: trade.price,
        note: trade.note || "",
      };
    },
    async onSaveTrade(trade) {
      const quantity = Math.floor(Number(this.draft.quantity));
      const price = Number(this.draft.price);
      if (!(quantity > 0) || !(price >= 0)) {
        this.setMessage("Quantity must be 1 or more and price cannot be negative.", true);
        return;
      }
      this.busy = true;
      try {
        await this.AddEditTrade({
          ...trade,
          sid: this.PropStrategy._id,
          buyorsell: this.draft.buyorsell,
          quantity,
          price,
          note: this.draft.note,
        });
        this.editTradeId = null;
        this.setMessage("", false);
      } catch (err) {
        this.setMessage(this.errorText(err, "Could not save the trade. Try again."), true);
      } finally {
        this.busy = false;
      }
    },
    async onDeleteTrade(trade) {
      const ok = await confirmDelete(
        `Delete this ${trade.buyorsell} trade of ${trade.quantity} ${basketSymbol(trade)}? You cannot undo this action.`,
        "Delete trade"
      );
      if (!ok) {
        return;
      }
      this.busy = true;
      try {
        await this.DeleteTrade({ sid: this.PropStrategy._id, tid: trade._id });
      } catch (err) {
        this.setMessage(this.errorText(err, "Could not delete the trade. Try again."), true);
      } finally {
        this.busy = false;
      }
    },
    async onExitStock(row) {
      const trade = exitTrade(row, this.nextOrder());
      if (!trade) {
        return;
      }
      await this.saveTrades(
        [...this.PropStrategy.trades, trade],
        `Exited ${row.symbol}: ${trade.buyorsell} ${trade.quantity} at ${this.money(trade.price)}.`
      );
    },
    async onExitAll() {
      const open = this.holdings.filter((row) => row.isOpen);
      const ok = await openConfirmDialog({
        title: "Exit all stocks",
        message: `Add exit trades for all ${open.length} open stocks at their last price?`,
        confirmLabel: "Exit all",
        danger: false,
      });
      if (!ok) {
        return;
      }
      let order = this.nextOrder();
      const exits = open.map((row) => exitTrade(row, order++)).filter(Boolean);
      await this.saveTrades(
        [...this.PropStrategy.trades, ...exits],
        `Exited ${exits.length} ${exits.length === 1 ? "stock" : "stocks"}.`
      );
    },
    async onRemoveStock(row) {
      const ok = await confirmDelete(
        `Remove ${row.symbol} and its ${row.tradeCount} ${row.tradeCount === 1 ? "trade" : "trades"} from this basket? You cannot undo this action.`,
        "Remove stock"
      );
      if (!ok) {
        return;
      }
      if (this.expanded === row.symbol) {
        this.expanded = null;
      }
      this.excluded = this.excluded.filter((s) => s !== row.symbol);
      await this.saveTrades(
        this.PropStrategy.trades.filter((t) => basketSymbol(t) !== row.symbol),
        `Removed ${row.symbol}.`
      );
    },
  },
};
</script>

<style scoped>
.basket {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
  min-width: 0;
}

.basket-summary {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 0.5rem 1rem;
  padding: 0.5rem 0.25rem;
}

.sum-cell {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.sum-label {
  font-size: 0.7rem;
  color: #6b7280;
}

.sum-value {
  font-size: 0.95rem;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.sum-value small {
  margin-left: 0.3rem;
  font-size: 0.75rem;
}

.sum-strong {
  font-weight: 600;
}

.basket-note,
.basket-refreshed {
  margin: 0;
  font-size: 0.75rem;
  color: #6b7280;
}

.basket-message {
  margin: 0;
  font-size: 0.8125rem;
}

.basket-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
}

.add-form,
.toolbar-right {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.35rem;
}

.add-symbol {
  width: 8rem;
  text-transform: uppercase;
}

.add-num {
  width: 6rem;
}

.search {
  width: 9rem;
}

.btn-text {
  width: auto;
  padding: 0 0.6rem;
  gap: 0.25rem;
}

.btn:disabled,
.btn-mini:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.basket-empty {
  padding: 0.75rem 0.25rem;
  font-size: 0.8125rem;
  color: #6b7280;
}

.basket-scroll {
  width: 100%;
  overflow-x: auto;
  -webkit-overflow-scrolling: touch;
}

.basket-table {
  min-width: 760px;
  border-collapse: collapse;
  font-variant-numeric: tabular-nums;
}

.basket-table th,
.basket-table td {
  padding: 0.35rem 0.4rem;
}

.basket-table thead th {
  font-weight: 500;
  white-space: nowrap;
}

.holding-row.is-closed {
  color: #6b7280;
}

.holding-row.is-excluded td:not(:first-child) {
  opacity: 0.5;
}

.symbol-btn {
  display: inline-flex;
  align-items: center;
  gap: 0.2rem;
  background: none;
  border: 0;
  padding: 0;
  color: inherit;
  cursor: pointer;
}

.symbol-btn .material-icons {
  font-size: 1.1rem;
}

.trade-count {
  margin-left: 0.25rem;
  font-size: 0.7rem;
  color: #6b7280;
}

.realized {
  display: block;
  font-size: 0.7rem;
  color: #6b7280;
}

.muted {
  color: #6b7280;
}

.sort-btn {
  display: inline-flex;
  align-items: center;
  gap: 0.15rem;
  background: none;
  border: 0;
  padding: 0;
  color: inherit;
  font: inherit;
  cursor: pointer;
}

.sort-active {
  font-weight: 600;
}

.sort-icon {
  font-size: 0.85rem;
}

.row-actions {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 0.15rem;
}

.detail-row > td {
  padding-top: 0;
  padding-bottom: 0.6rem;
}

.detail-table th {
  font-weight: 500;
  color: #6b7280;
}

.detail-input {
  box-sizing: border-box;
  width: 5rem;
  height: 1.8rem;
  padding: 0.15rem 0.35rem;
  border-radius: 0.375rem;
  color: inherit;
  text-align: right;
}

.detail-note {
  width: 9rem;
  text-align: left;
}

@media (min-width: 768px) {
  .basket-summary {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}

@media (min-width: 1024px) {
  .basket-summary {
    grid-template-columns: repeat(6, minmax(0, 1fr));
  }
}
</style>
