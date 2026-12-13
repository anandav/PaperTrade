<template>
  <div id="top" class="atelier-home">
    <section class="hero">
      <svg
        class="hero-art"
        viewBox="0 0 1440 900"
        preserveAspectRatio="xMaxYMid slice"
        aria-hidden="true"
      >
        <defs>
          <linearGradient id="fluteLight" x1="0" y1="0" x2="1" y2="0">
            <stop offset="0%" stop-color="#072D22" />
            <stop offset="48%" stop-color="#0E4938" />
            <stop offset="100%" stop-color="#052119" />
          </linearGradient>
          <linearGradient id="saffronSun" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stop-color="#FFD06B" />
            <stop offset="55%" stop-color="#FFB627" />
            <stop offset="100%" stop-color="#D97E04" />
          </linearGradient>
          <linearGradient id="mintGlass" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#DDF7EC" stop-opacity="0.34" />
            <stop offset="100%" stop-color="#6AC4A2" stop-opacity="0.08" />
          </linearGradient>
          <radialGradient id="sunGlow" cx="78%" cy="46%" r="48%">
            <stop offset="0%" stop-color="#FFB627" stop-opacity="0.34" />
            <stop offset="55%" stop-color="#196A50" stop-opacity="0.18" />
            <stop offset="100%" stop-color="#06291F" stop-opacity="0" />
          </radialGradient>
        </defs>

        <rect width="1440" height="900" fill="#06291F" />

        <g opacity="0.9">
          <rect x="760" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="812" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="864" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="916" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="968" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1020" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1072" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1124" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1176" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1228" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1280" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1332" y="0" width="44" height="900" fill="url(#fluteLight)" />
          <rect x="1384" y="0" width="56" height="900" fill="url(#fluteLight)" />
        </g>

        <rect width="1440" height="900" fill="url(#sunGlow)" />

        <path d="M 880 900 A 380 380 0 0 1 1440 520 L 1440 900 Z" fill="url(#saffronSun)" />
        <path d="M 970 900 A 290 290 0 0 1 1440 610 L 1440 900 Z" fill="#06291F" />
        <path d="M 1035 900 A 225 225 0 0 1 1440 675 L 1440 900 Z" fill="url(#mintGlass)" />

        <rect
          x="910"
          y="230"
          width="136"
          height="440"
          rx="68"
          fill="url(#mintGlass)"
          stroke="#DDF7EC"
          stroke-opacity="0.35"
          stroke-width="1.5"
        />
        <circle cx="1170" cy="310" r="108" fill="url(#saffronSun)" />
        <circle cx="1220" cy="310" r="76" fill="#06291F" />
        <path
          d="M 790 660 L 960 660 L 1090 480 L 1280 480 L 1440 330"
          fill="none"
          stroke="#FFD06B"
          stroke-width="3.5"
          stroke-linecap="round"
          stroke-linejoin="round"
          opacity="0.9"
        />
      </svg>

      <div class="hero-scrim" aria-hidden="true"></div>

      <div class="container">
        <div class="hero-inner">
          <h1>Rehearse every leg before the market opens.</h1>
          <p class="hero-lead">
            Simulate NIFTY and BANKNIFTY option structures, balance equity baskets, and import holdings in one calm workspace.
          </p>
          <div class="hero-action">
            <router-link v-if="isLoggedIn" to="/papertrade" class="cta-btn cta-saffron">
              Open workspace
            </router-link>
            <button v-else type="button" class="cta-btn cta-saffron" @click="b2cLogin">
              Launch free sandbox
            </button>
          </div>
        </div>
      </div>
    </section>

    <section id="payoff" class="section-alabaster">
      <div class="container">
        <div class="payoff-head">
          <div>
            <h2>See how every option leg behaves at expiry.</h2>
            <p class="section-copy">
              Compare defined-risk wings, ratio spreads, and short-premium structures with live NSE option chain pricing before placing a real order.
            </p>
          </div>
          <div class="segmented" role="tablist" aria-label="Choose an option payoff profile">
            <button
              type="button"
              role="tab"
              :aria-selected="activeStrategy === 'strangle'"
              :class="['seg-btn', { 'is-active': activeStrategy === 'strangle' }]"
              @click="activeStrategy = 'strangle'"
            >
              Hedged NIFTY strangle
            </button>
            <button
              type="button"
              role="tab"
              :aria-selected="activeStrategy === 'ratio'"
              :class="['seg-btn', { 'is-active': activeStrategy === 'ratio' }]"
              @click="activeStrategy = 'ratio'"
            >
              BANKNIFTY call ratio
            </button>
            <button
              type="button"
              role="tab"
              :aria-selected="activeStrategy === 'lizard'"
              :class="['seg-btn', { 'is-active': activeStrategy === 'lizard' }]"
              @click="activeStrategy = 'lizard'"
            >
              FINNIFTY jade lizard
            </button>
          </div>
        </div>

        <div v-if="activeStrategy === 'strangle'" class="payoff-panel">
          <div class="curve-stage">
            <svg
              class="curve-svg"
              viewBox="0 0 680 260"
              role="img"
              aria-label="Payoff curve for hedged NIFTY strangle showing flat profit plateau between 24300 and 24700"
            >
              <line x1="48" y1="145" x2="640" y2="145" stroke="#081C15" stroke-opacity="0.3" stroke-width="1.5" stroke-dasharray="5 5" />
              <polygon points="186,145 245,68 445,68 504,145" fill="#0B5E42" fill-opacity="0.18" />
              <polygon points="48,205 140,205 186,145 48,145" fill="#A9320B" fill-opacity="0.16" />
              <polygon points="504,145 550,205 640,205 640,145" fill="#A9320B" fill-opacity="0.16" />
              <polyline points="48,205 140,205 245,68 445,68 550,205 640,205" fill="none" stroke="#06291F" stroke-width="3.5" stroke-linejoin="round" />
              <circle cx="186" cy="145" r="5.5" fill="#FFB627" stroke="#081C15" stroke-width="2" />
              <circle cx="504" cy="145" r="5.5" fill="#FFB627" stroke="#081C15" stroke-width="2" />
              <text x="48" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">24,000</text>
              <text x="160" y="242" fill="#081C15" font-family="DM Sans, sans-serif" font-size="14" font-weight="600">24,185 BE</text>
              <text x="318" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">24,500</text>
              <text x="470" y="242" fill="#081C15" font-family="DM Sans, sans-serif" font-size="14" font-weight="600">24,815 BE</text>
              <text x="592" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">25,000</text>
              <text x="275" y="48" fill="#0B5E42" font-family="DM Sans, sans-serif" font-size="14" font-weight="700">Max profit +₹17,250</text>
            </svg>
            <dl class="curve-metrics tabular">
              <div>
                <dt>Net credit</dt>
                <dd>+₹17,250</dd>
              </div>
              <div>
                <dt>Defined max loss</dt>
                <dd>-₹12,750</dd>
              </div>
              <div>
                <dt>Profit zone</dt>
                <dd>24,185 to 24,815</dd>
              </div>
            </dl>
          </div>

          <div>
            <h3>Weekly hedged NIFTY strangle</h3>
            <p class="section-copy">
              Short inner wings collect theta decay while outer protective legs cap tail risk and trim margin requirements.
            </p>
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Side</th>
                    <th>Contract</th>
                    <th class="num">Qty</th>
                    <th class="num">LTP</th>
                  </tr>
                </thead>
                <tbody class="tabular">
                  <tr>
                    <td class="side-buy">Buy</td>
                    <td>NIFTY 24000 PE</td>
                    <td class="num">150</td>
                    <td class="num">₹28.40</td>
                  </tr>
                  <tr>
                    <td class="side-sell">Sell</td>
                    <td>NIFTY 24300 PE</td>
                    <td class="num">150</td>
                    <td class="num">₹92.00</td>
                  </tr>
                  <tr>
                    <td class="side-sell">Sell</td>
                    <td>NIFTY 24700 CE</td>
                    <td class="num">150</td>
                    <td class="num">₹81.60</td>
                  </tr>
                  <tr>
                    <td class="side-buy">Buy</td>
                    <td>NIFTY 25000 CE</td>
                    <td class="num">150</td>
                    <td class="num">₹30.20</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div v-else-if="activeStrategy === 'ratio'" class="payoff-panel">
          <div class="curve-stage">
            <svg
              class="curve-svg"
              viewBox="0 0 680 260"
              role="img"
              aria-label="Payoff curve for BANKNIFTY call ratio spread peaking at 52500"
            >
              <line x1="48" y1="150" x2="640" y2="150" stroke="#081C15" stroke-opacity="0.3" stroke-width="1.5" stroke-dasharray="5 5" />
              <polygon points="48,132 230,132 410,56 540,150 48,150" fill="#0B5E42" fill-opacity="0.18" />
              <polygon points="540,150 640,224 640,150" fill="#A9320B" fill-opacity="0.16" />
              <polyline points="48,132 230,132 410,56 640,224" fill="none" stroke="#06291F" stroke-width="3.5" stroke-linejoin="round" />
              <circle cx="540" cy="150" r="5.5" fill="#FFB627" stroke="#081C15" stroke-width="2" />
              <text x="48" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">51,500</text>
              <text x="206" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">52,000</text>
              <text x="384" y="242" fill="#0B5E42" font-family="DM Sans, sans-serif" font-size="14" font-weight="700">52,500 peak</text>
              <text x="512" y="242" fill="#081C15" font-family="DM Sans, sans-serif" font-size="14" font-weight="600">53,060 BE</text>
              <text x="342" y="38" fill="#0B5E42" font-family="DM Sans, sans-serif" font-size="14" font-weight="700">Peak +₹33,600</text>
            </svg>
            <dl class="curve-metrics tabular">
              <div>
                <dt>Net credit</dt>
                <dd>+₹3,600</dd>
              </div>
              <div>
                <dt>Peak at 52,500</dt>
                <dd>+₹33,600</dd>
              </div>
              <div>
                <dt>Upper breakeven</dt>
                <dd>53,060</dd>
              </div>
            </dl>
          </div>

          <div>
            <h3>BANKNIFTY 1x2 call ratio spread</h3>
            <p class="section-copy">
              Captures a measured move higher with zero downside expiry loss when opened for a modest net credit.
            </p>
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Side</th>
                    <th>Contract</th>
                    <th class="num">Qty</th>
                    <th class="num">LTP</th>
                  </tr>
                </thead>
                <tbody class="tabular">
                  <tr>
                    <td class="side-buy">Buy</td>
                    <td>BANKNIFTY 52000 CE</td>
                    <td class="num">60</td>
                    <td class="num">₹420.00</td>
                  </tr>
                  <tr>
                    <td class="side-sell">Sell</td>
                    <td>BANKNIFTY 52500 CE</td>
                    <td class="num">120</td>
                    <td class="num">₹240.00</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div v-else class="payoff-panel">
          <div class="curve-stage">
            <svg
              class="curve-svg"
              viewBox="0 0 680 260"
              role="img"
              aria-label="Payoff curve for FINNIFTY jade lizard showing zero upside risk"
            >
              <line x1="48" y1="150" x2="640" y2="150" stroke="#081C15" stroke-opacity="0.3" stroke-width="1.5" stroke-dasharray="5 5" />
              <polygon points="168,150 260,72 455,72 535,126 640,126 640,150" fill="#0B5E42" fill-opacity="0.18" />
              <polygon points="48,224 168,150 48,150" fill="#A9320B" fill-opacity="0.16" />
              <polyline points="48,224 260,72 455,72 535,126 640,126" fill="none" stroke="#06291F" stroke-width="3.5" stroke-linejoin="round" />
              <circle cx="168" cy="150" r="5.5" fill="#FFB627" stroke="#081C15" stroke-width="2" />
              <text x="142" y="242" fill="#081C15" font-family="DM Sans, sans-serif" font-size="14" font-weight="600">23,290 BE</text>
              <text x="236" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">23,500</text>
              <text x="430" y="242" fill="#355248" font-family="DM Sans, sans-serif" font-size="14">23,900</text>
              <text x="562" y="242" fill="#0B5E42" font-family="DM Sans, sans-serif" font-size="14" font-weight="600">No upside loss</text>
              <text x="292" y="52" fill="#0B5E42" font-family="DM Sans, sans-serif" font-size="14" font-weight="700">Max profit +₹13,650</text>
            </svg>
            <dl class="curve-metrics tabular">
              <div>
                <dt>Net credit</dt>
                <dd>+₹13,650</dd>
              </div>
              <div>
                <dt>Upside risk</dt>
                <dd>₹0 (fully covered)</dd>
              </div>
              <div>
                <dt>Lower breakeven</dt>
                <dd>23,290</dd>
              </div>
            </dl>
          </div>

          <div>
            <h3>FINNIFTY jade lizard</h3>
            <p class="section-copy">
              Combines a short put with a short call spread sized so total credit exceeds the call spread width.
            </p>
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Side</th>
                    <th>Contract</th>
                    <th class="num">Qty</th>
                    <th class="num">LTP</th>
                  </tr>
                </thead>
                <tbody class="tabular">
                  <tr>
                    <td class="side-sell">Sell</td>
                    <td>FINNIFTY 23500 PE</td>
                    <td class="num">65</td>
                    <td class="num">₹118.00</td>
                  </tr>
                  <tr>
                    <td class="side-sell">Sell</td>
                    <td>FINNIFTY 23900 CE</td>
                    <td class="num">65</td>
                    <td class="num">₹136.00</td>
                  </tr>
                  <tr>
                    <td class="side-buy">Buy</td>
                    <td>FINNIFTY 24100 CE</td>
                    <td class="num">65</td>
                    <td class="num">₹44.00</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>
      </div>
    </section>

    <section id="atelier-import" class="section-mint">
      <div class="container atelier-split">
        <div class="photo-frame">
          <img
            :src="statementFoldImg"
            alt="Folded saffron, sky-mint, and alabaster art paper sheets resting upright against fluted dark emerald stone in morning sunlight"
            loading="lazy"
            decoding="async"
          />
        </div>

        <div>
          <h2>Turn messy broker exports into balanced equity baskets.</h2>
          <p class="section-copy">
            Import plain equity rows from CSV, XLSX, or PDF statements into a single multi-symbol basket, then rebalance quantities against your target capital split using live NSE quotes.
          </p>

          <div class="basket-ledger">
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>Holding</th>
                    <th class="num">Imported qty</th>
                    <th class="num">Target split</th>
                    <th class="num">Live LTP</th>
                    <th class="num">Action</th>
                  </tr>
                </thead>
                <tbody class="tabular">
                  <tr>
                    <td>HDFCBANK</td>
                    <td class="num">60</td>
                    <td class="num">25.0%</td>
                    <td class="num">₹1,748.00</td>
                    <td class="num side-buy">+11 shares</td>
                  </tr>
                  <tr>
                    <td>RELIANCE</td>
                    <td class="num">75</td>
                    <td class="num">20.0%</td>
                    <td class="num">₹1,294.40</td>
                    <td class="num side-buy">+2 shares</td>
                  </tr>
                  <tr>
                    <td>INFY</td>
                    <td class="num">65</td>
                    <td class="num">20.0%</td>
                    <td class="num">₹1,886.50</td>
                    <td class="num side-sell">-12 shares</td>
                  </tr>
                  <tr>
                    <td>TCS</td>
                    <td class="num">22</td>
                    <td class="num">18.0%</td>
                    <td class="num">₹4,142.00</td>
                    <td class="num side-sell">-1 share</td>
                  </tr>
                  <tr>
                    <td>ICICIBANK</td>
                    <td class="num">45</td>
                    <td class="num">17.0%</td>
                    <td class="num">₹1,312.20</td>
                    <td class="num side-buy">+19 shares</td>
                  </tr>
                </tbody>
              </table>
            </div>
            <div class="basket-summary tabular">
              <span>Target basket capital: ₹5,00,000</span>
              <span>Single-save partial exits supported</span>
            </div>
          </div>
        </div>
      </div>
    </section>

    <section id="start" class="section-saffron">
      <div class="container closing-row">
        <div class="closing-text">
          <h2>Build conviction with live NSE quotes and zero capital risk.</h2>
          <p class="section-copy">
            Open an account in seconds and rehearse multi-leg options and equity splits at real market prices.
          </p>
        </div>
        <router-link v-if="isLoggedIn" to="/papertrade" class="cta-btn cta-forest">
          Open workspace
        </router-link>
        <button v-else type="button" class="cta-btn cta-forest" @click="b2cLogin">
          Start practicing now
        </button>
      </div>
    </section>

    <footer class="site-footer">
      <div class="container footer-row">
        <a class="brand-wordmark" href="#top">PaperTrade</a>
        <ul class="footer-links">
          <li><a href="#payoff">Multi-leg options</a></li>
          <li><a href="#atelier-import">Equity baskets</a></li>
          <li><a href="#atelier-import">Statement import</a></li>
        </ul>
        <span class="footer-note">Risk-free NSE options and equity basket sandbox.</span>
      </div>
    </footer>
  </div>
</template>

<script>
import { mapGetters } from "vuex";
import { apiUrl } from "../config";
import statementFoldImg from "../assets/home/statement-fold.jpg";

export default {
  name: "Home",
  data() {
    return {
      activeStrategy: "strangle",
      statementFoldImg,
    };
  },
  computed: {
    ...mapGetters("authModule", ["isLoggedIn"]),
  },
  methods: {
    b2cLogin() {
      window.location.href = apiUrl + "auth/b2c/login";
    },
  },
};
</script>

<style scoped>
.atelier-home {
  --forest: #06291f;
  --forest-mid: #0c3b2d;
  --alabaster: #f6faf8;
  --mint: #ddf7ec;
  --saffron: #ffb627;
  --saffron-hover: #ffc857;
  --ink: #081c15;
  --muted: #355248;
  --muted-on-forest: #bce0d2;
  --hairline: rgba(8, 28, 21, 0.18);
  --buy: #0b5e42;
  --sell: #a9320b;
  --font-display: "Bricolage Grotesque", system-ui, sans-serif;
  --font-body: "DM Sans", system-ui, sans-serif;
  --text-heading: clamp(1.875rem, 3.3vw, 2.75rem);
  --text-body: 1.0625rem;
  --text-sm: 0.875rem;
  --ease: cubic-bezier(0.22, 1, 0.36, 1);

  font-family: var(--font-body);
  font-size: var(--text-body);
  line-height: 1.58;
  color: var(--ink);
  background: var(--alabaster);
  -webkit-font-smoothing: antialiased;
  overflow-x: clip;
  text-align: left;
}

.atelier-home img {
  display: block;
  max-width: 100%;
}

.atelier-home a {
  color: inherit;
  text-decoration: none;
}

.tabular {
  font-variant-numeric: tabular-nums;
}

.container {
  width: min(1220px, calc(100% - 2.5rem));
  margin-inline: auto;
}

.hero {
  position: relative;
  min-height: 94dvh;
  background: var(--forest);
  color: var(--alabaster);
  display: flex;
  align-items: flex-end;
  padding: 8.5rem 0 5.25rem;
  overflow: hidden;
}

.hero-art {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;
  z-index: 1;
}

.hero-scrim {
  position: absolute;
  inset: 0;
  z-index: 2;
  pointer-events: none;
  background: linear-gradient(
    95deg,
    rgba(6, 41, 31, 0.94) 0%,
    rgba(6, 41, 31, 0.84) 46%,
    rgba(6, 41, 31, 0.12) 78%,
    rgba(6, 41, 31, 0) 100%
  );
}

.hero-inner {
  position: relative;
  z-index: 3;
  max-width: 780px;
}

.hero h1 {
  margin: 0;
  font-family: var(--font-display);
  font-size: clamp(3.15rem, 6.8vw, 6.15rem);
  font-weight: 800;
  line-height: 0.95;
  letter-spacing: -0.035em;
  color: var(--alabaster);
}

.hero-lead {
  margin: 1.65rem 0 0;
  max-width: 48ch;
  font-size: var(--text-body);
  color: var(--muted-on-forest);
}

.hero-action {
  margin-top: 2.25rem;
}

.cta-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0.95rem 2.1rem;
  border-radius: 999px;
  border: 0;
  cursor: pointer;
  font-family: var(--font-body);
  font-size: var(--text-body);
  font-weight: 700;
  transition: transform 180ms var(--ease), background-color 180ms var(--ease);
}

