import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.MISTYBERRY_MODULE_PORT ?? 5742);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue()],
  base: "./",
  server: { host: "127.0.0.1", port, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port, headers: isolationHeaders },
  build: {
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/node_modules/vxe-table/")) return "grid";
          if (
            /vxe-pc-ui\/es\/(ui|input|button|dynamics|tooltip|date-panel|number-input|icon|loading)\//.test(
              id,
            )
          )
            return "base-controls";
          if (id.includes("/node_modules/vxe-pc-ui/")) return "controls";
          if (
            id.includes("/node_modules/xe-utils/") ||
            id.includes("/node_modules/@vue/") ||
            id.includes("/node_modules/@vxe-ui/")
          )
            return "runtime";
        },
      },
    },
  },
});
