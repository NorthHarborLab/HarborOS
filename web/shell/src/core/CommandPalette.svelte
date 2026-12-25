<script lang="ts">
  import { AppIcon, fluentEnter } from "@harbor/ui";
  import { Search } from "@lucide/svelte";
  import type { DesktopCatalogItemDto } from "./api";
  import { t } from "../i18n/messages";

  interface Props {
    open: boolean;
    catalog: readonly DesktopCatalogItemDto[];
    onlaunch: (item: DesktopCatalogItemDto) => void;
    onclose: () => void;
  }

  let { open, catalog, onlaunch, onclose }: Props = $props();
  let query = $state("");

  const results = $derived.by(() => {
    const q = query.trim().toLowerCase();
    if (!q) return catalog.slice(0, 8);
    return catalog
      .filter(
        (c) =>
          c.name.toLowerCase().includes(q) ||
          c.id.toLowerCase().includes(q) ||
          c.description.toLowerCase().includes(q),
      )
      .slice(0, 10);
  });
</script>

{#if open}
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="cmd-backdrop" role="presentation" onclick={onclose}>
    <div
      class="cmd-box acrylic"
      role="dialog"
      tabindex="-1"
      onclick={(e) => e.stopPropagation()}
      onkeydown={(e) => {
        if (e.key === "Escape") onclose();
        if (e.key === "Enter" && results[0]) {
          onlaunch(results[0]);
          query = "";
          onclose();
        }
      }}
      {@attach fluentEnter({ y: -8, duration: 0.16 })}
    >
      <div class="cmd-input">
        <Search size={16} />
        <!-- svelte-ignore a11y_autofocus -->
        <input
          type="text"
          autofocus
          placeholder={t("desktop.searchPlaceholder")}
          bind:value={query}
        />
      </div>
      <div class="cmd-list">
        {#each results as item (item.id)}
          <button
            type="button"
            class="cmd-item"
            onclick={() => {
              onlaunch(item);
              query = "";
              onclose();
            }}
          >
            <AppIcon icon={item.icon} size={18} />
            <div class="cmd-meta">
              <span class="cmd-name">{item.name}</span>
              <span class="cmd-desc">{item.description}</span>
            </div>
          </button>
        {/each}
      </div>
    </div>
  </div>
{/if}

<style>
  .cmd-backdrop {
    position: fixed;
    inset: 0;
    z-index: 3000;
    display: flex;
    align-items: flex-start;
    justify-content: center;
    padding-top: 12vh;
    background: rgb(0 0 0 / 24%);
  }

  .cmd-box {
    width: min(520px, 92vw);
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .cmd-input {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 8px 14px;
    border-bottom: 1px solid var(--border);
    color: var(--text-muted);
  }

  .cmd-input input {
    border: none;
    background: transparent;
    box-shadow: none;
    font-size: 14px;
  }

  .cmd-list {
    max-height: 320px;
    overflow-y: auto;
    padding: 6px;
  }

  .cmd-item {
    display: flex;
    align-items: center;
    gap: 12px;
    width: 100%;
    padding: 8px 10px;
    text-align: left;
    background: transparent;
    border: none;
    border-radius: 6px;
    color: var(--text);
    cursor: pointer;
  }

  .cmd-item:hover {
    background: var(--control-hover);
  }

  .cmd-meta {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }

  .cmd-name {
    font-size: 13px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .cmd-desc {
    font-size: 12px;
    color: var(--text-muted);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
</style>