.cta-saffron {
  background: var(--saffron);
  color: var(--ink);
}

.cta-saffron:hover,
.cta-saffron:focus-visible {
  background: var(--saffron-hover);
  transform: translateY(-2px);
  outline: none;
}

.cta-forest {
  background: var(--ink);
  color: var(--alabaster);
}

.cta-forest:hover,
.cta-forest:focus-visible {
  background: var(--forest-mid);
  transform: translateY(-2px);
  outline: none;
}

.section-alabaster {
  background: var(--alabaster);
  padding: 6.25rem 0;
}

.section-mint {
  background: var(--mint);
  padding: 6.25rem 0;
  border-top: 1px solid var(--hairline);
}

.section-saffron {
  background: var(--saffron);
  color: var(--ink);
  padding: 5.5rem 0;
  border-top: 1px solid var(--hairline);
}

.atelier-home h2 {
  margin: 0;
  font-family: var(--font-display);
  font-size: var(--text-heading);
  font-weight: 800;
  line-height: 1.06;
  letter-spacing: -0.03em;
  color: var(--ink);
}

.atelier-home h3 {
  margin: 0 0 0.5rem;
  font-family: var(--font-display);
  font-size: var(--text-body);
  font-weight: 700;
  letter-spacing: -0.02em;
  color: var(--ink);
}

