import "@mistyberry/desktop-sdk/ui/theme.css";
import "./style.css";
import { createApp, h } from "vue";
import { createPinia } from "pinia";
import { createMemoryHistory, createRouter, RouterView } from "vue-router";
import App from "./App.vue";

const router = createRouter({
  history: createMemoryHistory(),
  routes: [
    { path: "/", redirect: "/photos" },
    ...["photos", "albums", "shared"].map((name) => ({ name, path: "/" + name, component: App })),
  ],
});
createApp({ render: () => h(RouterView) })
  .use(createPinia())
  .use(router)
  .mount("#app");
