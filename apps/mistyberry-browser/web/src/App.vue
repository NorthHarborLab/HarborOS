<script setup lang="ts">
import {
  AppIcon,
  AppSinglePageLayout,
  EmptyState,
  EnumTag,
  FormModal,
  SearchBox,
  SquareSwitch,
  WindowControls,
  copyTextToClipboard,
  createFallbackUuid,
  useAppFeedback,
  useAppLoading,
  useDesktopFormatters,
  useMistyBerryDesktop,
  useWindowIntent,
  type AppNavItem,
  type DesktopWindowToolbarItem,
  type DesktopWindowDrag,
} from "@mistyberry/desktop-sdk";
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from "vue";
import { createBrowserApi } from "./api";
import { buildViewportStreamMessage } from "./viewportProtocol";
import { useBrowserWindow } from "./useBrowserWindow";
import BrowserManager from "./components/BrowserManager.vue";
import { useConnect } from "./connect";
import BrowserLauncher from "./components/BrowserLauncher.vue";
import DesktopSettings from "./components/DesktopSettings.vue";
import SessionDiagnostics from "./components/SessionDiagnostics.vue";
import BrowserMenuBar from "./components/BrowserMenuBar.vue";
import ScoutPod from "./components/ScoutPod.vue";
import BrowserFilePicker from "./components/BrowserFilePicker.vue";
import BrowserViewportCanvas from "./components/BrowserViewportCanvas.vue";
import { createBrowserEnumDictionaries, t } from "./i18n";
import {
  classifyUrlSecurity,
  normalizeNavigableUrl,
  parseBrowserIntentEnvelope,
  parseBrowserLaunchIntent,
  resolveCoBrowseMode,
  validateUpstreamProxyUrl,
} from "./security";
import { desktopZones } from "./types";
import type {
  BrowserBookmark,
  BrowserEngine,
  DesktopOptions,
  DesktopProbe,
  BrowserDownload,
  BrowserDownloadsSnapshot,
  BrowserLaunchIntent,
  BrowserMode,
  LaunchSessionInput,
  BrowserProfile,
  BrowserProfileKind,
  BrowserSectionId,
  BrowserSession,
  BrowserTab,
} from "./types";
const { client, isWidget, isReady, params, context } = useMistyBerryDesktop();
const feedback = useAppFeedback(client);

// 首次状态请求与后续刷新共用 withLoading, 避免留下无人释放的初始计数。
const appLoading = useAppLoading({ delayMs: 100 });
const formatters = useDesktopFormatters();
const enumDictionaries = createBrowserEnumDictionaries();
const api = createBrowserApi(client.appBackend);
const { pairName, pairToken, pairState, pair, unpair } = useConnect(client.appBackend, () =>
  feedback.tip.error(t("pairFailed")),
);

const shareOnly = computed(() => params?.value?.intent === "mobile-share");
const activeSection = ref<BrowserSectionId>("sessions");
const managerSection = ref<BrowserSectionId>("sessions");
const viewing = ref(false);

const managing = computed(() => activeSection.value !== "live");

watch(
  activeSection,
  (section) => {
    if (section === "live") viewing.value = true;
    else managerSection.value = section;
  },
  { flush: "sync" },
);
const {
  custom,
  launcher,
  controls,
  desktopWindow,
  moveFromChrome,
  grip,
  move,
  connect,
  expand,
  collapse,
} = useBrowserWindow(
  client.window,
  activeSection,
  (error) => void feedback.notifyError(error, t("windowFailed")),
);
const starting = ref(true);
const connectingFrame = ref(false);
const opening = ref(false);
const profiles = ref<BrowserProfile[]>([]);
const sessions = ref<BrowserSession[]>([]);
const bookmarks = ref<BrowserBookmark[]>([]);
const runtimeAvailable = ref(true);
const engine = ref<BrowserEngine>("native");
function suggestedDesktop(): DesktopOptions {
  const zone = formatters.resolvedTimeZone.value;
  return {
    locale: formatters.locale.value === "en-US" ? "en-US" : "zh-CN",
    timeZone: desktopZones.includes(zone) ? zone : "UTC",
    cpuMilli: 4000,
    memoryMiB: 4096,
    shmMiB: 1024,
    webStore: false,
  };
}
const desktop = ref<DesktopOptions>(suggestedDesktop());
const probe = ref<DesktopProbe>();
const checking = ref(false);
const savingEngine = ref(false);
const buildingImage = ref(false);
const desktopImage = ref<{ image: string; ready: boolean }>();

async function checkImage() {
  probe.value = undefined;
  const result = await api.imageState();
  desktopImage.value = result;
  return result;
}

async function probeImage() {
  if (savingEngine.value) return;
  savingEngine.value = true;
  probe.value = undefined;
  try {
    if (!(await client.sudo.requestElevation(t("probeElevation"))).elevated) return;
    checking.value = true;
    probe.value = await api.probeImage();
  } catch (error) {
    await feedback.notifyError(error, t("probeFailed"));
  } finally {
    checking.value = false;
    savingEngine.value = false;
  }
}

async function inspectImage() {
  if (savingEngine.value) return;
  savingEngine.value = true;
  try {
    await checkImage();
  } catch (error) {
    desktopImage.value = undefined;
    await feedback.notifyError(error, t("engineFailed"));
  } finally {
    savingEngine.value = false;
  }
}
const showPerformance = ref(false);
const viewport = ref<InstanceType<typeof BrowserViewportCanvas>>();
const soundOn = ref(false);

const isPersonal = computed(() => activeSession.value?.mode === "personal" && !scoutActive.value);

const isDesktop = computed(() => activeSession.value?.engine === "selkies");

async function selectEngine(event: Event): Promise<void> {
  const select = event.target as HTMLSelectElement;
  await saveEngine(select.value === "selkies" ? "selkies" : "native");
  select.value = engine.value;
}

async function saveEngine(
  value: BrowserEngine,
  retrying = false,
  options = desktop.value,
): Promise<boolean> {
  if (savingEngine.value) return false;
  savingEngine.value = true;
  try {
    if (value === "selkies") {
      const local = await checkImage();
      if (!local.ready) {
        const result = await feedback.message.confirm({
          type: "question",
          title: t("buildImageTitle"),
          content: t("buildImageHint", { image: local.image }),
          buttons: [
            { id: "cancel", label: t("cancelBtn"), variant: "secondary" },
            { id: "build", label: t("buildImage"), variant: "primary" },
          ],
        });
        if (result.buttonId !== "build") return false;
      }
      const status = await client.sudo.requestElevation(
        t(local.ready ? "engineElevation" : "buildElevation"),
      );
      if (!status.elevated) return false;
      if (!local.ready) {
        buildingImage.value = true;
        await api.buildImage({ ...options });
        desktopImage.value = { ...local, ready: true };
      } else {
        await api.setEngine(value, { ...options });
      }
      desktop.value = { ...options };
    } else {
      await api.setEngine(value);
    }
    engine.value = value;
    if (!retrying) await feedback.tip.success(t("engineSaved"));
    return true;
  } catch (error) {
    await feedback.notifyError(error, t("engineFailed"));
    return false;
  } finally {
    buildingImage.value = false;
    savingEngine.value = false;
  }
}
const browserBinary = ref<string | null>(null);
const xvfbAvailable = ref(true);
const workspace = ref<HTMLElement>();
const tabStrip = ref<HTMLElement>();
const activeSessionId = ref("");

const personalProfiles = computed(() =>
  profiles.value.filter((profile) => profile.kind === "authenticated"),
);
const omniboxInput = ref("");
const downloadsSessionId = ref("");
const downloadsSnapshot = ref<BrowserDownloadsSnapshot>({
  items: [],
  usedBytes: 0,
  limitBytes: 256 * 1024 * 1024,
});
const bookmarkQuery = ref("");

// Modal states
const createProfileModalOpen = ref(false);
const createProfileBusy = ref(false);
let initialProfileKind: BrowserProfileKind = "anonymous";
const profileDraft = reactive<{
  name: string;
  kind: BrowserProfileKind;
  useProxy: boolean;
  upstreamProxyUrl: string;
  autoLaunch: boolean;
}>({
  name: "",
  kind: "anonymous",
  useProxy: false,
  upstreamProxyUrl: "",
  autoLaunch: true,
});
const bookmarkModalOpen = ref(false);
const bookmarkBusy = ref(false);
const bookmarkDraft = reactive({
  title: "",
  url: "",
});
const pendingLaunchIntent = ref<BrowserLaunchIntent | null>(null);

