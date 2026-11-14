<template>
  <div class="pt-4 sm:pt-5 pb-4 min-h-full px-2 sm:px-0">
    <div v-if="!Portfolio" class="portfolio-empty-state">
      <p class="portfolio-empty-copy">
        Select a portfolio from the left, or create a new one to get started.
      </p>
    </div>
    <div v-if="Portfolio" class="">
      <div
        class="
          portfolio-header
          border-b-2
          px-3
          sm:pl-5
          sm:pr-5
          pb-4
          border-gray-300
          dark:border-gray-800
        "
        :class="{ isPortfolioEdit: Portfolio == editPortfolio }"
      >
        <div class="portfolio-meta">
          <div class="portfolio-field">
            <label class="text-xs block text-gray-500" :for="'pf-name-' + Portfolio._id">
              Portfolio
            </label>
            <span class="view">
              {{ Portfolio.name }}
            </span>
            <input
              class="normal-edit edit"
              :id="'pf-name-' + Portfolio._id"
              placeholder="Edit Portfolio Name"
              type="text"
              v-model="Portfolio.name"
              @keyup.enter="onSavePortfolio(Portfolio)"
            />
          </div>
          <div class="portfolio-field">
            <label class="text-xs block text-gray-500" :for="'pf-ex-' + Portfolio._id">
              Exchange
            </label>
            <span class="view">
              {{ Portfolio.exchange }}
            </span>

            <input
              class="normal-edit edit"
              :id="'pf-ex-' + Portfolio._id"
              placeholder="Exchange Name"
              type="text"
              v-model="Portfolio.exchange"
              @keyup.enter="onSavePortfolio(Portfolio)"
            />
          </div>

          <div class="portfolio-field">
            <label class="text-xs block text-gray-500" :for="'pf-ob-' + Portfolio._id">
              Opening Balance
            </label>
            <span class="view">
              {{ $filters.decimal2(Portfolio.openingbalance) }}
            </span>

            <input
              class="normal-edit edit"
              :id="'pf-ob-' + Portfolio._id"
              placeholder="Opening Balance"
              type="number"
              v-model="Portfolio.openingbalance"
              @keyup.enter="onSavePortfolio(Portfolio)"
            />
          </div>

          <div class="portfolio-field">
            <span class="text-xs block text-gray-500" id="pf-cb-label">
              Current Balance
            </span>
            <span :class="FgColor" aria-labelledby="pf-cb-label">
              {{ $filters.decimal2(CurrentBalance) }}
            </span>
          </div>
          <div class="portfolio-field">
            <span class="text-xs block text-gray-500" id="pf-pnl-label">
              Current P&L
            </span>
            <span :class="FgColor" aria-labelledby="pf-pnl-label">
              {{ $filters.decimal2(TotalPortfolioAmount) }}
            </span>
          </div>
          <div class="portfolio-field">
            <span class="text-xs block text-gray-500" id="pf-nav-label">NAV</span>
            <span :class="FgColor" aria-labelledby="pf-nav-label">
              {{ $filters.decimal2(NAV) }}%
            </span>
          </div>
        </div>

        <div class="portfolio-actions">
          <button
            class="btn dark:text-orange-400 tooltip view"
            type="button"
            :aria-label="getLableConst.addNewStrategy"
            @click="onAddNewStrategy()"
          >
            <i class="material-icons" aria-hidden="true">playlist_add</i>
            <tooltip :Value="getLableConst.addNewStrategy" />
          </button>
          <button
            v-if="ImportCapabilities.enabled"
            class="btn dark:text-orange-400 tooltip view"
            type="button"
            :aria-label="getLableConst.importTrades"
            @click="onOpenImport()"
          >
            <i class="material-icons" aria-hidden="true">upload_file</i>
            <tooltip :Value="getLableConst.importTrades" />
          </button>
          <button
            class="btn tooltip view"
            type="button"
            aria-label="Edit portfolio"
            @click="onEditPortfolio(Portfolio)"
          >
            <i class="material-icons" aria-hidden="true">edit</i>
            <tooltip Value="Edit portfolio" />
          </button>
          <button
            class="btn edit tooltip"
            type="button"
            aria-label="Save portfolio"
            @click="onSavePortfolio(Portfolio)"
          >
            <i class="material-icons" aria-hidden="true">save</i>
            <tooltip Value="Save portfolio" />
          </button>
          <button
            class="btn ml-1 tooltip text-red-700 dark:text-red-700 view"
            type="button"
            aria-label="Remove portfolio"
            @click.stop="onDeletePortfolio(Portfolio)"
          >
            <i class="material-icons" aria-hidden="true">delete_forever</i>
            <tooltip Value="Remove portfolio" Location="above end" />
          </button>
        </div>
      </div>

      <p
        v-if="importMessage"
        class="px-3 sm:pl-5 sm:pr-5 mt-2 text-xs text-gray-500"
        role="status"
      >
        {{ importMessage }}
      </p>
      <div class="mt-3">
        <div
          class="strategy-empty"
          v-if="!hasStrategies"
        >
          <p class="strategy-empty-copy">
            No strategies yet. Add a strategy to start paper trading.
          </p>
          <button
            class="btn dark:text-orange-400 tooltip strategy-empty-btn"
            type="button"
            :aria-label="getLableConst.addNewStrategy"
            @click="onAddNewStrategy()"
          >
            <i class="material-icons" aria-hidden="true">playlist_add</i>
            <span class="strategy-empty-action">{{
              getLableConst.addNewStrategy
            }}</span>
            <tooltip
              :Value="getLableConst.addNewStrategy"
              Location="bottom end"
            />
          </button>
        </div>
        <div
          v-bind:id="'strategy_' + item._id"
          :key="item._id"
          v-for="item in Strategies"
        >
          <StrategyDetail :PropStrategy="item" />
        </div>
      </div>
    </div>
    <import-dialog
      :open="importOpen"
      :title="getLableConst.importTrades"
      hint="Upload the positions or holdings export from your broker. Each underlying becomes one strategy in this portfolio, or you can combine all stock holdings into one basket. Nothing is saved until you review and import."
      :confirm-label="importConfirmLabel"
      :can-confirm="importSelected.length > 0"
      :extract="onImportExtract"
      :confirm="onImportConfirm"
      @close="onImportClose"
    >
      <template #preview="{ result }">
        <p v-if="!result.strategies.length" class="import-empty">
          No positions were found in this document.
        </p>
        <div v-if="importEquityTotal >= 2" class="import-basket">
          <label class="import-basket-toggle">
            <input type="checkbox" class="mini-checkbox" v-model="importCombine" />
            <span>
              Combine {{ importEquityTotal }} stock holdings (plain equity only) into one basket strategy
            </span>
          </label>
          <label v-if="importCombine" class="import-basket-name" for="imp-basket-name">
            <span class="text-gray-500">Basket name</span>
            <input
              id="imp-basket-name"
              class="normal-edit"
              v-model="importBasketName"
              placeholder="Imported holdings"
            />
          </label>
        </div>
        <div
          v-for="(strategy, sIndex) in result.strategies"
          :key="strategy.symbol + strategy.symboltype"
          class="import-strategy"
          :class="{ 'import-strategy-off': !strategy.include }"
        >
          <div class="import-strategy-head">
            <label class="import-strategy-name">
              <input
                type="checkbox"
                class="mini-checkbox"
                :aria-label="'Import ' + strategy.symbol"
                v-model="strategy.include"
              />
              <span class="font-semibold">{{ strategy.symbol }}</span>
              <span class="text-gray-500">{{ strategy.symboltype }}</span>
            </label>
            <label
              v-if="strategy.symboltype != 'Equity'"
              class="import-lot"
              :for="'imp-lot-' + sIndex"
            >
              <span class="text-gray-500">Lot size</span>
              <input
                :id="'imp-lot-' + sIndex"
                class="import-num"
                type="number"
                min="1"
                step="1"
                :value="strategy.lotsize"
                @change="onImportLotSize(strategy, $event.target.value)"
              />
            </label>
            <span v-if="strategy.expiry" class="text-gray-500">
              Expiry {{ strategy.expiry }}
            </span>
          </div>
          <div class="import-scroll">
            <table class="import-table w-full text-xs">
              <thead>
                <tr class="text-right text-gray-500">
                  <th class="px-1 py-1 text-left">Side</th>
                  <th class="px-1 py-1 text-left">Type</th>
                  <th class="px-1 py-1">Strike</th>
                  <th class="px-1 py-1">{{ strategy.symboltype == "Equity" ? "Qty" : "Lots" }}</th>
                  <th class="px-1 py-1">Price</th>
                  <th class="px-1 py-1">LTP</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="(trade, tIndex) in strategy.trades"
                  :key="tIndex"
                  class="text-right border-t border-gray-300 dark:border-gray-700"
                >
                  <td
                    class="px-1 py-1 text-left"
                    :class="trade.buyorsell == 'Buy' ? 'text-green-700' : 'text-red-700'"
                  >
                    {{ trade.buyorsell }}
                  </td>
                  <td class="px-1 py-1 text-left">{{ trade.tradetype }}</td>
                  <td class="px-1 py-1">
                    {{ trade.tradetype == "Call" || trade.tradetype == "Put" ? trade.selectedstrike : "-" }}
                  </td>
                  <td class="px-1 py-1">
                    <input
                      class="import-num"
                      type="number"
                      min="0"
                      step="any"
                      :aria-label="'Quantity for ' + strategy.symbol + ' ' + trade.tradetype"
                      v-model.number="trade.quantity"
                    />
                  </td>
                  <td class="px-1 py-1">{{ $filters.decimal2(trade.price) }}</td>
                  <td class="px-1 py-1">
                    {{ trade.lasttradedprice ? $filters.decimal2(trade.lasttradedprice) : "-" }}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </template>
    </import-dialog>
  </div>
