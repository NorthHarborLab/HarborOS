import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};

const port = Number(process.env.HARBOR_MODULE_PORT ?? 5732);

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [vue()],
  base: "./",
  server: { host: "127.0.0.1", port, strictPort: true, headers: isolationHeaders },
  preview: { host: "127.0.0.1", port, headers: isolationHeaders },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes("/node_modules/vxe-table/")) return "vxe-table";
          if (/vxe-pc-ui\/es\/(ui|language|dynamics|input|date-panel|number-input)\//.test(id))
            return "vxe-input";
          if (id.includes("/node_modules/vxe-pc-ui/")) return "vxe-controls";
          if (/\/node_modules\/(@vue|vue|xe-utils|@vxe-ui|gsap)\//.test(id)) return "runtime";
        },
      },
    },
  },
});
