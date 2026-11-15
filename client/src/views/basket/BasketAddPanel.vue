<template>
  <section class="add-panel border-t border-b border-gray-300 dark:border-gray-700 bg-gray-100 dark:bg-gray-800" aria-labelledby="add-panel-title">
    <div class="panel-head">
      <h3 id="add-panel-title" class="panel-title text-gray-900 dark:text-white">Add stocks</h3>
      <button class="btn tooltip" type="button" aria-label="Close add stocks" @click="$emit('close')">
        <i class="material-icons" aria-hidden="true">close</i>
      </button>
    </div>

    <div class="panel-source">
      <label class="field grow">
        <span class="text-xs block text-gray-500">NSE symbols, separated by space, comma or new line</span>
        <textarea
          class="normal-edit symbols-input"
          v-model="symbolText"
          rows="3"
          placeholder="TCS INFY HDFCBANK ITC"
          :disabled="loading"
        ></textarea>
      </label>
      <div class="source-actions">
        <button class="btn btn-text dark:text-orange-400" type="button" :disabled="loading || !symbolText.trim()" @click="onLoadSymbols">
          <i class="material-icons" aria-hidden="true">{{ loading ? "hourglass_top" : "playlist_add" }}</i>
          <span>Add to list</span>
        </button>
        <label class="field" v-if="Plans.length">
          <span class="text-xs block text-gray-500">Or copy from split plan</span>
          <select class="normal-edit plan-select bg-gray-100 dark:bg-gray-800" :disabled="loading" @change="onPickPlan($event)">
            <option value="">Choose a plan</option>
            <option v-for="plan in Plans" :key="plan._id" :value="plan._id">
              {{ plan.name || "Untitled plan" }} ({{ (plan.items || []).length }})
            </option>
          </select>
        </label>
      </div>
    </div>

    <p
      v-if="message"
      class="panel-message"
      :class="messageIsError ? 'text-red-700 dark:text-red-400' : 'text-gray-700 dark:text-gray-300'"
      role="status"
    >
      {{ message }}
    </p>

    <template v-if="items.length">
      <div class="panel-mode" role="radiogroup" aria-label="How to set quantity">
        <label class="mode-option">
          <input type="radio" class="mode-radio" value="manual" v-model="mode" />
          <span>Quantity per stock</span>
        </label>
        <label class="mode-option">
          <input type="radio" class="mode-radio" value="split" v-model="mode" />
          <span>Split an amount</span>
        </label>
      </div>

      <div class="split-controls" v-if="mode === 'split'">
        <label class="field">
          <span class="text-xs block text-gray-500">Amount</span>
          <input class="normal-edit amount-input" type="number" min="0" step="100" v-model.number="amount" />
        </label>
        <label class="field">
          <span class="text-xs block text-gray-500">Allocation</span>
          <select class="normal-edit bg-gray-100 dark:bg-gray-800" v-model="allocationMode">
            <option v-for="m in allocationModes" :key="m.id" :value="m.id">{{ m.name }}</option>
          </select>
        </label>
        <label class="check-field">
          <input type="checkbox" class="mini-checkbox" v-model="useLeftover" />
          <span>Spend leftover</span>
        </label>
      </div>

      <div class="panel-scroll">
        <table class="panel-table w-full text-sm">
          <thead>
            <tr class="text-xs text-right text-gray-900 dark:text-white bg-gray-100 dark:bg-gray-800">
              <th class="text-left w-8">
                <input
                  type="checkbox"
                  class="mini-checkbox"
                  aria-label="Include all stocks"
                  :checked="items.every((i) => i.included)"
                  @change="onToggleAll($event.target.checked)"
                />
              </th>
              <th class="text-left">Symbol</th>
              <th>Held</th>
              <th>LTP</th>
              <th>Buy price</th>
              <th>Qty</th>
              <th>Cost</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in previewRows"
              :key="row.symbol"
              class="text-right border-t border-gray-300 dark:border-gray-600"
              :class="{ 'is-off': !row.included }"
            >
              <td class="text-left">
                <input
                  type="checkbox"
                  class="mini-checkbox"
                  :aria-label="'Include ' + row.symbol"
                  v-model="itemFor(row.symbol).included"
                />
              </td>
              <td class="text-left">
                <span class="font-semibold">{{ row.symbol }}</span>
                <span v-if="row.error" class="row-error text-red-700 dark:text-red-400">{{ row.error }}</span>
              </td>
              <td>
                <span v-if="row.heldQty">{{ row.heldQty }} @ {{ $filters.decimal2(row.heldAvg) }}</span>
                <span v-else class="muted">-</span>
              </td>
              <td>
                <span v-if="row.loading" class="muted">...</span>
                <span v-else-if="row.lasttradedprice > 0">{{ $filters.decimal2(row.lasttradedprice) }}</span>
                <span v-else class="muted">-</span>
              </td>
              <td>
                <input
                  class="cell-input border border-gray-300 dark:border-gray-600 bg-transparent"
                  type="number"
                  min="0"
                  step="0.05"
                  :aria-label="'Buy price for ' + row.symbol"
                  v-model.number="itemFor(row.symbol).price"
                />
              </td>
              <td>
                <input
                  v-if="mode === 'manual'"
                  class="cell-input border border-gray-300 dark:border-gray-600 bg-transparent"
                  type="number"
                  min="0"
                  step="1"
                  :aria-label="'Quantity for ' + row.symbol"
                  v-model.number="itemFor(row.symbol).qty"
                />
                <span v-else :class="{ 'row-error text-red-700 dark:text-red-400': row.included && row.price > 0 && !row.buyQty }">
                  {{ row.buyQty }}
                </span>
              </td>
              <td>{{ row.buyQty ? money(row.cost) : "-" }}</td>
              <td>
                <button
                  class="btn-mini text-red-600 dark:text-red-700"
                  type="button"
                  :aria-label="'Remove ' + row.symbol + ' from list'"
                  @click="onRemove(row.symbol)"
                >
                  <i class="material-icons" aria-hidden="true">close</i>
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="panel-foot">
        <div class="foot-summary">
          <span><strong>{{ summary.stocks }}</strong> {{ summary.stocks === 1 ? "stock" : "stocks" }}</span>
          <span><strong>{{ summary.shares }}</strong> shares</span>
          <span>Cost <strong>{{ money(summary.cost) }}</strong></span>
          <span v-if="mode === 'split'">Leftover <strong>{{ money(split.leftover) }}</strong></span>
          <span v-if="mode === 'split' && split.zeroCount" class="row-error text-red-700 dark:text-red-400">
            {{ split.zeroCount }} {{ split.zeroCount === 1 ? "stock gets" : "stocks get" }} 0 shares at this amount
          </span>
          <span v-if="summary.unpriced" class="row-error text-red-700 dark:text-red-400">
            {{ summary.unpriced }} without a buy price {{ summary.unpriced === 1 ? "is" : "are" }} skipped
          </span>
        </div>
        <div class="foot-actions">
          <button class="btn btn-text" type="button" :disabled="saving" @click="onClear">
            <span>Clear list</span>
          </button>
          <button
            class="btn btn-text btn-primary dark:text-orange-400"
            type="button"
            :disabled="saving || loading || !summary.stocks"
            @click="onConfirm"
          >
            <i class="material-icons" aria-hidden="true">shopping_cart_checkout</i>
            <span>Buy {{ summary.stocks }} {{ summary.stocks === 1 ? "stock" : "stocks" }}</span>
          </button>
        </div>
      </div>
    </template>
  </section>
