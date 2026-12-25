import { defineConfig } from "vitest/config";
import { desktopAliases } from "./vite.shared";
export default defineConfig({
  resolve: { alias: desktopAliases },
  test: {
    include: ["packages/**/*.test.ts", "apps/**/*.test.ts"],
    environment: "node",
  },
});