.section-copy {
  margin: 1rem 0 0;
  max-width: 60ch;
  color: var(--muted);
  font-size: var(--text-body);
}

.section-saffron .section-copy {
  color: var(--ink);
}

.payoff-head {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 2rem;
  padding-bottom: 2.25rem;
  border-bottom: 1px solid var(--hairline);
}

.segmented {
  display: inline-flex;
  flex-wrap: wrap;
  border: 1px solid var(--ink);
  border-radius: 999px;
  padding: 0.25rem;
  background: #ffffff;
}

.seg-btn {
  cursor: pointer;
  border: 0;
  background: transparent;
  padding: 0.5rem 1.1rem;
  border-radius: 999px;
  font-family: var(--font-body);
  font-size: var(--text-sm);
  font-weight: 600;
  color: var(--ink);
  transition: background-color 180ms var(--ease), color 180ms var(--ease);
}

.seg-btn.is-active {
  background: var(--forest);
  color: var(--alabaster);
}

.payoff-panel {
  display: grid;
  grid-template-columns: minmax(0, 1.05fr) minmax(0, 0.95fr);
  gap: 3rem;
  align-items: start;
  padding-top: 2.5rem;
}

.curve-stage {
  background: #ffffff;
  border: 1px solid var(--hairline);
  border-radius: 16px;
  padding: 1.5rem 1.75rem;
}

