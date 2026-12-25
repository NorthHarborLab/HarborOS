import { fileURLToPath } from "node:url";
export const desktopAliases = Object.fromEntries(
  ["contracts", "core", "sdk", "storage", "ui"].map((name) => [
    `@desktop/${name}`,
    fileURLToPath(new URL(`./packages/${name}/src`, import.meta.url)),
  ]),
);
export const isolationHeaders = {
  "Cross-Origin-Opener-Policy": "same-origin",
  "Cross-Origin-Embedder-Policy": "require-corp",
  "Cross-Origin-Resource-Policy": "cross-origin",
};
