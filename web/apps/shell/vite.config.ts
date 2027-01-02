import type { IncomingMessage, ServerResponse } from "node:http";
import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";
import { desktopAliases, isolationHeaders } from "../../vite.shared";
import { storeIcons } from "./storeIcons";
export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [
    vue(),
    storeIcons(),
    {
      name: "isolate-package-assets",
      configureServer(server) {
        server.middlewares.use(blockPackageAssets);
      },
      configurePreviewServer(server) {
        server.middlewares.use(blockPackageAssets);
      },
    },
  ],
  resolve: { alias: desktopAliases },
  optimizeDeps: { exclude: ["@sqlite.org/sqlite-wasm"] },
  worker: { format: "es" },
  server: {
    host: "127.0.0.1",
    port: Number(process.env.MISTYBERRY_DESKTOP_PORT ?? 5680),
    strictPort: true,
    headers: isolationHeaders,
    proxy: {
      "/api": {
        target: process.env.MISTYBERRY_API_URL ?? "http://127.0.0.1:8080",
        changeOrigin: true,
      },
    },
  },
  preview: {
    host: "127.0.0.1",
    port: Number(process.env.MISTYBERRY_DESKTOP_PORT ?? 5680),
    headers: isolationHeaders,
  },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        onlyExplicitManualChunks: true,
        manualChunks(id) {
          if (!id.includes("/node_modules/")) {
            if (/\/shell\/src\/features\/[^/]+\/json\.ts$/.test(id)) return "bridge-responses";
            if (/\/packages\/(sdk|contracts|core)\/src\//.test(id)) return "desktop-protocol";
            return;
          }
          if (/\.(css|woff2?|ttf)$/.test(id)) return;
          if (id.includes("/tyme4ts/")) return "calendar-lunar";
          if (id.includes("/vxe-table/")) return "grid";
          if (/\/vxe-pc-ui\/es\/(ui|dynamics|language|icon|button|tooltip)\//.test(id))
            return "grid-runtime";
          if (id.includes("/vxe-pc-ui/")) return "grid-controls";
          if (/\/(xe-utils|@vxe-ui)\//.test(id)) return "grid-runtime";
          if (id.includes("/lucide-vue-next/")) {
            // Keep the complete icon picker lazy, separate from the named imports in Shell.
            const family =
              /\/icons\/(align|arrow|calendar|circle|file|folder|git|map|message|panel|receipt|scan|square|text)-/.test(
                id,
              );
            const shellIcon =
              /\/(arrow-(left|up-right)|calendar-days|circle-(alert|check|help|pause|user-round|x|question-mark)|file-(text|pen-line)|folder-(open|plus|tree))\.js$/.test(
                id,
              );
            if (family && !shellIcon) return "menu-symbols";
            return;
          }
          return "runtime";
        },
      },
    },
  },
});

function blockPackageAssets(request: IncomingMessage, response: ServerResponse, next: () => void) {
  let path = request.url ?? "";
  try {
    path = decodeURIComponent(path);
  } catch {
    response.writeHead(400).end();
    return;
  }
  if (/^\/api\/configuration\/desktop-assets(?:[/?]|$)/i.test(path)) {
    response.writeHead(404).end();
    return;
  }
  next();
}
