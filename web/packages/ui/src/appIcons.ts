import type { Component } from "vue";
import { builtinUtilityIconDefinitions } from "./icons/builtinUtilityIcons";
import { devAndWorkspaceIconDefinitions } from "./icons/devAndWorkspaceIcons";
import {
  createHarborIconComponent,
  type HarborIconDefinition,
  type HarborIconId,
} from "./icons/harborIconFactory";
import { hostSystemIconDefinitions } from "./icons/hostSystemIcons";

export type { HarborIconDefinition, HarborIconId } from "./icons/harborIconFactory";

const iconIdentifierPattern = /^(?:(?:lucide|harbor):)?[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$/;

export const harborIconDefinitions: readonly HarborIconDefinition[] = [
  ...devAndWorkspaceIconDefinitions,
  ...hostSystemIconDefinitions,
  ...builtinUtilityIconDefinitions,
];

const definitionById = new Map<string, HarborIconDefinition>(
  harborIconDefinitions.map((definition) => [definition.id, definition]),
);

const definitionByAppOrMenu = new Map<string, HarborIconDefinition>();
for (const definition of harborIconDefinitions) {
  definitionByAppOrMenu.set(definition.appId, definition);
  if (definition.menuKey) definitionByAppOrMenu.set(definition.menuKey, definition);
}

const packageAppIdAliases: Readonly<Record<string, HarborIconId>> = {
  "harbor-code": "harbor:code-studio",
  "harbor-agent": "harbor:dev-workbench",
  "harbor-apiman": "harbor:api-client",
  "harbor-db": "harbor:db-studio",
  "harbor-docker": "harbor:host-docker",
  "harbor-ladder": "harbor:host-ladder",
};
for (const [aliasAppId, iconId] of Object.entries(packageAppIdAliases)) {
  const target = definitionById.get(iconId);
  if (target) definitionByAppOrMenu.set(aliasAppId, target);
}

export const harborIconComponents: Readonly<Record<HarborIconId, Component>> = Object.fromEntries(
  harborIconDefinitions.map((definition) => [definition.id, createHarborIconComponent(definition)]),
) as Record<HarborIconId, Component>;

export const harborIconPalettes: Readonly<Record<HarborIconId, readonly [string, string]>> =
  Object.fromEntries(
    harborIconDefinitions.map((definition) => [definition.id, definition.palette]),
  ) as Record<HarborIconId, readonly [string, string]>;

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
 * Resolve one of the dedicated Harbor graphic app icons.
 * Explicit custom icon names chosen by administrators are preserved untouched.
 */
export function resolveHarborIconId(
  name?: string | null,
  appId?: string | null,
): HarborIconId | undefined {
  if (name && definitionById.has(name)) return name as HarborIconId;
  if (!appId) return undefined;
  const definition = definitionByAppOrMenu.get(appId);
  if (!definition) return undefined;
  if (!name || isPackageIconAssetPath(name)) return definition.id;
  return undefined;
}

export function isGraphicAppIcon(
  input?: { name?: string | null; appId?: string | null; src?: string | null } | null,
): boolean {
  if (!input) return false;
  return Boolean(input.src || resolveHarborIconId(input.name, input.appId));
}
