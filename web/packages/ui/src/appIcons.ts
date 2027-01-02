import type { Component } from "vue";
import { builtinUtilityIconDefinitions } from "./icons/builtinUtilityIcons";
import { devAndWorkspaceIconDefinitions } from "./icons/devAndWorkspaceIcons";
import {
  createMistyBerryIconComponent,
  type MistyBerryIconDefinition,
  type MistyBerryIconId,
} from "./icons/mistyberryIconFactory";
import { hostNetworkIconDefinition } from "./icons/hostNetworkIcon";
import { hostSystemIconDefinitions } from "./icons/hostSystemIcons";

export type { MistyBerryIconDefinition, MistyBerryIconId } from "./icons/mistyberryIconFactory";

const iconIdentifierPattern = /^(?:(?:lucide|mistyberry):)?[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$/;

export const mistyberryIconDefinitions: readonly MistyBerryIconDefinition[] = [
  ...devAndWorkspaceIconDefinitions,
  ...hostSystemIconDefinitions,
  hostNetworkIconDefinition,
  ...builtinUtilityIconDefinitions,
];

const definitionById = new Map<string, MistyBerryIconDefinition>(
  mistyberryIconDefinitions.map((definition) => [definition.id, definition]),
);

const definitionByAppOrMenu = new Map<string, MistyBerryIconDefinition>();
for (const definition of mistyberryIconDefinitions) {
  definitionByAppOrMenu.set(definition.appId, definition);
  if (definition.menuKey) definitionByAppOrMenu.set(definition.menuKey, definition);
}

const iconIdAliases: Readonly<Record<string, MistyBerryIconId>> = {
  "mistyberry:app-store": "mistyberry:builtin-package-manager",
};

const packageAppIdAliases: Readonly<Record<string, MistyBerryIconId>> = {
  "mistyberry-code": "mistyberry:code-studio",
  "mistyberry-agent": "mistyberry:dev-workbench",
  "mistyberry-apiman": "mistyberry:api-client",
  "mistyberry-db": "mistyberry:db-studio",
  "mistyberry-docker": "mistyberry:host-docker",
  "mistyberry-ladder": "mistyberry:host-ladder",
  "mistyberry-store": "mistyberry:builtin-package-manager",
};

const legacyDefaultManifestIcons: Readonly<Record<string, ReadonlySet<string>>> = {
  "mistyberry-browser": new Set(["lucide:Globe"]),
  "notification-center": new Set(["Mail"]),
  "mistyberry-devkit": new Set(["lucide:Blocks"]),
};
for (const [aliasAppId, iconId] of Object.entries(packageAppIdAliases)) {
  const target = definitionById.get(iconId);
  if (target) definitionByAppOrMenu.set(aliasAppId, target);
}

export const mistyberryIconComponents: Readonly<Record<MistyBerryIconId, Component>> = Object.fromEntries(
  mistyberryIconDefinitions.map((definition) => [definition.id, createMistyBerryIconComponent(definition)]),
) as Record<MistyBerryIconId, Component>;

export const mistyberryIconPalettes: Readonly<Record<MistyBerryIconId, readonly [string, string]>> =
  Object.fromEntries(
    mistyberryIconDefinitions.map((definition) => [definition.id, definition.palette]),
  ) as Record<MistyBerryIconId, readonly [string, string]>;

/** Check whether a manifest icon declaration points to an in-package relative image asset. */
export function isPackageIconAssetPath(icon?: string | null): boolean {
  if (!icon || iconIdentifierPattern.test(icon)) return false;
  if (icon.startsWith("/") || icon.startsWith("\\") || icon.includes("\\")) return false;
  if (/[?#%:]/.test(icon) || icon === "desktop-package.json") return false;
  for (let index = 0; index < icon.length; index += 1) {
    const code = icon.charCodeAt(index);
    if (code < 0x20 || code === 0x7f) return false;
  }
  const segments = icon.split("/");
  if (segments.some((segment) => segment === "" || segment === "." || segment === ".."))
    return false;
  return /\.(?:svg|png|webp)$/i.test(icon);
}

/**
 * Resolve one of the dedicated MistyBerry graphic app icons.
 * Explicit custom icon names chosen by administrators are preserved untouched.
 */
export function resolveMistyBerryIconId(
  name?: string | null,
  appId?: string | null,
): MistyBerryIconId | undefined {
  if (name) {
    const aliased = iconIdAliases[name];
    if (aliased) return aliased;
    if (definitionById.has(name)) return name as MistyBerryIconId;
  }
  if (!appId) return undefined;
  const definition = definitionByAppOrMenu.get(appId);
  if (!definition) return undefined;
  if (!name || isPackageIconAssetPath(name) || legacyDefaultManifestIcons[appId]?.has(name)) {
    return definition.id;
  }
  return undefined;
}

export function isGraphicAppIcon(
  input?: { name?: string | null; appId?: string | null; src?: string | null } | null,
): boolean {
  if (!input) return false;
  return Boolean(input.src || resolveMistyBerryIconId(input.name, input.appId));
}