</template>

<script>
import { mapActions, mapGetters } from "vuex";
import { parseSymbolList, computeSplit, ALLOCATION_MODES } from "../../common/splitPlan";
import { BASKET_MAX_SYMBOLS } from "../../common/basket";

const QUOTE_CHUNK = 50;

const moneyFormat = new Intl.NumberFormat("en-IN", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function newItem(symbol, fields) {
  return {
    symbol,
    price: 0,
    lasttradedprice: 0,
    qty: 1,
    included: true,
    loading: false,
    error: "",
    note: "",
    ...fields,
  };
}

export default {
  name: "BasketAddPanel",
  emits: ["close", "added"],
  props: {
    PropStrategy: { type: Object, required: true },
    Holdings: { type: Array, default: () => [] },
  },
  data() {
    return {
      symbolText: "",
      items: [],
      mode: "manual",
      amount: 100000,
      allocationMode: "equal",
      useLeftover: true,
      allocationModes: ALLOCATION_MODES,
      loading: false,
      saving: false,
      message: "",
      messageIsError: false,
    };
  },
  computed: {
    ...mapGetters({
      Plans: "splitPlanModule/Plans",
    }),
    heldBySymbol() {
      const map = {};
      this.Holdings.forEach((row) => {
        map[row.symbol] = row;
      });
      return map;
    },
    split() {
      const input = this.items.map((item) => {
        const held = this.heldBySymbol[item.symbol];
        const long = held && held.openQty > 0;
        return {
          symbol: item.symbol,
          price: Number(item.price) || 0,
          included: item.included,
          holdqty: long ? held.openQty : 0,
          avgprice: long ? held.avg : 0,
        };
      });
      return computeSplit(this.amount, input, this.useLeftover, this.allocationMode);
    },
    previewRows() {
      const splitQty = {};
      this.split.rows.forEach((row) => {
        splitQty[row.symbol] = row.qty;
      });
      return this.items.map((item) => {
        const price = Number(item.price) || 0;
        const manualQty = Math.max(0, Math.floor(Number(item.qty) || 0));
        const buyQty = item.included && price > 0
          ? (this.mode === "split" ? splitQty[item.symbol] || 0 : manualQty)
          : 0;
        const held = this.heldBySymbol[item.symbol];
        return {
          ...item,
          price,
          buyQty,
          cost: buyQty * price,
          heldQty: held ? held.openQty : 0,
          heldAvg: held ? held.avg : 0,
        };
      });
    },
    summary() {
      const buying = this.previewRows.filter((row) => row.buyQty > 0);
      return {
        stocks: buying.length,
        shares: buying.reduce((sum, row) => sum + row.buyQty, 0),
        cost: buying.reduce((sum, row) => sum + row.cost, 0),
        unpriced: this.previewRows.filter((row) => row.included && !(row.price > 0)).length,
      };
    },
  },
  mounted() {
    if (!this.Plans.length) {
      this.GetPlans().catch(() => {});
    }
  },
  methods: {
    ...mapActions({
      GetPlans: "splitPlanModule/GetPlans",
      GetQuotes: "splitPlanModule/GetQuotes",
      EditStrategy: "strategyModule/EditStrategy",
    }),
    money(value) {
      return moneyFormat.format(Number(value) || 0);
    },
    setMessage(text, isError) {
      this.message = text || "";
      this.messageIsError = !!isError;
    },
    itemFor(symbol) {
      return this.items.find((i) => i.symbol === symbol);
    },
    roomLeft() {
      const inBasket = new Set(this.Holdings.map((row) => row.symbol));
      const listedNew = this.items.filter((i) => !inBasket.has(i.symbol)).length;
      return BASKET_MAX_SYMBOLS - inBasket.size - listedNew;
    },
    addSymbols(entries) {
      const inBasket = new Set(this.Holdings.map((row) => row.symbol));
      let room = this.roomLeft();
      const added = [];
      const overCap = [];
      entries.forEach((entry) => {
        if (this.itemFor(entry.symbol)) {
          return;
        }
        if (!inBasket.has(entry.symbol)) {
          if (room <= 0) {
            overCap.push(entry.symbol);
            return;
          }
          room -= 1;
        }
        const item = newItem(entry.symbol, entry.fields);
        this.items.push(item);
        added.push(item.symbol);
      });
      return { added, overCap };
    },
    async fetchQuotes(symbols) {
      if (!symbols.length) {
        return 0;
      }
      symbols.forEach((s) => {
        const item = this.itemFor(s);
        if (item) {
          item.loading = true;
          item.error = "";
        }
      });
      let failed = 0;
      try {
        for (let i = 0; i < symbols.length; i += QUOTE_CHUNK) {
          const quotes = await this.GetQuotes(symbols.slice(i, i + QUOTE_CHUNK));
          quotes.forEach((q) => {
            const item = this.itemFor(q.symbol);
            if (!item) {
              return;
            }
            if (q.lastPrice) {
              item.lasttradedprice = q.lastPrice;
              if (!(Number(item.price) > 0)) {
                item.price = q.lastPrice;
              }
            } else {
              failed += 1;
              item.error = "No NSE price";
            }
          });
        }
      } catch (err) {
        const text = err && err.response && err.response.data && err.response.data.message;
        this.setMessage(text || "Could not fetch NSE prices. Enter buy prices by hand.", true);
        return -1;
      } finally {
        symbols.forEach((s) => {
          const item = this.itemFor(s);
          if (item) {
            item.loading = false;
          }
        });
      }
      return failed;
    },
    async loadEntries(entries, invalid) {
      const { added, overCap } = this.addSymbols(entries);
      const notes = [];
      if (invalid && invalid.length) {
        notes.push(`Skipped invalid: ${invalid.join(", ")}.`);
      }
      if (overCap.length) {
        notes.push(`A basket holds at most ${BASKET_MAX_SYMBOLS} stocks, so ${overCap.length} were left out.`);
      }
      this.loading = true;
      this.setMessage(added.length ? `Fetching NSE prices for ${added.length} stocks...` : "", false);
      const failed = await this.fetchQuotes(added);
      this.loading = false;
      if (failed < 0) {
        return;
      }
      if (failed) {
        notes.unshift(`${failed} of ${added.length} prices could not be fetched. Enter their buy price by hand.`);
      } else if (added.length) {
        notes.unshift(`Added ${added.length} ${added.length === 1 ? "stock" : "stocks"} to the list.`);
      } else if (!notes.length) {
        notes.push("Those stocks are already in the list.");
      }
      this.setMessage(notes.join(" "), failed > 0 || overCap.length > 0 || (invalid && invalid.length > 0));
    },
    async onLoadSymbols() {
      const { valid, invalid } = parseSymbolList(this.symbolText);
      if (!valid.length) {
        this.setMessage("No valid NSE symbols found. Use symbols like TCS or HDFCBANK.", true);
        return;
      }
      this.symbolText = "";
      await this.loadEntries(valid.map((symbol) => ({ symbol })), invalid);
    },
    onPickPlan(event) {
      const plan = this.Plans.find((p) => p._id === event.target.value);
      event.target.value = "";
      if (!plan || !(plan.items || []).length) {
        return;
      }
      const result = computeSplit(plan.amount, plan.items, plan.useleftover, plan.allocationmode);
      const rows = result.rows.filter((row) => row.finalQty > 0);
      const skipped = result.rows.length - rows.length;
      const { added, overCap } = this.addSymbols(
        rows.map((row) => ({
          symbol: row.symbol,
          fields: {
            price: row.finalAvg || Number(row.price) || 0,
            lasttradedprice: Number(row.lasttradedprice) || 0,
            qty: row.finalQty,
            note: "Split plan copy",
          },
        }))
      );
      this.mode = "manual";
      const notes = [];
      if (added.length) {
        notes.push(`Copied ${added.length} ${added.length === 1 ? "stock" : "stocks"} from ${plan.name || "the plan"} with Total Qty at New Avg.`);
      } else {
        notes.push("Those stocks are already in the list.");
      }
      if (skipped) {
        notes.push(`${skipped} with no held or buy quantity ${skipped === 1 ? "was" : "were"} skipped.`);
      }
      if (overCap.length) {
        notes.push(`A basket holds at most ${BASKET_MAX_SYMBOLS} stocks, so ${overCap.length} were left out.`);
      }
      this.setMessage(notes.join(" "), overCap.length > 0);
    },
    onToggleAll(checked) {
      this.items.forEach((item) => {
        item.included = checked;
      });
    },
    onRemove(symbol) {
      this.items = this.items.filter((i) => i.symbol !== symbol);
    },
    onClear() {
      this.items = [];
      this.setMessage("", false);
    },
    async onConfirm() {
      const buying = this.previewRows.filter((row) => row.buyQty > 0);
      if (!buying.length) {
        return;
      }
      const trades = this.PropStrategy.trades || [];
      let order = trades.reduce((max, t) => Math.max(max, Number(t.order) || 0), -1) + 1;
      const fresh = buying.map((row) => ({
        symbol: row.symbol,
        tradetype: "Equity",
        buyorsell: "Buy",
        quantity: row.buyQty,
        price: row.price,
        lasttradedprice: row.lasttradedprice || 0,
        note: row.note || (this.mode === "split" ? "Basket split" : "Basket add"),
        order: order++,
      }));
      this.saving = true;
      try {
        await this.EditStrategy({ ...this.PropStrategy, trades: [...trades, ...fresh] });
        const cost = this.summary.cost;
        this.items = [];
        this.setMessage("", false);
        this.$emit(
          "added",
          `Bought ${fresh.length} ${fresh.length === 1 ? "stock" : "stocks"} for ${this.money(cost)}.`
        );
      } catch (err) {
        const text = err && err.response && err.response.data && err.response.data.message;
        this.setMessage(text || "Could not save the basket. Try again.", true);
      } finally {
        this.saving = false;
      }
    },
  },
};
</script>

<style scoped>
.add-panel {
  display: flex;
  flex-direction: column;
  gap: 0.6rem;
  padding: 0.75rem;
}

.panel-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.panel-title {
  margin: 0;
  font-size: 0.9rem;
  font-weight: 600;
}

.panel-source {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 0.6rem;
}

.source-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 0.6rem;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
  min-width: 0;
}

