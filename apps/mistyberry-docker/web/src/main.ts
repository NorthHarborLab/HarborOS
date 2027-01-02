import "@xterm/xterm/css/xterm.css";
import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";
import "./host-docker/host-docker.css";

createApp(App).mount("#app");
