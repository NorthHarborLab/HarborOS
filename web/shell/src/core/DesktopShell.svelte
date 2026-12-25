<script lang="ts">
  import {
    BUILTIN_LOCALES,
    formatDesktopClock,
    generateSafeId,
    type HarborLaunchIntent,
    type HarborWidgetDefinition,
  } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, FormModal, WindowFrame, type SnapZone } from "@harbor/ui";
  import { Bell, Globe, LayoutGrid, Lock, Moon, Search, ShieldCheck, Sun } from "@lucide/svelte";
  import { kernelApi, type AuthMeDto, type DesktopCatalogItemDto, type DesktopConfigDto } from "./api";
  import { systemApi, type InboxMessageDto } from "./systemApi";
  import { desktopStorage } from "./browserStorage/storageCoordinator.svelte";
  import {
    APPEARANCE_APP_ID,
    APPEARANCE_KEY,
    DEFAULT_APPEARANCE,
    resolveWallpaperCss,
    type DesktopAppearanceSettings,
  } from "./desktop/appearance";
  import ClockCalendarPanel from "./desktop/ClockCalendarPanel.svelte";
  import DesktopContextMenu from "./desktop/DesktopContextMenu.svelte";
  import DesktopGrid from "./desktop/DesktopGrid.svelte";
  import { DesktopEditHistory } from "./desktop/edits.svelte";
  import {
    computeGridColumns,
    currentScreenResolution,
    DEFAULT_GRID,
    layoutStorageKey,
    type GridSettings,
  } from "./desktop/gridSettings";
  import GridSettingsModal from "./desktop/GridSettingsModal.svelte";
  import {
    collectAppIdsIntoFolder,
    createEmptyFolder,
    emptyLayout,
    freeCell,
    purgeAppFromLayout,
    reconcileLayout,
    restoreLayout,
    type DesktopEntry,
    type DesktopLayout,
  } from "./desktop/layout";
  import NotificationToastHost, { type ToastItem } from "./desktop/NotificationToastHost.svelte";
  import WidgetPickerModal from "./desktop/WidgetPickerModal.svelte";
  import CommandPalette from "./CommandPalette.svelte";
  import LockScreen from "./LockScreen.svelte";
  import PackageSandboxFrame from "./PackageSandboxFrame.svelte";
  import StartMenu from "./StartMenu.svelte";
  import SudoModal from "./SudoModal.svelte";
  import CalculatorApp from "../builtins/CalculatorApp.svelte";
  import CalendarApp from "../builtins/CalendarApp.svelte";
  import HarborInfoApp from "../builtins/HarborInfoApp.svelte";
  import MemosApp from "../builtins/MemosApp.svelte";
  import MyProfileApp from "../builtins/MyProfileApp.svelte";
  import SystemSettingsApp from "../builtins/SystemSettingsApp.svelte";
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
    pinned: boolean;
    snapZone: SnapZone;
    intent?: HarborLaunchIntent;
    intentSeq: number;
  }

  let { me, config, onUserChanged, onSignedOut }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  let catalog = $state<DesktopCatalogItemDto[]>([]);
  let windows = $state<OpenWindow[]>([]);
  let topZ = $state(100);
  let focusedId = $state<string | null>(null);
  let snapPreview = $state<SnapZone>("none");
  let startOpen = $state(false);
  let cmdOpen = $state(false);
  let sudoOpen = $state(false);
  let clockOpen = $state(false);
  let inboxItems = $state<InboxMessageDto[]>([]);
  let unreadCount = $state(0);
  let lastUnreadSnapshot = -1;
  let locked = $state(false);
  let nowMs = $state(Date.now());
  let avatarVersion = $state(0);
  let avatarUrl = $state("");

  // Focus / DND timer
  let focusMinutes = $state(25);
  let focusUntilMs = $state(0);

  // Desktop Grid / Context Menu / Widgets / History
  let resolution = $state(currentScreenResolution());
  let appearance = $state<DesktopAppearanceSettings>({ ...DEFAULT_APPEARANCE });
  let layout = $state<DesktopLayout>(emptyLayout());
  let selectedEntryIds = $state<string[]>([]);
  let renamingEntryId = $state<string | null>(null);
  let ctxState = $state<{ x: number; y: number; entry?: DesktopEntry } | null>(null);
  let gridModalOpen = $state(false);
  let widgetPickerOpen = $state(false);
  let propsApp = $state.raw<DesktopCatalogItemDto | null>(null);
  let toasts = $state<ToastItem[]>([]);
  const history = new DesktopEditHistory();

  const activeGrid = $derived<GridSettings>(layout.grid ?? DEFAULT_GRID);
  const gridCols = $derived(
    computeGridColumns(typeof window !== "undefined" ? window.innerWidth : 1280, activeGrid),
  );
  const wallpaperCss = $derived(
    resolveWallpaperCss(appearance.wallpaperId, appearance.backgroundColor),
  );
  const clock = $derived(formatDesktopClock(nowMs, harborEnv.locale, harborEnv.timeZoneId));
  const resolvedWindows = $derived(
    windows.flatMap((win) => {
      const meta = catalog.find((c) => c.id === win.appId);
      return meta ? [{ win, meta }] : [];
    }),
  );

  function pushToast(title: string, body?: string, tone: ToastItem["tone"] = "info", onclick?: () => void) {
    if (focusUntilMs > Date.now() && tone === "info") {
      return;
    }
    const id = generateSafeId(6);
    toasts = [...toasts.slice(-3), { id, title, body, tone, onclick }];
    setTimeout(() => {
      toasts = toasts.filter((x) => x.id !== id);
    }, 5000);
  }

  function applyAppearanceLocally(next: DesktopAppearanceSettings) {
    appearance = next;
    harborEnv.applyRemoteAppearance({
      themePreference: next.themePreference,
      accentPresetId: next.accentPresetId,
      customAccentColor: next.customAccentColor,
      gpuProfile: next.gpuProfile,
      motionLevel: next.motionLevel,
      timeZoneId: me.timeZoneId,
    });
  }

  function loadPersistedDesktopState() {
    const savedApp = desktopStorage.readJson<Partial<DesktopAppearanceSettings> | null>(
      APPEARANCE_APP_ID,
      APPEARANCE_KEY,
      null,
    );
    if (savedApp) {
      applyAppearanceLocally({
        ...DEFAULT_APPEARANCE,
        ...savedApp,
        shortcutAppIds: Array.isArray(savedApp.shortcutAppIds)
          ? savedApp.shortcutAppIds
          : [...DEFAULT_APPEARANCE.shortcutAppIds],
      });
    } else {
      applyAppearanceLocally({ ...DEFAULT_APPEARANCE });
    }

    const rawLayout = desktopStorage.readJson<unknown>(
      APPEARANCE_APP_ID,
      layoutStorageKey(resolution),
      null,
    );
    const parsed = restoreLayout(rawLayout);
    if (catalog.length > 0) {
      const availableIds = new Set(catalog.map((c) => c.id));
      layout = reconcileLayout(parsed, appearance.shortcutAppIds, availableIds, gridCols);
    } else {
      layout = parsed;
    }
  }

  async function saveAppearance(next: DesktopAppearanceSettings) {
    applyAppearanceLocally(next);
    await desktopStorage.writeJson(APPEARANCE_APP_ID, APPEARANCE_KEY, next);
  }

  async function saveLayout(next: DesktopLayout, recordUndo = false) {
    if (recordUndo) {
      history.record({ layout, pins: [...appearance.shortcutAppIds] });
    }
    layout = next;
    await desktopStorage.writeJson(APPEARANCE_APP_ID, layoutStorageKey(resolution), next);
  }

  async function refreshAvatar() {
    try {
      const resp = await fetch(`/api/auth/avatar?v=${Date.now()}`, { credentials: "same-origin" });
      if (resp.ok) {
        const blob = await resp.blob();
        if (avatarUrl) URL.revokeObjectURL(avatarUrl);
        avatarUrl = URL.createObjectURL(blob);
      } else {
        if (avatarUrl) URL.revokeObjectURL(avatarUrl);
        avatarUrl = "";
      }
    } catch {
      avatarUrl = "";
    }
  }

  async function refreshCatalog() {
    const res = await kernelApi.getCatalog();
    catalog = res.items;
    const availableIds = new Set(catalog.map((c) => c.id));
    const current = restoreLayout(
      desktopStorage.readJson<unknown>(APPEARANCE_APP_ID, layoutStorageKey(resolution), layout),
    );
    layout = reconcileLayout(current, appearance.shortcutAppIds, availableIds, gridCols);
  }

  async function refreshInbox() {
    try {
      const res = await systemApi.listInbox();
      inboxItems = res.items;
      if (lastUnreadSnapshot >= 0 && res.unreadCount > lastUnreadSnapshot) {
        const newest = res.items[0];
        if (newest) {
          pushToast(newest.title, newest.body, newest.severity === "critical" ? "error" : newest.severity === "warning" ? "warning" : "info", () => {
            clockOpen = true;
          });
        }
      }
      lastUnreadSnapshot = res.unreadCount;
      unreadCount = res.unreadCount;
    } catch {
      // Non-fatal
    }
  }

  // Hydrate appearance/layout from Dual-Tier browser storage & react to cross-tab / server pulls
  $effect(() => {
    loadPersistedDesktopState();
    const unsub = desktopStorage.subscribe((appId, key) => {
      if (appId === "*" || (appId === APPEARANCE_APP_ID && (key === APPEARANCE_KEY || key.startsWith("desktop-layout:")))) {
        loadPersistedDesktopState();
      }
    });
    return unsub;
  });

  $effect(() => {
    void avatarVersion;
    void refreshAvatar();
  });

  $effect(() => {
    void harborEnv.locale;
    void refreshCatalog();
  });

  $effect(() => {
    void refreshInbox();
    const inboxPoll = setInterval(() => void refreshInbox(), 20000);
    return () => clearInterval(inboxPoll);
  });

  $effect(() => {
    const timer = setInterval(() => {
      nowMs = Date.now();
    }, 1000);

    const onResize = () => {
      const nextRes = currentScreenResolution();
      if (nextRes !== resolution) {
        resolution = nextRes;
        loadPersistedDesktopState();
      }
    };

    const onKeydown = (ev: KeyboardEvent) => {
      const target = ev.target as HTMLElement | null;
      const inInput = target && ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName);
      if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === "k") {
        ev.preventDefault();
        cmdOpen = !cmdOpen;
      } else if (!inInput && (ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === "z") {
        ev.preventDefault();
        if (ev.shiftKey) void redoDesktop();
        else void undoDesktop();
      } else if (!inInput && ev.key === "F2" && selectedEntryIds.length === 1) {
        renamingEntryId = selectedEntryIds[0]!;
      }
    };

    window.addEventListener("resize", onResize);
    window.addEventListener("keydown", onKeydown);
    return () => {
      clearInterval(timer);
      window.removeEventListener("resize", onResize);
      window.removeEventListener("keydown", onKeydown);
    };
  });

  async function undoDesktop() {
    const prev = history.undo({ layout, pins: [...appearance.shortcutAppIds] });
    if (!prev) return;
    await saveAppearance({ ...appearance, shortcutAppIds: prev.pins });
    await saveLayout(prev.layout, false);
  }

  async function redoDesktop() {
    const next = history.redo({ layout, pins: [...appearance.shortcutAppIds] });
    if (!next) return;
    await saveAppearance({ ...appearance, shortcutAppIds: next.pins });
    await saveLayout(next.layout, false);
  }

  function focusWindow(instanceId: string) {
    const win = windows.find((w) => w.instanceId === instanceId);
    if (!win) return;
    topZ += 1;
    win.zIndex = topZ;
    win.minimized = false;
    focusedId = instanceId;
  }

  function launchApp(item: DesktopCatalogItemDto, intent?: HarborLaunchIntent) {
    const existing = windows.find((w) => w.appId === item.id);
    if (existing) {
      if (intent) {
        existing.intent = intent;
        existing.intentSeq += 1;
      }
      focusWindow(existing.instanceId);
      return;
    }

    const offset = (windows.length % 6) * 26;
    const vw = typeof window !== "undefined" ? window.innerWidth : 1280;
    const vh = typeof window !== "undefined" ? window.innerHeight - 48 : 750;
    const w = Math.min(item.defaultSize.width, Math.max(360, vw - 40));
    const h = Math.min(item.defaultSize.height, Math.max(280, vh - 32));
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
        pinned: false,
        snapZone: "none",
        intent,
        intentSeq: intent ? 1 : 0,
      },
    ];
    focusedId = instanceId;
  }

  function launchAppById(appId: string, intent?: HarborLaunchIntent) {
    const found = catalog.find((c) => c.id === appId);
    if (found) {
      launchApp(found, intent);
    }
  }

  function closeWindow(instanceId: string) {
    windows = windows.filter((w) => w.instanceId !== instanceId);
    if (focusedId === instanceId) {
      const top = [...windows].filter((w) => !w.minimized).sort((a, b) => b.zIndex - a.zIndex)[0];
      focusedId = top?.instanceId ?? null;
    }
  }

  function togglePin(appId: string) {
    const has = appearance.shortcutAppIds.includes(appId);
    const nextPins = has
      ? appearance.shortcutAppIds.filter((id) => id !== appId)
      : [...appearance.shortcutAppIds, appId];
    history.record({ layout, pins: [...appearance.shortcutAppIds] });
    void saveAppearance({ ...appearance, shortcutAppIds: nextPins });
    const nextLayout = reconcileLayout(layout, nextPins, new Set(catalog.map((c) => c.id)), gridCols);
    void saveLayout(nextLayout, false);
  }

  function addWidgetToDesktop(app: DesktopCatalogItemDto, widget: HarborWidgetDefinition) {
    const cell = freeCell(layout.entries, layout.widgets ?? [], gridCols, false);
    const placement = {
      appId: app.id,
      id: widget.id,
      col: Math.min(Math.max(0, gridCols - widget.defaultSize.columns), cell.col),
      row: cell.row,
      columns: widget.defaultSize.columns,
      rows: widget.defaultSize.rows,
    };
    void saveLayout({ ...layout, widgets: [...(layout.widgets ?? []), placement] }, true);
    pushToast(en ? "Widget added" : "已添加小组件", widget.name, "success");
  }

  function handlePackageUninstalled(appId: string) {
    // Close any open window of the uninstalled app
    windows = windows.filter((w) => w.appId !== appId);
    // Unregister its desktop shortcuts & placed widgets immediately!
    const purged = purgeAppFromLayout(layout, appId);
    const nextPins = appearance.shortcutAppIds.filter((id) => id !== appId);
    void saveAppearance({ ...appearance, shortcutAppIds: nextPins });
    void saveLayout(purged, false);
    desktopStorage.purgeLocalApp(appId);
  }

  function handleUnpinSelection() {
    const ids = new Set(selectedEntryIds.length > 0 ? selectedEntryIds : ctxState?.entry ? [ctxState.entry.id] : []);
    if (ids.size === 0) return;
    history.record({ layout, pins: [...appearance.shortcutAppIds] });
    const removedAppIds = new Set<string>();
    const keptEntries = layout.entries.filter((e) => {
      if (ids.has(e.id)) {
        if (e.kind === "app") removedAppIds.add(e.appId);
        return false;
      }
      return true;
    });
    const nextPins = appearance.shortcutAppIds.filter((id) => !removedAppIds.has(id));
    selectedEntryIds = [];
    void saveAppearance({ ...appearance, shortcutAppIds: nextPins });
    void saveLayout({ ...layout, entries: keptEntries }, false);
  }

  function handleRenameCommit(entryId: string, newName: string) {
    renamingEntryId = null;
    if (!newName) return;
    const target = layout.entries.find((e) => e.id === entryId);
    if (!target) return;
    if (target.kind === "folder") {
      void saveLayout(
        {
          ...layout,
          entries: layout.entries.map((e) => (e.id === entryId && e.kind === "folder" ? { ...e, name: newName.slice(0, 40) } : e)),
        },
        true,
      );
    } else {
      void saveLayout(
        { ...layout, names: { ...(layout.names ?? {}), [target.appId]: newName.slice(0, 40) } },
        true,
      );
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
      // Non-fatal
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

  const canCollectSelected = $derived(
    selectedEntryIds.filter((id) => layout.entries.some((e) => e.id === id && e.kind === "app")).length >= 2,
  );
</script>

<div class="desktop-root" style={`background: ${wallpaperCss};`}>
  <!-- Desktop Icon Grid, Folders, Rubber-Band Select & Registered Widgets -->
  <DesktopGrid
    {catalog}
    {layout}
    grid={activeGrid}
    columns={gridCols}
    {config}
    selectedIds={selectedEntryIds}
    renamingId={renamingEntryId}
    onselect={(ids) => (selectedEntryIds = ids)}
    onopenapp={(app) => launchApp(app)}
    onlayoutchange={(next, rec) => void saveLayout(next, rec)}
    onrenamecommit={handleRenameCommit}
    onrenamecancel={() => (renamingEntryId = null)}
    oncontextmenu={(ev, entry) => {
      startOpen = false;
      clockOpen = false;
      ctxState = { x: ev.clientX, y: ev.clientY, entry };
    }}
  />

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
      pinned={win.pinned}
      snapZone={win.snapZone}
      onfocus={() => focusWindow(win.instanceId)}
      onclose={() => closeWindow(win.instanceId)}
      onminimize={() => {
        win.minimized = true;
        if (focusedId === win.instanceId) focusedId = null;
      }}
      ontogglepin={() => (win.pinned = !win.pinned)}
      onsnap={(zone) => (win.snapZone = zone)}
      onmove={(nx, ny) => {
        win.x = nx;
        win.y = ny;
      }}
      onresize={(nw, nh, nx, ny) => {
        win.width = nw;
        win.height = nh;
        if (nx !== undefined) win.x = nx;
        if (ny !== undefined) win.y = ny;
      }}
      onsnappreview={(zone) => (snapPreview = zone)}
    >
      {#if win.appId === "calculator"}
        <CalculatorApp />
      {:else if win.appId === "calendar"}
        <CalendarApp />
      {:else if win.appId === "memos"}
        <MemosApp />
      {:else if win.appId === "my-profile"}
        <MyProfileApp {me} onUserUpdated={onUserChanged} onAvatarChanged={() => (avatarVersion += 1)} />
      {:else if win.appId === "system-settings"}
        <SystemSettingsApp
          {me}
          {appearance}
          onAppearanceChange={(next) => void saveAppearance(next)}
          onUserUpdated={onUserChanged}
          onOpenGridSettings={() => (gridModalOpen = true)}
        />
      {:else if win.appId === "harbor-info"}
        <HarborInfoApp {config} {me} onOpenSettings={() => launchAppById("system-settings")} />
      {:else if win.appId === "app-store"}
        <AppStoreApp
          onCatalogChanged={() => void refreshCatalog()}
          onAppUninstalled={handlePackageUninstalled}
          onLaunchApp={(id) => launchAppById(id)}
          initialIntent={win.intent}
          intentSequence={win.intentSeq}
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
        <AiPlaygroundApp initialIntent={win.intent} intentSequence={win.intentSeq} />
      {:else if win.appId === "harbor-file"}
        <HarborFileApp
          {catalog}
          onLaunchIntent={(targetId, intent) => launchAppById(targetId, intent)}
        />
      {:else if win.appId === "harbor-resources"}
        <HarborResourcesApp />
      {:else if win.appId === "harbor-disks"}
        <HarborDisksApp />
      {:else if win.appId === "harbor-services"}
        <HarborServicesApp
          onOpenServiceLogs={(unitName) =>
            launchAppById("system-logs", { kind: "open-service-logs", unitName })}
        />
      {:else if win.appId === "harbor-apt"}
        <HarborAptApp initialIntent={win.intent} intentSequence={win.intentSeq} />
      {:else if win.appId === "system-logs"}
        <SystemLogsApp initialIntent={win.intent} intentSequence={win.intentSeq} />
      {:else if win.appId === "harbor-net"}
        <HarborNetApp
          onPrefillFirewallPort={(port, protocol) =>
            launchAppById("harbor-fw", { kind: "prefill-firewall-port", port, protocol })}
        />
      {:else if win.appId === "harbor-terminal"}
        <HarborTerminalApp initialIntent={win.intent} intentSequence={win.intentSeq} />
      {:else if win.appId === "harbor-fw"}
        <HarborFwApp initialIntent={win.intent} intentSequence={win.intentSeq} />
      {:else if win.appId === "harbor-gateway"}
        <HarborGatewayApp />
      {:else if win.appId === "harbor-backup"}
        <HarborBackupApp />
      {:else if meta.kind === "package" && meta.entryUrl}
        <PackageSandboxFrame
          appId={win.appId}
          instanceId={win.instanceId}
          entryUrl={meta.entryUrl}
          {config}
          initialIntent={win.intent}
          intentSequence={win.intentSeq}
        />
      {:else}
        <div class="system-placeholder">
          <AppIcon icon={meta.icon} size={36} />
          <h2>{meta.name}</h2>
          <p>{meta.description}</p>
        </div>
      {/if}
    </WindowFrame>
  {/each}

  {#if ctxState}
    <DesktopContextMenu
      x={ctxState.x}
      y={ctxState.y}
      mode={ctxState.entry ? "icon" : "desktop"}
      selectedCount={selectedEntryIds.length || 1}
      canCollect={canCollectSelected}
      canUndo={history.canUndo}
      canRedo={history.canRedo}
      isFolder={ctxState.entry?.kind === "folder"}
      onclose={() => (ctxState = null)}
      onopen={() => {
        if (ctxState?.entry?.kind === "app") launchAppById(ctxState.entry.appId);
        for (const id of selectedEntryIds) {
          const e = layout.entries.find((item) => item.id === id);
          if (e?.kind === "app") launchAppById(e.appId);
        }
      }}
      onrename={() => {
        if (ctxState?.entry) renamingEntryId = ctxState.entry.id;
      }}
      oncollect={() => {
        const appIds = layout.entries
          .filter((e) => selectedEntryIds.includes(e.id) && e.kind === "app")
          .map((e) => (e.kind === "app" ? e.appId : ""));
        void saveLayout(collectAppIdsIntoFolder(layout, appIds, gridCols, en ? "New Folder" : "新建文件夹"), true);
      }}
      onunpin={handleUnpinSelection}
      onproperties={() => {
        if (ctxState?.entry?.kind === "app") {
          propsApp = catalog.find((c) => c.id === (ctxState?.entry as { appId: string }).appId) ?? null;
        }
      }}
      onwidgets={() => (widgetPickerOpen = true)}
      oncreatefolder={() => void saveLayout(createEmptyFolder(layout, gridCols, en ? "New Folder" : "新建文件夹"), true)}
      ongridsettings={() => (gridModalOpen = true)}
      onsettings={() => launchAppById("system-settings")}
      onundo={() => void undoDesktop()}
      onredo={() => void redoDesktop()}
    />
  {/if}

  <StartMenu
    open={startOpen}
    {me}
    {catalog}
    pinnedAppIds={appearance.shortcutAppIds}
    {avatarUrl}
    onlaunch={launchApp}
    ontogglepin={togglePin}
    onlock={() => (locked = true)}
    onlogout={handleLogout}
    onclose={() => (startOpen = false)}
  />

  <ClockCalendarPanel
    open={clockOpen}
    {nowMs}
    {inboxItems}
    {focusMinutes}
    {focusUntilMs}
    onrefreshinbox={refreshInbox}
    onfocuschange={(m, u) => {
      focusMinutes = m;
      focusUntilMs = u;
    }}
    onclose={() => (clockOpen = false)}
    onopencalendar={() => {
      clockOpen = false;
      launchAppById("calendar");
    }}
  />

  <CommandPalette open={cmdOpen} {catalog} onlaunch={launchApp} onclose={() => (cmdOpen = false)} />
  <SudoModal open={sudoOpen} {me} onclose={() => (sudoOpen = false)} onelevated={onUserChanged} />
  <GridSettingsModal
    open={gridModalOpen}
    {resolution}
    background={wallpaperCss}
    value={activeGrid}
    onsave={(grid) => {
      gridModalOpen = false;
      void saveLayout({ ...layout, grid }, true);
    }}
    onclose={() => (gridModalOpen = false)}
  />
  <WidgetPickerModal
    open={widgetPickerOpen}
    {catalog}
    placedWidgets={layout.widgets ?? []}
    onadd={addWidgetToDesktop}
    onclose={() => (widgetPickerOpen = false)}
  />
  <FormModal
    open={propsApp !== null}
    title={en ? "Application Properties" : "应用属性"}
    maximizable={false}
    confirmLabel={en ? "Open" : "打开"}
    cancelLabel={en ? "Close" : "关闭"}
    onclose={() => (propsApp = null)}
    onconfirm={() => {
      if (propsApp) launchApp(propsApp);
      propsApp = null;
    }}
  >
    {#if propsApp}
      <dl class="props-dl">
        <dt>{en ? "Name" : "名称"}</dt><dd>{propsApp.name}</dd>
        <dt>ID</dt><dd class="mono">{propsApp.id}</dd>
        <dt>{en ? "Kind" : "类型"}</dt><dd>{propsApp.kind}</dd>
        <dt>{en ? "Widgets" : "注册小组件"}</dt><dd>{propsApp.widgets?.length ?? 0}</dd>
        <dt>{en ? "File Handlers" : "文件右键关联"}</dt><dd>{propsApp.fileHandlers?.length ?? 0}</dd>
        <dt>{en ? "Description" : "说明"}</dt><dd>{propsApp.description || "—"}</dd>
      </dl>
    {/if}
  </FormModal>

  <NotificationToastHost items={toasts} ondismiss={(id) => (toasts = toasts.filter((x) => x.id !== id))} />

  {#if locked}
    <LockScreen {me} {nowMs} onunlock={() => (locked = false)} />
  {/if}

  <!-- Win11 Fluent Taskbar -->
  <footer class="taskbar acrylic">
    <div class="taskbar-left">
      <button
        type="button"
        class={["task-btn start-trigger", { active: startOpen }]}
        onclick={() => {
          clockOpen = false;
          startOpen = !startOpen;
        }}
      >
        <LayoutGrid size={18} />
        <span>{t("desktop.start")}</span>
      </button>

      <button type="button" class="task-btn" onclick={() => (cmdOpen = true)} title="Ctrl+K">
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

      <button type="button" class="tray-chip" onclick={toggleQuickLocale} title="Switch Language">
        <Globe size={14} />
        <span>{harborEnv.locale === "en-US" ? "EN" : "中文"}</span>
      </button>

      <button
        type="button"
        class="tray-icon-btn"
        onclick={() => void saveAppearance({ ...appearance, themePreference: harborEnv.theme === "dark" ? "light" : "dark" })}
        aria-label="Theme"
      >
        {#if harborEnv.theme === "dark"}<Sun size={15} />{:else}<Moon size={15} />{/if}
      </button>

      <button
        type="button"
        class="tray-icon-btn"
        onclick={() => (locked = true)}
        aria-label={t("desktop.lock")}
      >
        <Lock size={15} />
      </button>

      <button
        type="button"
        class={["tray-clock-btn tabular-nums", { active: clockOpen }]}
        onclick={() => {
          startOpen = false;
          clockOpen = !clockOpen;
          if (clockOpen) void refreshInbox();
        }}
        aria-label={en ? "Notifications & Calendar" : "通知与日历"}
      >
        <div class="clock-text">
          <span class="t-time">{clock.time}</span>
          <span class="t-date">{clock.date}</span>
        </div>
        <div class="bell-wrap">
          <Bell size={14} />
          {#if unreadCount > 0}
            <span class="unread-dot">{unreadCount > 99 ? "99+" : unreadCount}</span>
          {/if}
        </div>
      </button>
    </div>
  </footer>
</div>

<style>
  .desktop-root {
    position: relative;
    width: 100vw;
    height: 100vh;
    overflow: hidden;
    background-size: cover;
    background-position: center;
  }

  .snap-ghost {
    position: fixed;
    z-index: 8000;
    border: 2px solid var(--accent);
    border-radius: 8px;
    background: color-mix(in srgb, var(--accent) 22%, transparent);
    pointer-events: none;
  }

  .system-placeholder {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    height: 100%;
    gap: 8px;
    color: var(--text-muted);
  }

  .props-dl { display: grid; grid-template-columns: 110px minmax(0, 1fr); gap: 8px 12px; margin: 0; font-size: 13px; }
  .props-dl dt { color: var(--text-muted); }
  .props-dl dd { margin: 0; overflow-wrap: anywhere; }
  .mono { font-family: var(--font-mono); }

  .taskbar {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 10000;
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 48px;
    padding: 0 10px;
    border-top: 1px solid var(--border-strong);
  }

  .taskbar-left { display: flex; align-items: center; gap: 6px; min-width: 0; flex: 1; }
  .task-btn {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    height: 36px;
    padding: 0 10px;
    border: none;
    border-radius: 6px;
    background: transparent;
    color: var(--text-strong);
    font-size: 13px;
    font-weight: 500;
    cursor: pointer;
    white-space: nowrap;
  }
  .task-btn:hover, .task-btn.active { background: var(--control-hover); }

  .running-strip { display: flex; align-items: center; gap: 4px; overflow-x: auto; min-width: 0; }
  .running-pill {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    height: 34px;
    max-width: 170px;
    padding: 0 10px;
    border: none;
    border-radius: 6px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    cursor: pointer;
    white-space: nowrap;
    position: relative;
  }
  .running-pill span { overflow: hidden; text-overflow: ellipsis; }
  .running-pill:hover { background: var(--control-hover); }
  .running-pill.focused { background: var(--control-active); color: var(--text-strong); }
  .running-pill.focused::after {
    content: "";
    position: absolute;
    left: 22%;
    right: 22%;
    bottom: 2px;
    height: 2px;
    border-radius: 2px;
    background: var(--accent);
  }

  .taskbar-tray { display: flex; align-items: center; gap: 5px; flex: none; }
  .tray-chip {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    height: 30px;
    padding: 0 9px;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text);
    font-size: 12px;
    cursor: pointer;
  }
  .tray-chip:hover { background: var(--control-hover); }
  .tray-chip.sudo-on { background: var(--warning-soft); color: var(--warning); font-weight: 600; }

  .tray-icon-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 30px;
    height: 30px;
    padding: 0;
    border: none;
    border-radius: 5px;
    background: transparent;
    color: var(--text);
    cursor: pointer;
  }
  .tray-icon-btn:hover { background: var(--control-hover); }

  .tray-clock-btn {
    display: flex;
    align-items: center;
    gap: 8px;
    height: 36px;
    padding: 0 10px;
    border: none;
    border-radius: 6px;
    background: transparent;
    color: var(--text-strong);
    cursor: pointer;
  }
  .tray-clock-btn:hover, .tray-clock-btn.active { background: var(--control-hover); }
  .clock-text { display: flex; flex-direction: column; align-items: flex-end; line-height: 1.15; }
  .t-time { font-size: 12px; font-weight: 600; }
  .t-date { font-size: 10px; color: var(--text-muted); }
  .bell-wrap { position: relative; display: flex; align-items: center; color: var(--text-muted); }
  .unread-dot {
    position: absolute;
    top: -6px;
    right: -7px;
    min-width: 14px;
    height: 14px;
    padding: 0 3px;
    border-radius: 8px;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 9px;
    font-weight: 700;
    display: flex;
    align-items: center;
    justify-content: center;
  }
</style>
