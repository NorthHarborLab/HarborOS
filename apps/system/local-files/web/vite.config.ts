import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig, type Plugin } from "vite";

const desktopSdkShimPath = fileURLToPath(new URL("./src/desktopSdkShim.ts", import.meta.url));

const mistyberryFilesSdkShimPlugin: Plugin = {
  name: "mistyberry-files-desktop-sdk-shim",
  enforce: "pre",
  resolveId(source, importer) {
    if (source !== "@mistyberry/desktop-sdk" || !importer) {
      return null;
    }
    const cleanImporter = importer.split("?")[0] ?? importer;
    if (
      cleanImporter.endsWith("/filesBackendClient.ts") ||
      cleanImporter.endsWith("/desktopSdkShim.ts") ||
      cleanImporter.endsWith("\\filesBackendClient.ts") ||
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

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [mistyberryFilesSdkShimPlugin, vue()],
  base: "./",
  server: { host: "127.0.0.1", port: 5725, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port: 5725, headers: isolationHeaders },
  build: {
    outDir: process.env.APP_OUT_DIR ?? "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/vxe-table/")) return "table";
          if (/\/vxe-pc-ui\/es\/(language|ui|dynamics|icon|loading|button|tooltip)\//.test(id))
            return "control-base";
          if (id.includes("/vxe-pc-ui/")) return "controls";
          if (id.includes("/@mistyberry/desktop-sdk/")) return "desktop";
          if (id.includes("/node_modules/")) return "vendor";
        },
      },
    },
  },
});