.curve-svg {
  width: 100%;
  height: auto;
  display: block;
}

.curve-metrics {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 1.25rem;
  margin: 1.5rem 0 0;
  padding-top: 1.25rem;
  border-top: 1px solid var(--hairline);
}

.curve-metrics dt {
  font-size: var(--text-sm);
  color: var(--muted);
  margin: 0 0 0.2rem;
}

.curve-metrics dd {
  margin: 0;
  font-size: var(--text-body);
  font-weight: 700;
  color: var(--ink);
}

.table-wrap {
  overflow-x: auto;
  margin-top: 1.25rem;
}

.atelier-home table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
}

.atelier-home th {
  font-size: var(--text-sm);
  font-weight: 600;
  color: var(--muted);
  padding: 0.7rem 0.75rem 0.7rem 0;
  border-bottom: 1.5px solid var(--ink);
}

.atelier-home td {
  font-size: var(--text-body);
  color: var(--ink);
  padding: 0.9rem 0.75rem 0.9rem 0;
  border-bottom: 1px solid var(--hairline);
  vertical-align: middle;
}

.atelier-home th.num,
.atelier-home td.num {
  text-align: right;
  padding-right: 0;
  padding-left: 0.75rem;
  white-space: nowrap;
}

.side-buy {
  font-weight: 700;
  color: var(--buy);
}

