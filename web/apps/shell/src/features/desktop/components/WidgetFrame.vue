<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount, watch } from "vue";
import type { WidgetItem, WidgetServices } from "../widgets";
const props = defineProps<{ item: WidgetItem; services: WidgetServices; detail?: boolean }>();
const emit = defineEmits<{ popover: [show: boolean] }>();
const element = ref<HTMLIFrameElement>();
const session = props.services.frame(props.item, !!props.detail, (v) => emit("popover", v));
const ready = ref(false);
const failed = ref(false);
let timer: number | undefined;
function timeout() {
  clearTimeout(timer);
  timer = window.setTimeout(() => {
    if (!ready.value) failed.value = true;
  }, 15000);
}
function resize() {
  const frame = element.value;
  if (!frame) return;
  const { columns, rows } = props.item.placement;
  session.resize({ columns, rows, width: frame.clientWidth, height: frame.clientHeight });
}
function load() {
  if (!element.value?.contentWindow) return;
  ready.value = false;
  failed.value = false;
  timeout();
  resize();
  session.attach(element.value.contentWindow, () => {
    clearTimeout(timer);
    failed.value = false;
    ready.value = true;
  });
  session.theme(props.services.theme());
}
watch(() => props.item.placement, resize, { flush: "post" });
const observer = new ResizeObserver(resize);
function visibility() {
  session.visibility(!document.hidden);
}
watch(
  () => props.services.theme(),
  (theme) => session.theme(theme),
);
onMounted(() => {
  timeout();
  observer.observe(element.value!);
  document.addEventListener("visibilitychange", visibility);
});
onBeforeUnmount(() => {
  document.removeEventListener("visibilitychange", visibility);
  clearTimeout(timer);
  observer.disconnect();
  session.dispose();
});
</script>
<template>
  <span v-if="failed" role="alert">小组件加载失败</span>
  <iframe
    ref="element"
    :src="session.src"
    :aria-label="item.definition.name + (detail ? '详情' : '小组件')"
    :class="{ ready }"
    sandbox="allow-scripts allow-same-origin"
    referrerpolicy="no-referrer"
    @load="load"
  />
</template>
<style scoped>
span {
  position: absolute;
  top: 50%;
  width: 100%;
  text-align: center;
  font-size: 12px;
  color: var(--text-muted);
}
iframe {
  display: block;
  width: 100%;
  height: 100%;
  border: 0;
  opacity: 0;
}
iframe.ready {
  opacity: 1;
}
</style>
