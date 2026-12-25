<script lang="ts">
  import { BUILTIN_LOCALES, formatDesktopClock, generateSafeId } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, WindowFrame, type SnapZone } from "@harbor/ui";
  import { Bell, Globe, LayoutGrid, Lock, Moon, Search, ShieldCheck, Sun } from "@lucide/svelte";
  import { kernelApi, type AuthMeDto, type DesktopCatalogItemDto, type DesktopConfigDto } from "./api";
  import { systemApi, type InboxMessageDto } from "./systemApi";
  import { desktopStorage } from "./storage.svelte";
  import CommandPalette from "./CommandPalette.svelte";
  import InboxDrawer from "./InboxDrawer.svelte";
  import LockScreen from "./LockScreen.svelte";
  import PackageSandboxFrame from "./PackageSandboxFrame.svelte";
  import StartMenu from "./StartMenu.svelte";
  import SudoModal from "./SudoModal.svelte";
  import CalculatorApp from "../builtins/CalculatorApp.svelte";
  import CalendarApp from "../builtins/CalendarApp.svelte";
  import HarborInfoApp from "../builtins/HarborInfoApp.svelte";
  import MemosApp from "../builtins/MemosApp.svelte";
  import PersonalSettingsApp from "../builtins/PersonalSettingsApp.svelte";
  import AiPlaygroundApp from "../system-apps/ai-playground/AiPlaygroundApp.svelte";
  import AiSettingsApp from "../system-apps/ai-settings/AiSettingsApp.svelte";
  import AppStoreApp from "../system-apps/app-store/AppStoreApp.svelte";
  import HarborAptApp from "../system-apps/harbor-apt/HarborAptApp.svelte";
  import HarborBackupApp from "../system-apps/harbor-backup/HarborBackupApp.svelte";
  import HarborDisksApp from "../system-apps/harbor-disks/HarborDisksApp.svelte";
  import HarborFileApp from "../system-apps/harbor-file/HarborFileApp.svelte";
  import HarborFwApp from "../system-apps/harbor-fw/HarborFwApp.svelte";
  import HarborGatewayApp from "../system-apps/harbor-gateway/HarborGatewayApp.svelte";
  import HarborNetApp from "../system-apps/harbor-net/HarborNetApp.svelte";
  import HarborResourcesApp from "../system-apps/harbor-resources/HarborResourcesApp.svelte";
  import HarborServicesApp from "../system-apps/harbor-services/HarborServicesApp.svelte";
  import HarborTerminalApp from "../system-apps/harbor-terminal/HarborTerminalApp.svelte";
  import NotificationChannelsApp from "../system-apps/notification-channels/NotificationChannelsApp.svelte";
  import SecretVaultApp from "../system-apps/secret-vault/SecretVaultApp.svelte";
  import SystemAuditApp from "../system-apps/system-audit/SystemAuditApp.svelte";
  import SystemLogsApp from "../system-apps/system-logs/SystemLogsApp.svelte";
  import TaskSchedulerApp from "../system-apps/task-scheduler/TaskSchedulerApp.svelte";
  import UserAdminApp from "../system-apps/user-admin/UserAdminApp.svelte";
  import { t } from "../i18n/messages";

  interface Props {
    me: AuthMeDto;
    config: DesktopConfigDto;
    onUserChanged: (updated: AuthMeDto) => void;
    onSignedOut: () => void;
  }

  interface OpenWindow {
    readonly instanceId: string;
    readonly appId: string;
    x: number;
    y: number;
    width: number;
    height: number;
    zIndex: number;
    minimized: boolean;
    snapZone: SnapZone;
  }

  let { me, config, onUserChanged, onSignedOut }: Props = $props();

  let catalog = $state<DesktopCatalogItemDto[]>([]);
  let windows = $state<OpenWindow[]>([]);
  let topZ = $state(100);
  let focusedId = $state<string | null>(null);
  let snapPreview = $state<SnapZone>("none");
  let startOpen = $state(false);
  let cmdOpen = $state(false);
  let sudoOpen = $state(false);
  let inboxOpen = $state(false);
  let inboxItems = $state<InboxMessageDto[]>([]);
  let unreadCount = $state(0);
  let locked = $state(false);
  let nowMs = $state(Date.now());

  const clock = $derived(formatDesktopClock(nowMs, harborEnv.locale, harborEnv.timeZoneId));
  const resolvedWindows = $derived(
    windows.flatMap((win) => {
      const meta = catalog.find((c) => c.id === win.appId);
      return meta ? [{ win, meta }] : [];
    }),
  );

  async function refreshCatalog() {
    const res = await kernelApi.getCatalog();
    catalog = res.items;
  }

  async function refreshInbox() {
    try {
      const res = await systemApi.listInbox();
      inboxItems = res.items;
      unreadCount = res.unreadCount;
    } catch {
      // Non-fatal during initial load
    }
  }

  // Re-fetch localized catalog names/descriptions whenever user switches language
  $effect(() => {
    void harborEnv.locale;
    void refreshCatalog();
  });

  $effect(() => {
    void refreshInbox();
    const inboxPoll = setInterval(() => {
      void refreshInbox();
    }, 20000);
    return () => {
      clearInterval(inboxPoll);
    };
  });

  $effect(() => {
    const timer = setInterval(() => {
      nowMs = Date.now();
    }, 1000);

    const onKeydown = (ev: KeyboardEvent) => {
      if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === "k") {
        ev.preventDefault();
        cmdOpen = !cmdOpen;
      }
    };
    window.addEventListener("keydown", onKeydown);

    return () => {
      clearInterval(timer);
      window.removeEventListener("keydown", onKeydown);
    };
  });

  function focusWindow(instanceId: string) {
    const win = windows.find((w) => w.instanceId === instanceId);
    if (!win) return;
    topZ += 1;
    win.zIndex = topZ;
    win.minimized = false;
    focusedId = instanceId;
  }

  function launchApp(item: DesktopCatalogItemDto) {
    const existing = windows.find((w) => w.appId === item.id);
    if (existing) {
      focusWindow(existing.instanceId);
      return;
    }

    const offset = (windows.length % 6) * 26;
    const vw = typeof window !== "undefined" ? window.innerWidth : 1280;
    const vh = typeof window !== "undefined" ? window.innerHeight - 48 : 750;
    const w = Math.min(item.defaultSize.width, vw - 40);
    const h = Math.min(item.defaultSize.height, vh - 32);
    const x = Math.max(16, Math.round((vw - w) / 2) + offset - 40);
    const y = Math.max(12, Math.round((vh - h) / 2) + offset - 30);

    topZ += 1;
    const instanceId = generateSafeId(8);
    windows = [
      ...windows,
      {
        instanceId,
        appId: item.id,
        x,
        y,
        width: w,
        height: h,
        zIndex: topZ,
        minimized: false,
        snapZone: "none",
      },
    ];
    focusedId = instanceId;
  }

  function closeWindow(instanceId: string) {
    windows = windows.filter((w) => w.instanceId !== instanceId);
    if (focusedId === instanceId) {
      const top = [...windows].filter((w) => !w.minimized).sort((a, b) => b.zIndex - a.zIndex)[0];
      focusedId = top?.instanceId ?? null;
    }
  }

  async function toggleQuickLocale() {
    const idx = BUILTIN_LOCALES.findIndex((l) => l.code === harborEnv.locale);
    const next = BUILTIN_LOCALES[(idx + 1) % BUILTIN_LOCALES.length] ?? BUILTIN_LOCALES[0]!;
    harborEnv.setLocale(next.code);
    try {
      const updated = await kernelApi.updatePreferences({
        displayName: me.displayName,
        preferredLocale: next.code,
        timeZoneId: harborEnv.timeZoneId,
      });
      onUserChanged(updated);
    } catch {
      // Keep client locale responsive even if network is transient
    }
  }

  async function handleLogout() {
    try {
      await kernelApi.logout();
    } finally {
      desktopStorage.clear();
      onSignedOut();
    }
  }

  const snapGhostStyle = $derived.by(() => {
    if (snapPreview === "maximized") return "inset: 6px 6px 54px 6px;";
    if (snapPreview === "left") return "top: 6px; left: 6px; width: calc(50% - 9px); height: calc(100vh - 60px);";
    if (snapPreview === "right") return "top: 6px; right: 6px; width: calc(50% - 9px); height: calc(100vh - 60px);";
    if (snapPreview === "top-left") return "top: 6px; left: 6px; width: calc(50% - 9px); height: calc((100vh - 60px) / 2);";
    if (snapPreview === "top-right") return "top: 6px; right: 6px; width: calc(50% - 9px); height: calc((100vh - 60px) / 2);";
    if (snapPreview === "bottom-left") return "bottom: 54px; left: 6px; width: calc(50% - 9px); height: calc((100vh - 60px) / 2);";
    if (snapPreview === "bottom-right") return "bottom: 54px; right: 6px; width: calc(50% - 9px); height: calc((100vh - 60px) / 2);";
    return "";
  });
