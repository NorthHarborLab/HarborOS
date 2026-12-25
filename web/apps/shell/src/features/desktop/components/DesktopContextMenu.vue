<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import {
  FolderPlus,
  LayoutGrid,
  Settings,
  Settings2,
  FolderOpen,
  Pencil,
  Trash2,
  Info,
  Undo2,
  Redo2,
} from "lucide-vue-next";
import { TASKBAR_HEIGHT } from "@desktop/core";
const props = defineProps<{
  x: number;
  y: number;
  icon?: boolean;
  selectedCount?: number;
  canCollect?: boolean;
  canUndo?: boolean;
  canRedo?: boolean;
}>();
const emit = defineEmits<{
  close: [restoreFocus: boolean];
  createFolder: [];
  widgets: [];
  settings: [];
  gridSettings: [];
  undo: [];
  redo: [];
  action: [value: "open" | "rename" | "delete" | "properties" | "collect"];
}>();
const menu = ref<HTMLElement>();
const size = ref({ width: 210, height: 96 });
const position = computed(() => ({
  left: `${Math.max(8, Math.min(props.x, innerWidth - size.value.width - 8))}px`,
  top: `${Math.max(8, Math.min(props.y, innerHeight - TASKBAR_HEIGHT - size.value.height - 8))}px`,
}));
function outside(event: PointerEvent) {
  if (event.target instanceof Node && !menu.value?.contains(event.target)) emit("close", false);
}
function dismiss() {
  emit("close", false);
}
function keydown(event: KeyboardEvent) {
  if (event.key === "Escape" || event.key === "Tab") {
    event.preventDefault();
    emit("close", true);
    return;
  }
  const keys = ["ArrowDown", "ArrowUp", "Home", "End"];
  if (!keys.includes(event.key)) return;
  event.preventDefault();
  const items = Array.from(
    menu.value?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]:not(:disabled)') ?? [],
  );
  const current = items.findIndex((item) => item === document.activeElement);
  const index =
    event.key === "Home"
      ? 0
      : event.key === "End"
        ? items.length - 1
        : (current + (event.key === "ArrowDown" ? 1 : -1) + items.length) % items.length;
  items[index]?.focus();
}
onMounted(async () => {
  await nextTick();
  if (!menu.value) return;
  size.value = { width: menu.value.offsetWidth, height: menu.value.offsetHeight };
  menu.value
    .querySelector<HTMLButtonElement>('[role="menuitem"]:not(:disabled)')
    ?.focus({ preventScroll: true });
  window.addEventListener("pointerdown", outside, true);
  window.addEventListener("resize", dismiss);
  window.addEventListener("blur", dismiss);
  window.addEventListener("scroll", dismiss, true);
});
onBeforeUnmount(() => {
  // Leave animation may overlap the next menu; retiring items must stop receiving input immediately.
  if (menu.value) {
    menu.value.inert = true;
    menu.value.setAttribute("aria-hidden", "true");
    menu.value.style.pointerEvents = "none";
  }
  window.removeEventListener("pointerdown", outside, true);
  window.removeEventListener("resize", dismiss);
  window.removeEventListener("blur", dismiss);
  window.removeEventListener("scroll", dismiss, true);
});
</script>
<template>
  <div
    ref="menu"
    class="desktop-context-menu"
    role="menu"
    aria-label="桌面菜单"
    :style="position"
    @keydown="keydown"
    @contextmenu.prevent
  >
    <p v-if="(selectedCount ?? 0) > 1" class="menu-hint">已选择 {{ selectedCount }} 项</p>
    <template v-if="icon">
      <button type="button" role="menuitem" @click="emit('action', 'open')">
        <FolderOpen :size="18" />打开
      </button>
      <button
        v-if="(selectedCount ?? 0) <= 1"
        type="button"
        role="menuitem"
        @click="emit('action', 'rename')"
      >
        <Pencil :size="18" />重命名
      </button>
      <button v-if="canCollect" type="button" role="menuitem" @click="emit('action', 'collect')">
        <FolderPlus :size="18" />放入新文件夹
      </button>
      <button type="button" role="menuitem" @click="emit('action', 'delete')">
        <Trash2 :size="18" />删除
      </button>
      <button
        v-if="(selectedCount ?? 0) <= 1"
        type="button"
        role="menuitem"
        @click="emit('action', 'properties')"
      >
        <Info :size="18" />属性
      </button>
    </template>
    <template v-else>
      <button type="button" role="menuitem" @click="emit('widgets')">
        <LayoutGrid :size="16" />添加小组件
      </button>
      <button type="button" role="menuitem" @click="emit('createFolder')">
        <FolderPlus :size="18" />新建文件夹
      </button>
      <button type="button" role="menuitem" @click="emit('gridSettings')">
        <Settings2 :size="16" />图标和网格
      </button>
      <button type="button" role="menuitem" @click="emit('settings')">
        <Settings :size="18" />桌面设置
      </button>
    </template>
    <div class="menu-divider" />
    <button type="button" role="menuitem" :disabled="!canUndo" @click="emit('undo')">
      <Undo2 :size="18" />撤销<span>Ctrl+Z</span>
    </button>
    <button type="button" role="menuitem" :disabled="!canRedo" @click="emit('redo')">
      <Redo2 :size="18" />重做<span>Ctrl+Shift+Z</span>
    </button>
  </div>
</template>
<style scoped>
.menu-hint {
  margin: 8px 12px;
  font-size: 12px;
  color: var(--text-muted);
}
.menu-divider {
  border-top: 1px solid var(--border);
  margin: 4px;
}
button:disabled {
  opacity: 0.4;
  cursor: default;
}
button span {
  margin-left: auto;
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 10px;
}
.desktop-context-menu {
  position: fixed;
  z-index: 10030;
  width: 240px;
  padding: 5px;
  color: var(--text);
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
button {
  display: flex;
  align-items: center;
  gap: 12px;
  width: 100%;
  padding: 10px 12px;
  color: inherit;
  background: transparent;
  border: 0;
  border-radius: 6px;
  text-align: left;
  font: inherit;
  font-size: 13px;
  cursor: pointer;
}
button:hover,
button:focus-visible {
  color: var(--accent-text);
  background: var(--control-hover);
  outline: none;
}
</style>
