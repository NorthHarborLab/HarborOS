<script lang="ts">
  import type { HarborWidgetDefinition } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, FormModal } from "@harbor/ui";
  import { Check, Package } from "@lucide/svelte";
  import type { DesktopCatalogItemDto } from "../api";
  import type { WidgetPlacement } from "./layout";

  interface Props {
    open: boolean;
    catalog: readonly DesktopCatalogItemDto[];
    placedWidgets: readonly WidgetPlacement[];
    onadd: (app: DesktopCatalogItemDto, widget: HarborWidgetDefinition) => void;
    onclose: () => void;
  }

  let { open, catalog, placedWidgets, onadd, onclose }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let selectedKey = $state("");

  interface Choice {
    readonly key: string;
    readonly app: DesktopCatalogItemDto;
    readonly widget: HarborWidgetDefinition;
    readonly added: boolean;
  }

  const choices = $derived.by<Choice[]>(() => {
    const out: Choice[] = [];
    for (const app of catalog) {
      const widgets = app.widgets ?? [];
      for (const widget of widgets) {
        const key = `${app.id}:${widget.id}`;
        const added = placedWidgets.some((w) => w.appId === app.id && w.id === widget.id);
        out.push({ key, app, widget, added });
      }
    }
    return out;
  });

  $effect(() => {
    if (open) {
      const firstAvail = choices.find((c) => !c.added);
      selectedKey = firstAvail?.key ?? "";
    }
  });

  const activeChoice = $derived(choices.find((c) => c.key === selectedKey && !c.added));
</script>

<FormModal
  {open}
  title={en ? "Add Desktop Widget" : "添加桌面小组件"}
  maximizable={false}
  confirmLabel={en ? "Add Widget" : "添加到桌面"}
  cancelLabel={en ? "Cancel" : "取消"}
  {onclose}
  onconfirm={() => {
    if (activeChoice) {
      onadd(activeChoice.app, activeChoice.widget);
      onclose();
    }
  }}
>
  {#if choices.length === 0}
    <p class="empty-msg">
      {en
        ? "No desktop widgets are registered by available apps or installed .hpkg packages."
        : "当前可用应用与已安装的 .hpkg 软件包尚未注册任何桌面小组件。"}
    </p>
  {:else}
    <div class="gallery">
      {#each choices as item (item.key)}
        <button
          type="button"
          class={["widget-choice", { selected: selectedKey === item.key && !item.added, added: item.added }]}
          disabled={item.added}
          onclick={() => (selectedKey = item.key)}
        >
          <div class="choice-top">
            <div class="choice-icon">
              <AppIcon icon={item.widget.icon || item.app.icon} size={20} />
            </div>
            <div class="choice-meta">
              <strong>{item.widget.name}</strong>
              <span>{item.app.name}</span>
            </div>
            {#if item.added}
              <span class="added-pill"><Check size={12} />{en ? "Added" : "已添加"}</span>
            {:else if item.app.kind === "package"}
              <span class="pkg-pill"><Package size={11} />.hpkg</span>
            {/if}
          </div>
          <div class="choice-footer tabular-nums">
            <span>{item.widget.defaultSize.columns} × {item.widget.defaultSize.rows}</span>
            {#if item.widget.minSize || item.widget.maxSize}
              <span>
                {item.widget.minSize ? `${item.widget.minSize.columns}×${item.widget.minSize.rows}` : ""}
                –
                {item.widget.maxSize ? `${item.widget.maxSize.columns}×${item.widget.maxSize.rows}` : ""}
              </span>
            {/if}
          </div>
        </button>
      {/each}
    </div>
  {/if}
</FormModal>

<style>
  .empty-msg {
    margin: 12px 0;
    color: var(--text-muted);
    font-size: 13px;
  }

  .gallery {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
    gap: 10px;
    min-width: min(500px, 80vw);
    max-height: 55vh;
    overflow-y: auto;
  }

  .widget-choice {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding: 12px;
    text-align: left;
    background: var(--surface-elevated);
    border: 1px solid var(--border);
    border-radius: 8px;
    cursor: pointer;
    transition: border-color 120ms ease, background-color 120ms ease;
  }

  .widget-choice:hover:not(:disabled) {
    background: var(--control-hover);
    border-color: var(--border-strong);
  }

  .widget-choice.selected {
    border-color: var(--accent);
    background: var(--accent-subtle);
    box-shadow: 0 0 0 1px var(--accent);
  }

  .widget-choice.added {
    opacity: 0.62;
    cursor: default;
  }

  .choice-top {
    display: flex;
    align-items: center;
    gap: 10px;
  }

  .choice-icon {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 36px;
    height: 36px;
    border-radius: 8px;
    background: var(--accent-soft);
    color: var(--accent);
    flex: none;
  }

  .choice-meta {
    display: grid;
    min-width: 0;
    flex: 1;
  }

  .choice-meta strong {
    font-size: 13px;
    color: var(--text-strong);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .choice-meta span {
    font-size: 11px;
    color: var(--text-muted);
  }

  .added-pill,
  .pkg-pill {
    display: inline-flex;
    align-items: center;
    gap: 3px;
    padding: 2px 6px;
    border-radius: 4px;
    font-size: 10px;
    font-weight: 600;
    background: var(--surface-subtle);
    color: var(--text-muted);
  }

  .added-pill {
    background: var(--success-soft);
    color: var(--success);
  }

  .choice-footer {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 11px;
    color: var(--text-subtle);
  }
</style>
