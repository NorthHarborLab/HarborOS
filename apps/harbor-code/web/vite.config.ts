import { fileURLToPath } from "node:url";
import grammarNotices from "@harbor/dev-editor/grammar-notices";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";

const desktopSdkShimPath = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));

const harborCodeSdkShimPlugin: Plugin = {
  name: "harbor-code-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@harbor/desktop-sdk" || !importer) {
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

const harborCodeTerminalFocusGuardPlugin: Plugin = {
  name: "harbor-code-terminal-focus-guard",
  enforce: "pre",
  transform(code, id) {
    const cleanId = id.split("?")[0]?.replaceAll("\\", "/") ?? "";
    if (!cleanId.endsWith("/@harbor/dev-editor/src/components/WorkspaceTerminal.vue")) {
      return null;
    }
    const next = code
      .replace(
        "if (value === \"ready\" && props.visible && !pending.value) active.focus();",
        "if (value === \"ready\" && props.visible && !pending.value && document.hasFocus()) active.focus();",
      )
      .replace(
        "    scheduleFit();\n    term?.focus();",
        "    scheduleFit();\n    if (document.hasFocus()) term?.focus();",
      );
    return next === code ? null : { code: next, map: null };
  },
};

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.HARBOR_MODULE_PORT ?? 5737);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [harborCodeSdkShimPlugin, harborCodeTerminalFocusGuardPlugin, vue(), grammarNotices],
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
