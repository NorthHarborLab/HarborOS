<script lang="ts">
  import { AppIcon, fluentEnter } from "@harbor/ui";
  import { Lock, LogOut, Search } from "@lucide/svelte";
  import type { AuthMeDto, DesktopCatalogItemDto } from "./api";
  import { t } from "../i18n/messages";

  interface Props {
    open: boolean;
    me: AuthMeDto;
    catalog: readonly DesktopCatalogItemDto[];
    onlaunch: (item: DesktopCatalogItemDto) => void;
    onlock: () => void;
    onlogout: () => void;
    onclose: () => void;
  }

  let { open, me, catalog, onlaunch, onlock, onlogout, onclose }: Props = $props();

  let query = $state("");
  let activeCategory = $state<string>("all");

  const categories = ["all", "utilities", "apps", "security", "ai", "storage", "host"] as const;

  const filtered = $derived.by(() => {
    const q = query.trim().toLowerCase();
    return catalog.filter((item) => {
      if (activeCategory !== "all" && item.category !== activeCategory) {
        return false;
      }
      if (!q) {
        return true;
      }
      return (
        item.name.toLowerCase().includes(q) ||
        item.id.toLowerCase().includes(q) ||
        item.description.toLowerCase().includes(q)
      );
    });
  });

  function categoryLabel(cat: string): string {
    if (cat === "all") {
      return "All";
    }
    return t(`cat.${cat}`);
  }
</script>

{#if open}
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="start-backdrop" role="presentation" onclick={onclose}></div>
  <aside class="start-panel acrylic" aria-label={t("desktop.start")} {@attach fluentEnter({ y: 14, duration: 0.18 })}>
    <div class="search-bar">
      <Search size={15} />
      <input
        type="text"
        placeholder={t("desktop.searchPlaceholder")}
        bind:value={query}
      />
    </div>

    <div class="cat-tabs">
      {#each categories as cat (cat)}
        <button
          type="button"
          class={["cat-pill", { active: activeCategory === cat }]}
          onclick={() => (activeCategory = cat)}
        >
          {categoryLabel(cat)}
        </button>
      {/each}
    </div>

    <div class="apps-grid">
      {#if filtered.length === 0}
        <div class="empty-msg">{t("desktop.noApps")}</div>
      {:else}
        {#each filtered as app (app.id)}
          <button
            type="button"
            class="app-tile"
            title={app.description}
            onclick={() => {
              onlaunch(app);
              onclose();
            }}
          >
            <div class="tile-icon">
              <AppIcon icon={app.icon} size={22} />
            </div>
            <span class="tile-name">{app.name}</span>
          </button>
        {/each}
      {/if}
    </div>

    <footer class="start-footer">
      <button
        type="button"
        class="user-chip"
        onclick={() => {
          const settings = catalog.find((c) => c.id === "personal-settings");
          if (settings) onlaunch(settings);
          onclose();
        }}
      >
        <span class="user-avatar">{me.displayName.slice(0, 1).toUpperCase()}</span>
        <span class="user-label">{me.displayName}</span>
      </button>

      <div class="power-actions">
        <button type="button" class="button" onclick={() => { onclose(); onlock(); }}>
          <Lock size={14} />
          <span>{t("desktop.lock")}</span>
        </button>
        <button type="button" class="button" onclick={() => { onclose(); onlogout(); }}>
          <LogOut size={14} />
          <span>{t("desktop.logout")}</span>
        </button>
      </div>
    </footer>
  </aside>
{/if}

<style>
  .start-backdrop {
    position: fixed;
    inset: 0 0 48px 0;
    z-index: 1400;
  }

  .start-panel {
    position: fixed;
    left: 12px;
    bottom: 58px;
    z-index: 1500;
    display: flex;
    flex-direction: column;
    width: min(580px, calc(100vw - 24px));
    height: min(540px, calc(100vh - 80px));
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .search-bar {
    display: flex;
    align-items: center;
    gap: 8px;
    margin: 16px 16px 10px 16px;
    padding: 0 10px;
    background: var(--control);
    border: 1px solid var(--border-strong);
    border-radius: 4px;
    color: var(--text-muted);
  }

  .search-bar input {
    border: none;
    background: transparent;
    box-shadow: none;
  }

  .cat-tabs {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    padding: 0 16px 10px 16px;
  }

  .cat-pill {
    height: 26px;
    padding: 0 10px;
    font-size: 12px;
    background: var(--control);
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--text-muted);
    cursor: pointer;
  }

  .cat-pill.active {
    background: var(--accent);
    border-color: var(--accent);
    color: var(--on-accent);
  }

  .apps-grid {
    flex: 1;
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(96px, 1fr));
    align-content: start;
    gap: 8px;
    padding: 8px 16px 16px 16px;
    overflow-y: auto;
  }

  .app-tile {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 6px;
    padding: 12px 6px;
    background: transparent;
    border: 1px solid transparent;
    border-radius: 6px;
    color: var(--text);
    cursor: pointer;
  }

  .app-tile:hover {
    background: var(--control-hover);
    border-color: var(--border);
  }

  .tile-icon {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 40px;
    height: 40px;
    border-radius: 8px;
    background: var(--accent-soft);
    color: var(--accent);
  }

  .tile-name {
    font-size: 12px;
    line-height: 16px;
    text-align: center;
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .empty-msg {
    grid-column: 1 / -1;
    padding: 36px 0;
    text-align: center;
    color: var(--text-subtle);
    font-size: 13px;
  }

  .start-footer {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 54px;
    padding: 0 16px;
    background: var(--surface-muted);
    border-top: 1px solid var(--border);
  }

  .user-chip {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 4px 8px;
    background: transparent;
    border: none;
    border-radius: 4px;
    cursor: pointer;
    color: var(--text-strong);
  }

  .user-chip:hover {
    background: var(--control-hover);
  }

  .user-avatar {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 28px;
    height: 28px;
    border-radius: 50%;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 12px;
    font-weight: 600;
  }

  .user-label {
    font-size: 13px;
    font-weight: 500;
  }

  .power-actions {
    display: flex;
    align-items: center;
    gap: 6px;
  }
</style>
