<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, fluentEnter } from "@harbor/ui";
  import { Folder, FolderOpen, X } from "@lucide/svelte";
  import type { DesktopCatalogItemDto, DesktopConfigDto } from "../api";
  import DesktopWidgetCard from "./DesktopWidgetCard.svelte";
  import type { GridSettings } from "./gridSettings";
  import {
    groupEntriesIntoFolder,
    moveEntry,
    type DesktopEntry,
    type DesktopLayout,
    type GridCell,
    type WidgetPlacement,
  } from "./layout";

  interface Props {
    catalog: readonly DesktopCatalogItemDto[];
    layout: DesktopLayout;
    grid: GridSettings;
    columns: number;
    config: DesktopConfigDto;
    selectedIds: string[];
    renamingId: string | null;
    onselect: (ids: string[]) => void;
    onopenapp: (app: DesktopCatalogItemDto) => void;
    onlayoutchange: (next: DesktopLayout, recordUndo: boolean) => void;
    onrenamecommit: (entryId: string, newName: string) => void;
    onrenamecancel: () => void;
    oncontextmenu: (ev: MouseEvent, entry?: DesktopEntry) => void;
  }

  let {
    catalog,
    layout,
    grid,
    columns,
    config,
    selectedIds,
    renamingId,
    onselect,
    onopenapp,
    onlayoutchange,
    onrenamecommit,
    onrenamecancel,
    oncontextmenu,
  }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let gridEl = $state<HTMLElement | null>(null);
  let openFolderId = $state<string | null>(null);
  let renameDraft = $state("");

  // Rubber-band marquee selection
  let marquee = $state<{ x1: number; y1: number; x2: number; y2: number } | null>(null);

  // Dragging desktop shortcut/folder
  let draggingId = $state<string | null>(null);
  let dragOffset = $state<{ x: number; y: number }>({ x: 0, y: 0 });
  let dropTargetId = $state<string | null>(null);
  let dropCell = $state<GridCell | null>(null);

  const appMap = $derived(new Map(catalog.map((a) => [a.id, a])));
  const openFolder = $derived(
    openFolderId ? layout.entries.find((e) => e.id === openFolderId && e.kind === "folder") ?? null : null,
  );
  const openFolderApps = $derived(
    openFolder && openFolder.kind === "folder"
      ? openFolder.appIds.flatMap((id) => {
          const child = appMap.get(id);
          return child ? [child] : [];
        })
      : [],
  );
  const gridEntries = $derived(
    layout.entries.map((entry) => ({
      entry,
      isSelected: selectedIds.includes(entry.id),
      isDragging: draggingId === entry.id,
      isDropFolder: dropTargetId === entry.id,
      app: entry.kind === "app" ? appMap.get(entry.appId) ?? null : null,
      previewApps:
        entry.kind === "folder"
          ? entry.appIds.slice(0, 4).flatMap((fid) => {
              const fapp = appMap.get(fid);
              return fapp ? [fapp] : [];
            })
          : [],
    })),
  );

  const resolvedWidgets = $derived(
    (layout.widgets ?? []).flatMap((placement) => {
      const app = appMap.get(placement.appId);
      const definition = app?.widgets?.find((w) => w.id === placement.id);
      return app && definition ? [{ placement, app, definition }] : [];
    }),
  );

  $effect(() => {
    if (renamingId) {
      const entry = layout.entries.find((e) => e.id === renamingId);
      if (entry) {
        renameDraft =
          entry.kind === "folder"
            ? entry.name
            : (layout.names?.[entry.appId] ?? appMap.get(entry.appId)?.name ?? entry.appId);
      }
    }
  });

  function labelFor(entry: DesktopEntry): string {
    if (entry.kind === "folder") {
      return entry.name;
    }
    return layout.names?.[entry.appId] ?? appMap.get(entry.appId)?.name ?? entry.appId;
  }

  function handleCanvasPointerDown(ev: PointerEvent) {
    if (ev.button !== 0 || (ev.target as HTMLElement).closest(".d-entry, .widget-card, .folder-popover")) {
      return;
    }
    openFolderId = null;
    if (!ev.ctrlKey && !ev.metaKey && !ev.shiftKey) {
      onselect([]);
    }
    const startX = ev.clientX;
    const startY = ev.clientY;
    const rect = gridEl?.getBoundingClientRect();
    const ox = rect?.left ?? 0;
    const oy = rect?.top ?? 0;

    const onMove = (moveEv: PointerEvent) => {
      if (Math.abs(moveEv.clientX - startX) < 5 && Math.abs(moveEv.clientY - startY) < 5) {
        return;
      }
      marquee = {
        x1: Math.min(startX, moveEv.clientX) - ox,
        y1: Math.min(startY, moveEv.clientY) - oy,
        x2: Math.max(startX, moveEv.clientX) - ox,
        y2: Math.max(startY, moveEv.clientY) - oy,
      };
      const hits: string[] = [];
      for (const entry of layout.entries) {
        const ex1 = entry.cell.col * grid.cellWidth + 4;
        const ey1 = entry.cell.row * grid.cellHeight + 4;
        const ex2 = ex1 + grid.cellWidth - 8;
        const ey2 = ey1 + grid.cellHeight - 8;
        if (ex1 <= marquee.x2 && ex2 >= marquee.x1 && ey1 <= marquee.y2 && ey2 >= marquee.y1) {
          hits.push(entry.id);
        }
      }
      onselect(hits);
    };

    const onUp = () => {
      marquee = null;
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
  }

  function handleEntryPointerDown(ev: PointerEvent, entry: DesktopEntry) {
    if (ev.button !== 0 || renamingId === entry.id) {
      return;
    }
    ev.stopPropagation();
    openFolderId = null;

    if (ev.ctrlKey || ev.metaKey) {
      const next = selectedIds.includes(entry.id)
        ? selectedIds.filter((id) => id !== entry.id)
        : [...selectedIds, entry.id];
      onselect(next);
    } else if (!selectedIds.includes(entry.id)) {
      onselect([entry.id]);
    }

    const startX = ev.clientX;
    const startY = ev.clientY;
    const rect = gridEl?.getBoundingClientRect();
    let moved = false;

    const onMove = (moveEv: PointerEvent) => {
      const dx = moveEv.clientX - startX;
      const dy = moveEv.clientY - startY;
      if (!moved && Math.hypot(dx, dy) < 6) {
        return;
      }
      moved = true;
      draggingId = entry.id;
      dragOffset = { x: dx, y: dy };

      const col = Math.max(0, Math.min(columns - 1, Math.floor((moveEv.clientX - (rect?.left ?? 0)) / grid.cellWidth)));
      const row = Math.max(0, Math.min(64, Math.floor((moveEv.clientY - (rect?.top ?? 0)) / grid.cellHeight)));
      dropCell = { col, row };

      const occupant = layout.entries.find(
        (other) => other.id !== entry.id && other.cell.col === col && other.cell.row === row,
      );
      dropTargetId = occupant && entry.kind === "app" ? occupant.id : null;
    };

    const onUp = () => {
      if (moved && dropCell) {
        if (dropTargetId && entry.kind === "app") {
          onlayoutchange(
            groupEntriesIntoFolder(layout, entry.id, dropTargetId, en ? "New Folder" : "新建文件夹"),
            true,
          );
        } else if (dropCell.col !== entry.cell.col || dropCell.row !== entry.cell.row) {
          onlayoutchange(moveEntry(layout, entry.id, dropCell), true);
        }
      }
      draggingId = null;
      dragOffset = { x: 0, y: 0 };
      dropTargetId = null;
      dropCell = null;
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
  }

  function handleEntryDoubleClick(entry: DesktopEntry) {
    if (renamingId === entry.id) {
      return;
    }
    if (entry.kind === "folder") {
      openFolderId = openFolderId === entry.id ? null : entry.id;
      return;
    }
    const app = appMap.get(entry.appId);
    if (app) {
      onopenapp(app);
    }
  }

  function updateWidget(next: WidgetPlacement) {
    const others = (layout.widgets ?? []).filter(
      (w) => !(w.appId === next.appId && w.id === next.id),
    );
    onlayoutchange({ ...layout, widgets: [...others, next] }, true);
  }

  function removeWidget(appId: string, widgetId: string) {
    const remaining = (layout.widgets ?? []).filter(
      (w) => !(w.appId === appId && w.id === widgetId),
    );
    onlayoutchange({ ...layout, widgets: remaining }, true);
  }

  function removeFromFolder(folderId: string, appId: string) {
    const updated = layout.entries
      .map((entry) =>
        entry.id === folderId && entry.kind === "folder"
          ? { ...entry, appIds: entry.appIds.filter((id) => id !== appId) }
          : entry,
      )
      .filter((entry) => !(entry.kind === "folder" && entry.id === folderId && entry.appIds.length === 0));
    onlayoutchange({ ...layout, entries: updated }, true);
  }
</script>

<div
  bind:this={gridEl}
  class="desktop-grid"
  role="region"
  aria-label={en ? "Desktop icons and widgets" : "桌面图标与小组件"}
  onpointerdown={handleCanvasPointerDown}
  oncontextmenu={(ev) => {
    if ((ev.target as HTMLElement).closest(".d-entry, .widget-card, .folder-popover")) {
      return;
    }
    ev.preventDefault();
    oncontextmenu(ev, undefined);
  }}
>
  {#if dropCell && draggingId && !dropTargetId}
    <div
      class="drop-ghost"
      style={`left: ${dropCell.col * grid.cellWidth + 4}px; top: ${dropCell.row * grid.cellHeight + 4}px; width: ${grid.cellWidth - 8}px; height: ${grid.cellHeight - 8}px;`}
    ></div>
  {/if}

  {#each gridEntries as { entry, isSelected, isDragging, isDropFolder, app, previewApps } (entry.id)}
    <div
      class={["d-entry", { selected: isSelected, dragging: isDragging, "drop-target": isDropFolder }]}
      role="button"
      tabindex="0"
      data-entry-id={entry.id}
      style={`left: ${entry.cell.col * grid.cellWidth + 4 + (isDragging ? dragOffset.x : 0)}px; top: ${entry.cell.row * grid.cellHeight + 4 + (isDragging ? dragOffset.y : 0)}px; width: ${grid.cellWidth - 8}px; height: ${grid.cellHeight - 8}px;`}
      title={entry.kind === "folder" ? entry.name : app?.description ?? labelFor(entry)}
      onpointerdown={(e) => handleEntryPointerDown(e, entry)}
      ondblclick={() => handleEntryDoubleClick(entry)}
      onkeydown={(e) => {
        if (renamingId === entry.id) return;
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          handleEntryDoubleClick(entry);
        }
      }}
      oncontextmenu={(e) => {
        e.preventDefault();
        e.stopPropagation();
        if (!selectedIds.includes(entry.id)) {
          onselect([entry.id]);
        }
        oncontextmenu(e, entry);
      }}
    >
      <div
        class={["entry-icon", { folder: entry.kind === "folder" }]}
        style={`width: ${grid.iconSize}px; height: ${grid.iconSize}px; border-radius: ${Math.round(grid.iconSize * 0.22)}px;`}
      >
        {#if entry.kind === "folder"}
          {#if previewApps.length > 0}
            <div class="folder-mini-grid">
              {#each previewApps as fapp (fapp.id)}
                <AppIcon icon={fapp.icon} size={Math.max(11, Math.round(grid.iconSize * 0.3))} />
              {/each}
            </div>
          {:else}
            <Folder size={Math.round(grid.iconSize * 0.54)} />
          {/if}
        {:else if app}
          <AppIcon icon={app.icon} size={Math.round((grid.iconSize * 0.56) / 2) * 2} />
        {/if}
      </div>

      {#if renamingId === entry.id}
        <input
          class="rename-input"
          type="text"
          bind:value={renameDraft}
          onclick={(e) => e.stopPropagation()}
          ondblclick={(e) => e.stopPropagation()}
          onkeydown={(e) => {
            e.stopPropagation();
            if (e.key === "Enter") {
              onrenamecommit(entry.id, renameDraft.trim());
            } else if (e.key === "Escape") {
              onrenamecancel();
            }
          }}
          onblur={() => onrenamecommit(entry.id, renameDraft.trim())}
        />
      {:else}
        <span class="entry-label">{labelFor(entry)}</span>
      {/if}
    </div>
  {/each}

  {#each resolvedWidgets as { placement, app, definition } (`${placement.appId}:${placement.id}`)}
    <DesktopWidgetCard
      {placement}
      {app}
      {definition}
      {grid}
      {columns}
      {config}
      onupdate={updateWidget}
      onremove={() => removeWidget(placement.appId, placement.id)}
      onopenapp={(id) => {
        const target = appMap.get(id);
        if (target) onopenapp(target);
      }}
    />
  {/each}

  {#if openFolder && openFolder.kind === "folder"}
    <div
      class="folder-popover acrylic"
      style={`left: ${Math.min(window.innerWidth - 340, Math.max(12, openFolder.cell.col * grid.cellWidth))}px; top: ${Math.min(window.innerHeight - 280, Math.max(12, (openFolder.cell.row + 1) * grid.cellHeight))}px;`}
      {@attach fluentEnter({ y: 6, scale: 0.96, duration: 0.16 })}
    >
      <header class="fp-head">
        <FolderOpen size={15} />
        <strong>{openFolder.name}</strong>
        <button type="button" class="fp-close" onclick={() => (openFolderId = null)} aria-label="Close">
          <X size={14} />
        </button>
      </header>
      <div class="fp-grid">
        {#if openFolderApps.length === 0}
          <span class="fp-empty">{en ? "Empty folder" : "空文件夹"}</span>
        {:else}
          {#each openFolderApps as child (child.id)}
            <button
              type="button"
              class="fp-item"
              ondblclick={() => {
                onopenapp(child);
                openFolderId = null;
              }}
              onclick={() => {
                onopenapp(child);
                openFolderId = null;
              }}
              oncontextmenu={(e) => {
                e.preventDefault();
                removeFromFolder(openFolder.id, child.id);
              }}
              title={en ? "Click to open, right-click to remove" : "点击打开，右键移出文件夹"}
            >
              <div class="fp-icon"><AppIcon icon={child.icon} size={22} /></div>
              <span>{child.name}</span>
            </button>
          {/each}
        {/if}
      </div>
    </div>
  {/if}

  {#if marquee}
    <div
      class="marquee-box"
      style={`left: ${marquee.x1}px; top: ${marquee.y1}px; width: ${marquee.x2 - marquee.x1}px; height: ${marquee.y2 - marquee.y1}px;`}
    ></div>
  {/if}
</div>

<style>
  .desktop-grid {
    position: absolute;
    inset: 8px 8px 56px 8px;
    overflow: hidden;
  }

  .d-entry {
    position: absolute;
    z-index: 2;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 5px;
    padding: 6px 4px;
    border: 1px solid transparent;
    border-radius: 6px;
    cursor: default;
    user-select: none;
    transition: background-color 100ms ease, border-color 100ms ease;
  }

  .d-entry:hover {
    background: rgb(255 255 255 / 12%);
    border-color: rgb(255 255 255 / 18%);
  }

  .d-entry.selected {
    background: color-mix(in srgb, var(--accent) 28%, transparent);
    border-color: color-mix(in srgb, var(--accent) 68%, transparent);
  }

  .d-entry.dragging {
    z-index: 25;
    opacity: 0.85;
    pointer-events: none;
  }

  .d-entry.drop-target {
    background: color-mix(in srgb, var(--accent) 36%, transparent);
    border: 2px dashed var(--accent);
  }

  .drop-ghost {
    position: absolute;
    z-index: 1;
    border: 1px dashed rgb(255 255 255 / 45%);
    border-radius: 6px;
    background: rgb(255 255 255 / 8%);
    pointer-events: none;
  }

  .entry-icon {
    display: flex;
    align-items: center;
    justify-content: center;
    background: rgb(20 26 36 / 58%);
    border: 1px solid rgb(255 255 255 / 16%);
    box-shadow: 0 3px 10px rgb(0 0 0 / 28%);
    color: #fff;
    backdrop-filter: blur(8px);
  }

  .entry-icon.folder {
    background: rgb(255 255 255 / 16%);
  }

  .folder-mini-grid {
    display: grid;
    grid-template-columns: repeat(2, 1fr);
    grid-template-rows: repeat(2, 1fr);
    gap: 2px;
    place-items: center;
    width: 78%;
    height: 78%;
  }

  .entry-label {
    max-width: 100%;
    font-size: 12px;
    line-height: 15px;
    text-align: center;
    color: #fff;
    text-shadow: 0 1px 3px rgb(0 0 0 / 88%);
    display: -webkit-box;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    -webkit-box-orient: vertical;
    overflow: hidden;
    word-break: break-word;
  }

  .rename-input {
    min-height: 22px;
    padding: 1px 4px;
    font-size: 11px;
    text-align: center;
  }

  .marquee-box {
    position: absolute;
    z-index: 30;
    border: 1px solid var(--accent);
    background: color-mix(in srgb, var(--accent) 20%, transparent);
    pointer-events: none;
  }

  .folder-popover {
    position: fixed;
    z-index: 6000;
    width: 312px;
    border: 1px solid var(--border-strong);
    border-radius: 10px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .fp-head {
    display: flex;
    align-items: center;
    gap: 8px;
    height: 36px;
    padding: 0 10px 0 12px;
    border-bottom: 1px solid var(--border);
    color: var(--text-strong);
    font-size: 13px;
  }

  .fp-head strong {
    flex: 1;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .fp-close {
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

  .fp-close:hover {
    background: var(--control-hover);
  }

  .fp-grid {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 6px;
    padding: 10px;
    max-height: 240px;
    overflow-y: auto;
  }

  .fp-item {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 5px;
    padding: 8px 4px;
    border: 1px solid transparent;
    border-radius: 6px;
    background: transparent;
    color: var(--text);
    font-size: 11px;
    cursor: pointer;
  }

  .fp-item:hover {
    background: var(--control-hover);
    border-color: var(--border);
  }

  .fp-icon {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 38px;
    height: 38px;
    border-radius: 8px;
    background: var(--accent-soft);
    color: var(--accent);
  }

  .fp-empty {
    grid-column: 1 / -1;
    padding: 16px;
    text-align: center;
    color: var(--text-subtle);
    font-size: 12px;
  }
</style>
