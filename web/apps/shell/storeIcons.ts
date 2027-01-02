import { readFile } from "node:fs/promises";
import { Package } from "lucide-vue-next";
import type { Plugin } from "vite";
import { h } from "vue";
import { renderToString } from "vue/server-renderer";
import {
  mistyberryIconComponents,
  mistyberryIconDefinitions,
  resolveMistyBerryIconId,
} from "../../packages/ui/src/appIcons";

// Resolve package aliases through the same registry as AppIcon, without shipping the renderer.
export async function renderStoreIcons() {
  const icons = new Map<string, string>();
  const apps = new Map(
    mistyberryIconDefinitions
      .filter(({ appId }) => !appId.startsWith("builtin-"))
      .map(({ id, appId }) => [id, appId]),
  );
  apps.set("mistyberry:builtin-package-manager", "mistyberry-store");
  for (const appId of [
    "mistyberry-agent",
    "mistyberry-apiman",
    "mistyberry-code",
    "mistyberry-db",
    "mistyberry-docker",
    "mistyberry-ladder",
  ]) {
    const id = resolveMistyBerryIconId(undefined, appId);
    if (!id) throw new Error(`Missing Shell icon for ${appId}`);
    apps.set(id, appId);
  }
  for (const [id, appId] of apps) {
    icons.set(`${appId}.svg`, await renderToString(h(mistyberryIconComponents[id], { size: 64 })));
  }
  icons.set(
    "mistyberry-board.svg",
    await readFile(new URL("./src/features/packages/mistyberry-board.svg", import.meta.url), "utf8"),
  );
  icons.set(
    "mistyberry-mind.svg",
    await readFile(new URL("./src/features/packages/mistyberry-mind.svg", import.meta.url), "utf8"),
  );
  icons.set(
    "mistyberry-photos.svg",
    await readFile(new URL("./src/features/packages/mistyberry-photos.svg", import.meta.url), "utf8"),
  );
  for (const [appId, component] of Object.entries({
    fallback: Package,
  })) {
    icons.set(
      `${appId}.svg`,
      await renderToString(h(component, { size: 64, color: "#397fd3", strokeWidth: 1.7 })),
    );
  }
  return icons;
}

/** Stable same-origin URLs for package indexes in both Vite dev and the static Shell build. */
export function storeIcons(): Plugin {
  return {
    name: "store-icons",
    async configureServer(server) {
      const icons = await renderStoreIcons();
      server.middlewares.use("/store-icons", (request, response, next) => {
        const svg = icons.get(request.url?.split("?")[0]?.slice(1) ?? "");
        if (!svg || (request.method !== "GET" && request.method !== "HEAD")) return next();
        response.setHeader("Content-Type", "image/svg+xml");
        response.end(request.method === "GET" ? svg : undefined);
      });
    },
    async generateBundle() {
      for (const [name, source] of await renderStoreIcons()) {
        this.emitFile({ type: "asset", fileName: `store-icons/${name}`, source });
      }
    },
  };
}
