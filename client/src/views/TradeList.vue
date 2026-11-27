<template>
  <div class="trade-list">
    <div
      class="trade-empty"
      v-if="!PropStrategy.isarchive && !hasTradeLegs"
    >
      <p class="trade-empty-copy">
        No trades yet. Add a call, put, future, or equity leg to track P&amp;L
        and payoff.
      </p>
      <button
        class="btn dark:text-orange-400 tooltip trade-empty-btn"
        type="button"
        :aria-label="getLableConst.addTrade"
        @click="onBindAddEditTrade()"
      >
        <i class="material-icons" aria-hidden="true">playlist_add</i>
        <span class="trade-empty-action">{{ getLableConst.addTrade }}</span>
        <tooltip :Value="getLableConst.addTrade" Location="bottom end" />
      </button>
    </div>
    <div
      class="trade-scroll"
      v-if="!PropStrategy.isarchive && hasTradeLegs"
      @dragover.prevent
      @dragenter.prevent
    >
      <div class="table trade-table w-full border-collapse">
        <div class="table-row-group">
          <div
            class="table-row text-xs text-right text-gray-900 dark:text-white"
          >
            <div class="table-cell trade-col-drag"></div>
            <div class="table-cell px-1 py-3 w-12">
              <label class="block ">
                <input
                  type="checkbox"
                  class="mini-checkbox"
                  aria-label="Select all trades"
                  v-model="SelectAll"
                />
              </label>
            </div>
            <div
              class="table-cell px-1 py-3"
              v-if="PropStrategy.symboltype != 'Equity'"
            >
              Strike Price
            </div>
            <div class="table-cell px-1 py-3">Trade Type</div>
            <div class="table-cell px-1 py-3">B/S</div>
            <div class="table-cell px-1 py-3">Qty</div>
            <div class="table-cell px-1 py-3">Spot Price</div>
            <div class="table-cell px-1 py-3" v-if="showLtpColumn">
              LTP
            </div>
            <div class="table-cell px-1 py-3">Total Price</div>
            <div class="table-cell px-1 trade-actions-col">
              <div class="trade-actions trade-actions-header">
                <button
                  class="btn dark:text-orange-400 tooltip view"
                  type="button"
                  :aria-label="getLableConst.addTrade"
                  @click="onBindAddEditTrade()"
                  v-if="!this.PropStrategy.isarchive"
                >
                  <i class="material-icons" aria-hidden="true">playlist_add</i>
                  <tooltip
                    :Value="getLableConst.addTrade"
                    Location="bottom end"
                  />
                </button>

                <button
                  class="btn tooltip"
                  type="button"
                  aria-label="Exit all open trades"
                  @click="onExitAllTrade()"
                >
                  <i class="material-icons" aria-hidden="true">exit_to_app</i>
                  <tooltip Value="Exit all open trades" Location="bottom end" />
                </button>
                <dropdown
                  class="text-red-600 inline-block view tooltip"
                  Tooltip="Refresh prices (LTP)"
                  TooltipLocation="bottom end"
                  :Icon="`currency_rupee`"
                  :Items="LTPAction"
                  :Type="`Menu`"
                  :MinItem="2"
                  @itemclicked="onLTPDropDownItemClicked"
                >
                </dropdown>
              </div>
            </div>
          </div>
        </div>
        <div class="table-row-group" @drop="onDrop($event)">
          <div
            class="
              table-row
              text-right
              border-t border-gray-300
              dark:border-gray-600
            "
            draggable="true"
            @dragover="onDragOver($event, index)"
            @dragstart="onDragStart($event, item, index)"
            @keyup.113="onInlineEditTrade(item)"
            v-for="(item, index) in PropStrategy.trades"
            :key="item._id"
            :data-id="item._id"
            :data-order="item.order"
            :class="[
              item && editTrade && item._id == editTrade._id
                ? `isTradeEdit`
                : ``,
              item.color,
            ]"
            v-cloak
          >
            <div class="table-cell trade-col-drag" v-show="!item.ismove">
              <svg
                class="
                  cursor-move
                  pt-1
                  view
                  fill-current
                  text-gray-400
                  dark:text-gray-500
                "
                width="10"
                height="15"
                viewBox="0 0 2 5"
                version="1.1"
                aria-hidden="true"
              >
                <path
                  id="rect2026"
                  style="stroke-width: 0.264583"
                  d="M 1.7134726,6.3056817 H 2.4866974 V 7.0479501 H 1.7134726 Z m -1.48504562,0 H 1.0016518 V 7.0479501 H 0.22842698 Z M 1.7134726,5.1017156 H 2.4866974 V 5.8439839 H 1.7134726 Z m -1.48504562,0 H 1.0016518 V 5.8439839 H 0.22842698 Z M 1.7067486,3.9151924 H 2.4799734 V 4.6574607 H 1.7067486 Z m -1.48504561,0 H 0.99492782 V 4.6574607 H 0.22170299 Z M 1.7067486,2.7112265 H 2.4799734 V 3.4534948 H 1.7067486 Z m -1.48504561,0 H 0.99492782 V 3.4534948 H 0.22170299 Z M 1.704524,1.4995462 H 2.4777489 V 2.2418146 H 1.704524 Z m -1.48504551,0 H 0.99270332 V 2.2418146 H 0.21947849 Z M 1.704524,0.29558012 H 2.4777489 V 1.0378485 H 1.704524 Z m -1.48504551,0 H 0.99270332 V 1.0378485 H 0.21947849 Z"
                />
              </svg>
            </div>
            <div class="table-cell px-1 py-2 trade-select-cell">
              <div class="trade-select-row">
                <button
                  class="trade-color-btn tooltip view"
                  type="button"
                  aria-label="Change row highlight"
                  @click="onChangeColor(item)"
                >
                  <i class="material-icons" aria-hidden="true">palette</i>
                  <tooltip Value="Change row highlight" Location="above start" />
                </button>
                <label class="trade-check-label">
                  <input
                    type="checkbox"
                    class="mini-checkbox view"
                    :value="item._id"
                    :aria-label="'Select trade ' + item._id"
                    v-model="selectedIDs"
                    @change="onCheckStateChanged(item)"
                  />
                </label>
              </div>
            </div>
            <div
              class="table-cell px-1 py-2"
              v-if="PropStrategy.symboltype != 'Equity'"
            >
              <div
                v-show="item.tradetype == 'Call' || item.tradetype == 'Put'"
                class="view strike-controls"
              >
                <button
                  class="tooltip"
                  type="button"
                  aria-label="Lower strike by one step"
                  @click="onIncrementDecrement(-1, item)"
                >
                  <i class="font13px material-icons" aria-hidden="true"
                    >arrow_downward</i
                  >
                  <tooltip Value="Lower strike" />
                </button>
                <span>
                  {{ item.selectedstrike }}
                </span>
                <button
                  class="tooltip"
                  type="button"
                  aria-label="Raise strike by one step"
                  @click="onIncrementDecrement(1, item)"
                >
                  <i class="font13px material-icons" aria-hidden="true"
                    >arrow_upward</i
                  >
                  <tooltip Value="Raise strike" />
                </button>
              </div>
              <div
                v-show="item.tradetype == 'Call' || item.tradetype == 'Put'"
                class="edit"
              >
                <input
                  v-model="item.selectedstrike"
                  :step="PropStrategy.strikepricestep"
                  @keydown.enter="onInlineSaveTrade(item)"
                  type="number"
                  class="trade-edit-input text-right"
                />
              </div>
            </div>
            <div class="table-cell px-1 py-2">
              <span class="view">
                {{ item.tradetype }}
              </span>
              <select
                class="trade-edit-select edit"
                :id="'tt-' + item._id"
                v-model="item.tradetype"
                aria-label="Trade type"
              >
                  <option
                    :key="key"
                    v-for="(value, key) in AvailableTradeTypes"
                    v-bind:value="value"
                  >
                    {{ value }}
                  </option>
              </select>
            </div>
            <div class="table-cell px-1 py-2">
              <span class="view" :class="sideClass(item.buyorsell)">
                {{ item.buyorsell }}
              </span>
              <SwitchButton
                :PropTrade="item"
                AriaLabel="Buy or Sell"
              />
            </div>
            <div class="table-cell px-1 py-2">
              <span class="view">
                {{ item.quantity }}
              </span>
              <input
                v-model="item.quantity"
                min="1"
                type="number"
                class="trade-edit-input trade-edit-qty edit text-right"
                @keydown.enter="onInlineSaveTrade(item)"
              />
            </div>
            <div class="table-cell px-1 py-2">
              <span class="view">
                {{ $filters.decimal2(item.price) }}
              </span>
              <input
                v-model="item.price"
                type="text"
                class="trade-edit-input trade-edit-price edit text-right"
                @keydown.enter="onInlineSaveTrade(item)"
              />
            </div>
            <div v-if="showLtpColumn" class="table-cell px-1 py-2">
              <div v-if="item.lasttradedprice >= 0" class="ltp-cell">
                <button
                  class="tooltip"
                  type="button"
                  aria-label="Copy last price into spot price"
                  @click="onLTPClick(item)"
                >
                  <i class="font13px material-icons" aria-hidden="true">west</i>
                  <tooltip
                    Value="Use last price as spot"
                    Location="above end"
                  />
                </button>

                <span>
                  {{ $filters.decimal2(item.lasttradedprice) }}
                </span>
              </div>
              <span v-else class="trade-muted">-</span>
            </div>
            <div class="table-cell px-1 py-2">
              {{
                item.buyorsell == "Buy"
                  ? (
                      item.price *
                      (effectiveLotSize(PropStrategy) * item.quantity) *
                      -1
                    ).toFixed(2)
                  : (
                      item.price *
                      (effectiveLotSize(PropStrategy) * item.quantity)
                    ).toFixed(2)
              }}
            </div>
            <div class="table-cell px-1">
              <div class="trade-actions">
                <button
                  class="btn tooltip view"
                  type="button"
                  :aria-label="getLableConst.editTrade"
                  @click="onInlineEditTrade(item)"
                >
                  <i class="material-icons" aria-hidden="true">edit</i>
                  <tooltip
                    :Value="getLableConst.editTrade"
                    Location="above end"
                  />
                </button>
                <button
                  class="btn tooltip edit"
                  type="button"
                  :aria-label="getLableConst.saveTrade"
                  @click="onInlineSaveTrade(item)"
                >
                  <i class="material-icons" aria-hidden="true">save</i>
                  <tooltip
                    :Value="getLableConst.saveTrade"
                    Location="above end"
                  />
                </button>
                <button
                  class="btn tooltip view"
                  type="button"
                  :aria-label="getLableConst.exitTrade"
                  v-show="!item.isexit"
                  @click="onInlineExitTrade(item)"
                >
                  <i class="material-icons" aria-hidden="true">logout</i>
                  <tooltip
                    :Value="getLableConst.exitTrade"
                    Location="above end"
                  />
                </button>
                <button
                  class="btn tooltip text-red-600 dark:text-red-400"
                  type="button"
                  :aria-label="getLableConst.deleteTrade"
                  @click="onDeleteTrade(PropStrategy._id, item._id)"
                >
                  <i class="material-icons" aria-hidden="true"
                    >delete_forever</i
                  >
                  <tooltip
                    :Value="getLableConst.deleteTrade"
                    Location="above end"
                  />
                </button>
              </div>
            </div>
          </div>
        </div>
        <div class="table-row-group">
          <div class="table-row text-right border-t border-yellow-500">
            <div class="table-cell trade-col-drag"></div>
            <div class="table-cell"></div>
            <div
              class="table-cell"
              v-if="PropStrategy.symboltype != 'Equity'"
            ></div>
            <div class="table-cell"></div>
            <div class="table-cell"></div>
            <div class="table-cell"></div>
            <div class="table-cell"></div>
            <div class="table-cell" v-if="showLtpColumn"></div>
            <div class="table-cell px-1 py-2 trade-pnl-cell">
              <span class="trade-pnl-label">P&L</span>
              <span :class="FgColor">{{ $filters.decimal2(TotalAmount) }}</span>
            </div>
            <div class="table-cell trade-actions-col"></div>
          </div>
        </div>
      </div>
    </div>
    <div v-if="this.PropStrategy.isarchive" class="trade-archived">
      <span class="trade-pnl-label">Archived. Simulated P&amp;L</span>
      <span :class="FgColor">
        {{ $filters.decimal2(TotalAmount) }}
      </span>
    </div>
  </div>
