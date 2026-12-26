import "@desktop/ui/theme.css";
import { applyTheme, defaultTheme } from "@desktop/ui/theme";
import { ensureCryptoRandomUuid } from "@desktop/core";
import { createApp } from "vue";
import { createPinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import App from "./App.vue";
import { loadLoginPageVariant, loginPageVariantKey } from "./features/auth/loginAppearance";
import DesktopView from "./views/DesktopView.vue";
import "./styles.css";
ensureCryptoRandomUuid();
if (window.matchMedia("(prefers-color-scheme: dark)").matches) {
  applyTheme({ ...defaultTheme, mode: "dark" });
}
const loginPageVariant = await loadLoginPageVariant();
const router = createRouter({
  history: createMemoryHistory(),
  routes: [
    { path: "/", component: DesktopView },
    { path: "/:pathMatch(.*)*", redirect: "/" },
  ],
});
createApp(App)
  .provide(loginPageVariantKey, loginPageVariant)
  .use(createPinia())
  .use(router)
  .mount("#app");
