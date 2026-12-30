import { readFile } from "node:fs/promises";
import { Package } from "lucide-vue-next";
import type { Plugin } from "vite";
import { h } from "vue";
import { renderToString } from "vue/server-renderer";
import {
  harborIconComponents,
  harborIconDefinitions,
  resolveHarborIconId,
} from "../../packages/ui/src/appIcons";

// Resolve package aliases through the same registry as AppIcon, without shipping the renderer.
export async function renderStoreIcons() {
  const icons = new Map<string, string>();
  const apps = new Map(
    harborIconDefinitions
      .filter(({ appId }) => !appId.startsWith("builtin-"))
      .map(({ id, appId }) => [id, appId]),
  );
  apps.set("harbor:builtin-package-manager", "harbor-store");
  for (const appId of [
    "harbor-agent",
    "harbor-apiman",
    "harbor-code",
    "harbor-db",
    "harbor-docker",
    "harbor-ladder",
  ]) {
    const id = resolveHarborIconId(undefined, appId);
    if (!id) throw new Error(`Missing Shell icon for ${appId}`);
    apps.set(id, appId);
  }
  for (const [id, appId] of apps) {
    icons.set(`${appId}.svg`, await renderToString(h(harborIconComponents[id], { size: 64 })));
  }
  icons.set(
    "harbor-board.svg",
    await readFile(new URL("./src/features/packages/harbor-board.svg", import.meta.url), "utf8"),
  );
  icons.set(
    "harbor-mind.svg",
    await readFile(new URL("./src/features/packages/harbor-mind.svg", import.meta.url), "utf8"),
  );
  icons.set(
    "harbor-photos.svg",
    await readFile(new URL("./src/features/packages/harbor-photos.svg", import.meta.url), "utf8"),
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
