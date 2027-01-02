<script setup lang="ts">
import { AppIcon } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { t } from "../i18n";
import type { BrowserSession } from "../types";

const props = defineProps<{
  session: BrowserSession | null;
  windowGrip?: {
    pointerdown: (event: PointerEvent) => void;
    pointermove: (event: PointerEvent) => void;
    lostpointercapture: () => void;
  };
}>();
const emit = defineEmits<{
  manage: [];
  copy: [];
}>();

const floating = computed(() => !!props.session);
const compact = computed(() => floating.value && props.session?.engine === "selkies");
const gripLabel = computed(() =>
  t(!compact.value ? "moveWindow" : props.windowGrip ? "moveBarAndWindow" : "moveBar"),
);
const root = ref<HTMLElement>();
const pinned = ref(false);
const revealed = ref(true);
const position = ref(76);
const hidden = computed(() => floating.value && !pinned.value && !revealed.value);
const pinKey = "mistyberry-browser:toolbar:pinned";
let timer: number | undefined;
let drag: { id: number; offset: number } | undefined;
let nearTop = false;

function show() {
  window.clearTimeout(timer);
  revealed.value = true;
}
function scheduleHide(delay = 850) {
  window.clearTimeout(timer);
  if (!floating.value || pinned.value || drag || nearTop) return;
  timer = window.setTimeout(() => {
    const bar = root.value;
    if (
      !bar ||
      bar.matches(":hover") ||
      bar.querySelector(":focus-visible, input:focus, select:focus")
    )
      return;
    revealed.value = false;
  }, delay);
}
function revealBriefly() {
  show();
  scheduleHide(1800);
}
function pin(value: boolean) {
  pinned.value = value;
  try {
    localStorage.setItem(pinKey, value ? "1" : "0");
  } catch {
    // An isolated frame may only retain the preference for this window.
  }
  show();
}
function collapse() {
  if (pinned.value) pin(false);
  if (
    document.activeElement instanceof HTMLElement &&
    root.value?.contains(document.activeElement)
  ) {
    document.activeElement.blur();
  }
  revealed.value = false;
}
function pointerMoved(event: PointerEvent) {
  if (!floating.value || event.buttons || event.pointerType === "touch") return;
  const atEdge = event.clientY <= 10;
  if (atEdge) show();
  if (nearTop === atEdge) return;
  nearTop = atEdge;
  if (!nearTop) scheduleHide();
}
function leaveWindow() {
  nearTop = false;
  scheduleHide();
}
function escape() {
  if (floating.value && !pinned.value) collapse();
}
function startDrag(event: PointerEvent) {
  if (!root.value || event.button !== 0 || !event.isPrimary) return;
  if (props.windowGrip && (!compact.value || event.shiftKey)) {
    props.windowGrip.pointerdown(event);
    return;
  }
  const handle = event.currentTarget as HTMLElement;
  handle.setPointerCapture(event.pointerId);
  drag = { id: event.pointerId, offset: event.clientX - root.value.getBoundingClientRect().left };
  show();
}
function moveDrag(event: PointerEvent) {
  if (!drag) {
    props.windowGrip?.pointermove(event);
    return;
  }
  if (drag.id !== event.pointerId || !root.value) return;
  const available = document.documentElement.clientWidth - root.value.offsetWidth;
  if (available > 0)
    position.value = Math.min(100, Math.max(0, (100 * (event.clientX - drag.offset)) / available));
}
function endDrag() {
  props.windowGrip?.lostpointercapture();
  drag = undefined;
  scheduleHide();
}

watch(
  () => props.session?.id,
  () => {
    nearTop = false;
    if (typeof window !== "undefined") revealBriefly();
  },
);
onMounted(() => {
  try {
    pinned.value = localStorage.getItem(pinKey) === "1";
  } catch {
    // Storage is optional for sandboxed clients.
  }
  revealBriefly();
  document.addEventListener("pointermove", pointerMoved, true);
  document.documentElement.addEventListener("pointerleave", leaveWindow);
});
onBeforeUnmount(() => {
  window.clearTimeout(timer);
  document.removeEventListener("pointermove", pointerMoved, true);
  document.documentElement.removeEventListener("pointerleave", leaveWindow);
});
</script>

<template>
  <button
    v-if="hidden"
    class="bar-touch"
    type="button"
    :aria-label="t('showBar')"
    @click="revealBriefly"
  >
    <AppIcon name="lucide:chevron-down" :size="16" />
  </button>
  <header
    ref="root"
    class="browser-bar"
    :class="{ 'is-floating': floating, 'is-compact': compact, 'is-hidden': hidden }"
    :style="{ '--bar-position': position + '%' }"
    @pointerenter="show"
    @pointerleave="scheduleHide()"
    @focusin="show"
    @focusout="scheduleHide()"
    @keydown.esc.stop="escape"
  >
    <button
      v-if="compact || windowGrip"
      type="button"
      class="icon-btn bar-handle"
      :aria-label="gripLabel"
      :title="gripLabel"
      @pointerdown="startDrag"
      @pointermove="moveDrag"
      @lostpointercapture="endDrag"
      @keydown.left.prevent="position = Math.max(0, position - 5)"
      @keydown.right.prevent="position = Math.min(100, position + 5)"
      @dblclick="position = 76"
    >
      <AppIcon name="lucide:grip-vertical" :size="16" />
    </button>
    <button
      class="bar-trigger"
      type="button"
      :title="t('openManager')"
      :aria-label="t('openManager')"
      @click="emit('manage')"
    >
      <AppIcon name="lucide:panels-top-left" :size="16" />
      <span>{{ t("manageShort") }}</span>
    </button>
    <button
      v-if="compact"
      class="icon-btn"
      type="button"
      :aria-label="t('copyUrl')"
      :title="t('copyUrl')"
      @click="emit('copy')"
    >
      <AppIcon name="lucide:copy" :size="16" />
    </button>
    <slot />
    <template v-if="floating">
      <button
        type="button"
        class="icon-btn bar-pin"
        :class="{ 'is-active': pinned }"
        :title="t(pinned ? 'unpinBar' : 'pinBar')"
        :aria-label="t(pinned ? 'unpinBar' : 'pinBar')"
        :aria-pressed="pinned"
        @click="pin(!pinned)"
      >
        <AppIcon name="lucide:pin" :size="18" />
      </button>
      <button
        type="button"
        class="icon-btn"
        :title="t('hideBar')"
        :aria-label="t('hideBar')"
        @click="collapse"
      >
        <AppIcon name="lucide:chevron-up" :size="18" />
      </button>
    </template>
    <slot name="window" />
  </header>
</template>