</template>
<script>
import { inject } from "vue";
import { mapActions, mapState, mapGetters } from "vuex";
import myMixins from "../shared/chart";
import SwitchButton from "../components/ui/SwitchButton";
import { confirmDelete } from "../shared/confirmDialog";

export default {
  name: "TradeList",
  mixins: [myMixins],
  components: {
    SwitchButton,
    // TradeListRow,
  },
  data: function () {
    return {
      selectedIDs: [],
      editTrade: null,

      // txtAddTrade: this.$getConst("addTrade"),
      // txtEditTrade: this.$getConst("editTrade"),
      // txtSaveTrade: this.$getConst("saveTrade"),
      // txtExitTrade: this.$getConst("exitTrade"),
      // txtDeleteTrade: this.$getConst("deleteTrade"),
      // txtGetLiveData: this.$getConst("getLiveData"),

      bgColor: ["bg-red-100", "bg-green-100", "bg-orange-200"],
      TradeAction: [
        { _id: "1", name: "Exit", icon: "logout", click: "" },
        { _id: "2", name: "Duplicate", icon: "content_copy", click: "" },
        {
          _id: "3",
          name: "Delete",
          icon: "delete_forever",
          click: "",
          color: "text-red-600 dark:text-red-700",
        },
      ],
      LTPAction: [
        { _id: "updateltp", name: "Refresh last prices", icon: "get_app", click: "" },
        { _id: "updateexit", name: "Refresh exit prices", icon: "vertical_align_bottom", click: "" },
        { _id: "updateall", name: "Refresh all prices", icon: "save_alt", click: "" }
      ],
      pnlpercentage: 0,
    };
  },
  props: {
    PropStrategy: {},
    PropSelectedTraded: { type: Array },
    EditTradeForExternal: {},
    TTL: { value: 0 },
    //pnlpercentage : {type : int, value :0},
  },
  methods: {
    ...mapActions({
      EditStrategy: "strategyModule/EditStrategy",
      AddEditTrade: "tradeModule/AddEditTrade",
      BindAddEditTrade: "tradeModule/BindAddEditTrade",
      DeleteTrade: "tradeModule/DeleteTrade",
      CheckStateChanged: "tradeModule/CheckStateChanged",
      GetLiveData: "dataModule/GetLiveData",
    }),
    refreshPayoffChart: function () {
      this.$nextTick(() => {
        this.GenerateChart(this.PropStrategy);
      });
    },
    onDeleteTrade: async function (sid, tid) {
      const ok = await confirmDelete(
        "Delete this trade leg? You cannot undo this action.",
        "Delete trade"
      );
      if (!ok) {
        return;
      }
      this.DeleteTrade({ sid, tid }).then(() => {
        this.refreshPayoffChart();
      });
    },
    onGetLiveData: function (action) {
      const symbol = (this.PropStrategy?.symbol || "").toString().trim();
      if (!symbol && !this.PropStrategy?.ismultiplesymbol) {
        window.alert(
          "Set a Symbol on this strategy before refreshing prices."
        );
        return;
      }
      this.GetLiveData({
        portfolio: this.Portfolio,
        strategy: this.PropStrategy,
        action: action,
      }).then((quoteError) => {
        if (quoteError) window.alert(quoteError);
        this.refreshPayoffChart();
      }).catch(() => {
        window.alert("Could not refresh prices. Please try again.");
      });
    },
    onInlineEditTrade: function (trade) {
      this.editTrade = trade;
    },
    onInlineSaveTrade: function (trade) {
      this.editTrade = null;
      trade.selectedstrike =
        trade.tradetype == "Call" || trade.tradetype == "Put"
          ? trade.selectedstrike
          : undefined;
      this.AddEditTrade(trade).then(() => {
        this.$emit("onItemEnterKeyPressed");
        this.refreshPayoffChart();
      });
    },
    onDragStart: function (e) {
      ///Ref:// https://github.com/WebDevSimplified/Drag-And-Drop
      const row = e.target;
      row.classList.add("dragging");
      row.classList.add("bg-pink-100");
    },
    onDragOver: function (e) {
      const row = e.target.parentElement;
      if (row.classList.contains("table-row")) {
        const container = row.parentElement;
        const afterElement = this.getDragAfterElement(container, e.clientY);
        const draggable = document.querySelector(".dragging");
        if (afterElement == null) {
          container.appendChild(draggable);
        } else {
          container.insertBefore(draggable, afterElement);
        }
      }
    },
    onDrop: function (e) {
      e.preventDefault();
      const row = document.querySelector(".dragging");
      row.classList.remove("dragging");
      row.classList.remove("bg-pink-100");
      const tableRowsGroup = row.closest(".table-row-group");
      const tableRows = tableRowsGroup.querySelectorAll(".table-row");
      let i = 0;
      tableRows.forEach((row) => {
        this.PropStrategy.trades.forEach((y) => {
          const x = row.getAttribute("data-id");
          if (x == y._id) {
            y.order = i;
          }
        });
        i += 1;
      });
      this.EditStrategy(this.PropStrategy).then(() => {
        this.refreshPayoffChart();
      });
    },
    onInlineExitTrade: function (trade) {
      var _exitTrade = this.getOppositeTrade(trade);
      this.AddEditTrade(_exitTrade).then(() => {
        this.refreshPayoffChart();
      });
    },
    onExitAllTrade: function () {
      var trades = this.PropStrategy.trades || [];
      var chain = Promise.resolve();
      trades.forEach((trade, index) => {
        chain = chain.then(() => {
          return new Promise((resolve) => {
            setTimeout(() => {
              this.AddEditTrade(this.getOppositeTrade(trade)).then(resolve);
            }, index * 200);
          });
        });
      });
      chain.then(() => {
        this.refreshPayoffChart();
      });
    },
    onCheckStateChanged: function (trade) {
      trade.checked = !trade.checked;
      this.CheckStateChanged(this.PropStrategy).then(() => {
        this.refreshPayoffChart();
      });
    },
    onBindAddEditTrade: function () {
      this.BindAddEditTrade(this.PropStrategy).then(() => {
        this.refreshPayoffChart();
      });
    },
    onChangeColor: function (trade) {
      const findNextColor = (val) => {
        let index = -1;
        for (let i = 0; i < this.bgColor.length; i++) {
          if (this.bgColor[i] == val) {
            index = i;
          }
        }
        if (index == -1) {
          return this.bgColor[0];
        } else {
          return this.bgColor[index + 1];
        }
      };
      trade.color = findNextColor(trade.color);
      this.AddEditTrade(trade);
    },
    sideClass: function (side) {
      if (side == "Buy") {
        return "text-green-700 dark:text-green-400";
      }
      if (side == "Sell") {
        return "text-red-700 dark:text-red-400";
      }
      return "";
    },
    onLTPClick: function (trade) {
      trade.price = trade.lasttradedprice;
      this.AddEditTrade(trade).then(() => {
        this.refreshPayoffChart();
      });
    },
    onActionDropDownItemClicked: function (
      control,
      actionid,
      actionname,
      item
    ) {
      if (actionid == 3) {
        this.onInlineExitTrade(item);
      }
    },
    onLTPDropDownItemClicked: function (control, action) {
      this.onGetLiveData(action);
    },
    onIncrementDecrement(incdec, trade) {
      trade.selectedstrike =
        trade.selectedstrike + incdec * this.PropStrategy.strikepricestep;
      this.AddEditTrade(trade).then(() => {
        this.$emit("onItemEnterKeyPressed");
        this.refreshPayoffChart();
      });
    },
    getDragAfterElement: function (container, y) {
      const draggableElements = [
        ...container.querySelectorAll(".table-row:not(.dragging)"),
      ];

      return draggableElements.reduce(
        (closest, child) => {
          const box = child.getBoundingClientRect();
          const offset = y - box.top - box.height / 2;

          if (offset < 0 && offset > closest.offset) {
            return { offset: offset, element: child };
          } else {
            return closest;
          }
        },
        { offset: Number.NEGATIVE_INFINITY }
      ).element;
    },
    getSortedTrades: function () {
      const compare = function (a, b) {
        if (a.order < b.order) return -1;
        if (a.order > b.order) return 1;
        return 0;
      };
      if (this.PropStrategy.trades.length > 0) {
        return this.PropStrategy.trades.sort(compare);
      } else {
        return this.PropStrategy.trades;
      }
    },
    getOppositeTrade: function (trade) {
      var _exitTrade = { ...trade };
      _exitTrade.buyorsell = _exitTrade.buyorsell == "Buy" ? "Sell" : "Buy";
      _exitTrade.isexit = true;
      _exitTrade.partnerid = _exitTrade._id;
      _exitTrade._id = null;
      _exitTrade.sid = this.PropStrategy._id;
      return _exitTrade;
    }
    ,
  },
  mounted() {
    this.SelectAll = true;
  },
  computed: {
    ...mapGetters({
      Portfolio: "portfolioModule/Portfolio",
    }),

    ...mapState(["TradeSelectChange"]),
    SelectAll: {
      ///ref: https://stackoverflow.com/questions/33571382/check-all-checkboxes-vuejs
      get: function () {
        return this.PropStrategy.trades
          ? this.PropStrategy.trades.length == this.selectedIDs.length
          : false;
      },
      set: function (value) {
        var selected = [];
        this.PropStrategy?.trades?.forEach(function (t) {
          if (value) {
            selected.push(t._id);
          }
          t.checked = value;
        });
        this.selectedIDs = selected;

        if (!this.PropStrategy.isarchive) {
          this.CheckStateChanged(this.PropStrategy).then(() => {
            this.refreshPayoffChart();
          });
        }
      },
    },

    hasTradeLegs: function () {
      return this.hasTrades(this.PropStrategy);
    },
    AvailableTradeTypes: function () {
      if (this.PropStrategy.symboltype == "Equity") {
        return { 4: "Equity" };
      }
      return this.TRADETYPE;
    },
    showLtpColumn: function () {
      return !!(this.Portfolio && this.Portfolio.exchange);
    },
    TotalAmount: function () {
      if (!this.hasTradeLegs) {
        return 0;
      }
      let price = 0;
      const selected = this.selectedIDs || [];
      this.PropStrategy?.trades?.forEach((_trade) => {
        if (selected.length && !selected.includes(_trade._id)) {
          return;
        }
        const lotsize = this.effectiveLotSize(this.PropStrategy);
        if (_trade.buyorsell == "Buy") {
          price = price - _trade.price * (lotsize * _trade.quantity);
        } else {
          price = price + _trade.price * (lotsize * _trade.quantity);
        }
      });
      return price;
    },
    PnLPercnet: {
      get: function () {
        return this.pnlpercentage;
      },
      set: function (value) {
        this.pnlpercentage = value;
      },
    },
    FgColor: function () {
      if (!this.hasTradeLegs) {
        return { "text-gray-500": true, "dark:text-gray-400": true };
      }
      return {
        "text-green-700 dark:text-green-400": this.TotalAmount >= 0,
        "text-red-700 dark:text-red-400": this.TotalAmount < 0,
      };
    },
  },
  watch: {
    TTL(val) {
      this.pnlpercentage = val;
    }
  },
  setup() {
    let getLableConst = inject('GETCONST');
    return { getLableConst };
  },
};
</script>
<style scoped>
[v-cloak] {
  display: none;
}

