import {
  computed,
  inject,
  onBeforeUnmount,
  provide,
  ref,
  shallowRef,
  type InjectionKey,
} from "vue";
import { createStore, get, update } from "idb-keyval";
import type { DesktopContext } from "@mistyberry/desktop-sdk";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import { unpack } from "../helpers/packedResources";
import { emptyLibrary, builtinIcons, type Library, type Icons } from "./types";

function createCenter(root: () => string) {
  const library = shallowRef<Library>(emptyLibrary());
  const material = shallowRef<Icons>();
  const appFeedback = useAppFeedback();
  const t = useEditorText();
  const busy = ref(false);
  const available = ref(false);
  const workspace = computed(root);
  const active = computed(() =>
    library.value.installed.filter(
      (item) => !item.disabled && !item.excluded.includes(workspace.value),
    ),
  );
  const icons = computed(() => {
    const selected = library.value.icons;
    if (!selected) return;
    return active.value.find((x) => x.id === selected)?.icons ?? material.value;
  });
  const theme = computed(
    () =>
      active.value
        .flatMap((x) => x.themes.map((theme, index) => ({ theme, key: x.id + "/" + index })))
        .find((x) => x.key === library.value.theme)?.theme,
  );
  let store: ReturnType<typeof createStore>;
  let key = "";
  let channel: BroadcastChannel | undefined;
  let version = 0;
  async function refresh() {
    const current = ++version;
    try {
      const data = await get<Library>(key, store);
      if (current !== version) return;
      library.value = data ?? emptyLibrary();
      available.value = true;
    } catch {
      void appFeedback.tip.error(
        t(
          "浏览器无法读取扩展存储，请检查站点存储权限",
          "Cannot read extensions. Check site storage permissions.",
        ),
      );
    }
  }
  function start(context: DesktopContext) {
    if (!context.accountId || !context.environmentId || key) return;
    key = JSON.stringify([context.environmentId, context.accountId]);
    void import("virtual:mistyberry-code/materialAssets")
      .then(({ default: data }) => {
        material.value = unpack<Icons>(data);
      })
      .catch(() => {
        void appFeedback.tip.error(
          t("内置图标主题加载失败", "Could not load the built-in icon theme"),
        );
      });
    try {
      store = createStore("mistyberry.editor.extensions.v1", "library");
      if (typeof BroadcastChannel !== "undefined") {
        channel = new BroadcastChannel("mistyberry.editor.extensions");
        channel.onmessage = () => void refresh();
      }
      void refresh();
    } catch {
      void appFeedback.tip.error(
        t("浏览器未启用扩展存储", "Extension storage is unavailable in this browser"),
      );
    }
  }
  async function change(edit: (value: Library) => void) {
    if (busy.value || !available.value) return false;
    busy.value = true;
    try {
      await update<Library>(
        key,
        (old) => {
          const next = old ?? emptyLibrary();
          edit(next);
          return next;
        },
        store,
      );
      await refresh();
      channel?.postMessage("changed");
      return true;
    } catch {
      void appFeedback.tip.error(
        t(
          "无法保存扩展，请检查浏览器可用空间",
          "Cannot save extensions. Check browser storage space.",
        ),
      );
      return false;
    } finally {
      busy.value = false;
    }
  }
  onBeforeUnmount(() => {
    version++;
    channel?.close();
  });
  return { library, icons, active, workspace, theme, busy, available, change, start };
}
export type ExtensionCenter = ReturnType<typeof createCenter>;
const key: InjectionKey<ExtensionCenter> = Symbol("extensions");
export function provideExtensions(root: () => string) {
  const center = createCenter(root);
  provide(key, center);
  return center;
}
export const useExtensions = () => inject(key, undefined);
export { builtinIcons };