</script>

<div class="desktop-root">
  <!-- Desktop Shortcut Grid -->
  <div class="desktop-icons">
    {#each catalog.slice(0, 14) as item (item.id)}
      <button
        type="button"
        class="desktop-shortcut"
        ondblclick={() => launchApp(item)}
        onclick={() => launchApp(item)}
        title={item.description}
      >
        <div class="shortcut-glyph">
          <AppIcon icon={item.icon} size={24} />
        </div>
        <span class="shortcut-label">{item.name}</span>
      </button>
    {/each}
  </div>

  <!-- 6-Zone Magnetic Snap Preview Ghost -->
  {#if snapPreview !== "none"}
    <div class="snap-ghost acrylic" style={snapGhostStyle}></div>
  {/if}

  <!-- Open Windows (Same-Origin T0 Svelte 5 Components + Cross-Origin :82 .hpkg Sandboxes) -->
  {#each resolvedWindows as { win, meta } (win.instanceId)}
    <WindowFrame
      title={meta.name}
      icon={meta.icon}
      x={win.x}
      y={win.y}
      width={win.width}
      height={win.height}
      minWidth={meta.minSize.width}
      minHeight={meta.minSize.height}
      zIndex={win.zIndex}
      focused={focusedId === win.instanceId && !win.minimized}
      minimized={win.minimized}
      snapZone={win.snapZone}
      onfocus={() => focusWindow(win.instanceId)}
      onclose={() => closeWindow(win.instanceId)}
      onminimize={() => {
        win.minimized = true;
        if (focusedId === win.instanceId) focusedId = null;
      }}
      onsnap={(zone) => {
        win.snapZone = zone;
      }}
      onmove={(nx, ny) => {
        win.x = nx;
        win.y = ny;
      }}
      onresize={(nw, nh) => {
        win.width = nw;
        win.height = nh;
      }}
      onsnappreview={(zone) => {
        snapPreview = zone;
      }}
    >
      {#if win.appId === "calculator"}
        <CalculatorApp />
      {:else if win.appId === "calendar"}
        <CalendarApp />
      {:else if win.appId === "memos"}
        <MemosApp />
      {:else if win.appId === "personal-settings"}
        <PersonalSettingsApp {me} onUserUpdated={onUserChanged} />
      {:else if win.appId === "harbor-info"}
        <HarborInfoApp {config} {me} />
      {:else if win.appId === "app-store"}
        <AppStoreApp
          onCatalogChanged={() => void refreshCatalog()}
          onLaunchApp={(targetId) => {
            const target = catalog.find((c) => c.id === targetId);
            if (target) launchApp(target);
          }}
        />
      {:else if win.appId === "user-admin"}
        <UserAdminApp {me} />
      {:else if win.appId === "secret-vault"}
        <SecretVaultApp />
      {:else if win.appId === "system-audit"}
        <SystemAuditApp />
      {:else if win.appId === "task-scheduler"}
        <TaskSchedulerApp />
      {:else if win.appId === "notification-channels"}
        <NotificationChannelsApp onNoticeSent={refreshInbox} />
      {:else if win.appId === "ai-settings"}
        <AiSettingsApp />
      {:else if win.appId === "ai-playground"}
        <AiPlaygroundApp />
      {:else if win.appId === "harbor-file"}
        <HarborFileApp />
      {:else if win.appId === "harbor-resources"}
        <HarborResourcesApp />
      {:else if win.appId === "harbor-services"}
        <HarborServicesApp />
      {:else if win.appId === "harbor-apt"}
        <HarborAptApp />
      {:else if win.appId === "system-logs"}
        <SystemLogsApp />
      {:else if win.appId === "harbor-net"}
        <HarborNetApp />
      {:else if win.appId === "harbor-terminal"}
        <HarborTerminalApp />
      {:else if win.appId === "harbor-fw"}
        <HarborFwApp />
      {:else if win.appId === "harbor-gateway"}
        <HarborGatewayApp />
      {:else if win.appId === "harbor-backup"}
        <HarborBackupApp />
      {:else if win.appId === "harbor-disks"}
        <HarborDisksApp />
      {:else if meta.kind === "package" && meta.entryUrl}
        <PackageSandboxFrame
          appId={win.appId}
          instanceId={win.instanceId}
          entryUrl={meta.entryUrl}
          {config}
        />
      {:else}
        <div class="system-placeholder">
          <AppIcon icon={meta.icon} size={36} />
          <h2>{meta.name}</h2>
          <p>{meta.description}</p>
          <span class="m2-badge">{t("desktop.comingSoon")}</span>
        </div>
      {/if}
    </WindowFrame>
  {/each}

  <StartMenu
    open={startOpen}
    {me}
    {catalog}
    onlaunch={launchApp}
    onlock={() => (locked = true)}
    onlogout={handleLogout}
    onclose={() => (startOpen = false)}
  />

  <CommandPalette
    open={cmdOpen}
    {catalog}
    onlaunch={launchApp}
    onclose={() => (cmdOpen = false)}
  />

  <SudoModal
    open={sudoOpen}
    {me}
    onclose={() => (sudoOpen = false)}
    onelevated={onUserChanged}
  />

  <InboxDrawer
    open={inboxOpen}
    items={inboxItems}
    onrefresh={refreshInbox}
    onclose={() => (inboxOpen = false)}
  />

  {#if locked}
    <LockScreen {me} {nowMs} onunlock={() => (locked = false)} />
  {/if}

  <!-- Win11 Fluent Taskbar -->
  <footer class="taskbar acrylic">
    <div class="taskbar-left">
      <button
        type="button"
        class={["task-btn start-trigger", { active: startOpen }]}
        onclick={() => (startOpen = !startOpen)}
      >
        <LayoutGrid size={18} />
        <span>{t("desktop.start")}</span>
      </button>

      <button
        type="button"
        class="task-btn"
        onclick={() => (cmdOpen = true)}
        title="Ctrl+K"
      >
        <Search size={16} />
      </button>

      <div class="running-strip">
        {#each resolvedWindows as { win, meta } (win.instanceId)}
          <button
            type="button"
            class={["running-pill", { focused: focusedId === win.instanceId && !win.minimized }]}
            onclick={() => {
              if (focusedId === win.instanceId && !win.minimized) {
                win.minimized = true;
                focusedId = null;
              } else {
                focusWindow(win.instanceId);
              }
            }}
          >
            <AppIcon icon={meta.icon} size={16} />
            <span>{meta.name}</span>
          </button>
        {/each}
      </div>
    </div>

    <div class="taskbar-tray">
      {#if me.allowSudo}
        <button
          type="button"
          class={["tray-chip", { "sudo-on": me.sudoActive }]}
          onclick={() => (sudoOpen = true)}
        >
          <ShieldCheck size={14} />
          <span>{me.sudoActive ? t("desktop.sudo.active") : t("desktop.sudo.elevate")}</span>
        </button>
      {/if}

      <button
        type="button"
        class="tray-chip"
        onclick={toggleQuickLocale}
        title="Switch Language"
      >
        <Globe size={14} />
        <span>{harborEnv.locale === "en-US" ? "EN" : "中文"}</span>
      </button>

      <button
        type="button"
        class="tray-icon-btn"
        onclick={() => harborEnv.setTheme(harborEnv.theme === "dark" ? "light" : "dark")}
        aria-label="Theme"
      >
        {#if harborEnv.theme === "dark"}
          <Sun size={15} />
        {:else}
          <Moon size={15} />
        {/if}
      </button>

      <button
        type="button"
        class="tray-icon-btn bell-btn"
        onclick={() => {
          inboxOpen = !inboxOpen;
          if (inboxOpen) void refreshInbox();
        }}
        aria-label={t("inbox.title")}
      >
        <Bell size={15} />
        {#if unreadCount > 0}
          <span class="unread-dot tabular-nums">{unreadCount > 99 ? "99+" : unreadCount}</span>
        {/if}
      </button>

      <button
        type="button"
        class="tray-icon-btn"
        onclick={() => (locked = true)}
        aria-label={t("desktop.lock")}
      >
        <Lock size={15} />
      </button>

      <div class="tray-clock tabular-nums">
        <span class="t-time">{clock.time}</span>
        <span class="t-date">{clock.date}</span>
      </div>
    </div>
  </footer>
</div>

<style>
  .desktop-root {
    position: relative;
    width: 100vw;
    height: 100vh;
    overflow: hidden;
    background:
      radial-gradient(circle at 14% 18%, var(--accent-soft), transparent 44%),
      radial-gradient(circle at 86% 74%, var(--accent-subtle), transparent 48%),
      var(--canvas);
  }

  .desktop-icons {
    display: grid;
    grid-auto-flow: column;
    grid-template-rows: repeat(auto-fill, 88px);
    grid-auto-columns: 92px;
    gap: 8px;
    height: calc(100vh - 56px);
    padding: 14px;
    align-content: start;
    justify-content: start;
  }

  .desktop-shortcut {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 6px;
    padding: 8px 4px;
    background: transparent;
    border: 1px solid transparent;
    border-radius: 6px;
    color: var(--text-strong);
    cursor: pointer;
    user-select: none;
  }

  .desktop-shortcut:hover {
    background: var(--control-hover);
    border-color: var(--border);
  }

  .shortcut-glyph {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 42px;
    height: 42px;
    border-radius: 10px;
    background: var(--surface-elevated);
    border: 1px solid var(--border);
    color: var(--accent);
    box-shadow: var(--shadow-soft);
  }

  .shortcut-label {
    font-size: 12px;
    line-height: 15px;
    text-align: center;
    max-width: 84px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .snap-ghost {
    position: fixed;
    z-index: 1200;
    border: 2px solid var(--accent);
    border-radius: 8px;
    pointer-events: none;
  }

  .system-placeholder {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 10px;
    height: 100%;
    padding: 24px;
    text-align: center;
    color: var(--text-muted);
  }

  .system-placeholder h2 {
    margin: 4px 0 0 0;
    font-size: 17px;
    color: var(--text-strong);
  }

  .system-placeholder p {
    margin: 0;
    max-width: 420px;
    font-size: 13px;
  }

  .m2-badge {
    margin-top: 6px;
    padding: 4px 10px;
    font-size: 12px;
    background: var(--accent-soft);
    color: var(--accent);
    border-radius: 4px;
  }

  .taskbar {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 1600;
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 48px;
    padding: 0 10px;
    border-top: 1px solid var(--border-strong);
  }

  .taskbar-left {
    display: flex;
    align-items: center;
    gap: 6px;
    min-width: 0;
    flex: 1;
  }

  .task-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    height: 36px;
    padding: 0 12px;
    font-size: 13px;
    font-weight: 600;
    color: var(--text-strong);
    background: transparent;
    border: 1px solid transparent;
    border-radius: 6px;
    cursor: pointer;
  }

  .task-btn:hover,
  .task-btn.active {
    background: var(--control-hover);
    border-color: var(--border);
  }

  .start-trigger {
    color: var(--accent);
  }

  .running-strip {
    display: flex;
    align-items: center;
    gap: 4px;
    overflow-x: auto;
    min-width: 0;
  }

  .running-pill {
    position: relative;
    display: inline-flex;
    align-items: center;
    gap: 7px;
    height: 36px;
    max-width: 170px;
    padding: 0 12px;
    font-size: 12px;
    font-weight: 500;
    color: var(--text);
    background: transparent;
    border: 1px solid transparent;
    border-radius: 6px;
    cursor: pointer;
    white-space: nowrap;
  }

  .running-pill:hover {
    background: var(--control-hover);
  }

  .running-pill.focused {
    background: var(--control-hover);
    border-color: var(--border);
    color: var(--text-strong);
  }

  .running-pill.focused::after {
    content: "";
    position: absolute;
    left: 12px;
    right: 12px;
    bottom: 2px;
    height: 3px;
    border-radius: 2px;
    background: var(--accent);
  }

  .running-pill > span {
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .taskbar-tray {
    display: flex;
    align-items: center;
    gap: 6px;
    flex: none;
  }

  .tray-chip {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    height: 30px;
    padding: 0 9px;
    font-size: 12px;
    font-weight: 500;
    background: var(--control);
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--text);
    cursor: pointer;
  }

  .tray-chip:hover {
    background: var(--control-hover);
  }

  .tray-chip.sudo-on {
    border-color: var(--success);
    color: var(--success);
    background: var(--success-soft);
  }

  .tray-icon-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 32px;
    height: 32px;
    background: transparent;
    border: none;
    border-radius: 4px;
    color: var(--text);
    cursor: pointer;
  }

  .tray-icon-btn:hover {
    background: var(--control-hover);
  }

  .bell-btn {
    position: relative;
  }

  .unread-dot {
    position: absolute;
    top: 2px;
    right: 1px;
    min-width: 15px;
    height: 15px;
    padding: 0 3px;
    font-size: 10px;
    line-height: 15px;
    font-weight: 600;
    text-align: center;
    border-radius: 8px;
    background: var(--accent);
    color: var(--on-accent);
  }

  .tray-clock {
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    padding: 0 6px;
    line-height: 1.15;
    user-select: none;
  }

  .t-time {
    font-size: 12px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .t-date {
    font-size: 11px;
    color: var(--text-muted);
  }
</style>
