import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";

const desktopSdkShimPath = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));
const backupSdkShimPlugin: Plugin = {
  name: "harbor-backup-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@harbor/desktop-sdk" || !importer) return null;
    const cleanImporter = importer.split("?")[0]?.replaceAll("\\", "/");
    if (
      cleanImporter?.endsWith("/backupBackendClient.ts") ||
      cleanImporter?.endsWith("/desktopSdkShim.ts")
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

const port = Number(process.env.HARBOR_MODULE_PORT ?? 5736);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [backupSdkShimPlugin, vue()],
  base: "./",
  server: { host: "127.0.0.1", port, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port, headers: isolationHeaders },
  build: {
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/node_modules/vxe-table/")) return "table";
          if (
            /\/vxe-pc-ui\/es\/(language|ui|dynamics|icon|loading|tooltip|empty|button)\//.test(id)
          )
            return "vxe-core";
          if (id.includes("/node_modules/vxe-pc-ui/")) return "controls";
          if (id.includes("/node_modules/@vxe-ui/") || id.includes("/node_modules/xe-utils/"))
            return "vxe-core";
          if (id.includes("/node_modules/@harbor/desktop-sdk/dist/internal/sdk/")) return "desktop";
          if (id.includes("/node_modules/@vue/") || id.includes("/node_modules/vue/")) return "vue";
          if (id.includes("/node_modules/gsap/")) return "motion";
        },
      },
    },
  },
});
