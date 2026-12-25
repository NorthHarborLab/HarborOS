import { defineConfig } from "vite";
import { svelte } from "@sveltejs/vite-plugin-svelte";

export default defineConfig({
  base: "./",
  build: {
    modulePreload: false,
    rollupOptions: { output: { format: "iife", inlineDynamicImports: true } },
  },
  plugins: [
    svelte(),
    {
      // An opaque sandbox cannot fetch ES modules without CORS headers.
      name: "sandbox-classic-script",
      apply: "build",
      transformIndexHtml(html) {
        return html.replace('<script type="module" crossorigin', '<script defer')
          .replace('<link rel="stylesheet" crossorigin', '<link rel="stylesheet"');
      },
    },
  ],
});