</template>
<script>
import { inject } from "vue";
import { mapActions, mapGetters } from "vuex";
import StrategyDetail from "./StrategyDetail.vue";
import myMixins from "../shared/chart";
import { confirmDelete } from "../shared/confirmDialog";
import ImportDialog from "../components/ui/ImportDialog.vue";

function isStockHolding(strategy) {
  return (
    strategy.symboltype == "Equity" &&
    Array.isArray(strategy.trades) &&
    strategy.trades.length > 0 &&
    strategy.trades.every((t) => t.tradetype == "Equity")
  );
}
export default {
  name: "PortfolioDetail",
  components: {
    StrategyDetail,
    ImportDialog,
  },
  computed: {
    ...mapGetters({
      Portfolio: "portfolioModule/Portfolio",
      Strategies: "strategyModule/Strategies",
      ImportCapabilities: "docImportModule/Capabilities",
    }),
    importSelected: function () {
      return this.importResult
        ? this.importResult.strategies.filter((s) => s.include)
        : [];
    },
    importEquityTotal: function () {
      return this.importResult
        ? this.importResult.strategies.filter((s) => isStockHolding(s)).length
        : 0;
    },
    importBasketActive: function () {
      return (
        this.importCombine &&
        this.importSelected.filter((s) => isStockHolding(s)).length >= 2
      );
    },
    importPlanned: function () {
      if (!this.importBasketActive) {
        return this.importSelected;
      }
      const equity = this.importSelected.filter((s) => isStockHolding(s));
      const others = this.importSelected.filter((s) => !isStockHolding(s));
      let order = 0;
      const basket = {
        name: (this.importBasketName || "").trim() || "Imported holdings",
        symbol: "",
        symboltype: "Equity",
        ismultiplesymbol: true,
        lotsize: 1,
        strikepricestep: equity[0].strikepricestep,
        hidechart: true,
        trades: equity.flatMap((strategy) =>
          strategy.trades.map((trade) => ({
            ...trade,
            symbol: trade.symbol || strategy.symbol,
            order: order++,
          }))
        ),
      };
      return [basket, ...others];
    },
    importConfirmLabel: function () {
      const n = this.importPlanned.length;
      return `Import ${n} ${n === 1 ? "strategy" : "strategies"}`;
    },
    TotalPortfolioAmount: {
      get: function () {
        let price = 0;
        this.Strategies.forEach((_startegy) => {
          const lotsize = this.effectiveLotSize(_startegy);
          _startegy?.trades?.forEach((_trade) => {
            price =
              _trade.buyorsell == "Buy"
                ? price - _trade.price * (lotsize * _trade.quantity)
                : price + _trade.price * (lotsize * _trade.quantity);
          });
        });

        return price;
      },
    },
    CurrentBalance: {
      get: function () {
        return ~~this.Portfolio.openingbalance + this.TotalPortfolioAmount;
      },
    },
    NAV: {
      get: function () {
        const openingbalance = ~~this.Portfolio.openingbalance;
        if (!openingbalance) {
          return 0;
        }
        return (this.CurrentBalance / openingbalance) * 100;
      },
    },
    FgColor: function () {
      return {
        "text-green-700": this.TotalPortfolioAmount >= 0,
        "text-red-700": this.TotalPortfolioAmount < 0,
      };
    },
    hasStrategies: function () {
      return Array.isArray(this.Strategies) && this.Strategies.length > 0;
    },
  },
  methods: {
    ...mapActions({
      AddStrategy: "strategyModule/AddStrategy",
      SavePortfolio: "portfolioModule/SavePortfolio",
      DeletePortfolio: "portfolioModule/DeletePortfolio",
      ImportStrategies: "strategyModule/ImportStrategies",
      SaveImportedStrategies: "strategyModule/SaveImportedStrategies",
    }),
    onImportExtract: async function (file) {
      const result = await this.ImportStrategies(file);
      result.strategies = (result.strategies || []).map((s) => ({ ...s, include: true }));
      this.importResult = result;
      return result;
    },
    onImportLotSize: function (strategy, value) {
      const lotsize = Math.floor(Number(value));
      if (!(lotsize > 0)) {
        return;
      }
      strategy.lotsize = lotsize;
      strategy.trades.forEach((trade) => {
        if (trade.units && trade.units % lotsize === 0) {
          trade.quantity = trade.units / lotsize;
        }
      });
    },
    onImportConfirm: async function () {
      const basketStocks = this.importBasketActive
        ? this.importSelected.filter((s) => isStockHolding(s)).length
        : 0;
      const strategies = this.importPlanned.map((strategy) => {
        const clean = { ...strategy };
        delete clean.include;
        return clean;
      });
      const total = strategies.length;
      const { saved, trades, error } = await this.SaveImportedStrategies({
        portfolioId: this.Portfolio._id,
        strategies,
      });
      if (error) {
        const reason = error.response && error.response.data && error.response.data.message;
        throw new Error(
          `Imported ${saved} of ${total} strategies. ${reason || "Could not save the rest."}`
        );
      }
      this.importMessage = `Imported ${saved} ${saved === 1 ? "strategy" : "strategies"} with ${trades} ${trades === 1 ? "trade" : "trades"}.`;
      if (basketStocks) {
        this.importMessage += ` ${basketStocks} stocks were combined into one basket.`;
      }
    },
    onOpenImport: function () {
      this.importMessage = "";
      this.importOpen = true;
    },
    onImportClose: function () {
      this.importOpen = false;
      this.importResult = null;
      this.importCombine = true;
      this.importBasketName = "Imported holdings";
    },
    onAddNewStrategy: function () {
      if (!this.Portfolio?._id) {
        return;
      }
      this.isEdit = !this.isEdit;
      this.AddStrategy(this.Portfolio._id);
    },
    onEditPortfolio: function (portfolio) {
      this.editPortfolio = portfolio;
    },
    onSavePortfolio: function (portfolio) {
      this.editPortfolio = null;
      this.SavePortfolio(portfolio);
    },
    onDeletePortfolio: async function (portfolio) {
      const target = portfolio || this.Portfolio;
      if (!target || !(target._id || target.id)) {
        return;
      }
      const name = target.name || "this portfolio";
      const ok = await confirmDelete(
        "Remove portfolio \"" +
          name +
          "\" and its strategies from your list? They will no longer appear in PaperTrade.",
        "Remove portfolio"
      );
      if (!ok) {
        return;
      }
      try {
        await this.DeletePortfolio(target);
      } catch (e) {
        console.error(e);
      }
    },
  },
  mounted: function () {
    this.$store.dispatch("docImportModule/GetImportCapabilities");
  },
  watch: {
    "Portfolio._id": function () {
      this.importMessage = "";
    },
  },
  mixins: [myMixins],
  data: function () {
    return {
      isEdit: false,
      editPortfolio: null,
      importOpen: false,
      importResult: null,
      importCombine: true,
      importBasketName: "Imported holdings",
      importMessage: "",
    };
  },
  setup() {
    let getLableConst = inject("GETCONST");
    return { getLableConst };
  },
};
</script>

