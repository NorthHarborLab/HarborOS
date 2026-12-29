import { fileURLToPath } from "node:url";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vitest/config";

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: {
      "vitest-environment-grid": fileURLToPath(
        new URL("./src/grid-test-environment.ts", import.meta.url),
      ),
    },
  },
  test: { include: ["src/**/*.test.ts"], environment: "node" },
});
