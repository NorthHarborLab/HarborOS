<script setup lang="ts">
import { useMotion } from "@desktop/ui/useMotion";
import WindowToolbar from "../components/WindowToolbar.vue";
import WindowFrame from "../components/WindowFrame.vue";
import BuiltinContent from "../features/builtins/BuiltinContent.vue";
import { isBuiltin } from "../features/builtins/registry";
import type { useDesktop } from "../features/desktop/useDesktop";
import type { StoredMemo } from "../features/builtins/memos/memoStore";

const props = defineProps<{
  desktop: ReturnType<typeof useDesktop>;
  shareWindowId?: string;
  memos: readonly StoredMemo[];
  currentTime: () => Date;
}>();
const emit = defineEmits<{ openMemo: [id: string] }>();
const windowMotion = useMotion();
const builtinParamString = (
  item: ReturnType<typeof useDesktop>["windows"][number],
  key: "intent" | "filePath",
): string | undefined => {
  const value = props.desktop.builtinParams?.(item)?.[key];
  return typeof value === "string" ? value : undefined;
};
const windowEnter = (element: Element, done: () => void) =>
  windowMotion.enter(element, done, "window");
const windowLeave = (element: Element, done: () => void) => {
  element.classList.add("is-closing");
  windowMotion.leave(element, done, "window");
};
</script>
<template>
  <TransitionGroup
    :css="false"
    @enter="windowEnter"
    @leave="windowLeave"
    @enter-cancelled="windowMotion.stop"
    @leave-cancelled="windowMotion.stop"
    ><WindowFrame
      v-for="item in desktop.windows"
      :key="item.id"
      :class="{ 'mobile-share-window': item.id === shareWindowId }"
      :item="item"
      :media-policy="desktop.mediaPolicy(item)"
      :src="desktop.source(item)"
      :allowed-origins="desktop.allowedAppOrigins.value"
      :update-available="desktop.updated(item)"
      @focus="desktop.focus(item)"
      @minimize="desktop.minimize(item)"
      @maximize="desktop.maximize(item)"
      @snap="desktop.snap(item, $event)"
      @toggle-top="desktop.toggleTop(item)"
      @settings="desktop.openSettings(item)"
      @close="desktop.close(item)"
      @reload="desktop.reload(item)"
      @restore-drag="desktop.setBounds(item, $event, false)"
      @bounds="desktop.setBounds(item, $event)"
      @loaded="desktop.attach(item, $event)"
      ><template v-if="isBuiltin(item.app.id)" #default>
        <BuiltinContent
          :id="item.app.id"
          :storage="desktop.builtinStorage(item)!"
          :memos="memos"
          :now="item.app.id === 'builtin-calendar' ? currentTime() : undefined"
          :apps="desktop.availableApps.value"
          :initial-intent="builtinParamString(item, 'intent')"
          :initial-file-path="builtinParamString(item, 'filePath')"
          @open-memo="emit('openMemo', $event)"
          @dirty="item.dirty = $event"
          @catalog-changed="desktop.refreshCatalog()"
        /> </template></WindowFrame
  ></TransitionGroup>
  <template v-for="item in desktop.windows" :key="item.id">
    <WindowToolbar
      v-if="
        item.toolbar?.length && item.headerless && !item.compactBounds && item.status === 'ready'
      "
      v-show="!item.minimized"
      :item="item"
      @focus="desktop.focus(item)"
      @command="desktop.toolbarCommand(item, $event)"
      @pin="desktop.pinToolbar(item)"
      @move="item.toolbarPosition = $event"
      @bounds="desktop.setBounds(item, $event)"
    />
  </template>
</template>
