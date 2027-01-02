import { isVNode, type Component } from "vue";
import { mistyberryIconComponents } from "./appIcons";

let icons: Promise<Map<string, Component>> | undefined;

export interface MenuIconOption {
  component: Component;
  name: string;
}

/** Share the installed complete Lucide collection without loading it at desktop startup. */
function loadIcons(): Promise<Map<string, Component>> {
  if (!icons)
    icons = import("lucide-vue-next")
      .then((library) => {
        const result = new Map<string, Component>(Object.entries(mistyberryIconComponents));
        for (const [name, icon] of Object.entries(library.icons)) {
          // Lucide exposes its canonical kebab name in the vnode, including special digit names.
          const vnode = icon({}, { attrs: {}, slots: {}, emit: () => {} });
          if (!isVNode(vnode) || typeof vnode.props?.name !== "string") continue;
          const key = vnode.props.name;
          result.set(`lucide:${key}`, icon);
          result.set(`lucide:${name}`, icon);
          result.set(name, icon);
          result.set(key, icon);
        }
        return result;
      })
      .catch((reason: unknown) => {
        icons = undefined;
        throw reason;
      });
  return icons;
}

export async function loadMenuIconNames(): Promise<string[]> {
  return (await loadMenuIconOptions()).map((icon) => icon.name);
}

export async function loadMenuIconOptions(): Promise<MenuIconOption[]> {
  return [...(await loadIcons()).entries()]
    .filter(
      ([name]) =>
        name.startsWith("mistyberry:") || (name.startsWith("lucide:") && name === name.toLowerCase()),
    )
    .sort(([left], [right]) => {
      const leftMistyBerry = left.startsWith("mistyberry:") ? 0 : 1;
      const rightMistyBerry = right.startsWith("mistyberry:") ? 0 : 1;
      return leftMistyBerry - rightMistyBerry || left.localeCompare(right);
    })
    .map(([name, component]) => ({ component, name }));
}

export async function resolveMenuIcon(name: string): Promise<Component | undefined> {
  return (await loadIcons()).get(name);
}
