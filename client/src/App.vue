<template>
  <div id="app" class="text-sm font-medium text-gray-500 dark:text-gray-400">
    <nav
      class="site-nav fixed top-0 left-0 right-0 z-50"
      :class="navSurfaceClass"
      role="navigation"
      aria-label="Primary"
    >
      <div class="nav-inner" :class="{ 'nav-inner-home': isHomeRoute }">
        <router-link to="/" class="brand" :class="{ 'brand-home': isHomeRoute }">
          Paper<span>Trade</span>
        </router-link>

        <div class="nav-links" :class="{ 'nav-links-home': isHomeRoute }">
          <a v-if="isHomeRoute" class="home-anchor" href="#payoff">Multi-leg options</a>
          <a v-if="isHomeRoute" class="home-anchor" href="#atelier-import">Equity baskets</a>
          <a v-if="isHomeRoute" class="home-anchor" href="#atelier-import">Statement import</a>
          <router-link v-if="isLoggedIn" to="/papertrade">Workspace</router-link>
          <router-link v-if="isLoggedIn && !isHomeRoute" to="/split-planner">Split Planner</router-link>
          <router-link v-if="!isLoggedIn" to="/about">About</router-link>
        </div>

        <div class="nav-right">
          <span v-if="isLoggedIn && email" class="nav-email">{{ email }}</span>
          <button
            v-if="isLoggedIn"
            type="button"
            class="nav-pill"
            :class="{ 'nav-pill-home': isHomeRoute }"
            @click="logout"
          >
            Logout
          </button>
          <button
            v-else
            type="button"
            class="nav-pill"
            :class="{ 'nav-pill-home': isHomeRoute }"
            @click="b2cLogin"
          >
            Log in
          </button>
        </div>
      </div>
    </nav>
    <main role="main">
      <router-view />
    </main>
    <AppFooter />
    <ConfirmDialog />
  </div>
</template>

<script>
import AppFooter from "./components/ui/AppFooter";
import ConfirmDialog from "./components/ui/ConfirmDialog";
import { mapGetters, mapActions } from "vuex";
import { apiUrl } from "./config";

export default {
  components: {
    AppFooter,
    ConfirmDialog,
  },
  data() {
    return {
      isScrolled: false,
    };
  },
  created() {
    const urlParams = new URLSearchParams(window.location.search);
    const token = urlParams.get("token");
    const refreshToken = urlParams.get("refreshToken");

    if (token) {
      this.$store
        .dispatch("authModule/b2cLogin", { token, refreshToken })
        .then(() => {
          this.$router.replace("/papertrade");
        });
    }
  },
  mounted() {
    this.handleScroll();
    window.addEventListener("scroll", this.handleScroll, { passive: true });
  },
  beforeUnmount() {
    window.removeEventListener("scroll", this.handleScroll);
  },
  computed: {
    ...mapGetters("authModule", ["isLoggedIn", "username", "email"]),
    isHomeRoute() {
      return this.$route.name === "Home";
    },
    navSurfaceClass() {
      if (this.isHomeRoute) {
        return this.isScrolled ? "nav-home nav-home-scrolled" : "nav-home";
      }
      return "nav-app";
    },
  },
  methods: {
    ...mapActions("authModule", ["logout"]),
    handleScroll() {
      this.isScrolled = window.scrollY > 16;
    },
    logout() {
      this.$store.dispatch("authModule/logout");
    },
    b2cLogin() {
      window.location.href = apiUrl + "auth/b2c/login";
    },
  },
};
</script>

<style scoped>
.site-nav {
  font-family: "DM Sans", system-ui, sans-serif;
  transition: background-color 180ms cubic-bezier(0.22, 1, 0.36, 1),
    border-color 180ms cubic-bezier(0.22, 1, 0.36, 1),
    backdrop-filter 180ms cubic-bezier(0.22, 1, 0.36, 1);
}

.nav-app {
  height: 4rem;
  background-color: rgba(246, 250, 248, 0.96);
  border-bottom: 1px solid rgba(8, 28, 21, 0.14);
  backdrop-filter: blur(10px);
}

.nav-home {
  height: 4.5rem;
  background-color: transparent;
  border-bottom: 1px solid transparent;
}

.nav-home-scrolled {
  height: 4rem;
  background-color: rgba(6, 41, 31, 0.94);
  border-bottom-color: rgba(246, 250, 248, 0.14);
  backdrop-filter: blur(12px);
}

.nav-inner {
  width: 100%;
  height: 100%;
  padding: 0 1.5rem;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1.5rem;
  white-space: nowrap;
}

.nav-inner-home {
  width: min(1220px, calc(100% - 2.5rem));
  margin: 0 auto;
  padding: 0;
}

.brand {
  color: #081c15;
  font-family: "Bricolage Grotesque", system-ui, sans-serif;
  font-size: 1.375rem;
  font-weight: 800;
  letter-spacing: -0.03em;
  line-height: 1;
  text-decoration: none;
  flex-shrink: 0;
}

