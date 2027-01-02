<script setup lang="ts">
import { onBeforeUnmount, onMounted, onUpdated, ref, watch } from "vue";

const props = defineProps<{ streaming: boolean }>();
const viewport = ref<HTMLElement | null>(null);
const content = ref<HTMLElement | null>(null);
let pinned = true;
let observer: ResizeObserver | undefined;

function trackScroll() {
  const el = viewport.value;
  if (el) pinned = el.scrollHeight - el.clientHeight - el.scrollTop <= 2;
}

function followReply() {
  const el = viewport.value;
  if (el && (props.streaming || pinned)) el.scrollTop = el.scrollHeight;
}

// 发送时恢复跟随，结束时等操作栏渲染完毕再对齐底部。
watch(
  () => props.streaming,
  () => {
    pinned = true;
    followReply();
  },
  { flush: "post" },
);

// 用户在输出中途向上滚动时，即使下一段文字尚未换行也要跟随。
onUpdated(() => {
  if (props.streaming && !pinned) followReply();
});

onMounted(() => {
  if (!viewport.value || !content.value) return;
  observer = new ResizeObserver(followReply);
  observer.observe(viewport.value);
  observer.observe(content.value);
  followReply();
});
onBeforeUnmount(() => observer?.disconnect());
</script>

<template>
  <div class="mind-chat-viewport">
    <slot name="background" />
    <div ref="viewport" class="mind-chat-scroll" data-testid="mind-chat-scroll" @scroll.passive="trackScroll">
      <div ref="content" class="mind-chat-content">
        <slot />
      </div>
    </div>
  </div>
</template>