.edit {
  display: none !important;
}

.isTradeEdit .edit {
  display: inline-flex !important;
}

.isTradeEdit .view {
  display: none !important;
}

.isTradeEdit select.edit,
.isTradeEdit input.edit,
.isTradeEdit .trade-edit-select,
.isTradeEdit .trade-edit-input {
  display: inline-block !important;
}

.trade-empty {
  display: flex;
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
  padding: 0.65rem 0.5rem;
  width: 100%;
}
.trade-empty-copy {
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
:global(.dark) .trade-empty-copy {
  color: #9ca3af;
}
.trade-empty-action {
  margin-left: 0.35rem;
  font-size: 0.8125rem;
  line-height: 1;
}
.trade-empty-btn {
  flex-shrink: 0;
  margin-left: auto;
  width: auto;
  min-width: auto;
  padding: 0 0.65rem;
  height: 2rem;
}
.trade-scroll {
  width: 100%;
  max-width: 100%;
  overflow-x: auto;
  overflow-y: visible;
  -webkit-overflow-scrolling: touch;
  padding-bottom: 0.25rem;
}

.trade-table {
  min-width: 720px;
  font-variant-numeric: tabular-nums;
}

.trade-muted {
  color: #6b7280;
}

:global(.dark) .trade-muted {
  color: #9ca3af;
}

.trade-archived {
  display: flex;
  align-items: baseline;
  padding: 0.25rem 0;
  font-size: 0.8125rem;
  font-variant-numeric: tabular-nums;
}

.trade-color-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  height: 1.75rem;
  width: 1.75rem;
  padding: 0;
  border: 0;
  border-radius: 0.25rem;
  background: transparent;
  color: #6b7280;
  cursor: pointer;
}

