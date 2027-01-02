import { describe, expect, it } from "vitest";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import {
  harborIconComponents,
  harborIconDefinitions,
  isGraphicAppIcon,
  isPackageIconAssetPath,
  resolveHarborIconId,
} from "./appIcons";

describe("dedicated MistyBerry flat app icons", () => {
  it("defines 38 unique flat geometric vector icons with zero gradients", async () => {
    expect(harborIconDefinitions).toHaveLength(38);
    expect(new Set(harborIconDefinitions.map((item) => item.id)).size).toBe(38);
    expect(new Set(harborIconDefinitions.map((item) => item.appId)).size).toBe(38);

    const renderedMarkups = new Set<string>();
    for (const def of harborIconDefinitions) {
      const html = await renderToString(
        createSSRApp({
          render: () => h(harborIconComponents[def.id], { size: 54 }),
        }),
      );
      expect(html).toContain(`data-harbor-icon="${def.id}"`);
      expect(html).toContain('viewBox="0 0 64 64"');
      expect(html).toContain('width="64" height="64" rx="14"');
      expect(html).not.toContain("<linearGradient");
      expect(html).not.toContain("<radialGradient");
      expect(html).not.toContain("<defs");
      renderedMarkups.add(html);

      const framelessHtml = await renderToString(
        createSSRApp({
          render: () => h(harborIconComponents[def.id], { size: 20, frameless: true }),
        }),
      );
      expect(framelessHtml).not.toContain('width="64" height="64" rx="14"');
    }
    expect(renderedMarkups.size).toBe(38);
  });

  it("resolves dedicated MistyBerry icons and package assets while preserving custom overrides", () => {
    expect(resolveHarborIconId("harbor:host-network", "host-network")).toBe("harbor:host-network");
    expect(resolveHarborIconId(undefined, "host-network")).toBe("harbor:host-network");
    expect(resolveHarborIconId(undefined, "host.network")).toBe("harbor:host-network");
    expect(resolveHarborIconId("harbor:object-storage", "object-storage")).toBe(
      "harbor:object-storage",
    );
    expect(resolveHarborIconId(undefined, "storage.bucket")).toBe("harbor:object-storage");
    expect(resolveHarborIconId("harbor:notification-channels", "notification-channels")).toBe(
      "harbor:notification-channels",
    );
    expect(resolveHarborIconId(undefined, "notification.channel")).toBe(
      "harbor:notification-channels",
    );
    expect(resolveHarborIconId(undefined, "identity.role")).toBe("harbor:permission-management");
    expect(resolveHarborIconId("harbor:ai-settings", "ai-settings")).toBe("harbor:ai-settings");
    expect(resolveHarborIconId(undefined, "ai.settings")).toBe("harbor:ai-settings");
    expect(resolveHarborIconId("harbor:ai-invocations", "ai-invocations")).toBe(
      "harbor:ai-invocations",
    );
    expect(resolveHarborIconId(undefined, "ai.invocation")).toBe("harbor:ai-invocations");
    expect(resolveHarborIconId("harbor:ai-playground", "ai-playground")).toBe(
      "harbor:ai-playground",
    );
    expect(resolveHarborIconId(undefined, "ai.model")).toBe("harbor:ai-playground");
    expect(resolveHarborIconId("harbor:user-management", "user-management")).toBe(
      "harbor:user-management",
    );
    expect(resolveHarborIconId(undefined, "identity.person")).toBe("harbor:user-management");
    expect(resolveHarborIconId("harbor:system-audit", "system-audit")).toBe("harbor:system-audit");
    expect(resolveHarborIconId(undefined, "audit.system")).toBe("harbor:system-audit");
    expect(resolveHarborIconId("harbor:secret-management", "secret-management")).toBe(
      "harbor:secret-management",
    );
    expect(resolveHarborIconId("harbor:builtin-calculator", "builtin-calculator")).toBe(
      "harbor:builtin-calculator",
    );
    expect(resolveHarborIconId("harbor:code-studio", "code-studio")).toBe("harbor:code-studio");
    expect(resolveHarborIconId("harbor:host-gateway", "host-gateway")).toBe("harbor:host-gateway");
    expect(resolveHarborIconId("harbor:host-disks", "host-disks")).toBe("harbor:host-disks");
    expect(resolveHarborIconId(undefined, "host.disk")).toBe("harbor:host-disks");
    expect(resolveHarborIconId(undefined, "harbor-info")).toBe("harbor:harbor-info");
    expect(resolveHarborIconId(undefined, "identity.security")).toBe("harbor:harbor-info");
    expect(resolveHarborIconId(undefined, "host-ladder")).toBe("harbor:host-ladder");
    expect(resolveHarborIconId("harbor:dev-workbench", "harbor-agent")).toBe(
      "harbor:dev-workbench",
    );
    expect(resolveHarborIconId("harbor:api-client", "harbor-apiman")).toBe("harbor:api-client");
    expect(resolveHarborIconId("harbor:db-studio", "harbor-db")).toBe("harbor:db-studio");
    expect(resolveHarborIconId("harbor:host-docker", "harbor-docker")).toBe("harbor:host-docker");
    expect(resolveHarborIconId(undefined, "harbor-agent")).toBe("harbor:dev-workbench");
    expect(resolveHarborIconId("harbor:app-store", "harbor-store")).toBe(
      "harbor:builtin-package-manager",
    );
    expect(resolveHarborIconId("harbor:app-store")).toBe("harbor:builtin-package-manager");
    expect(resolveHarborIconId(undefined, "harbor-store")).toBe("harbor:builtin-package-manager");
    expect(resolveHarborIconId("harbor:harbor-browser", "harbor-browser")).toBe(
      "harbor:harbor-browser",
    );
    expect(resolveHarborIconId("lucide:Globe", "harbor-browser")).toBe("harbor:harbor-browser");
    expect(resolveHarborIconId(undefined, "harbor-browser")).toBe("harbor:harbor-browser");
    expect(resolveHarborIconId("harbor:notification-center", "notification-center")).toBe(
      "harbor:notification-center",
    );
    expect(resolveHarborIconId("Mail", "notification-center")).toBe("harbor:notification-center");
    expect(resolveHarborIconId(undefined, "notification.inbox")).toBe("harbor:notification-center");
    expect(resolveHarborIconId("harbor:harbor-devkit", "harbor-devkit")).toBe(
      "harbor:harbor-devkit",
    );
    expect(resolveHarborIconId("lucide:Blocks", "harbor-devkit")).toBe("harbor:harbor-devkit");
    expect(resolveHarborIconId(undefined, "harbor-devkit")).toBe("harbor:harbor-devkit");
    expect(resolveHarborIconId("assets/icon.svg", "code-studio")).toBe("harbor:code-studio");
    expect(resolveHarborIconId("lucide:rocket", "code-studio")).toBeUndefined();
    expect(resolveHarborIconId("lucide:network", "host-gateway")).toBeUndefined();
    expect(resolveHarborIconId("lucide:rocket", "harbor-browser")).toBeUndefined();
    expect(resolveHarborIconId("lucide:Globe", "code-studio")).toBeUndefined();
    expect(resolveHarborIconId("Mail", "harbor-chat")).toBeUndefined();
    expect(resolveHarborIconId("lucide:Blocks", "code-studio")).toBeUndefined();
    expect(isGraphicAppIcon({ name: "harbor:host-gateway", appId: "host-gateway" })).toBe(true);
    expect(isGraphicAppIcon({ name: "lucide:rocket", appId: "host-gateway" })).toBe(false);
    expect(
      isGraphicAppIcon({
        name: "assets/custom.svg",
        appId: "other-app",
        src: "http://127.0.0.1:8081/packages/other-app/1.0.0/assets/custom.svg",
      }),
    ).toBe(true);
  });

  it("validates relative package icon asset paths safely", () => {
    expect(isPackageIconAssetPath("icon.svg")).toBe(true);
    expect(isPackageIconAssetPath("assets/app-icon.png")).toBe(true);
    expect(isPackageIconAssetPath("media/logo.WEBP")).toBe(true);
    expect(isPackageIconAssetPath("lucide:box")).toBe(false);
    expect(isPackageIconAssetPath("harbor:code-studio")).toBe(false);
    expect(isPackageIconAssetPath("../icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("/icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("https://evil.example/icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("icon.svg?v=1")).toBe(false);
    expect(isPackageIconAssetPath("icon.js")).toBe(false);
  });
});
