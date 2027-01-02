import { fileURLToPath } from "node:url";
import grammarNotices from "@mistyberry/dev-editor/grammar-notices";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.MISTYBERRY_MODULE_PORT ?? 5735);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue(), grammarNotices],
  worker: { format: "es" },
  optimizeDeps: {
    include: [
      "@mistyberry/dev-editor > vscode-textmate",
      "@mistyberry/dev-editor > vscode-oniguruma",
      "@mistyberry/dev-editor > @babel/parser",
      "@mistyberry/dev-editor > @vue/compiler-dom",
      "@mistyberry/dev-editor > @xterm/xterm",
      "@mistyberry/dev-editor > @xterm/addon-fit",
    ],
    exclude: ["@mistyberry/dev-editor"],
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