.trade-color-btn i {
  font-size: 15px;
  line-height: 1;
}

.trade-color-btn:hover {
  color: #374151;
  background-color: rgba(107, 114, 128, 0.12);
}

:global(.dark) .trade-color-btn {
  color: #9ca3af;
}

:global(.dark) .trade-color-btn:hover {
  color: #e5e7eb;
  background-color: rgba(156, 163, 175, 0.12);
}

.trade-color-btn:focus-visible,
.strike-controls button:focus-visible,
.ltp-cell button:focus-visible {
  outline: 2px solid #9ca3af;
  outline-offset: 1px;
}

:global(.dark) .trade-table .bg-red-100 {
  background-color: rgba(248, 113, 113, 0.14);
}

:global(.dark) .trade-table .bg-green-100 {
  background-color: rgba(74, 222, 128, 0.12);
}

:global(.dark) .trade-table .bg-orange-200 {
  background-color: rgba(251, 146, 60, 0.16);
}

.trade-actions {
  display: inline-flex;
  flex-wrap: nowrap;
  align-items: center;
  justify-content: flex-end;
  gap: 0.2rem;
  position: relative;
  z-index: 1;
}

.trade-actions-header {
  z-index: 2;
}

.trade-actions-col {
  min-width: 6.5rem;
  overflow: visible;
}

