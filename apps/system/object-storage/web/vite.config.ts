import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";

const shimPath = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));
const storageShim: Plugin = {
  name: "object-storage-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@mistyberry/desktop-sdk" || !importer) return null;
    const file = importer.split("?")[0]?.replaceAll("\\", "/");
    if (file?.endsWith("/storageBackendClient.ts") || file?.endsWith("/desktopSdkShim.ts")) {
      return null;
    }
    return shimPath;
  },
};

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [storageShim, vue()],
  base: "./",
  server: { host: "127.0.0.1", port: 5722, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port: 5722, headers: isolationHeaders },
  build: {
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/vxe-table/")) return "table";
          if (
            /vxe-pc-ui\/es\/(ui|language|vxe-icon|dynamics|icon|button|loading|tooltip|text|link|checkbox|radio)\//.test(
              id,
            )
          )
            return "controls-core";
          if (id.includes("/vxe-pc-ui/")) return "controls";
          if (id.includes("/@mistyberry/desktop-sdk/")) return "desktop";
          if (id.includes("/node_modules/")) return "vendor";
        },
      },
    },
  },
});