.field.grow {
  flex: 1 1 18rem;
}

.symbols-input {
  width: 100%;
  min-height: 4rem;
  text-transform: uppercase;
  resize: vertical;
}

.plan-select {
  min-width: 12rem;
}

.amount-input {
  width: 9rem;
}

.check-field,
.mode-radio {
  accent-color: #e07a2f;
}

.mode-option {
  display: inline-flex;
  align-items: center;
  gap: 0.35rem;
  font-size: 0.8125rem;
}

.panel-mode {
  display: flex;
  flex-wrap: wrap;
  gap: 1rem;
}

.split-controls {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: 0.75rem;
}

.panel-message {
  margin: 0;
  font-size: 0.8125rem;
}

.row-error {
  margin-left: 0.35rem;
  font-size: 0.75rem;
}

.muted {
  color: #6b7280;
}

.panel-scroll {
  max-height: 24rem;
  overflow: auto;
  -webkit-overflow-scrolling: touch;
}

.panel-table {
  min-width: 640px;
  border-collapse: collapse;
  font-variant-numeric: tabular-nums;
}

.panel-table th,
.panel-table td {
  padding: 0.3rem 0.4rem;
}

.panel-table thead th {
  position: sticky;
  top: 0;
  font-weight: 500;
  background: inherit;
  z-index: 1;
}

.panel-table tr.is-off td:not(:first-child) {
  opacity: 0.5;
}

.cell-input {
  box-sizing: border-box;
  width: 5.5rem;
  height: 1.8rem;
  padding: 0.15rem 0.35rem;
  border-radius: 0.375rem;
  color: inherit;
  text-align: right;
}

.panel-foot {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0.6rem;
}

.foot-summary {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem 1rem;
  font-size: 0.8125rem;
  font-variant-numeric: tabular-nums;
}

.foot-actions {
  display: flex;
  gap: 0.4rem;
}

.btn-text {
  width: auto;
  padding: 0 0.6rem;
  gap: 0.25rem;
}

.btn-primary {
  font-weight: 600;
}

.btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
</style>
