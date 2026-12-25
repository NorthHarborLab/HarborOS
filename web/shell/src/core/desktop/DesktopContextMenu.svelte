<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { fluentEnter } from "@harbor/ui";
  import {
    FolderInput,
    FolderPlus,
    Grid2x2,
    Info,
    LayoutGrid,
    ExternalLink,
    Pencil,
    Redo2,
    Settings,
    Trash2,
    Undo2,
  } from "@lucide/svelte";

  interface Props {
    x: number;
    y: number;
    mode: "desktop" | "icon";
    selectedCount: number;
    canCollect: boolean;
    canUndo: boolean;
    canRedo: boolean;
    isFolder?: boolean;
    onclose: () => void;
    onopen: () => void;
    onrename: () => void;
    oncollect: () => void;
    onunpin: () => void;
    onproperties: () => void;
    onwidgets: () => void;
    oncreatefolder: () => void;
    ongridsettings: () => void;
    onsettings: () => void;
    onundo: () => void;
    onredo: () => void;
  }

  let {
    x,
    y,
    mode,
    selectedCount,
    canCollect,
    canUndo,
    canRedo,
    isFolder = false,
    onclose,
    onopen,
    onrename,
    oncollect,
    onunpin,
    onproperties,
    onwidgets,
    oncreatefolder,
    ongridsettings,
    onsettings,
    onundo,
    onredo,
  }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let menuEl = $state<HTMLElement | null>(null);
  let pos = $state<{ left: number; top: number }>({ left: 0, top: 0 });

  $effect(() => {
    const rawX = x;
    const rawY = y;
    const el = menuEl;
    if (!el) {
      pos = { left: rawX, top: rawY };
      return;
    }
    const rect = el.getBoundingClientRect();
    const w = rect.width || 210;
    const h = rect.height || 240;
    const left = rawX + w > window.innerWidth - 8 ? Math.max(8, window.innerWidth - w - 8) : Math.max(8, rawX);
    const top = rawY + h > window.innerHeight - 54 ? Math.max(8, window.innerHeight - h - 54) : Math.max(8, rawY);
    pos = { left, top };
  });

  function run(fn: () => void) {
    fn();
    onclose();
  }
</script>

<!-- svelte-ignore a11y_click_events_have_key_events -->
<div class="ctx-backdrop" role="presentation" onclick={onclose} oncontextmenu={(e) => { e.preventDefault(); onclose(); }}></div>

<div
  bind:this={menuEl}
  class="desktop-ctx acrylic"
  role="menu"
  aria-label={en ? "Context Menu" : "桌面菜单"}
  style={`left: ${pos.left}px; top: ${pos.top}px;`}
  {@attach fluentEnter({ y: 4, scale: 0.97, duration: 0.14 })}
>
  {#if mode === "icon"}
    <button type="button" role="menuitem" class="ctx-item" onclick={() => run(onopen)}>
      <ExternalLink size={15} />
      <span>{en ? (selectedCount > 1 ? `Open (${selectedCount})` : "Open") : (selectedCount > 1 ? `打开 (${selectedCount})` : "打开")}</span>
    </button>
    {#if selectedCount <= 1}
      <button type="button" role="menuitem" class="ctx-item" onclick={() => run(onrename)}>
        <Pencil size={15} />
        <span>{en ? "Rename" : "重命名"}</span>
      </button>
    {/if}
    {#if canCollect}
      <button type="button" role="menuitem" class="ctx-item" onclick={() => run(oncollect)}>
        <FolderInput size={15} />
        <span>{en ? "Collect into folder" : "收纳到文件夹"}</span>
      </button>
    {/if}
    <div class="ctx-sep"></div>
    <button type="button" role="menuitem" class="ctx-item danger" onclick={() => run(onunpin)}>
      <Trash2 size={15} />
      <span>
        {en
          ? (isFolder ? "Delete folder" : selectedCount > 1 ? `Remove (${selectedCount})` : "Remove from desktop")
          : (isFolder ? "删除文件夹" : selectedCount > 1 ? `从桌面移除 (${selectedCount})` : "从桌面移除")}
      </span>
    </button>
    {#if selectedCount <= 1}
      <div class="ctx-sep"></div>
      <button type="button" role="menuitem" class="ctx-item" onclick={() => run(onproperties)}>
        <Info size={15} />
        <span>{en ? "Properties" : "属性"}</span>
      </button>
    {/if}
  {:else}
    <button type="button" role="menuitem" class="ctx-item" onclick={() => run(onwidgets)}>
      <LayoutGrid size={15} />
      <span>{en ? "Add widgets" : "添加小组件"}</span>
    </button>
    <button type="button" role="menuitem" class="ctx-item" onclick={() => run(oncreatefolder)}>
      <FolderPlus size={15} />
      <span>{en ? "New folder" : "新建文件夹"}</span>
    </button>
    <div class="ctx-sep"></div>
    <button type="button" role="menuitem" class="ctx-item" onclick={() => run(ongridsettings)}>
      <Grid2x2 size={15} />
      <span>{en ? "Icon and grid size" : "图标和网格"}</span>
    </button>
    <button type="button" role="menuitem" class="ctx-item" onclick={() => run(onsettings)}>
      <Settings size={15} />
      <span>{en ? "Personalization & Settings" : "个性化与系统配置"}</span>
    </button>
    <div class="ctx-sep"></div>
    <button type="button" role="menuitem" class="ctx-item" disabled={!canUndo} onclick={() => run(onundo)}>
      <Undo2 size={15} />
      <span>{en ? "Undo" : "撤销"}</span>
      <kbd>Ctrl+Z</kbd>
    </button>
    <button type="button" role="menuitem" class="ctx-item" disabled={!canRedo} onclick={() => run(onredo)}>
      <Redo2 size={15} />
      <span>{en ? "Redo" : "重做"}</span>
      <kbd>Ctrl+Shift+Z</kbd>
    </button>
  {/if}
</div>

<style>
  .ctx-backdrop {
    position: fixed;
    inset: 0;
    z-index: 12000;
  }

  .desktop-ctx {
    position: fixed;
    z-index: 12010;
    min-width: 212px;
    padding: 5px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    display: flex;
    flex-direction: column;
    gap: 2px;
  }

  .ctx-item {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    height: 32px;
    padding: 0 10px;
    background: transparent;
    border: none;
    border-radius: 5px;
    color: var(--text);
    font-size: 13px;
    text-align: left;
    cursor: pointer;
    white-space: nowrap;
  }

  .ctx-item:hover:not(:disabled) {
    background: var(--control-hover);
  }

  .ctx-item:disabled {
    opacity: 0.42;
    cursor: not-allowed;
  }

  .ctx-item.danger {
    color: var(--danger);
  }

  .ctx-item kbd {
    margin-left: auto;
    font-family: var(--font-mono);
    font-size: 10px;
    color: var(--text-subtle);
  }

  .ctx-sep {
    height: 1px;
    margin: 3px 8px;
    background: var(--border);
  }
</style>
