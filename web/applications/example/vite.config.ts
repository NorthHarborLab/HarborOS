import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";
const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};
export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue()],
  base: "./",
  define: { __APP_VERSION__: JSON.stringify(process.env.APP_VERSION ?? "1.0.0") },
  server: {
    host: "127.0.0.1",
    port: 5681,
    strictPort: true,
    headers: isolationHeaders,
    proxy: {
      "/packages/": {
        target: process.env.MISTYBERRY_API_URL ?? "http://127.0.0.1:8080",
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/packages\//, "/api/configuration/desktop-assets/"),
      },
    },
  },
  preview: { host: "127.0.0.1", port: 5681, headers: isolationHeaders },
  build: { outDir: process.env.APP_OUT_DIR ?? "dist", emptyOutDir: true },
});
