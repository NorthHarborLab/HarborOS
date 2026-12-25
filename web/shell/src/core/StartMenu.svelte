<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, fluentEnter } from "@harbor/ui";
  import {
    ChevronDown,
    Ellipsis,
    Info,
    LayoutGrid,
    LockKeyhole,
    LogOut,
    Pin,
    PinOff,
    Search,
    Settings,
    UserRound,
    X,
  } from "@lucide/svelte";
  import type { AuthMeDto, DesktopCatalogItemDto } from "./api";
  import { t } from "../i18n/messages";

  interface Props {
    open: boolean;
    me: AuthMeDto;
    catalog: readonly DesktopCatalogItemDto[];
    pinnedAppIds: readonly string[];
    avatarUrl?: string;
    onlaunch: (item: DesktopCatalogItemDto) => void;
    ontogglepin: (appId: string) => void;
    onlock: () => void;
    onlogout: () => void;
    onclose: () => void;
  }

  let {
    open,
    me,
    catalog,
    pinnedAppIds,
    avatarUrl = "",
    onlaunch,
    ontogglepin,
    onlock,
    onlogout,
    onclose,
  }: Props = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let query = $state("");
  let activeCategory = $state<string>("all");
  let overflowOpen = $state(false);
  let searchEl = $state<HTMLInputElement | null>(null);

  const primaryCats = ["all", "utilities", "apps", "host", "storage"] as const;
  const overflowCats = ["security", "ai"] as const;

  const startApps = $derived(
    catalog.filter((c) => c.id !== "my-profile" && c.id !== "system-settings" && c.id !== "harbor-info"),
  );

  const filtered = $derived.by(() => {
    const q = query.trim().toLowerCase();
    return startApps.filter((item) => {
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

  const pinnedSet = $derived(new Set(pinnedAppIds));

  function catLabel(cat: string): string {
    if (cat === "all") return en ? "All" : "全部";
    return t(`cat.${cat}`);
  }

  function launchSystemId(id: string) {
    const found = catalog.find((c) => c.id === id);
    if (found) {
      onlaunch(found);
      onclose();
    }
  }

  $effect(() => {
    if (open) {
      query = "";
      overflowOpen = false;
      setTimeout(() => searchEl?.focus(), 30);
    }
  });
</script>

{#if open}
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="start-backdrop" role="presentation" onclick={onclose}></div>
  <div
    class="start-menu acrylic"
    role="dialog"
    tabindex="-1"
    aria-label={en ? "Start Menu" : "开始菜单"}
    onkeydown={(e) => {
      if (e.key === "Escape") onclose();
    }}
    {@attach fluentEnter({ y: 18, scale: 0.975, duration: 0.2 })}
  >
    <!-- Left Account & System Rail (HarborWorkbench StartMenu.vue parity) -->
    <aside class="start-account">
      <div class="account-profile">
        <div class="account-avatar">
          {#if avatarUrl}
            <img src={avatarUrl} alt={me.displayName} />
          {:else}
            <span>{me.displayName.slice(0, 1).toUpperCase()}</span>
          {/if}
        </div>
        <strong>{me.displayName}</strong>
        <span class="account-role">
          {me.isAdmin ? (en ? "Platform Admin" : "平台管理员") : (en ? "Workspace User" : "工作账号")}
        </span>
        <span class="account-meta">
          @{me.username}{#if me.linuxUid !== null} · UID {me.linuxUid}{/if}
        </span>
      </div>

      <div class="account-actions">
        <button type="button" class="rail-btn" onclick={() => launchSystemId("my-profile")}>
          <UserRound size={17} />
          <span>{en ? "My Profile" : "我的资料"}</span>
        </button>
        <button type="button" class="rail-btn" onclick={() => launchSystemId("system-settings")}>
          <Settings size={17} />
          <span>{en ? "System Settings" : "系统配置"}</span>
        </button>
        <button type="button" class="rail-btn" onclick={() => launchSystemId("harbor-info")}>
          <Info size={17} />
          <span>{en ? "About System" : "关于系统"}</span>
        </button>
        <div class="rail-sep"></div>
        <button type="button" class="rail-btn" onclick={() => { onclose(); onlock(); }}>
          <LockKeyhole size={17} />
          <span>{en ? "Lock Screen" : "锁屏"}</span>
        </button>
        <button type="button" class="rail-btn danger" onclick={() => { onclose(); onlogout(); }}>
          <LogOut size={17} />
          <span>{en ? "Sign Out" : "退出登录"}</span>
        </button>
      </div>
    </aside>

    <!-- Right Application Browser -->
    <div class="start-content">
      <header class="start-heading">
        <strong>{en ? "Applications" : "应用"}</strong>
        <span class="app-count tabular-nums">{filtered.length}</span>
        <button type="button" class="close-btn" onclick={onclose} aria-label={en ? "Close" : "关闭"}>
          <X size={16} />
        </button>
      </header>

      <label class="start-search">
        <Search size={16} />
        <input
          bind:this={searchEl}
          type="text"
          bind:value={query}
          placeholder={en ? "Search apps or categories…" : "搜索应用或分类…"}
        />
        {#if query}
          <button type="button" class="clear-btn" onclick={() => (query = "")} aria-label="Clear">
            <X size={13} />
          </button>
        {/if}
      </label>

      <nav class="cat-bar" aria-label={en ? "Categories" : "应用分类"}>
        {#each primaryCats as cat (cat)}
          <button
            type="button"
            class={["cat-pill", { active: activeCategory === cat }]}
            onclick={() => { activeCategory = cat; overflowOpen = false; }}
          >
            {#if cat === "all"}<LayoutGrid size={13} />{/if}
            <span>{catLabel(cat)}</span>
          </button>
        {/each}

        <div class="overflow-wrap">
          <button
            type="button"
            class={["cat-pill", { active: (overflowCats as readonly string[]).includes(activeCategory) }]}
            onclick={() => (overflowOpen = !overflowOpen)}
          >
            <Ellipsis size={13} />
            <span>
              {(overflowCats as readonly string[]).includes(activeCategory)
                ? catLabel(activeCategory)
                : (en ? "More" : "更多")}
            </span>
            <ChevronDown size={12} />
          </button>

          {#if overflowOpen}
            <div class="overflow-menu acrylic" role="menu">
              {#each overflowCats as cat (cat)}
                <button
                  type="button"
                  role="menuitem"
                  class={["overflow-item", { active: activeCategory === cat }]}
                  onclick={() => { activeCategory = cat; overflowOpen = false; }}
                >
                  {catLabel(cat)}
                </button>
              {/each}
            </div>
          {/if}
        </div>
      </nav>

      <div class="apps-list">
        {#if filtered.length === 0}
          <div class="empty-msg">
            {query
              ? (en ? "No matching apps found." : "没有匹配的应用或分类")
              : (en ? "No apps available." : "暂无可使用的应用")}
          </div>
        {:else}
          {#each filtered as app (app.id)}
            <div class="app-row">
              <button
                type="button"
                class="app-launch"
                onclick={() => {
                  onlaunch(app);
                  onclose();
                }}
              >
                <div class="app-icon-box">
                  <AppIcon icon={app.icon} size={20} />
                </div>
                <div class="app-info">
                  <strong>{app.name}</strong>
                  <span>{app.description || catLabel(app.category)}</span>
                </div>
              </button>
              <button
                type="button"
                class={["pin-btn", { pinned: pinnedSet.has(app.id) }]}
                title={pinnedSet.has(app.id) ? (en ? "Unpin from desktop" : "从桌面取消固定") : (en ? "Pin to desktop" : "固定到桌面")}
                aria-label={pinnedSet.has(app.id) ? (en ? "Unpin" : "取消固定") : (en ? "Pin" : "固定")}
                onclick={() => ontogglepin(app.id)}
              >
                {#if pinnedSet.has(app.id)}
                  <PinOff size={14} />
                {:else}
                  <Pin size={14} />
                {/if}
              </button>
            </div>
          {/each}
        {/if}
      </div>
    </div>
  </div>
{/if}

<style>
  .start-backdrop {
    position: fixed;
    inset: 0 0 48px 0;
    z-index: 9000;
  }

  .start-menu {
    position: fixed;
    left: 12px;
    bottom: 58px;
    z-index: 9010;
    display: grid;
    grid-template-columns: 204px minmax(0, 1fr);
    width: min(720px, calc(100vw - 24px));
    height: min(560px, calc(100vh - 80px));
    border: 1px solid var(--border-strong);
    border-radius: 12px;
    box-shadow: var(--shadow-elevated);
    overflow: hidden;
  }

  .start-account {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    padding: 20px 12px 14px 12px;
    background: color-mix(in srgb, var(--surface-muted) 88%, transparent);
    border-right: 1px solid var(--border);
  }

  .account-profile {
    display: flex;
    flex-direction: column;
    align-items: center;
    text-align: center;
    gap: 4px;
    padding: 4px 6px;
  }

  .account-avatar {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 60px;
    height: 60px;
    margin-bottom: 6px;
    border-radius: 50%;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 22px;
    font-weight: 600;
    overflow: hidden;
    box-shadow: var(--shadow-soft);
  }

  .account-avatar img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }

  .account-profile strong {
    font-size: 14px;
    color: var(--text-strong);
  }

  .account-role {
    padding: 1px 8px;
    border-radius: 10px;
    background: var(--accent-soft);
    color: var(--accent);
    font-size: 11px;
    font-weight: 500;
  }

  .account-meta {
    margin-top: 2px;
    font-size: 11px;
    color: var(--text-subtle);
    font-family: var(--font-mono);
  }

  .account-actions {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }

  .rail-btn {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    height: 36px;
    padding: 0 12px;
    border: none;
    border-radius: 6px;
    background: transparent;
    color: var(--text);
    font-size: 13px;
    text-align: left;
    cursor: pointer;
    transition: background-color 100ms ease;
  }

  .rail-btn:hover {
    background: var(--control-hover);
  }

  .rail-btn.danger {
    color: var(--danger);
  }

  .rail-sep {
    height: 1px;
    margin: 5px 8px;
    background: var(--border);
  }

  .start-content {
    display: flex;
    flex-direction: column;
    min-height: 0;
    padding: 14px 16px 12px 16px;
    gap: 10px;
  }

  .start-heading {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .start-heading strong {
    font-size: 15px;
    color: var(--text-strong);
  }

  .app-count {
    font-size: 11px;
    color: var(--text-subtle);
    padding: 1px 7px;
    border-radius: 10px;
    background: var(--surface-subtle);
  }

  .close-btn {
    margin-left: auto;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 28px;
    height: 28px;
    padding: 0;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text-muted);
    cursor: pointer;
  }

  .close-btn:hover {
    background: var(--control-hover);
    color: var(--text-strong);
  }

  .start-search {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 0 10px;
    background: var(--control);
    border: 1px solid var(--border-strong);
    border-radius: 6px;
    color: var(--text-muted);
  }

  .start-search input {
    border: none;
    background: transparent;
    box-shadow: none;
  }

  .clear-btn {
    display: inline-flex;
    padding: 2px;
    border: none;
    background: transparent;
    color: var(--text-subtle);
    cursor: pointer;
  }

  .cat-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
  }

  .cat-pill {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    height: 28px;
    padding: 0 10px;
    border: 1px solid var(--border);
    border-radius: 5px;
    background: var(--control);
    color: var(--text-muted);
    font-size: 12px;
    cursor: pointer;
  }

  .cat-pill:hover {
    background: var(--control-hover);
  }

  .cat-pill.active {
    background: var(--accent);
    border-color: var(--accent);
    color: var(--on-accent);
  }

  .overflow-wrap {
    position: relative;
  }

  .overflow-menu {
    position: absolute;
    top: calc(100% + 4px);
    left: 0;
    z-index: 20;
    min-width: 120px;
    padding: 4px;
    border: 1px solid var(--border-strong);
    border-radius: 6px;
    box-shadow: var(--shadow-elevated);
    display: flex;
    flex-direction: column;
    gap: 2px;
  }

  .overflow-item {
    height: 28px;
    padding: 0 10px;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    text-align: left;
    cursor: pointer;
  }

  .overflow-item:hover,
  .overflow-item.active {
    background: var(--control-hover);
    color: var(--accent);
  }

  .apps-list {
    flex: 1;
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(210px, 1fr));
    align-content: start;
    gap: 6px;
    overflow-y: auto;
    padding-right: 4px;
  }

  .app-row {
    display: flex;
    align-items: center;
    gap: 4px;
    padding: 4px;
    border-radius: 7px;
    transition: background-color 100ms ease;
  }

  .app-row:hover {
    background: var(--control-hover);
  }

  .app-launch {
    flex: 1;
    min-width: 0;
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 6px;
    border: none;
    background: transparent;
    text-align: left;
    cursor: pointer;
  }

  .app-icon-box {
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

  .app-info {
    display: grid;
    min-width: 0;
  }

  .app-info strong {
    font-size: 13px;
    color: var(--text-strong);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .app-info span {
    font-size: 11px;
    color: var(--text-muted);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .pin-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 28px;
    height: 28px;
    padding: 0;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text-subtle);
    cursor: pointer;
    flex: none;
    opacity: 0.7;
  }

  .pin-btn:hover {
    background: var(--surface-subtle);
    color: var(--text-strong);
    opacity: 1;
  }

  .pin-btn.pinned {
    color: var(--accent);
    opacity: 1;
  }

  .empty-msg {
    grid-column: 1 / -1;
    padding: 40px 0;
    text-align: center;
    color: var(--text-subtle);
    font-size: 13px;
  }

  @media (max-width: 640px) {
    .start-menu {
      grid-template-columns: 1fr;
    }
    .start-account {
      border-right: none;
      border-bottom: 1px solid var(--border);
    }
  }
</style>
