import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.MISTYBERRY_MODULE_PORT ?? 5739);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue()],
  base: "./",
  server: { port, strictPort: true, headers: isolationHeaders },
  preview: { port, headers: isolationHeaders },
  build: { outDir: process.env.APP_OUT_DIR ?? "dist", emptyOutDir: true },
});