.trade-col-drag {
  width: 1rem;
  min-width: 1rem;
}

.trade-pnl-cell {
  white-space: nowrap;
  vertical-align: middle;
}

.trade-pnl-label {
  display: inline;
  margin-right: 0.4rem;
  font-size: 0.75rem;
  font-weight: 500;
  color: #6b7280;
}

:global(.dark) .trade-pnl-label {
  color: #9ca3af;
}

.trade-edit-select {
  box-sizing: border-box;
  width: 5.5rem;
  min-width: 5.5rem;
  height: 2rem;
  min-height: 2rem;
  padding: 0.2rem 0.35rem;
  border: 1px solid #d1d5db;
  border-radius: 0.375rem;
  background-color: transparent;
  color: inherit;
  font-size: 0.8125rem;
  font-weight: 500;
  line-height: 1.2;
  cursor: pointer;
}

:global(.dark) .trade-edit-select {
  border-color: #4b5563;
  background-color: #1f2937;
}

.trade-edit-select:focus {
  outline: 2px solid #9ca3af;
  outline-offset: 1px;
}

.trade-edit-input {
  box-sizing: border-box;
  width: 4.5rem;
  min-width: 4.5rem;
  height: 2rem;
  min-height: 2rem;
  padding: 0.2rem 0.4rem;
  border: 1px solid #d1d5db;
  border-radius: 0.375rem;
  background-color: transparent;
  color: inherit;
  font-size: 0.8125rem;
  font-weight: 500;
  line-height: 1.2;
}

