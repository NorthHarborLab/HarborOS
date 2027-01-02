import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";

const shim = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));

const gatewaySdkShim: Plugin = {
  name: "host-gateway-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@mistyberry/desktop-sdk" || !importer) return null;
    const file = importer.split("?")[0] ?? importer;
    if (/[\\/](gatewayBackendClient|desktopSdkShim)\.ts$/.test(file)) return null;
    return shim;
  },
};

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.MISTYBERRY_MODULE_PORT ?? 5743);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [gatewaySdkShim, vue()],
  base: "./",
  server: { host: "127.0.0.1", port, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port, headers: isolationHeaders },
  build: {
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    chunkSizeWarningLimit: 550,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/vxe-table/")) return "tables";
          if (id.includes("/vxe-pc-ui/")) return "controls";
          if (id.includes("/@mistyberry/desktop-sdk/")) return "desktop";
          if (id.includes("/node_modules/")) return "vendor";
        },
      },
    },
  },
});