const activeSession = computed<BrowserSession | null>(() => {
  if (!sessions.value.length) {
    return null;
  }
  return (
    sessions.value.find((item) => item.id === activeSessionId.value) ?? sessions.value[0] ?? null
  );
});

const navItems = computed<readonly (AppNavItem & { id: BrowserSectionId })[]>(() => [
  {
    id: "sessions",
    label: t("sessionHome"),
    icon: "lucide:globe",
    badge: sessions.value.length > 0 ? sessions.value.length : undefined,
  },
  { id: "scout", label: t("navScout"), icon: "lucide:compass" },
  {
    id: "downloads",
    label: t("navDownloads"),
    icon: "lucide:download",
    badge:
      downloadsSnapshot.value.items.length > 0 ? downloadsSnapshot.value.items.length : undefined,
  },
  {
    id: "bookmarks",
    label: t("navBookmarks"),
    icon: "lucide:bookmark",
    badge: bookmarks.value.length > 0 ? bookmarks.value.length : undefined,
  },
]);

const activeCoBrowseMode = computed(() => resolveCoBrowseMode(activeSession.value));

const activeUrlSecurity = computed(() =>
  classifyUrlSecurity(activeSession.value?.currentUrl ?? "", activeSession.value),
);

const securitySummary = computed(() => {
  const labels = {
    https: t("secHttps"),
    http: t("secHttp"),
    "lan-authorized": t("secLanAuthorized"),
    "anonymous-vault": t("secAnonymousVault"),
    "authenticated-vault": t("secAuthenticatedVault"),
  };
  const { badge, vaultBadge } = activeUrlSecurity.value;
  return [...new Set([labels[badge], labels[vaultBadge]])].join(" · ");
});

const scoutActive = computed(() => activeSession.value?.profileId.startsWith("scout_"));

function showScoutSession(session: BrowserSession): void {
  upsertSession(session);
  activeSessionId.value = session.id;
  void expand();
}

const takeoverLabel = computed(() =>
  scoutActive.value
    ? t("scoutReturn")
    : activeSession.value?.takeoverActive
      ? t("takeoverReleaseBtn")
      : t("takeoverEnableBtn"),
);

watch(
  [() => activeSession.value?.activeTabId, tabStrip],
  () => {
    tabStrip.value
      ?.querySelector(".is-active")
      ?.scrollIntoView({ block: "nearest", inline: "nearest" });
  },
  { flush: "post" },
);

function scrollTabs(event: WheelEvent): void {
  const strip = tabStrip.value;
  if (strip && !event.ctrlKey && !event.deltaX && strip.scrollWidth > strip.clientWidth) {
    event.preventDefault();
    strip.scrollLeft += event.deltaY;
  }
}

const activeBookmarkMatch = computed<BrowserBookmark | null>(() => {
  const currentUrl = activeSession.value?.currentUrl;
  if (!currentUrl || currentUrl === "about:blank") {
    return null;
  }
  return bookmarks.value.find((item) => item.url === currentUrl) ?? null;
});

const filteredBookmarks = computed<BrowserBookmark[]>(() => {
  const needle = bookmarkQuery.value.trim().toLowerCase();
  if (!needle) {
    return bookmarks.value;
  }
  return bookmarks.value.filter(
    (item) => item.title.toLowerCase().includes(needle) || item.url.toLowerCase().includes(needle),
  );
});

const runtimeStatusDescription = computed(() =>
  t("runtimeStatusDesc", {
    binary: browserBinary.value ?? t("notDetectedWord"),
    xvfb: xvfbAvailable.value ? t("availableWord") : t("unavailableWord"),
  }),
);

function upsertSession(updated: BrowserSession): void {
  const boundProfile = profiles.value.find((p) => p.id === updated.profileId);
  const enriched: BrowserSession = boundProfile
    ? {
        ...updated,
        profileName: updated.profileName || boundProfile.name,
        profileKind: boundProfile.kind,
      }
    : updated;
  const idx = sessions.value.findIndex((item) => item.id === enriched.id);
  if (idx >= 0) {
    const next = sessions.value.slice();
    next[idx] = enriched;
    sessions.value = next;
  } else {
    sessions.value = [enriched, ...sessions.value];
  }
  if (!activeSessionId.value || activeSessionId.value === enriched.id) {
    activeSessionId.value = enriched.id;
  }
  if (!downloadsSessionId.value) {
    downloadsSessionId.value = enriched.id;
  }
}