.side-sell {
  font-weight: 700;
  color: var(--sell);
}

.atelier-split {
  display: grid;
  grid-template-columns: minmax(0, 0.82fr) minmax(0, 1.18fr);
  gap: 4rem;
  align-items: center;
}

.photo-frame {
  border-radius: 16px;
  overflow: hidden;
  border: 1px solid var(--hairline);
  box-shadow: 0 24px 48px rgba(6, 41, 31, 0.14);
  background: var(--forest);
}

.photo-frame img {
  width: 100%;
  aspect-ratio: 3 / 4;
  object-fit: cover;
}

.basket-ledger {
  margin-top: 1.5rem;
}

.basket-summary {
  display: flex;
  flex-wrap: wrap;
  justify-content: space-between;
  gap: 1rem;
  padding-top: 1rem;
  font-size: var(--text-sm);
  font-weight: 600;
  color: var(--ink);
}

.closing-row {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 2rem;
}

.closing-text {
  max-width: 680px;
}

.site-footer {
  background: var(--forest);
  color: var(--alabaster);
  padding: 2.75rem 0 4.75rem;
}

.brand-wordmark {
  font-family: var(--font-display);
  font-size: 1.5rem;
  font-weight: 800;
  letter-spacing: -0.03em;
  color: var(--alabaster);
  line-height: 1;
}