.brand span {
  color: #0b5e42;
}

.brand-home {
  color: #f6faf8;
  font-size: 1.5rem;
}

.brand-home span {
  color: #ffb627;
}

.nav-links {
  display: flex;
  align-items: center;
  gap: 1.75rem;
  margin-left: 1rem;
  margin-right: auto;
  min-width: 0;
}

.nav-links-home {
  margin-left: 0;
  margin-right: 0;
  gap: 2rem;
}

.nav-links a {
  color: #355248;
  font-size: 0.875rem;
  font-weight: 500;
  text-decoration: none;
  padding: 0.25rem 0;
  border-bottom: 1.5px solid transparent;
  transition: color 180ms cubic-bezier(0.22, 1, 0.36, 1),
    border-color 180ms cubic-bezier(0.22, 1, 0.36, 1);
}

.nav-links a:hover,
.nav-links a:focus-visible {
  color: #06291f;
  border-bottom-color: #0b5e42;
  outline: none;
}

.nav-links a.router-link-exact-active {
  color: #06291f;
  font-weight: 600;
  border-bottom-color: #0b5e42;
}

.nav-links-home a {
  color: #bce0d2;
}

.nav-links-home a:hover,
.nav-links-home a:focus-visible,
.nav-links-home a.router-link-exact-active {
  color: #ffb627;
  border-bottom-color: #ffb627;
}

.nav-right {
  display: flex;
  align-items: center;
  gap: 1rem;
  flex-shrink: 0;
}

.nav-email {
  font-size: 0.875rem;
  font-weight: 500;
  color: #355248;
  max-width: 220px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.nav-inner-home .nav-email {
  color: #bce0d2;
}

.nav-pill {
  cursor: pointer;
  font-family: "DM Sans", system-ui, sans-serif;
  font-size: 0.875rem;
  font-weight: 600;
  line-height: 1;
  color: #081c15;
  background: transparent;
  border: 1.5px solid rgba(8, 28, 21, 0.32);
  border-radius: 9999px;
  padding: 0.5rem 1.15rem;
  transition: border-color 180ms cubic-bezier(0.22, 1, 0.36, 1),
    background-color 180ms cubic-bezier(0.22, 1, 0.36, 1),
    color 180ms cubic-bezier(0.22, 1, 0.36, 1);
}

.nav-pill:hover,
.nav-pill:focus-visible {
  border-color: #06291f;
  background-color: #06291f;
  color: #f6faf8;
  outline: none;
}

.nav-pill-home {
  color: #f6faf8;
  border-color: rgba(246, 250, 248, 0.45);
}

.nav-pill-home:hover,
.nav-pill-home:focus-visible {
  border-color: #ffb627;
  background-color: #ffb627;
  color: #081c15;
}

.brand:focus-visible {
  outline: 2px solid #ffb627;
  outline-offset: 4px;
  border-radius: 4px;
}

@media (max-width: 960px) {
  .home-anchor,
  .nav-email {
    display: none;
  }

  .nav-links-home {
    margin-left: auto;
    margin-right: 0.5rem;
    gap: 1.25rem;
  }
}

@media (max-width: 600px) {
  .nav-inner {
    padding: 0 1rem;
    gap: 0.75rem;
  }

  .nav-inner-home {
    width: calc(100% - 2rem);
    padding: 0;
  }

  .brand,
  .brand-home {
    font-size: 1.25rem;
  }

  .nav-links {
    margin-left: 0.5rem;
    gap: 1rem;
  }

  .nav-pill {
    padding: 0.45rem 0.95rem;
  }
}

@media (prefers-reduced-motion: reduce) {
  .site-nav,
  .nav-links a,
  .nav-pill {
    transition: none;
  }
}
</style>

<style>
.dark #app .nav-app {
  background-color: rgba(6, 26, 20, 0.96);
  border-bottom-color: rgba(246, 250, 248, 0.12);
}

.dark #app .nav-app .brand {
  color: #f6faf8;
}

.dark #app .nav-app .brand span {
  color: #ffb627;
}

.dark #app .nav-app .nav-links a {
  color: #bce0d2;
}

.dark #app .nav-app .nav-links a:hover,
.dark #app .nav-app .nav-links a:focus-visible,
.dark #app .nav-app .nav-links a.router-link-exact-active {
  color: #ffb627;
  border-bottom-color: #ffb627;
}

.dark #app .nav-app .nav-email {
  color: #bce0d2;
}

.dark #app .nav-app .nav-pill {
  color: #f6faf8;
  border-color: rgba(246, 250, 248, 0.38);
}

.dark #app .nav-app .nav-pill:hover,
.dark #app .nav-app .nav-pill:focus-visible {
  border-color: #ffb627;
  background-color: #ffb627;
  color: #081c15;
}
</style>
