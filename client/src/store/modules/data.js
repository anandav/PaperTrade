// import "dotenv/config";
import {

    SETEXCHANGEDETAIL,
    SETCURRENTEXCHANGE,
    SETLOADEDEXCHANGE,
} from "../mutationtype";
import axios from "axios";

const apiUrl = process.env.APIURL || "/";
let pendingLoad = null;
let pendingExchange = "";

export default {
    namespaced: true,
    state: {
        CurrentExchange: "",
        Exchanges: [],
        SymbolTypes: [],
        Symbols: [],
        LoadedExchange: null,
    },
    getters: {
        CurrentExchange: state => {
            return state.CurrentExchange;
        },
        Exchanges: state => {
            return state.Exchanges;
        },
        SymbolTypes: state => {
            return state.SymbolTypes;
        },
        Symbols: state => {
            return state.Symbols;
        },

    },
    mutations: {
        [SETEXCHANGEDETAIL](state, data) {
            state.Exchanges = data.ExchangeDetail.Exchanges;
            state.SymbolTypes = data.ExchangeDetail.SymbolTypes;
            state.Symbols = data.Symbols;
        },
        [SETCURRENTEXCHANGE](state, currentExchange) {
            state.CurrentExchange = currentExchange;
        },
        [SETLOADEDEXCHANGE](state, exchange) {
            state.LoadedExchange = exchange;
        },
    },
    actions: {
        PortfolioLoad({ commit, state }, { portfolio, action }) {
            const exchange = portfolio.exchange || "";
            const loaded = state.LoadedExchange === exchange && state.SymbolTypes.length > 0 && state.Symbols.length > 0;
            if (loaded) {
                commit(SETCURRENTEXCHANGE, exchange || state.CurrentExchange);
                return Promise.resolve();
            }
            if (pendingLoad && pendingExchange === exchange) {
                return pendingLoad;
            }
            let postData = {
                portfolio,
                action,
            };
            let url = `${apiUrl}data/`;
            if (exchange) {
                commit(SETCURRENTEXCHANGE, exchange);
            }
            const request = axios.post(url, postData).then(function (res) {
                if (res.status == 200 && pendingLoad === request) {
                    commit(SETEXCHANGEDETAIL, res.data);
                    commit(SETLOADEDEXCHANGE, exchange);
                }
            }).catch(function () {
                if (pendingLoad === request) {
                    commit(SETLOADEDEXCHANGE, null);
                }
            }).finally(function () {
                if (pendingLoad === request) {
                    pendingLoad = null;
                    pendingExchange = "";
                }
            });
            pendingLoad = request;
            pendingExchange = exchange;
            return request;
        },
        GetLiveData({ dispatch }, { portfolio, strategy, action }) {
            let postData = {
                portfolio,
                strategy,
                action
            };
            let url = `${apiUrl}data/`;
            return axios.post(url, postData).then(function (res) {
                if (res.status == 200) {
                    const { quoteError, ...updatedStrategy } = res.data;
                    return dispatch("strategyModule/EditStrategy", updatedStrategy, { root: true }).then(() => quoteError);
                }
            });
        },
        StrategySymbolChange({ dispatch }, { portfolio, strategy, action }) {
            let postData = {
                portfolio,
                strategy,
                action
            };
            let url = `${apiUrl}data/`;
            axios.post(url, postData).then(function (res) {
                if (res.status == 200) {
                    dispatch("strategyModule/CommitStrategy", res.data, { root: true });
                }
            });
        },
    }
};