.footer-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 1.5rem;
}

.footer-links {
  display: flex;
  flex-wrap: wrap;
  gap: 1.75rem;
  list-style: none;
  margin: 0;
  padding: 0;
}

.footer-links a,
.footer-note {
  font-size: var(--text-sm);
  color: var(--muted-on-forest);
}

.footer-links a:hover,
.footer-links a:focus-visible {
  color: var(--saffron);
  outline: none;
}

@media (max-width: 960px) {
  .payoff-panel,
  .atelier-split {
    grid-template-columns: 1fr;
  }

  .hero-scrim {
    background: linear-gradient(
      180deg,
      rgba(6, 41, 31, 0.72) 0%,
      rgba(6, 41, 31, 0.88) 65%,
      rgba(6, 41, 31, 0.96) 100%
    );
  }
}

@media (max-width: 600px) {
  .container {
    width: calc(100% - 2rem);
  }

  .hero {
    min-height: 82dvh;
    padding: 7rem 0 3.75rem;
  }

  .section-alabaster,
  .section-mint,
  .section-saffron {
    padding: 4.25rem 0;
  }

  .curve-metrics {
    grid-template-columns: 1fr;
  }
}

@media (prefers-reduced-motion: reduce) {
  .cta-btn,
  .seg-btn {
    transition: none;
  }
}
</style>
