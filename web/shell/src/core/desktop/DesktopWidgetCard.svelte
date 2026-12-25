<script lang="ts">
  import type { HarborWidgetDefinition } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, fluentEnter } from "@harbor/ui";
  import { Ellipsis, Maximize2, RotateCcw, Trash2 } from "@lucide/svelte";
  import type { DesktopCatalogItemDto, DesktopConfigDto } from "../api";
  import type { GridSettings } from "./gridSettings";
  import type { WidgetPlacement } from "./layout";
  import PackageSandboxFrame from "../PackageSandboxFrame.svelte";
  import CalendarAgendaWidget from "./widgets/CalendarAgendaWidget.svelte";
  import QuickMemosWidget from "./widgets/QuickMemosWidget.svelte";
  import StorageOverviewWidget from "./widgets/StorageOverviewWidget.svelte";
  import SystemVitalsWidget from "./widgets/SystemVitalsWidget.svelte";

  interface Props {
    placement: WidgetPlacement;
    app: DesktopCatalogItemDto;
    definition: HarborWidgetDefinition;
    grid: GridSettings;
    columns: number;
    config: DesktopConfigDto;
    onupdate: (next: WidgetPlacement) => void;
    onremove: () => void;
    onopenapp: (appId: string) => void;
  }

  let { placement, app, definition, grid, columns, config, onupdate, onremove, onopenapp }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  let menuOpen = $state(false);
  let draft = $state<WidgetPlacement | null>(null);
  let interacting = $state(false);

  const active = $derived(draft ?? placement);
  const minSize = $derived(definition.minSize ?? { columns: 1, rows: 1 });
  const maxSize = $derived(definition.maxSize ?? { columns: 6, rows: 6 });
  const resizable = $derived(minSize.columns !== maxSize.columns || minSize.rows !== maxSize.rows);

  const style = $derived(
    `left: ${active.col * grid.cellWidth + 4}px; top: ${active.row * grid.cellHeight + 4}px; width: ${active.columns * grid.cellWidth - 8}px; height: ${active.rows * grid.cellHeight - 8}px;`,
  );

  const widgetEntryUrl = $derived.by(() => {
    if (!app.entryUrl) return null;
    try {
      const url = new URL(app.entryUrl);
      if (definition.entry) {
        const base = url.pathname.slice(0, url.pathname.lastIndexOf("/") + 1);
        url.pathname = base + definition.entry.replace(/^\/+/, "");
      }
      url.searchParams.set("widget", definition.id);
      url.searchParams.set("mode", "widget");
      return url.toString();
    } catch {
      return null;
    }
  });

  function beginPointer(ev: PointerEvent, resize: boolean) {
    if (ev.button !== 0 || (ev.target as HTMLElement).closest(".w-actions")) {
      return;
    }
    ev.stopPropagation();
    menuOpen = false;
    const startX = ev.clientX;
    const startY = ev.clientY;
    const base = placement;
    interacting = true;

    const onMove = (moveEv: PointerEvent) => {
      const dx = Math.round((moveEv.clientX - startX) / grid.cellWidth);
      const dy = Math.round((moveEv.clientY - startY) / grid.cellHeight);
      if (resize) {
        draft = {
          ...base,
          columns: Math.max(minSize.columns, Math.min(maxSize.columns, columns - base.col, base.columns + dx)),
          rows: Math.max(minSize.rows, Math.min(maxSize.rows, base.rows + dy)),
        };
      } else {
        draft = {
          ...base,
          col: Math.max(0, Math.min(columns - base.columns, base.col + dx)),
          row: Math.max(0, Math.min(64, base.row + dy)),
        };
      }
    };

    const onUp = () => {
      const finalDraft = draft;
      draft = null;
      interacting = false;
      if (finalDraft && (
        finalDraft.col !== base.col ||
        finalDraft.row !== base.row ||
        finalDraft.columns !== base.columns ||
        finalDraft.rows !== base.rows
      )) {
        onupdate(finalDraft);
      }
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
  }
</script>

<section
  class={["widget-card acrylic", { interacting, "content-only": definition.contentOnly }]}
  {style}
  aria-label={definition.name}
  oncontextmenu={(e) => {
    e.preventDefault();
    e.stopPropagation();
    menuOpen = !menuOpen;
  }}
  {@attach fluentEnter({ scale: 0.96, duration: 0.18 })}
>
  {#if !definition.contentOnly}
    <header class="w-head" role="toolbar" tabindex="-1" onpointerdown={(e) => beginPointer(e, false)}>
      <AppIcon icon={definition.icon || app.icon} size={14} />
      <strong>{definition.name}</strong>
      <div class="w-actions">
        <button
          type="button"
          class="w-btn"
          aria-label={en ? "Widget menu" : "小组件菜单"}
          onclick={() => (menuOpen = !menuOpen)}
        >
          <Ellipsis size={14} />
        </button>
      </div>
    </header>
  {/if}

  <div class="w-body">
    {#if app.id === "harbor-resources" && definition.id === "system-vitals"}
      <SystemVitalsWidget {onopenapp} />
    {:else if app.id === "calendar" && definition.id === "month-agenda"}
      <CalendarAgendaWidget {onopenapp} />
    {:else if app.id === "memos" && definition.id === "quick-notes"}
      <QuickMemosWidget {onopenapp} />
    {:else if app.id === "harbor-disks" && definition.id === "storage-overview"}
      <StorageOverviewWidget {onopenapp} />
    {:else if app.kind === "package" && widgetEntryUrl}
      <PackageSandboxFrame
        appId={app.id}
        instanceId={`widget:${app.id}:${definition.id}`}
        entryUrl={widgetEntryUrl}
        {config}
        widgetContext={{
          id: definition.id,
          mode: "widget",
          columns: active.columns,
          rows: active.rows,
        }}
      />
    {:else}
      <div class="w-fallback">
        <AppIcon icon={definition.icon || app.icon} size={22} />
        <span>{definition.name}</span>
      </div>
    {/if}

    {#if interacting}
      <div class="drag-shield"></div>
    {/if}
  </div>

  {#if menuOpen}
    <div class="w-menu acrylic" role="menu">
      <button type="button" role="menuitem" onclick={() => { menuOpen = false; onopenapp(app.id); }}>
        <Maximize2 size={13} />
        <span>{en ? "Open app" : "打开所属软件"}</span>
      </button>
      {#if resizable}
        <button
          type="button"
          role="menuitem"
          onclick={() => {
            menuOpen = false;
            onupdate({ ...placement, ...definition.defaultSize });
          }}
        >
          <RotateCcw size={13} />
          <span>{en ? "Reset size" : "恢复默认大小"}</span>
        </button>
      {/if}
      <button type="button" role="menuitem" class="danger" onclick={() => { menuOpen = false; onremove(); }}>
        <Trash2 size={13} />
        <span>{en ? "Remove widget" : "移除小组件"}</span>
      </button>
    </div>
  {/if}

  {#if draft}
    <span class="size-badge tabular-nums">{draft.columns} × {draft.rows}</span>
  {/if}

  {#if resizable}
    <div
      class="w-resize"
      role="presentation"
      onpointerdown={(e) => beginPointer(e, true)}
      title={en ? "Resize widget" : "调整小组件大小"}
    ></div>
  {/if}
</section>

<style>
  .widget-card {
    position: absolute;
    z-index: 4;
    display: grid;
    grid-template-rows: 32px minmax(0, 1fr);
    border: 1px solid var(--border-strong);
    border-radius: 12px;
    box-shadow: var(--shadow-soft);
    overflow: hidden;
  }

  .widget-card.content-only {
    grid-template-rows: minmax(0, 1fr);
    background: transparent;
    border-color: transparent;
    box-shadow: none;
  }

  .widget-card.interacting {
    z-index: 12;
    outline: 2px solid var(--accent);
    opacity: 0.92;
  }

  .w-head {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 0 6px 0 12px;
    border-bottom: 1px solid var(--border);
    cursor: grab;
    user-select: none;
    color: var(--text-strong);
    font-size: 12px;
  }

  .w-head strong {
    flex: 1;
    font-weight: 600;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .w-actions {
    display: flex;
  }

  .w-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 24px;
    height: 24px;
    padding: 0;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--text-muted);
    cursor: pointer;
  }

  .w-btn:hover {
    background: var(--control-hover);
    color: var(--text-strong);
  }

  .w-body {
    position: relative;
    min-height: 0;
    overflow: hidden;
  }

  .drag-shield {
    position: absolute;
    inset: 0;
    z-index: 10;
  }

  .w-fallback {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    height: 100%;
    gap: 6px;
    color: var(--text-muted);
    font-size: 12px;
  }

  .w-menu {
    position: absolute;
    top: 30px;
    right: 6px;
    z-index: 20;
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 146px;
    padding: 4px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
  }

  .w-menu button {
    display: flex;
    align-items: center;
    gap: 8px;
    width: 100%;
    height: 28px;
    padding: 0 8px;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    cursor: pointer;
    text-align: left;
    white-space: nowrap;
  }

  .w-menu button:hover {
    background: var(--control-hover);
  }

  .w-menu button.danger {
    color: var(--danger);
  }

  .size-badge {
    position: absolute;
    right: 8px;
    bottom: 8px;
    padding: 2px 6px;
    border-radius: 4px;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 10px;
    font-weight: 600;
    pointer-events: none;
  }

  .w-resize {
    position: absolute;
    right: 0;
    bottom: 0;
    width: 16px;
    height: 16px;
    cursor: nwse-resize;
  }
</style>