.trade-edit-qty {
  width: 3.25rem;
  min-width: 3.25rem;
}

.trade-edit-price {
  width: 5rem;
  min-width: 5rem;
}

:global(.dark) .trade-edit-input {
  border-color: #4b5563;
  background-color: #1f2937;
}

.trade-edit-input:focus {
  outline: 2px solid #9ca3af;
  outline-offset: 1px;
}

.trade-actions .tooltip,
.trade-actions .dropdown {
  overflow: visible;
}

.trade-actions .btn,
.trade-actions .dropdown {
  vertical-align: middle;
}

.trade-select-cell {
  vertical-align: middle;
  white-space: nowrap;
  width: 1%;
  min-width: 3.5rem;
}

.trade-select-row {
  display: inline-flex;
  flex-direction: row;
  flex-wrap: nowrap;
  align-items: center;
  justify-content: flex-start;
  gap: 0.25rem;
  height: 1.75rem;
}

.trade-select-row .btn-mini {
  flex: 0 0 auto;
}

.trade-check-label {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  height: 1.75rem;
  margin: 0;
  line-height: 1;
}

.trade-check-label .mini-checkbox {
  margin: 0;
  vertical-align: middle;
}

.strike-controls,
.ltp-cell {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 0.1rem;
}

.strike-controls button,
.ltp-cell button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  height: 1.75rem;
  width: 1.75rem;
  padding: 0;
  border: 0;
  background: transparent;
  color: inherit;
  cursor: pointer;
}
</style>