async function refreshDownloads(targetSessionId?: string): Promise<void> {
  const sid = targetSessionId ?? downloadsSessionId.value ?? activeSession.value?.id ?? "";
  if (!sid) {
    downloadsSnapshot.value = {
      items: [],
      usedBytes: 0,
      limitBytes: 256 * 1024 * 1024,
    };
    return;
  }
  try {
    downloadsSnapshot.value = await api.listDownloads(sid);
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function refreshState(notifySuccess = false): Promise<void> {
  await appLoading.withLoading(async () => {
    try {
      const snapshot = await api.getState();
      profiles.value = snapshot.profiles;
      sessions.value = snapshot.sessions;
      bookmarks.value = snapshot.bookmarks;
      engine.value = snapshot.engine ?? "native";
      desktop.value = snapshot.desktop ?? suggestedDesktop();
      runtimeAvailable.value = snapshot.runtimeAvailable;
      browserBinary.value = snapshot.browserBinary;
      xvfbAvailable.value = snapshot.xvfbAvailable;
      if (
        snapshot.sessions.length > 0 &&
        !snapshot.sessions.some((s) => s.id === activeSessionId.value)
      ) {
        const first = snapshot.sessions[0];
        if (first) {
          activeSessionId.value = first.id;
        }
      } else if (snapshot.sessions.length === 0) {
        activeSessionId.value = "";
        await endViewing();
      }
      if (activeSession.value) {
        omniboxInput.value =
          activeSession.value.currentUrl === "about:blank" ? "" : activeSession.value.currentUrl;
        if (
          !downloadsSessionId.value ||
          !snapshot.sessions.some((s) => s.id === downloadsSessionId.value)
        ) {
          downloadsSessionId.value = activeSession.value.id;
        }
      } else {
        omniboxInput.value = "";
        downloadsSessionId.value = "";
      }
      if (downloadsSessionId.value) {
        await refreshDownloads(downloadsSessionId.value);
      }
      if (notifySuccess) {
        await feedback.tip.success(t("refreshedTip"));
      }
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("loadingState"));
}

async function ensureAnonymousProfile(): Promise<BrowserProfile> {
  const existing = profiles.value.find((p) => p.kind === "anonymous");
  if (existing) {
    return existing;
  }
  const created = await api.createProfile({
    name: `${t("profileKindAnonymous")} ${createFallbackUuid().slice(0, 4)}`,
    kind: "anonymous",
    upstreamProxyUrl: null,
  });
  profiles.value = [...profiles.value, created];
  return created;
}

function initialViewport() {
  const area =
    workspace.value?.closest<HTMLElement>(".mistyberry-single-page-layout") ??
    workspace.value ??
    (typeof document !== "undefined" ? document.documentElement : undefined);
  // The management window has its own bounds. The browser reports its viewport on connection.
  if (launcher.value || !area?.clientWidth || area.clientHeight < 240) {
    return { viewportWidth: 1280, viewportHeight: 720 };
  }
  const { width, height } = buildViewportStreamMessage(
    area.clientWidth,
    area.clientHeight,
    engine.value === "selkies",
  );
  return { viewportWidth: width, viewportHeight: height };
}

async function launchWithApproval(input: LaunchSessionInput) {
  try {
    return await api.launchSession(input);
  } catch (error) {
    if (
      !(error instanceof Error) ||
      !("code" in error) ||
      (error.code !== "selkies_approval_required" && error.code !== "selkies_image_missing")
    ) {
      throw error;
    }
    if (error.code === "selkies_image_missing") {
      if (!(await saveEngine("selkies", true))) return;
      return api.launchSession(input);
    }
    const choice = await feedback.message.confirm({
      type: "question",
      title: t("engineReauthorize"),
      content: t("engineRetryHint"),
      buttons: [
        { id: "cancel", label: t("cancelBtn"), variant: "secondary" },
        { id: "confirm", label: t("engineRetry"), variant: "primary" },
      ],
    });
    if (choice.buttonId !== "confirm" || !(await saveEngine("selkies", true))) return;
    // Retry exactly once with the original profile, address and viewport.
    return api.launchSession(input);
  }
}

async function launchFromManager(
  profile: BrowserProfile | undefined | null,
  address: string,
  mode: BrowserMode,
) {
  if (opening.value) return;
  const url = address ? normalizeNavigableUrl(address) : undefined;
  if (address && !url) {
    await feedback.tip.warning(t("invalidUrlTip"));
    return;
  }
  opening.value = true;
  try {
    if (profile === null && mode === "personal") {
      await openDefault(url || undefined);
    } else {
      await startSession(profile ?? undefined, url || undefined, mode);
    }
  } finally {
    opening.value = false;
  }
}

async function resumeSession(id: string) {
  if (!sessions.value.some((entry) => entry.id === id)) return;
  activeSessionId.value = id;
  downloadsSessionId.value = id;
  await expand();
}

function navigateSection(section: BrowserSectionId) {
  if (section === "live") {
    if (activeSession.value) void expand();
  } else activeSection.value = section;
}

async function openDefault(initialUrl?: string) {
  try {
    let profile = profiles.value.find((item) => item.personalDefault);
    if (!profile) {
      const created = await api.personalProfile();
      profiles.value = [...profiles.value.filter((item) => item.id !== created.id), created];
      profile = created;
    }
    const active = sessions.value.find(
      (item) => item.mode === "personal" && item.profileId === profile.id,
    );
    if (active) {
      await resumeSession(active.id);
      if (initialUrl) await openUrlInActiveOrNewSession(initialUrl);
    } else await startSession(profile, initialUrl);
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function quickLaunchAnonymousSession(initialUrl?: string): Promise<void> {
  await startSession(undefined, initialUrl);
}

async function launchProfileSession(profile: BrowserProfile, initialUrl?: string): Promise<void> {
  const existing = sessions.value.find((s) => s.profileId === profile.id && s.mode === "personal");
  if (existing && !initialUrl) {
    await resumeSession(existing.id);
    return;
  }
  await startSession(profile, initialUrl);
}

async function startSession(
  profile?: BrowserProfile,
  initialUrl?: string,
  mode: BrowserMode = "personal",
): Promise<void> {
  await appLoading.withLoading(async () => {
    try {
      const selected = profile ?? (await ensureAnonymousProfile());
      const created = await launchWithApproval({
        mode,
        profileId: selected.id,
        ...(initialUrl ? { initialUrl } : {}),
        ...initialViewport(),
      });
      if (!created) return;
      upsertSession(created);
      activeSessionId.value = created.id;
      downloadsSessionId.value = created.id;
      await expand();
      if (!custom.value) await feedback.tip.success(t("sessionLaunchedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("loadingState"));
}

async function openUrlInActiveOrNewSession(rawUrl: string, external = false): Promise<void> {
  const normalized = normalizeNavigableUrl(rawUrl);
  if (!normalized) {
    await feedback.tip.warning(t("invalidUrlTip"));
    return;
  }
  if (!activeSession.value || ((external || managing.value) && !isPersonal.value)) {
    if (external) await quickLaunchAnonymousSession(normalized);
    else await openDefault(normalized);
    return;
  }
  await expand();
  try {
    if (isDesktop.value && isPersonal.value) {
      await nextTick();
      if (!viewport.value?.openAddress(normalized))
        await feedback.tip.warning(t("viewportDisconnected"));
      return;
    }
    const updated = await api.navigate(activeSession.value.id, normalized);
    upsertSession(updated);
    omniboxInput.value = updated.currentUrl === "about:blank" ? "" : updated.currentUrl;
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function submitOmnibox(): Promise<void> {
  const normalized = normalizeNavigableUrl(omniboxInput.value);
  if (!normalized) {
    await feedback.tip.warning(t("invalidUrlTip"));
    return;
  }
  await openUrlInActiveOrNewSession(normalized);
}

async function runToolbarAction(action: "back" | "forward" | "reload" | "new-tab"): Promise<void> {
  const session = activeSession.value;
  if (!session) {
    return;
  }
  try {
    if (action === "new-tab" && isDesktop.value && isPersonal.value) {
      if (!viewport.value?.openAddress("about:blank"))
        await feedback.tip.warning(t("viewportDisconnected"));
      return;
    }
    const updated = await api.performAction(session.id, { action });
    upsertSession(updated);
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function switchBrowserTab(tab: BrowserTab): Promise<void> {
  const session = activeSession.value;
  if (!session || tab.id === session.activeTabId) {
    return;
  }
  try {
    const updated = await api.performAction(session.id, {
      action: "switch-tab",
      tabId: tab.id,
    });
    upsertSession(updated);
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function closeBrowserTab(tab: BrowserTab): Promise<void> {
  const session = activeSession.value;
  if (!session) {
    return;
  }
  if (session.tabs.length <= 1) {
    await confirmCloseActiveSession();
    return;
  }
  try {
    const updated = await api.performAction(session.id, {
      action: "close-tab",
      tabId: tab.id,
    });
    upsertSession(updated);
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

async function confirmDangerAction(
  title: string,
  content: string,
  confirmLabel: string,
): Promise<boolean> {
  const result = await feedback.message.confirm({
    type: "question",
    title,
    content,
    buttons: [
      { id: "cancel", label: t("cancelBtn"), variant: "secondary" },
      { id: "confirm", label: confirmLabel, variant: "danger" },
    ],
  });
  return result.buttonId === "confirm";
}

async function removeSession(id: string) {
  if (!sessions.value.some((entry) => entry.id === id)) return;
  sessions.value = sessions.value.filter((entry) => entry.id !== id);
  if (activeSessionId.value === id) activeSessionId.value = sessions.value[0]?.id ?? "";
  if (downloadsSessionId.value === id) downloadsSessionId.value = activeSessionId.value;
  if (!sessions.value.length) await endViewing();
}

async function endViewing() {
  if (!viewing.value) return;
  viewing.value = false;
  if (!managing.value) activeSection.value = "sessions";
  await collapse();
}

function streamSession(updated: BrowserSession) {
  if (updated.id !== activeSession.value?.id) return;
  if (updated.status === "closed") void removeSession(updated.id);
  else upsertSession(updated);
}
let disconnectTimer: number | undefined;

function checkDisconnected(id: string) {
  // Selkies may disconnect before the independent Chrome control pipe closes.
  window.clearTimeout(disconnectTimer);
  disconnectTimer = window.setTimeout(async () => {
    if (id !== activeSession.value?.id) return;
    try {
      await api.getSession(id);
    } catch (error) {
      if (error instanceof Error && "code" in error && error.code === "session_not_found")
        await removeSession(id);
    }
  }, 650);
}

async function confirmCloseActiveSession(): Promise<void> {
  if (activeSession.value) await confirmCloseSession(activeSession.value);
}

async function confirmCloseSession(session: BrowserSession): Promise<void> {
  const confirmed = await confirmDangerAction(
    t("closeSessionConfirmTitle"),
    t("closeSessionConfirmBody", {
      name: session.profileName || session.id,
    }),
    t(managing.value ? "closeSelected" : "closeSession"),
  );
  if (!confirmed) {
    return;
  }
  await appLoading.withLoading(async () => {
    try {
      await api.closeSession(session.id);
      await removeSession(session.id);
      await feedback.tip.success(t("sessionClosedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("workingBusy"));
}

async function toggleHumanTakeover(autoTriggered = false): Promise<void> {
  const session = activeSession.value;
  if (!session) {
    return;
  }
  if (scoutActive.value) {
    if (!autoTriggered) activeSection.value = "scout";
    return;
  }
  const nextActive = autoTriggered ? true : !session.takeoverActive;
  try {
    const updated = await api.setTakeover(session.id, {
      active: nextActive,
      reason: autoTriggered ? "human_viewport_click" : "toolbar_toggle",
    });
    upsertSession(updated);
    if (autoTriggered) {
      await feedback.tip.info(t("takeoverAutoYieldTip"));
    } else if (updated.takeoverActive) {
      await feedback.tip.warning(t("takeoverEnabledTip"));
    } else {
      await feedback.tip.success(t("takeoverReleasedTip"));
    }
  } catch (error) {
    await feedback.notifyError(error, t("takeoverFailedTip"));
  }
}

async function copyUrlToHostClipboard(url: string): Promise<void> {
  if (!url) {
    return;
  }
  const ok = await copyTextToClipboard(url);
  if (ok) {
    await feedback.tip.success(t("urlCopiedTip"));
  } else {
    await feedback.tip.warning(t("clipboardUnavailableTip"));
  }
}

async function currentPage() {
  const session = activeSession.value;
  if (session?.engine !== "selkies") return session;
  if (session.mode === "personal") {
    const url = await viewport.value?.readAddress();
    if (session.id !== activeSession.value?.id || managing.value) return;
    if (!url || !normalizeNavigableUrl(url)) {
      await feedback.tip.warning(t("addressUnavailable"));
      return;
    }
    return { ...session, currentUrl: url, title: url };
  }
  const updated = await api.performAction(session.id, { action: "current-page" });
  if (session.id !== activeSession.value?.id || managing.value) return;
  upsertSession(updated);
  return updated;
}

async function copyCurrentPageUrl() {
  try {
    const session = await currentPage();
    if (session) {
      if (session.engine === "selkies") viewport.value?.focusImeTextarea();
      await copyUrlToHostClipboard(session.currentUrl);
      if (
        session.id === activeSession.value?.id &&
        !managing.value &&
        document.activeElement === document.body
      )
        viewport.value?.focusImeTextarea();
    }
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

function toggleCurrentPageBookmark() {
  return saveCurrentPage(activeBookmarkMatch.value?.id);
}
let savingPage = false;

async function saveCurrentPage(removeId?: string): Promise<void> {
  if (savingPage) return;
  savingPage = true;
  try {
    const session = await currentPage();
    if (!session || !/^https?:\/\//i.test(session.currentUrl)) return;
    const existing = bookmarks.value.find((item) => item.url === session.currentUrl);
    if (existing) {
      if (removeId !== existing.id) return;
      const targetId = existing.id;
      await api.deleteBookmark(targetId);
      bookmarks.value = bookmarks.value.filter((item) => item.id !== targetId);
      await feedback.tip.info(t("bookmarkRemovedTip"));
    } else {
      const created = await api.createBookmark({
        title: session.title || session.currentUrl,
        url: session.currentUrl,
      });
      bookmarks.value = [created, ...bookmarks.value];
      await feedback.tip.success(t("bookmarkAddedTip", { title: created.title }));
    }
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    savingPage = false;
  }
}

// Profiles CRUD

function resetProfileDraft(): void {
  profileDraft.name = "";
  profileDraft.kind = initialProfileKind;
  profileDraft.useProxy = false;
  profileDraft.upstreamProxyUrl = "";
  profileDraft.autoLaunch = true;
}

function openCreateProfileModal(kind: BrowserProfileKind = "anonymous"): void {
  initialProfileKind = kind;
  resetProfileDraft();
  createProfileModalOpen.value = true;
}

async function submitCreateProfile(): Promise<void> {
  const trimmedName = profileDraft.name.trim();
  if (!trimmedName) {
    await feedback.tip.warning(t("profileNameRequiredTip"));
    return;
  }
  let upstreamProxyUrl: string | null = null;
  if (profileDraft.useProxy) {
    const proxyCheck = validateUpstreamProxyUrl(profileDraft.upstreamProxyUrl);
    if (!proxyCheck.valid) {
      await feedback.tip.warning(t(proxyCheck.reasonKey ?? "invalidProxyUrlTip"));
      return;
    }
    upstreamProxyUrl = proxyCheck.normalized;
  }
  createProfileBusy.value = true;
  try {
    const created = await api.createProfile({
      name: trimmedName,
      kind: profileDraft.kind,
      upstreamProxyUrl,
    });
    profiles.value = [...profiles.value, created];
    createProfileModalOpen.value = false;
    await feedback.tip.success(t("profileCreatedTip", { name: created.name }));
    if (profileDraft.autoLaunch) {
      await launchProfileSession(created);
    }
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    createProfileBusy.value = false;
  }
}

async function confirmDeleteProfile(profile: BrowserProfile): Promise<void> {
  const confirmed = await confirmDangerAction(
    t("deleteProfileConfirmTitle"),
    t("deleteProfileConfirmBody", { name: profile.name }),
    t("actionDelete"),
  );
  if (!confirmed) {
    return;
  }
  await appLoading.withLoading(async () => {
    try {
      await api.deleteProfile(profile.id);
      profiles.value = profiles.value.filter((item) => item.id !== profile.id);
      sessions.value = sessions.value.filter((item) => item.profileId !== profile.id);
      if (!sessions.value.some((s) => s.id === activeSessionId.value)) {
        activeSessionId.value = sessions.value[0]?.id ?? "";
      }
      await feedback.tip.success(t("profileDeletedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("workingBusy"));
}

// Quarantined Downloads export

async function exportQuarantinedDownload(item: BrowserDownload): Promise<void> {
  const sid = item.sessionId || downloadsSessionId.value || activeSession.value?.id;
  if (!sid) {
    return;
  }
  try {
    const saveTarget = await client.dialogs.saveFile({
      title: t("saveDownloadDialogTitle"),
      suggestedName: item.fileName,
    });
    if (!saveTarget || !saveTarget.grantToken) {
      return;
    }
    await api.exportDownload(sid, item.id, saveTarget.grantToken);
    await refreshDownloads(sid);
    await feedback.tip.success(t("downloadExportedTip", { name: item.fileName }));
  } catch (error) {
    await feedback.notifyError(error, t("downloadExportFailedTip"));
  }
}
const intranetBusy = ref(false);

const networkLabel = computed(() =>
  t(activeSession.value?.intranetAllowed ? "disableNetwork" : "navIntranet"),
);

async function toggleIntranet() {
  const target = activeSession.value;
  if (!target || scoutActive.value || intranetBusy.value) return;
  const enable = !target.intranetAllowed;
  intranetBusy.value = true;
  try {
    const result = await feedback.message.confirm({
      type: enable ? "warning" : "question",
      title: networkLabel.value,
      content: t(enable ? "networkScope" : "networkRevoke", {
        name: target.profileName || target.id,
      }),
      buttons: [
        { id: "cancel", label: t("cancelBtn"), variant: "secondary" },
        { id: "confirm", label: t(enable ? "allowNetwork" : "disableNetwork"), variant: "primary" },
      ],
    });
    if (result.buttonId !== "confirm" || activeSession.value?.id !== target.id) return;
    if (enable && !(await client.sudo.requestElevation(t("networkElevation"))).elevated) return;
    if (activeSession.value?.id !== target.id || managing.value) return;
    const state = await api.setIntranet(target.id, enable);
    if (sessions.value.some((s) => s.id === target.id)) upsertSession(state);
    await feedback.tip.success(t(enable ? "networkEnabled" : "networkDisabled"));
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    intranetBusy.value = false;
  }
}

async function refreshBookmarks() {
  try {
    bookmarks.value = await client.appBackend.getJson<BrowserBookmark[]>("/bookmarks");
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

watch(managerSection, (section) => {
  if (section === "bookmarks") void refreshBookmarks();
});

watch(
  () => activeSession.value?.bookmarkRevision,
  (next) => {
    if (next) void refreshBookmarks();
  },
);

// Bookmarks CRUD

function resetBookmarkDraft(): void {
  bookmarkDraft.title = "";
  bookmarkDraft.url = "";
}

function openAddBookmarkModal(): void {
  resetBookmarkDraft();
  bookmarkModalOpen.value = true;
}

async function submitAddBookmark(): Promise<void> {
  const normalizedUrl = normalizeNavigableUrl(bookmarkDraft.url);
  if (!normalizedUrl || normalizedUrl === "about:blank") {
    await feedback.tip.warning(t("invalidUrlTip"));
    return;
  }
  const title = bookmarkDraft.title.trim() || normalizedUrl;
  bookmarkBusy.value = true;
  try {
    const created = await api.createBookmark({
      title,
      url: normalizedUrl,
    });
    bookmarks.value = [created, ...bookmarks.value];
    bookmarkModalOpen.value = false;
    await feedback.tip.success(t("bookmarkAddedTip", { title: created.title }));
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    bookmarkBusy.value = false;
  }
}

async function confirmDeleteBookmark(bookmark: BrowserBookmark): Promise<void> {
  const confirmed = await confirmDangerAction(
    t("deleteBookmarkConfirmTitle"),
    t("deleteBookmarkConfirmBody", { title: bookmark.title }),
    t("actionDelete"),
  );
  if (!confirmed) {
    return;
  }
  try {
    await api.deleteBookmark(bookmark.id);
    bookmarks.value = bookmarks.value.filter((item) => item.id !== bookmark.id);
    await feedback.tip.success(t("bookmarkRemovedTip"));
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  }
}

function isProfileRunning(profileId: string): boolean {
  return sessions.value.some((s) => s.profileId === profileId && s.mode === "personal");
}

async function applyBrowserLaunchIntent(intent: BrowserLaunchIntent): Promise<void> {
  if (!isReady.value || starting.value) {
    pendingLaunchIntent.value = intent;
    return;
  }
  if (intent.kind === "open-url") {
    await openUrlInActiveOrNewSession(intent.url, true);
    return;
  }
  if (intent.extractedUrl) {
    await openUrlInActiveOrNewSession(intent.extractedUrl, true);
    return;
  }
  const fileName = intent.filePath.split(/[\\/]/).pop() || intent.filePath;
  await feedback.tip.info(t("fileHandlerBlockedTip", { name: fileName }));
}
useWindowIntent<BrowserLaunchIntent>(client, {
  parse: parseBrowserLaunchIntent,
  onIntent: (intent) => {
    void applyBrowserLaunchIntent(intent);
  },
  onEnvelope: (envelope) => {
    const parsed = parseBrowserIntentEnvelope(envelope);
    if (parsed) {
      void applyBrowserLaunchIntent(parsed);
    }
  },
});

function trackDrag(point: DesktopWindowDrag) {
  void client.window.drag(point).catch(() => {
    // A closing app may already have lost its desktop connection.
  });
}
const toolbarFailed = ref(false);

const externalBar = computed(
  () =>
    !!context?.value?.windowToolbar &&
    !toolbarFailed.value &&
    custom.value &&
    !launcher.value &&
    activeSection.value === "live" &&
    isDesktop.value &&
    !activeSession.value?.pickerId &&
    !shareOnly.value,
);

const toolbar = computed(() => {
  const items: DesktopWindowToolbarItem[] = [];
  const actions = new Map<string, () => unknown>();
  const session = activeSession.value;
  if (externalBar.value && session) {
    function command(id: string, title: string, run: () => unknown) {
      const key = "browser-bar:" + id;
      actions.set(key, run);
      return { id: key, title: title.slice(0, 100) };
    }
    items.push({
      ...command("manager", t("openManager"), () => navigateSection(managerSection.value)),
      label: t("manageShort"),
      icon: "panels-top-left",
    });
    if (!scoutActive.value)
      items.push({
        ...command("intranet", networkLabel.value, toggleIntranet),
        icon: "network",
        pressed: !!session.intranetAllowed,
      });
    items.push({
      ...command("audio", t(soundOn.value ? "muteAudio" : "enableAudio"), () =>
        viewport.value?.toggleAudio(),
      ),
      icon: soundOn.value ? "volume-2" : "volume-x",
      pressed: soundOn.value,
    });
    items.push({
      ...command("performance", t("performance"), () => {
        showPerformance.value = !showPerformance.value;
      }),
      icon: "activity",
      pressed: showPerformance.value,
    });
    if (!isPersonal.value)
      items.push({
        ...command("takeover", takeoverLabel.value, () => toggleHumanTakeover(false)),
        icon: session.takeoverActive ? "bot" : "shield-alert",
        label: scoutActive.value
          ? t("scoutReturn")
          : t(session.takeoverActive ? "handBackShort" : "takeOverShort"),
        pressed: session.takeoverActive,
      });
    items.push({ ...command("copy", t("copyUrl"), copyCurrentPageUrl), icon: "copy" });
    items.push({ ...command("close", t("closeBrowser"), confirmCloseActiveSession), icon: "x" });
  }
  return { items, actions };
});

watch(
  () => JSON.stringify(toolbar.value.items),
  async () => {
    if (!context?.value?.windowToolbar || toolbarFailed.value) return;
    try {
      await client.window.setToolbar(toolbar.value.items);
    } catch {
      // The Shell can be rolled back independently. Keep the in-app bar usable.
      toolbarFailed.value = true;
    }
  },
);
let pendingCommand: string | undefined;
const stopCommandListener = client.on("command-executed", (payload: unknown) => {
  const cmdId =
    typeof payload === "string"
      ? payload
      : payload && typeof payload === "object"
        ? String(
            (payload as Record<string, unknown>).commandId ??
              (payload as Record<string, unknown>).id ??
              "",
          )
        : "";
  const action = toolbar.value.actions.get(cmdId);
  if (action) {
    void action();
    return;
  }
  if (cmdId !== "new-tab" && cmdId !== "new-anonymous-session") return;
  if (starting.value) pendingCommand = cmdId;
  else void runCommand(cmdId);
});

async function runCommand(cmdId: string) {
  if (cmdId === "new-tab") {
    if (activeSession.value && isPersonal.value) {
      await expand();
      void runToolbarAction("new-tab");
    } else {
      await openDefault();
    }
  } else if (cmdId === "new-anonymous-session") {
    void quickLaunchAnonymousSession();
  }
}

// Title, activity and takeover updates must not overwrite an address being edited.

watch(
  [
    () => activeSession.value?.id,
    () => activeSession.value?.activeTabId,
    () => activeSession.value?.currentUrl,
  ],
  ([id, , url]) => {
    omniboxInput.value = !url || url === "about:blank" ? "" : url;
    if (id && !downloadsSessionId.value) {
      downloadsSessionId.value = id;
    }
  },
);

watch([activeSection, downloadsSessionId], ([section, sid]) => {
  if (section === "downloads" && sid) {
    void refreshDownloads(sid);
  }
});

watch(
  [isReady, shareOnly],
  async ([ready, sharing]) => {
    if (!ready || sharing) {
      return;
    }
    if (!isWidget.value && context?.value?.windowFrame) {
      connectingFrame.value = true;
      await connect(
        !pendingLaunchIntent.value && !pendingCommand && !parseBrowserLaunchIntent(params.value),
      );
      connectingFrame.value = false;
    }
    await refreshState(false);
    starting.value = false;
    if (pendingCommand) {
      const command = pendingCommand;
      pendingCommand = undefined;
      await runCommand(command);
    }
    if (pendingLaunchIntent.value) {
      const queued = pendingLaunchIntent.value;
      pendingLaunchIntent.value = null;
      await applyBrowserLaunchIntent(queued);
    }
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  window.clearTimeout(disconnectTimer);
  stopCommandListener();
});
</script>
<template>
  <section v-if="isWidget" class="browser-widget">
    <div class="browser-widget__header">
      <span class="browser-widget__title">{{ t("widgetTitle") }}</span>
      <EnumTag
        :dictionaries="enumDictionaries"
        dictionary="browser.cobrowse"
        :value="activeCoBrowseMode"
        :unavailable-label="t('enumUnavailable')"
      />
    </div>
    <div class="browser-widget__count">
      {{ t("widgetActiveSessions", { count: formatters.formatNumber(sessions.length) }) }}
    </div>
    <div class="browser-widget__meta">
      {{ runtimeAvailable ? t("widgetRuntimeReady") : t("widgetRuntimeMissing") }}
    </div>
  </section>
  <ScoutPod v-else-if="shareOnly" share-only :api="api" :confirm-danger="confirmDangerAction" />
  <AppSinglePageLayout
    v-else-if="isReady && !connectingFrame"
    :padded="false"
    :scrollable="false"
    :loading="appLoading.visible.value"
    :loading-text="appLoading.text.value"
  >
    <BrowserMenuBar
      v-if="!managing && !externalBar && !activeSession?.pickerId"
      :session="activeSession"
      :window-grip="custom ? grip : undefined"
      @copy="copyCurrentPageUrl"
      @manage="navigateSection(managerSection)"
    >
      <template #window>
        <WindowControls
          v-if="custom && isDesktop && activeSection === 'live'"
          :maximized="false"
          :maximizable="false"
          :close-label="t('closeBrowser')"
          @close="confirmCloseActiveSession"
        />
        <WindowControls v-else-if="custom" v-bind="controls" />
      </template>
      <div v-if="activeSection === 'live'" class="context-row live-toolbar">
        <div v-if="!isDesktop" class="context-row__grow">
          <div
            v-if="activeSession"
            ref="tabStrip"
            class="tab-strip"
            @wheel="scrollTabs"
            role="tablist"
            :aria-label="t('tabListAria')"
          >
            <div
              v-for="tab in activeSession.tabs"
              :key="tab.id"
              class="browser-tab"
              :class="{ 'is-active': tab.id === activeSession.activeTabId }"
            >
              <button
                type="button"
                role="tab"
                class="browser-tab__select"
                :aria-selected="tab.id === activeSession.activeTabId"
                :title="tab.title || tab.url"
                @click="switchBrowserTab(tab)"
              >
                <AppIcon name="lucide:globe" :size="14" />
                <span class="browser-tab__title">
                  {{ tab.title === "about:blank" ? t("untitledTab") : tab.title }}
                </span>
              </button>
              <button
                type="button"
                class="browser-tab__close"
                :aria-label="t('closeTab', { title: tab.title })"
                :title="t('closeTab', { title: tab.title })"
                @click="closeBrowserTab(tab)"
              >
                <AppIcon name="lucide:x" :size="14" />
              </button>
            </div>
          </div>
          <button
            v-if="activeSession && !scoutActive"
            type="button"
            class="icon-btn"
            :aria-label="t('newTab')"
            :title="t('newTab')"
            @click="runToolbarAction('new-tab')"
          >
            <AppIcon name="lucide:plus" :size="16" />
          </button>
        </div>
        <template v-if="activeSession && !isDesktop">
          <div class="omnibox-nav-group">
            <button
              type="button"
              class="icon-btn"
              :disabled="!activeSession.canGoBack"
              :aria-label="t('navBack')"
              :title="t('navBack')"
              @click="runToolbarAction('back')"
            >
              <AppIcon name="lucide:arrow-left" :size="16" />
            </button>
            <button
              type="button"
              class="icon-btn"
              :disabled="!activeSession.canGoForward"
              :aria-label="t('navForward')"
              :title="t('navForward')"
              @click="runToolbarAction('forward')"
            >
              <AppIcon name="lucide:arrow-right" :size="16" />
            </button>
            <button
              type="button"
              class="icon-btn"
              :aria-label="t('navReload')"
              :title="t('navReload')"
              @click="runToolbarAction('reload')"
            >
              <AppIcon name="lucide:rotate-cw" :size="16" />
            </button>
          </div>
          <form class="omnibox-form" @submit.prevent="submitOmnibox">
            <span
              class="compact-security"
              role="img"
              :title="securitySummary"
              :aria-label="securitySummary"
              :data-security="activeUrlSecurity.badge"
            >
              <AppIcon
                :name="
                  activeUrlSecurity.badge === 'https'
                    ? 'lucide:lock'
                    : activeUrlSecurity.badge === 'http'
                      ? 'lucide:triangle-alert'
                      : 'lucide:shield'
                "
                :size="14"
              />
            </span>
            <div class="omnibox-badges">
              <EnumTag
                :dictionaries="enumDictionaries"
                dictionary="browser.security"
                :value="activeUrlSecurity.badge"
                :unavailable-label="t('enumUnavailable')"
              />
              <EnumTag
                v-if="activeUrlSecurity.badge !== activeUrlSecurity.vaultBadge"
                :dictionaries="enumDictionaries"
                dictionary="browser.security"
                :value="activeUrlSecurity.vaultBadge"
                :unavailable-label="t('enumUnavailable')"
              />
            </div>
            <input
              v-model="omniboxInput"
              :readonly="scoutActive"
              type="text"
              class="omnibox-input"
              :placeholder="t('urlPlaceholder')"
              :aria-label="t('urlInputAria')"
              autocomplete="off"
              spellcheck="false"
            />
            <div class="omnibox-inline-actions">
              <button
                type="button"
                class="omnibox-inline-btn"
                :aria-label="t('copyUrl')"
                :title="t('copyUrl')"
                @click="copyUrlToHostClipboard(activeSession.currentUrl)"
              >
                <AppIcon name="lucide:copy" :size="14" />
              </button>
              <button
                type="button"
                class="omnibox-inline-btn"
                :class="{ 'is-bookmarked': Boolean(activeBookmarkMatch) }"
                :aria-label="
                  activeBookmarkMatch ? t('toggleBookmarkRemove') : t('toggleBookmarkAdd')
                "
                :title="activeBookmarkMatch ? t('toggleBookmarkRemove') : t('toggleBookmarkAdd')"
                @click="toggleCurrentPageBookmark"
              >
                <AppIcon name="lucide:star" :size="14" />
              </button>
            </div>
          </form>
        </template>
        <div class="context-row__right">
          <button
            v-if="activeSession && !scoutActive"
            type="button"
            class="icon-btn"
            :aria-label="networkLabel"
            :title="networkLabel"
            :aria-pressed="!!activeSession.intranetAllowed"
            :disabled="intranetBusy"
            @click="toggleIntranet"
          >
            <AppIcon name="lucide:network" :size="16" />
          </button>
          <button
            v-if="isDesktop && activeSection === 'live'"
            type="button"
            class="icon-btn"
            :class="{ 'is-active': soundOn }"
            :aria-pressed="soundOn"
            :aria-label="t(soundOn ? 'muteAudio' : 'enableAudio')"
            :title="t(soundOn ? 'muteAudio' : 'enableAudio')"
            @click="viewport?.toggleAudio()"
          >
            <AppIcon :name="soundOn ? 'lucide:volume-2' : 'lucide:volume-x'" :size="16" />
          </button>
          <button
            v-if="activeSession"
            type="button"
            class="icon-btn"
            :class="{ 'is-active': showPerformance }"
            :aria-pressed="showPerformance"
            :aria-label="t('performance')"
            :title="t('performance')"
            @click="showPerformance = !showPerformance"
          >
            <AppIcon name="lucide:activity" :size="16" />
          </button>
          <div v-if="activeSession" class="cobrowse-cluster" :data-mode="activeCoBrowseMode">
            <span v-if="isPersonal" class="personal-label" :title="t('personalModeHint')">{{
              t("personalMode")
            }}</span>
            <EnumTag
              v-if="
                !isPersonal &&
                !activeSession.takeoverActive &&
                !activeSession.mindActive &&
                !isDesktop
              "
              class="cobrowse-status"
              :dictionaries="enumDictionaries"
              dictionary="browser.cobrowse"
              :value="activeCoBrowseMode"
              :unavailable-label="t('enumUnavailable')"
            />
            <button
              v-if="!isPersonal"
              type="button"
              class="button compact takeover-button"
              :title="takeoverLabel"
              :aria-label="takeoverLabel"
              :aria-pressed="activeSession.takeoverActive"
              :class="activeSession.takeoverActive ? 'warning-soft' : 'primary'"
              @click="toggleHumanTakeover(false)"
            >
              <AppIcon
                :name="activeSession.takeoverActive ? 'lucide:bot' : 'lucide:shield-alert'"
                :size="14"
              />
              <span>{{
                scoutActive
                  ? t("scoutReturn")
                  : activeSession.takeoverActive
                    ? t("handBackShort")
                    : t("takeOverShort")
              }}</span>
            </button>
            <button
              v-if="!isDesktop"
              type="button"
              class="icon-btn"
              :aria-label="t('closeSession')"
              :title="t('closeSession')"
              @click="confirmCloseActiveSession"
            >
              <AppIcon name="lucide:power" :size="16" />
            </button>
          </div>
        </div>
      </div>
    </BrowserMenuBar>
    <div
      v-if="viewing && activeSession"
      ref="workspace"
      class="live-workspace"
      :inert="managing || !!activeSession.pickerId"
      :aria-hidden="managing"
    >
      <BrowserViewportCanvas
        ref="viewport"
        @audio-change="soundOn = $event"
        :show-performance="showPerformance"
        :session="activeSession"
        :create-stream-ticket="api.createSessionStreamTicket"
        :maximized="controls.maximized"
        :inactive="managing || !!activeSession.pickerId"
        :track-drag="custom && context?.windowDrag ? trackDrag : undefined"
        @move-window="moveFromChrome"
        @bookmark-page="saveCurrentPage()"
        @history="runToolbarAction($event)"
        @desktop-window="desktopWindow"
        @disconnected="checkDisconnected"
        @session-updated="streamSession"
        @stream-error="(err) => feedback.tip.error(err.message || t('loadStateFailed'))"
        @auto-takeover="toggleHumanTakeover(true)"
      >
        <SessionDiagnostics
          :key="activeSession.id"
          :session="activeSession"
          :load="api.diagnostics"
        />
      </BrowserViewportCanvas>
      <div v-if="activeCoBrowseMode === 'mind-active'" role="status" class="mind-active-label">
        <AppIcon name="lucide:bot" :size="16" />
        {{ t("coBrowseMindActive") }}
      </div>
    </div>
    <BrowserManager
      :visible="managing"
      :custom="custom"
      :section="managerSection"
      :items="navItems"
      :over-browser="viewing && !!activeSession"
      @navigate="navigateSection"
      @return="navigateSection('live')"
    >
      <template #title>
        <button
          type="button"
          class="manager-caption"
          :title="t('moveWindow')"
          :aria-label="t('moveWindow')"
          v-on="grip"
          @dblclick="controls.onMaximize"
          @keydown.left.prevent="move(-20, 0)"
          @keydown.right.prevent="move(20, 0)"
          @keydown.up.prevent="move(0, -20)"
          @keydown.down.prevent="move(0, 20)"
        >
          <AppIcon name="lucide:compass" :size="18" />{{ t("managerName") }}
        </button>
        <WindowControls v-bind="controls" />
      </template>
      <template #toolbar>
        <!-- 3. Quarantined Downloads Context Toolbar -->
        <div v-if="managerSection === 'downloads'" class="context-row">
          <div class="context-row__grow">
            <select
              v-model="downloadsSessionId"
              class="session-picker"
              :aria-label="t('toolbarSessionLabel')"
              :disabled="sessions.length === 0"
            >
              <option v-if="sessions.length === 0" value="">
                {{ t("noActiveSessionOption") }}
              </option>
              <option v-for="sess in sessions" :key="sess.id" :value="sess.id">
                {{ sess.profileName || sess.id }}
              </option>
            </select>
            <span class="quota-pill">
              <AppIcon name="lucide:hard-drive" :size="14" />
              <span>
                {{
                  t("downloadsQuotaSummary", {
                    used: formatters.formatBytes(downloadsSnapshot.usedBytes),
                    limit: formatters.formatBytes(downloadsSnapshot.limitBytes),
                  })
                }}
              </span>
            </span>
          </div>
          <div class="context-row__right">
            <button
              type="button"
              class="button"
              :disabled="!downloadsSessionId"
              @click="refreshDownloads()"
            >
              <AppIcon name="lucide:refresh-cw" :size="14" />
              <span>{{ t("refresh") }}</span>
            </button>
          </div>
        </div>
        <!-- 5. Bookmarks Context Toolbar -->
        <div v-else class="context-row">
          <div class="context-row__grow">
            <SearchBox
              v-model="bookmarkQuery"
              compact
              :placeholder="t('searchBookmarksPlaceholder')"
              :aria-label="t('searchBookmarksPlaceholder')"
            />
          </div>
          <div class="context-row__right">
            <button type="button" class="button primary" @click="openAddBookmarkModal">
              <AppIcon name="lucide:plus" :size="14" />
              <span>{{ t("addBookmarkBtn") }}</span>
            </button>
          </div>
        </div>
      </template>
      <BrowserLauncher
        v-if="managerSection === 'sessions'"
        :current="viewing ? activeSession?.id : undefined"
        :engine="engine"
        :sessions="sessions"
        :profiles="personalProfiles"
        :busy="starting || opening || appLoading.isLoading.value"
        @refresh="refreshState(true)"
        @resume="resumeSession"
        @close="confirmCloseSession"
        @launch="launchFromManager"
      >
        <template #connect>
          <details class="connect-box">
            <summary>
              <AppIcon name="lucide:plug" :size="16" />{{ t("connectName") }}
              <span v-if="pairState !== 'off'"> · {{ pairName }}</span>
              <AppIcon name="lucide:chevron-down" :size="16" />
            </summary>
            <div class="connect-panel">
              <small>{{ t("pairWarning") }}</small>
              <template v-if="pairState === 'off'">
                <a class="connect-download" href="./mistyberry-connect.zip" download>{{
                  t("pairDownload")
                }}</a>
                <small>{{ t("pairHelp") }}</small>
                <form class="connect-tools" @submit.prevent="pair">
                  <input
                    v-model.trim="pairName"
                    class="fluent-input"
                    maxlength="40"
                    :placeholder="t('pairName')"
                    :aria-label="t('pairName')"
                    required
                  />
                  <input
                    v-model.trim="pairToken"
                    type="password"
                    class="fluent-input"
                    autocomplete="off"
                    maxlength="80"
                    :placeholder="t('pairToken')"
                    :aria-label="t('pairToken')"
                    required
                  />
                  <button type="submit" class="button primary">{{ t("pairStart") }}</button>
                </form>
              </template>
              <div v-else class="image-actions">
                <span role="status">{{
                  t(
                    pairState === "read"
                      ? "pairRead"
                      : pairState === "scroll"
                        ? "pairScroll"
                        : pairState === "waiting"
                          ? "pairWaiting"
                          : "pairReady",
                  )
                }}</span>
                <button type="button" class="button" @click="unpair">{{ t("pairStop") }}</button>
              </div>
            </div>
          </details>
        </template>
        <div class="security-card">
          <label for="browser-engine" class="security-card__title">{{ t("engineLabel") }}</label>
          <select
            class="fluent-select"
            id="browser-engine"
            :disabled="savingEngine"
            :value="engine"
            @change="selectEngine"
          >
            <option value="native">{{ t("nativeEngine") }}</option>
            <option value="selkies">{{ t("selkiesEngine") }}</option>
          </select>
          <small>{{ t("engineHint") }}</small>
          <DesktopSettings
            v-if="engine === 'selkies'"
            :options="desktop"
            :disabled="savingEngine"
            @apply="saveEngine('selkies', false, $event)"
          />
          <div class="image-actions">
            <button type="button" class="button" :disabled="savingEngine" @click="inspectImage">
              <AppIcon name="lucide:package-search" :size="14" />
              {{ t("inspectImage") }}
            </button>
            <button
              v-if="engine === 'selkies' || desktopImage?.ready === false"
              type="button"
              class="button"
              :class="{ primary: desktopImage?.ready === false }"
              :disabled="savingEngine"
              @click="saveEngine('selkies')"
            >
              {{ t(desktopImage?.ready === false ? "buildImage" : "engineReauthorize") }}
            </button>
            <button
              v-if="desktopImage?.ready"
              type="button"
              class="button"
              :disabled="savingEngine"
              @click="probeImage"
            >
              <AppIcon name="lucide:monitor-check" :size="14" />{{
                t(checking ? "probeBusy" : "probeImage")
              }}
            </button>
            <small v-if="desktopImage" role="status">
              {{ desktopImage.image }} ·
              {{
                t(
                  buildingImage
                    ? "imageBuilding"
                    : desktopImage.ready
                      ? "imageReady"
                      : "imageMissing",
                )
              }}
            </small>
          </div>
          <small v-if="probe && desktopImage?.ready" role="status">
            {{
              t("probeReport", {
                chrome: probe.chrome,
                gl: t(probe.webGl ? "available" : "unavailable"),
                h264: t(probe.h264 ? "available" : "unavailable"),
                efficient:
                  probe.efficient == null ? "—" : t(probe.efficient ? "yesHint" : "noHint"),
              })
            }}
          </small>
        </div>
        <div class="context-row">
          <small class="profile-status"
            >{{ runtimeAvailable ? t("runtimeReadyBadge") : t("runtimeDegradedBadge") }} ·
            {{ runtimeStatusDescription }}</small
          >
          <button type="button" class="button" @click="openCreateProfileModal()">
            <AppIcon name="lucide:plus" :size="14" />{{ t("createProfileBtn") }}
          </button>
        </div>
        <div v-if="profiles.length > 0" class="data-card">
          <div class="table-scroll">
            <table class="fluent-table">
              <thead>
                <tr>
                  <th>{{ t("colProfileName") }}</th>
                  <th>{{ t("colProfileKind") }}</th>
                  <th>{{ t("colUpstreamProxy") }}</th>
                  <th>{{ t("colVaultSeal") }}</th>
                  <th>{{ t("colCreatedAt") }}</th>
                  <th>{{ t("colActions") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="profile in profiles" :key="profile.id">
                  <td class="cell-strong">
                    {{ profile.name }}<br /><code>{{ profile.id }}</code>
                  </td>
                  <td>
                    <EnumTag
                      :dictionaries="enumDictionaries"
                      dictionary="browser.profileKind"
                      :value="profile.kind"
                      :unavailable-label="t('enumUnavailable')"
                    />
                  </td>
                  <td class="mono-cell">
                    {{ profile.upstreamProxyUrl || t("directEgressLabel") }}
                  </td>
                  <td>
                    {{
                      isProfileRunning(profile.id)
                        ? t("vaultUnsealedActiveLabel")
                        : profile.kind === "authenticated"
                          ? t("vaultSealedLabel")
                          : t("vaultEphemeralLabel")
                    }}
                  </td>
                  <td class="tabular-cell">
                    {{ formatters.formatDateTime(profile.createdAt) }}
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        @click="launchProfileSession(profile)"
                      >
                        {{
                          isProfileRunning(profile.id)
                            ? t("actionOpenActiveSession")
                            : t("actionLaunchSession")
                        }}
                      </button>
                      <button
                        type="button"
                        class="table-row-action is-danger"
                        @click="confirmDeleteProfile(profile)"
                      >
                        {{ t("actionDelete") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <EmptyState
          v-else
          icon="lucide:shield"
          :title="t('profilesEmptyTitle')"
          :description="t('profilesEmptyDesc')"
        >
          <button type="button" class="button primary" @click="openCreateProfileModal()">
            <AppIcon name="lucide:plus" :size="14" />
            <span>{{ t("createProfileBtn") }}</span>
          </button>
        </EmptyState></BrowserLauncher
      >
      <ScoutPod
        v-else-if="managerSection === 'scout'"
        :api="api"
        :confirm-danger="confirmDangerAction"
        :page-link="activeSession?.currentUrl"
        @open="showScoutSession"
        @changed="refreshState()"
        @error="(error) => feedback.notifyError(error, t('loadStateFailed'))"
      />
      <!-- SECTION 3: Quarantined Downloads -->
      <div v-else-if="managerSection === 'downloads'" class="section-page">
        <article class="security-card">
          <div class="security-card__top">
            <h2 class="security-card__title">{{ t("navDownloads") }}</h2>
            <span class="security-card__status">256 MiB tmpfs</span>
          </div>
          <small>{{ t("downloadsPolicyNote") }}</small>
        </article>
        <EmptyState
          v-if="!downloadsSessionId"
          icon="lucide:download"
          :title="t('downloadsNoSessionTitle')"
          :description="t('downloadsEmptyDesc')"
        >
          <button type="button" class="button" @click="navigateSection('sessions')">
            {{ t("sessionHome") }}
          </button>
        </EmptyState>
        <div v-else-if="downloadsSnapshot.items.length > 0" class="data-card">
          <div class="table-scroll">
            <table class="fluent-table">
              <thead>
                <tr>
                  <th>{{ t("colFileName") }}</th>
                  <th>{{ t("colFileSize") }}</th>
                  <th>{{ t("colDigest") }}</th>
                  <th>{{ t("colStatus") }}</th>
                  <th>{{ t("colCreatedAt") }}</th>
                  <th>{{ t("colActions") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="item in downloadsSnapshot.items" :key="item.id">
                  <td class="cell-strong">{{ item.fileName }}</td>
                  <td class="tabular-cell">
                    {{ formatters.formatBytes(item.sizeBytes) }}
                  </td>
                  <td class="mono-cell">
                    {{ item.sha256 ? `${item.sha256.slice(0, 16)}…` : "—" }}
                  </td>
                  <td>
                    <EnumTag
                      :dictionaries="enumDictionaries"
                      dictionary="browser.downloadStatus"
                      :value="item.status"
                      :unavailable-label="t('enumUnavailable')"
                    />
                  </td>
                  <td class="tabular-cell">
                    {{ formatters.formatDateTime(item.createdAt) }}
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        :disabled="item.status === 'downloading' || item.status === 'failed'"
                        @click="exportQuarantinedDownload(item)"
                      >
                        {{ t("actionExportDownload") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
        <EmptyState
          v-else
          icon="lucide:inbox"
          :title="t('downloadsEmptyTitle')"
          :description="t('downloadsEmptyDesc')"
        />
      </div>
      <!-- SECTION 5: Bookmarks -->
      <div v-else class="section-page">
        <div v-if="filteredBookmarks.length > 0" class="data-card">
          <div class="table-scroll">
            <table class="fluent-table">
              <thead>
                <tr>
                  <th>{{ t("colBookmarkTitle") }}</th>
                  <th>{{ t("colBookmarkUrl") }}</th>
                  <th>{{ t("colCreatedAt") }}</th>
                  <th>{{ t("colActions") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="bm in filteredBookmarks" :key="bm.id">
                  <td class="cell-strong">{{ bm.title }}</td>
                  <td class="mono-cell">{{ bm.url }}</td>
                  <td class="tabular-cell">
                    {{ formatters.formatDateTime(bm.createdAt) }}
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        @click="openUrlInActiveOrNewSession(bm.url)"
                      >
                        {{ t("actionOpenInBrowser") }}
                      </button>
                      <button
                        type="button"
                        class="table-row-action"
                        @click="copyUrlToHostClipboard(bm.url)"
                      >
                        {{ t("actionCopyUrl") }}
                      </button>
                      <button
                        type="button"
                        class="table-row-action is-danger"
                        @click="confirmDeleteBookmark(bm)"
                      >
                        {{ t("actionDelete") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
        <EmptyState
          v-else
          icon="lucide:bookmark"
          :title="t('bookmarksEmptyTitle')"
          :description="t('bookmarksEmptyDesc')"
        >
          <button type="button" class="button primary" @click="openAddBookmarkModal">
            <AppIcon name="lucide:plus" :size="14" />
            <span>{{ t("addBookmarkBtn") }}</span>
          </button>
        </EmptyState>
      </div>
    </BrowserManager>
  </AppSinglePageLayout>
  <BrowserFilePicker
    :client="client"
    v-if="activeSession?.pickerId && !managing && !scoutActive"
    :key="activeSession.id + activeSession.pickerId"
    :session-id="activeSession.id"
    :request="activeSession.pickerId"
    :multiple="!!activeSession.pickerMultiple"
    @completed="viewport?.focusImeTextarea()"
  />
  <!-- Create Profile Vault Modal -->
  <FormModal
    :open="createProfileModalOpen"
    :title="t('createProfileModalTitle')"
    :busy="createProfileBusy"
    :busy-text="t('workingBusy')"
    :confirm-text="t('createProfileConfirm')"
    :maximizable="false"
    @cancel="createProfileModalOpen = false"
    @reset="resetProfileDraft"
    @confirm="submitCreateProfile"
  >
    <div class="form-stack">
      <label class="field">
        <span class="field-label">{{ t("fieldProfileName") }}</span>
        <input
          v-model="profileDraft.name"
          type="text"
          class="fluent-input"
          :placeholder="t('fieldProfileNamePlaceholder')"
          maxlength="64"
        />
      </label>
      <label class="field">
        <span class="field-label">{{ t("fieldProfileKind") }}</span>
        <select v-model="profileDraft.kind" class="fluent-select">
          <option value="anonymous">{{ t("profileKindAnonymous") }}</option>
          <option value="authenticated">{{ t("profileKindAuthenticated") }}</option>
        </select>
      </label>
      <div class="field">
        <SquareSwitch v-model="profileDraft.useProxy" :label="t('fieldBindProxySwitch')" />
      </div>
      <label v-if="profileDraft.useProxy" class="field">
        <span class="field-label">{{ t("fieldProxyUrl") }}</span>
        <input
          v-model="profileDraft.upstreamProxyUrl"
          type="text"
          class="fluent-input is-mono"
          :placeholder="t('fieldProxyUrlPlaceholder')"
        />
      </label>
      <div class="field">
        <SquareSwitch v-model="profileDraft.autoLaunch" :label="t('fieldAutoLaunchSwitch')" />
      </div>
    </div>
  </FormModal>
  <!-- Add Bookmark Modal -->
  <FormModal
    :open="bookmarkModalOpen"
    :title="t('addBookmarkModalTitle')"
    :busy="bookmarkBusy"
    :busy-text="t('workingBusy')"
    :confirm-text="t('addBookmarkConfirm')"
    :maximizable="false"
    @cancel="bookmarkModalOpen = false"
    @reset="resetBookmarkDraft"
    @confirm="submitAddBookmark"
  >
    <div class="form-stack">
      <label class="field">
        <span class="field-label">{{ t("fieldBookmarkTitle") }}</span>
        <input
          v-model="bookmarkDraft.title"
          type="text"
          class="fluent-input"
          :placeholder="t('fieldBookmarkTitlePlaceholder')"
          maxlength="120"
        />
      </label>
      <label class="field">
        <span class="field-label">{{ t("fieldBookmarkUrl") }}</span>
        <input
          v-model="bookmarkDraft.url"
          type="text"
          class="fluent-input is-mono"
          :placeholder="t('urlPlaceholder')"
        />
      </label>
    </div>
  </FormModal>
</template>
