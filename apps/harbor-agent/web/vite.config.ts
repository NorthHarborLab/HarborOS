import { fileURLToPath } from "node:url";
import grammarNotices from "@harbor/dev-editor/grammar-notices";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.HARBOR_MODULE_PORT ?? 5735);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue(), grammarNotices],
  worker: { format: "es" },
  optimizeDeps: {
    include: [
      "@harbor/dev-editor > vscode-textmate",
      "@harbor/dev-editor > vscode-oniguruma",
      "@harbor/dev-editor > @babel/parser",
      "@harbor/dev-editor > @vue/compiler-dom",
      "@harbor/dev-editor > @xterm/xterm",
      "@harbor/dev-editor > @xterm/addon-fit",
    ],
    exclude: ["@harbor/dev-editor"],
  },
  base: "./",
  server: { port, strictPort: true, headers: isolationHeaders },
  preview: { port, headers: isolationHeaders },
  build: {
    license: { fileName: "assets/dependencies.txt" },
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
  },
});
