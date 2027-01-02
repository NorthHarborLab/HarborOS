import { describe, expect, it } from "vitest";
import { createSSRApp, h } from "vue";
import { renderToString } from "vue/server-renderer";
import {
  mistyberryIconComponents,
  mistyberryIconDefinitions,
  isGraphicAppIcon,
  isPackageIconAssetPath,
  resolveMistyBerryIconId,
} from "./appIcons";

describe("dedicated MistyBerry flat app icons", () => {
  it("defines 38 unique flat geometric vector icons with zero gradients", async () => {
    expect(mistyberryIconDefinitions).toHaveLength(38);
    expect(new Set(mistyberryIconDefinitions.map((item) => item.id)).size).toBe(38);
    expect(new Set(mistyberryIconDefinitions.map((item) => item.appId)).size).toBe(38);

    const renderedMarkups = new Set<string>();
    for (const def of mistyberryIconDefinitions) {
      const html = await renderToString(
        createSSRApp({
          render: () => h(mistyberryIconComponents[def.id], { size: 54 }),
        }),
      );
      expect(html).toContain(`data-mistyberry-icon="${def.id}"`);
      expect(html).toContain('viewBox="0 0 64 64"');
      expect(html).toContain('width="64" height="64" rx="14"');
      expect(html).not.toContain("<linearGradient");
      expect(html).not.toContain("<radialGradient");
      expect(html).not.toContain("<defs");
      renderedMarkups.add(html);

      const framelessHtml = await renderToString(
        createSSRApp({
          render: () => h(mistyberryIconComponents[def.id], { size: 20, frameless: true }),
        }),
      );
      expect(framelessHtml).not.toContain('width="64" height="64" rx="14"');
    }
    expect(renderedMarkups.size).toBe(38);
  });

  it("resolves dedicated MistyBerry icons and package assets while preserving custom overrides", () => {
    expect(resolveMistyBerryIconId("mistyberry:host-network", "host-network")).toBe("mistyberry:host-network");
    expect(resolveMistyBerryIconId(undefined, "host-network")).toBe("mistyberry:host-network");
    expect(resolveMistyBerryIconId(undefined, "host.network")).toBe("mistyberry:host-network");
    expect(resolveMistyBerryIconId("mistyberry:object-storage", "object-storage")).toBe(
      "mistyberry:object-storage",
    );
    expect(resolveMistyBerryIconId(undefined, "storage.bucket")).toBe("mistyberry:object-storage");
    expect(resolveMistyBerryIconId("mistyberry:notification-channels", "notification-channels")).toBe(
      "mistyberry:notification-channels",
    );
    expect(resolveMistyBerryIconId(undefined, "notification.channel")).toBe(
      "mistyberry:notification-channels",
    );
    expect(resolveMistyBerryIconId(undefined, "identity.role")).toBe("mistyberry:permission-management");
    expect(resolveMistyBerryIconId("mistyberry:ai-settings", "ai-settings")).toBe("mistyberry:ai-settings");
    expect(resolveMistyBerryIconId(undefined, "ai.settings")).toBe("mistyberry:ai-settings");
    expect(resolveMistyBerryIconId("mistyberry:ai-invocations", "ai-invocations")).toBe(
      "mistyberry:ai-invocations",
    );
    expect(resolveMistyBerryIconId(undefined, "ai.invocation")).toBe("mistyberry:ai-invocations");
    expect(resolveMistyBerryIconId("mistyberry:ai-playground", "ai-playground")).toBe(
      "mistyberry:ai-playground",
    );
    expect(resolveMistyBerryIconId(undefined, "ai.model")).toBe("mistyberry:ai-playground");
    expect(resolveMistyBerryIconId("mistyberry:user-management", "user-management")).toBe(
      "mistyberry:user-management",
    );
    expect(resolveMistyBerryIconId(undefined, "identity.person")).toBe("mistyberry:user-management");
    expect(resolveMistyBerryIconId("mistyberry:system-audit", "system-audit")).toBe("mistyberry:system-audit");
    expect(resolveMistyBerryIconId(undefined, "audit.system")).toBe("mistyberry:system-audit");
    expect(resolveMistyBerryIconId("mistyberry:secret-management", "secret-management")).toBe(
      "mistyberry:secret-management",
    );
    expect(resolveMistyBerryIconId("mistyberry:builtin-calculator", "builtin-calculator")).toBe(
      "mistyberry:builtin-calculator",
    );
    expect(resolveMistyBerryIconId("mistyberry:code-studio", "code-studio")).toBe("mistyberry:code-studio");
    expect(resolveMistyBerryIconId("mistyberry:host-gateway", "host-gateway")).toBe("mistyberry:host-gateway");
    expect(resolveMistyBerryIconId("mistyberry:host-disks", "host-disks")).toBe("mistyberry:host-disks");
    expect(resolveMistyBerryIconId(undefined, "host.disk")).toBe("mistyberry:host-disks");
    expect(resolveMistyBerryIconId(undefined, "mistyberry-info")).toBe("mistyberry:mistyberry-info");
    expect(resolveMistyBerryIconId(undefined, "identity.security")).toBe("mistyberry:mistyberry-info");
    expect(resolveMistyBerryIconId(undefined, "host-ladder")).toBe("mistyberry:host-ladder");
    expect(resolveMistyBerryIconId("mistyberry:dev-workbench", "mistyberry-agent")).toBe(
      "mistyberry:dev-workbench",
    );
    expect(resolveMistyBerryIconId("mistyberry:api-client", "mistyberry-apiman")).toBe("mistyberry:api-client");
    expect(resolveMistyBerryIconId("mistyberry:db-studio", "mistyberry-db")).toBe("mistyberry:db-studio");
    expect(resolveMistyBerryIconId("mistyberry:host-docker", "mistyberry-docker")).toBe("mistyberry:host-docker");
    expect(resolveMistyBerryIconId(undefined, "mistyberry-agent")).toBe("mistyberry:dev-workbench");
    expect(resolveMistyBerryIconId("mistyberry:app-store", "mistyberry-store")).toBe(
      "mistyberry:builtin-package-manager",
    );
    expect(resolveMistyBerryIconId("mistyberry:app-store")).toBe("mistyberry:builtin-package-manager");
    expect(resolveMistyBerryIconId(undefined, "mistyberry-store")).toBe("mistyberry:builtin-package-manager");
    expect(resolveMistyBerryIconId("mistyberry:mistyberry-browser", "mistyberry-browser")).toBe(
      "mistyberry:mistyberry-browser",
    );
    expect(resolveMistyBerryIconId("lucide:Globe", "mistyberry-browser")).toBe("mistyberry:mistyberry-browser");
    expect(resolveMistyBerryIconId(undefined, "mistyberry-browser")).toBe("mistyberry:mistyberry-browser");
    expect(resolveMistyBerryIconId("mistyberry:notification-center", "notification-center")).toBe(
      "mistyberry:notification-center",
    );
    expect(resolveMistyBerryIconId("Mail", "notification-center")).toBe("mistyberry:notification-center");
    expect(resolveMistyBerryIconId(undefined, "notification.inbox")).toBe("mistyberry:notification-center");
    expect(resolveMistyBerryIconId("mistyberry:mistyberry-devkit", "mistyberry-devkit")).toBe(
      "mistyberry:mistyberry-devkit",
    );
    expect(resolveMistyBerryIconId("lucide:Blocks", "mistyberry-devkit")).toBe("mistyberry:mistyberry-devkit");
    expect(resolveMistyBerryIconId(undefined, "mistyberry-devkit")).toBe("mistyberry:mistyberry-devkit");
    expect(resolveMistyBerryIconId("assets/icon.svg", "code-studio")).toBe("mistyberry:code-studio");
    expect(resolveMistyBerryIconId("lucide:rocket", "code-studio")).toBeUndefined();
    expect(resolveMistyBerryIconId("lucide:network", "host-gateway")).toBeUndefined();
    expect(resolveMistyBerryIconId("lucide:rocket", "mistyberry-browser")).toBeUndefined();
    expect(resolveMistyBerryIconId("lucide:Globe", "code-studio")).toBeUndefined();
    expect(resolveMistyBerryIconId("Mail", "mistyberry-chat")).toBeUndefined();
    expect(resolveMistyBerryIconId("lucide:Blocks", "code-studio")).toBeUndefined();
    expect(isGraphicAppIcon({ name: "mistyberry:host-gateway", appId: "host-gateway" })).toBe(true);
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
    expect(isPackageIconAssetPath("mistyberry:code-studio")).toBe(false);
    expect(isPackageIconAssetPath("../icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("/icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("https://evil.example/icon.svg")).toBe(false);
    expect(isPackageIconAssetPath("icon.svg?v=1")).toBe(false);
    expect(isPackageIconAssetPath("icon.js")).toBe(false);
  });
});
