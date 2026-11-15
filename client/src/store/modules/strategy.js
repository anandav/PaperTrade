import {
    GETALLSTRATEGIES,
    ADDEDITSTRATEGY,
    DELETESTRATEGY,
    SETEXCHANGEDETAIL,
} from "../mutationtype";

import axios from "axios";

const apiUrl = process.env.APIURL || "/";
const strategyModule = {
    namespaced: true,
    state: {
        Strategies: [],

    },
    getters: {
        Strategies: state => {
            return state.Strategies;
        },
    },
    mutations: {
        [GETALLSTRATEGIES](state, _strategies) {
            state.Strategies = Array.isArray(_strategies) ? _strategies : [];
            state.Strategies.forEach(s => {
                s.x0 = s.x1 = undefined;
                if (!Array.isArray(s.trades)) {
                    s.trades = [];
                }
                s.trades.forEach(t => { t.checked = undefined; });
            });
        },
        [ADDEDITSTRATEGY](state, _strategy) {
            if (!_strategy) {
                return;
            }
            if (!Array.isArray(_strategy.trades)) {
                _strategy.trades = [];
            }
            var foundIndex = state.Strategies.findIndex(x => x._id == _strategy._id);
            if (foundIndex > -1) {
                Object.assign(state.Strategies[foundIndex], _strategy);
            } else {
                state.Strategies = [_strategy, ...state.Strategies];
            }
        },
        [DELETESTRATEGY](state, _strategyId) {
            for (let i = 0, l = state.Strategies.length; i < l; i++) {
                if (state.Strategies[i]._id == _strategyId) {
                    state.Strategies.splice(i, 1);
                    return;
                }
            }
        },
        [SETEXCHANGEDETAIL](state, exchangeDetail) {
            state.ExchangeDetail = exchangeDetail
        },

    },
    actions: {
        GetAllStrategies: async function ({ commit }, item) {
            axios.post(apiUrl + "strategy/findusingportfolioid", {
                "fieldName": "portfolio",
                "fieldValue": item._id,
            }).then(function (res) {
                if (res.data) {
                    commit(GETALLSTRATEGIES, res.data);
                }
            });
        },
        AddStrategy({ commit }, _pid) {
            var item = {
                name: "Strategy",
                description: "",
                symbol: "NIFTY",
                symboltype: "Indices",
                portfolio: _pid,
                lotsize: 65,
                strikepricestep: 50,
                trades: [],
            };
            return axios.post(apiUrl + "strategy/save", item).then(function (res) {
                if (res && res.status >= 200 && res.status < 300 && res.data) {
                    const strategy = {
                        ...res.data,
                        isedit: true,
                        trades: Array.isArray(res.data.trades) ? res.data.trades : [],
                    };
                    commit(ADDEDITSTRATEGY, strategy);
                    return strategy;
                }
            });
        },
        EditStrategy({ commit }, item) {
            return axios.post(apiUrl + "strategy/save", item).then(function (res) {
                if (res && res.status >= 200 && res.status < 300 && res.data) {
                    const strategy = {
                        ...res.data,
                        trades: Array.isArray(res.data.trades)
                            ? res.data.trades
                            : (item.trades || []),
                    };
                    commit(ADDEDITSTRATEGY, strategy);
                    return strategy;
                }
            });
        },
        DeleteStrategy({ commit }, item) {
            return axios.post(apiUrl + "strategy/delete", item).then(function (res) {
                if (res && res.status >= 200 && res.status < 300) {
                    commit(DELETESTRATEGY, item._id);
                }
            })
        },
        MoveStrategy({ commit }, { Strategy, PortfolioID }) {
            Strategy.portfolio = PortfolioID;
            return axios.post(apiUrl + "strategy/save", Strategy).then(function (res) {
                if (res && res.status >= 200 && res.status < 300 && res.data) {
                    commit(DELETESTRATEGY, res.data._id || Strategy._id);
                }
            });
        },
        MergeStrategy({ commit, rootGetters }, { SourceStrategy, DestinationStrategyID }) {
            const allStrategies = rootGetters["strategyModule/Strategies"];

            let DestinationStrategy;
            allStrategies.forEach(x => {
                if (x._id == DestinationStrategyID) {
                    DestinationStrategy = x;
                }
            })

            const intoBasket = DestinationStrategy && DestinationStrategy.ismultiplesymbol
                && DestinationStrategy.symboltype == "Equity" && SourceStrategy.symboltype == "Equity";
            if (DestinationStrategy && (intoBasket || (SourceStrategy.symbol == DestinationStrategy.symbol
                && SourceStrategy.lotsize == DestinationStrategy.lotsize
                && SourceStrategy.strikepricestep == DestinationStrategy.strikepricestep))) {

                SourceStrategy.trades.forEach(x => {
                    x._id = undefined;
                    if (intoBasket && !x.symbol) {
                        x.symbol = SourceStrategy.symbol;
                    }
                });
                DestinationStrategy.trades = [...DestinationStrategy.trades, ...SourceStrategy.trades];
                return axios.post(apiUrl + "strategy/save", DestinationStrategy).then(function () {
                    return axios.post(apiUrl + "strategy/delete", SourceStrategy).then(function (res2) {
                        if (res2 && res2.status >= 200 && res2.status < 300) {
                            commit(DELETESTRATEGY, SourceStrategy._id);
                        }
                    });
                });
            } else {
                console.error("Source and destination strategy not matching (Symbol/Lot size/Strike Price Step).");
            }
        },
        async ImportStrategies(context, file) {
            const form = new FormData();
            form.append("file", file);
            const response = await axios.post(apiUrl + "import/papertrade", form);
            return response.data;
        },
        async SaveImportedStrategies({ dispatch }, { portfolioId, strategies }) {
            let saved = 0;
            let trades = 0;
            let error = null;
            for (const strategy of strategies) {
                try {
                    await axios.post(apiUrl + "strategy/save", {
                        ...strategy,
                        portfolio: portfolioId,
                        trades: strategy.trades.map((trade) => {
                            const clean = { ...trade };
                            delete clean.units;
                            return clean;
                        }),
                    });
                    saved += 1;
                    trades += strategy.trades.length;
                } catch (err) {
                    error = err;
                    break;
                }
            }
            if (saved) {
                await dispatch("GetAllStrategies", { _id: portfolioId });
            }
            return { saved, trades, error };
        },
        AddStrategyFromDataModule({ dispatch }, Strategy) {
            dispatch("EditStrategy", Strategy);
        },
        CommitStrategy({ commit }, Strategy) {
            commit(ADDEDITSTRATEGY, Strategy);
        }
    },
};

export default strategyModule;