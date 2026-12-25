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
  plugins: [
    {
      name: "harbor-agent-editor-host",
      enforce: "pre",
      transform(code, id) {
        if (!id.includes("/@harbor/dev-editor/src/")) return;
        // Reuse the ticketed socket. A second WebSocket would consume the ticket twice.
        if (id.endsWith("/helpers/workspaceTerminal.ts")) {
          return code
            .replace(
              "socket = open(ticket.wsUrl);",
              "socket = ticket.socket ?? open(ticket.wsUrl);",
            )
            .replace(
              'if (phase === "closed") return;\n      if (container',
              'if (phase === "closed") { ticket.socket?.close(); return; }\n      if (container',
            );
        }
        if (id.endsWith("/components/GitLogDock.vue") || id.endsWith("/components/GitMenus.vue")) {
          return code
            .replaceAll("navigator" + ".clipboard", "agentClient.clipboard")
            .replace(
              '<script setup lang="ts">',
              '<script setup lang="ts">\nimport { agentClient } from "/src/agentBackendClient";',
            );
        }
      },
    },
    vue(),
    grammarNotices,
  ],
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
