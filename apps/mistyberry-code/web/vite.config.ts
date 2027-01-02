import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";
import grammarNotices from "./src/editor/grammarNotices.mjs";

const desktopSdkShimPath = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));

const mistyberryCodeSdkShimPlugin: Plugin = {
  name: "mistyberry-code-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@mistyberry/desktop-sdk" || !importer) {
      return null;
    }
    const cleanImporter = importer.split("?")[0] ?? importer;
    if (
      cleanImporter.endsWith("/codeBackendClient.ts") ||
      cleanImporter.endsWith("/desktopSdkShim.ts") ||
      cleanImporter.endsWith("\\codeBackendClient.ts") ||
      cleanImporter.endsWith("\\desktopSdkShim.ts")
    ) {
      return null;
    }
    return desktopSdkShimPath;
  },
};

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.MISTYBERRY_MODULE_PORT ?? 5737);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [mistyberryCodeSdkShimPlugin, vue(), grammarNotices],
  worker: { format: "es" },
  optimizeDeps: {
    include: [
      "vscode-textmate",
      "vscode-oniguruma",
      "@babel/parser",
      "@vue/compiler-dom",
      "@xterm/xterm",
      "@xterm/addon-fit",
    ],
  },
  base: "./",
  server: { host: "127.0.0.1", port, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port, headers: isolationHeaders },
  build: {
    license: { fileName: "assets/dependencies.txt" },
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    chunkSizeWarningLimit: 6000,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("node_modules/monaco-editor/")) {
            return "monaco";
          }
          if (id.includes("node_modules/")) {
            return "vendor";
          }
          return undefined;
        },
      },
    },
  },
});
