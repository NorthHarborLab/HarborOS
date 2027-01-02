import type { AppManifest } from "@desktop/core";
import { isBuiltin } from "../builtins/registry";

export interface StartMenuSection {
  key: string;
  name: string;
  apps: AppManifest[];
}

export interface StartMenuGroup {
  key: string;
  name: string;
  icon: string;
  sections: StartMenuSection[];
}

/** Group installed, authorized applications using desktop catalog navigation. */
export function buildStartMenu(apps: readonly AppManifest[]): StartMenuGroup[] {
  const groups = new Map<string, StartMenuGroup>();
  const order = new Map<string, number>();
  const add = (
    app: AppManifest,
    primary: { key: string; name: string; icon?: string; sort: number },
    secondary = primary,
  ) => {
    order.set(primary.key, primary.sort);
    order.set(secondary.key, secondary.sort);
    let group = groups.get(primary.key);
    if (!group) {
      group = {
        key: primary.key,
        name: primary.name,
        icon: primary.icon || "Folder",
        sections: [],
      };
      groups.set(primary.key, group);
    }
    let section = group.sections.find((item) => item.key === secondary.key);
    if (!section) {
      section = { key: secondary.key, name: secondary.name, apps: [] };
      group.sections.push(section);
    }
    section.apps.push(app);
  };
  const fallback: AppManifest[] = [];
  const builtins: AppManifest[] = [];
  for (const app of apps) {
    if (isBuiltin(app.id)) {
      builtins.push(app);
      continue;
    }
    if (app.navigation) {
      if (!app.navigation.visible) continue;
      const baseIcon = app.packageIcon ?? app.icon;
      const navIcon = app.navigation.icon;
      const keepIconUrl = !navIcon || navIcon === baseIcon || navIcon === `mistyberry:${app.id}`;
      const display = {
        ...app,
        name: app.navigation.name ?? app.name,
        icon: navIcon ?? app.icon,
        iconUrl: keepIconUrl ? app.iconUrl : undefined,
        iconBackground: app.navigation.iconBackground,
      };
      const primary = app.navigation.categories[0];
      if (!primary) fallback.push(display);
      else add(display, primary, app.navigation.categories[1] ?? primary);
      continue;
    }
    fallback.push(app);
  }
  const sortByMenu = (a: { key: string }, b: { key: string }) =>
    (order.get(a.key) ?? 0) - (order.get(b.key) ?? 0) || a.key.localeCompare(b.key);
  const sortApps = (list: AppManifest[]) =>
    list.sort(
      (a, b) => (a.navigation?.sort ?? 0) - (b.navigation?.sort ?? 0) || a.id.localeCompare(b.id),
    );
  const result = [...groups.values()].sort(sortByMenu);
  for (const group of result) {
    group.sections.sort(sortByMenu);
    for (const section of group.sections) sortApps(section.apps);
  }
  sortApps(fallback);
  if (builtins.length)
    result.unshift({
      key: "__framework__",
      name: "基础工具",
      icon: "LayoutGrid",
      sections: [{ key: "__framework__", name: "基础工具", apps: builtins }],
    });
  if (fallback.length)
    result.push({
      key: "__uncategorized__",
      name: "其他应用",
      icon: "grid-2x2",
      sections: [{ key: "__uncategorized__", name: "其他应用", apps: fallback }],
    });
  return result;
}

/** Match category names, second-level menu names, and installed package details. */
export function filterStartMenu(
  groups: readonly StartMenuGroup[],
  query: string,
): StartMenuGroup[] {
  const term = query.trim().toLocaleLowerCase();
  if (!term) return [...groups];
  const matches = (value: string) => value.toLocaleLowerCase().includes(term);
  return groups.flatMap((group) => {
    if (matches(group.name)) return [group];
    const sections = group.sections.flatMap((section) => {
      if (matches(section.name)) return [section];
      const apps = section.apps.filter((app) => [app.name, app.description, app.id].some(matches));
      return apps.length ? [{ ...section, apps }] : [];
    });
    return sections.length ? [{ ...group, sections }] : [];
  });
}