<style scoped>
.import-basket {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem 1rem;
  margin-bottom: 0.75rem;
  padding: 0.5rem 0.6rem;
  border: 1px solid #f59e0b;
  border-radius: 0.375rem;
}
.import-basket-toggle,
.import-basket-name {
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
  font-size: 0.8125rem;
}
.import-empty {
  margin: 0.5rem 0;
  color: #6b7280;
}
.import-strategy {
  margin-bottom: 0.75rem;
  padding: 0.5rem 0.6rem;
  border: 1px solid #d1d5db;
  border-radius: 0.375rem;
}
:global(.dark) .import-strategy {
  border-color: #374151;
}
.import-strategy-off {
  opacity: 0.5;
}
.import-strategy-head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.4rem 1rem;
  margin-bottom: 0.35rem;
  font-size: 0.8125rem;
}
.import-strategy-name,
.import-lot {
  display: inline-flex;
  align-items: center;
  gap: 0.4rem;
}
.import-scroll {
  overflow-x: auto;
}
.import-table th {
  font-weight: 500;
}
.import-num {
  width: 5rem;
  padding: 0.1rem 0.3rem;
  border: 1px solid #d1d5db;
  border-radius: 0.25rem;
  background: transparent;
  color: inherit;
  font-size: 0.75rem;
  text-align: right;
}
:global(.dark) .import-num {
  border-color: #4b5563;
}
[v-cloak] {
  display: none;
}
.form-control {
  width: 200px;
}
.edit {
  display: none;
}
.isPortfolioEdit .edit {
  display: inline-flex;
}
.isPortfolioEdit .view {
  display: none;
}
.portfolio-empty-state {
  padding: 1.25rem 1rem;
}
.portfolio-empty-copy {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 500;
  line-height: 1.4;
  color: #6b7280;
}
:global(.dark) .portfolio-empty-copy {
  color: #9ca3af;
}
.strategy-empty {
  display: flex;
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  padding: 0.75rem 0.75rem;
  margin: 0 0.5rem;
  border: 1px dashed #9ca3af;
  border-radius: 0.375rem;
  background: transparent;
}
:global(.dark) .strategy-empty {
  border-color: #4b5563;
}
.strategy-empty-copy {
  margin: 0;
  flex: 1;
  min-width: 0;
  font-size: 0.8125rem;
  font-weight: 500;
  line-height: 1.3;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  color: #6b7280;
}
:global(.dark) .strategy-empty-copy {
  color: #9ca3af;
}
.strategy-empty-action {
  margin-left: 0.35rem;
  font-size: 0.8125rem;
  line-height: 1;
}
.strategy-empty-btn {
  flex-shrink: 0;
  margin-left: auto;
  width: auto;
  min-width: auto;
  padding: 0 0.65rem;
  height: 2rem;
}
.portfolio-header {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}
.portfolio-meta {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 0.75rem 1rem;
}
.portfolio-field {
  min-width: 0;
}
.portfolio-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.25rem;
}
@media (min-width: 768px) {
  .portfolio-meta {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
@media (min-width: 1024px) {
  .portfolio-header {
    flex-direction: row;
    align-items: flex-start;
    gap: 0.5rem;
  }
  .portfolio-meta {
    flex: 1;
    grid-template-columns: repeat(6, minmax(0, 1fr));
    gap: 0.5rem;
  }
  .portfolio-actions {
    flex-shrink: 0;
    margin-left: auto;
    padding-top: 0.25rem;
  }
}
</style>
