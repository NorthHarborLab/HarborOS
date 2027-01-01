<script setup lang="ts">
import {
  AppIcon,
  AppPageTransition,
  AppSidebarLayout,
  EmptyState,
  EnumTag,
  FormModal,
  SearchBox,
  SquareSwitch,
  copyTextToClipboard,
  createFallbackUuid,
  useAppFeedback,
  useAppLoading,
  useDesktopFormatters,
  useHarborDesktop,
  useWindowIntent,
  type AppNavItem,
} from "@harbor/desktop-sdk";
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import { createBrowserApi } from "./api";
import { buildViewportStreamMessage } from "./viewportProtocol";
import ScoutPod from "./components/ScoutPod.vue";
import BrowserViewportCanvas from "./components/BrowserViewportCanvas.vue";
import { createBrowserEnumDictionaries, t } from "./i18n";
import {
  classifyUrlSecurity,
  isIntranetGrantExpired,
  normalizeNavigableUrl,
  parseBrowserIntentEnvelope,
  parseBrowserLaunchIntent,
  resolveCoBrowseMode,
  validateIntranetGrantDraft,
  validateUpstreamProxyUrl,
} from "./security";
import type {
  BrowserBookmark,
  BrowserEngine,
  BrowserDownload,
  BrowserDownloadsSnapshot,
  BrowserIntranetGrant,
  BrowserLaunchIntent,
  BrowserProfile,
  BrowserProfileKind,
  BrowserSectionId,
  BrowserSession,
  BrowserTab,
} from "./types";

const { client, isWidget, isReady, params } = useHarborDesktop();
const feedback = useAppFeedback(client);
// 首次状态请求与后续刷新共用 withLoading, 避免留下无人释放的初始计数。
const appLoading = useAppLoading({ delayMs: 100 });
const formatters = useDesktopFormatters();
const enumDictionaries = createBrowserEnumDictionaries();
const api = createBrowserApi(client.appBackend);

const shareOnly = computed(() => params?.value?.intent === "mobile-share");
const activeSection = ref<BrowserSectionId>("live");
const sidebarCollapsed = ref(false);

const profiles = ref<BrowserProfile[]>([]);
const sessions = ref<BrowserSession[]>([]);
const bookmarks = ref<BrowserBookmark[]>([]);
const intranetGrants = ref<BrowserIntranetGrant[]>([]);
const runtimeAvailable = ref(true);
const engine = ref<BrowserEngine>("native");
const savingEngine = ref(false);
const isDesktop = computed(() => activeSession.value?.engine === "selkies");

async function selectEngine(event: Event): Promise<void> {
  const select = event.target as HTMLSelectElement;
  await saveEngine(select.value === "selkies" ? "selkies" : "native");
  select.value = engine.value;
}

async function saveEngine(value: BrowserEngine): Promise<void> {
  if (savingEngine.value) return;
  savingEngine.value = true;
  try {
    if (value === "selkies") {
      const status = await client.sudo.requestElevation(t("engineElevation"));
      if (!status.elevated) return;
    }
    await api.setEngine(value);
    engine.value = value;
    await feedback.tip.success(t("engineSaved"));
  } catch (error) {
    await feedback.notifyError(error, t("engineFailed"));
  } finally {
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
const pasteModalOpen = ref(false);
const pasteBusy = ref(false);
const pasteText = ref("");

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

const intranetModalOpen = ref(false);
const intranetBusy = ref(false);
const intranetDraft = reactive({
  profileId: "",
  hostOrCidr: "",
  allowedPortsText: "80, 443",
  ttlMinutes: 30,
  reason: "",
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

const activeIntranetGrantsCount = computed(
  () => intranetGrants.value.filter((g) => !isIntranetGrantExpired(g)).length,
);

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "live",
    label: t("navLive"),
    icon: "lucide:globe",
    badge: sessions.value.length > 0 ? sessions.value.length : undefined,
  },
  { id: "scout", label: t("navScout"), icon: "lucide:compass" },
  {
    id: "profiles",
    label: t("navProfiles"),
    icon: "lucide:shield",
    badge: profiles.value.length > 0 ? profiles.value.length : undefined,
  },
  {
    id: "downloads",
    label: t("navDownloads"),
    icon: "lucide:download",
    badge:
      downloadsSnapshot.value.items.length > 0 ? downloadsSnapshot.value.items.length : undefined,
  },
  {
    id: "intranet",
    label: t("navIntranet"),
    icon: "lucide:network",
    badge: activeIntranetGrantsCount.value > 0 ? activeIntranetGrantsCount.value : undefined,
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
  classifyUrlSecurity(
    activeSession.value?.currentUrl ?? "",
    activeSession.value,
    intranetGrants.value,
  ),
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
  activeSection.value = "live";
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

const compactActions = computed(() => [
  {
    icon: "lucide:copy",
    label: t("copyUrl"),
    run: () => activeSession.value && copyUrlToHostClipboard(activeSession.value.currentUrl),
  },
  {
    icon: "lucide:star",
    label: activeBookmarkMatch.value ? t("toggleBookmarkRemove") : t("toggleBookmarkAdd"),
    run: toggleCurrentPageBookmark,
  },
  { icon: "lucide:clipboard-paste", label: t("explicitPasteBtn"), run: openExplicitPasteModal },
  ...(scoutActive.value
    ? []
    : [{ icon: "lucide:upload", label: t("uploadFileBtn"), run: triggerGrantedFileUpload }]),
]);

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
      intranetGrants.value = snapshot.intranetGrants;
      engine.value = snapshot.engine ?? "native";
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
  const area = workspace.value;
  if (!area?.clientWidth || !area.clientHeight) {
    return {};
  }
  const { width, height } = buildViewportStreamMessage(area.clientWidth, area.clientHeight);
  return { viewportWidth: width, viewportHeight: height };
}

async function quickLaunchAnonymousSession(initialUrl?: string): Promise<void> {
  await appLoading.withLoading(async () => {
    try {
      const anonProfile = await ensureAnonymousProfile();
      const created = await api.launchSession({
        profileId: anonProfile.id,
        ...(initialUrl ? { initialUrl } : {}),
        ...initialViewport(),
      });
      upsertSession(created);
      activeSessionId.value = created.id;
      downloadsSessionId.value = created.id;
      activeSection.value = "live";
      await feedback.tip.success(t("sessionLaunchedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("loadingState"));
}

async function launchProfileSession(profile: BrowserProfile, initialUrl?: string): Promise<void> {
  const existing = sessions.value.find((s) => s.profileId === profile.id);
  if (existing && !initialUrl) {
    activeSessionId.value = existing.id;
    activeSection.value = "live";
    return;
  }
  await appLoading.withLoading(async () => {
    try {
      const created = await api.launchSession({
        profileId: profile.id,
        ...(initialUrl ? { initialUrl } : {}),
        ...initialViewport(),
      });
      upsertSession(created);
      activeSessionId.value = created.id;
      downloadsSessionId.value = created.id;
      activeSection.value = "live";
      await feedback.tip.success(t("sessionLaunchedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("loadingState"));
}

async function openUrlInActiveOrNewSession(rawUrl: string): Promise<void> {
  const normalized = normalizeNavigableUrl(rawUrl);
  if (!normalized) {
    await feedback.tip.warning(t("invalidUrlTip"));
    return;
  }
  if (!activeSession.value) {
    await quickLaunchAnonymousSession(normalized);
    return;
  }
  activeSection.value = "live";
  try {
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

async function confirmCloseActiveSession(): Promise<void> {
  const session = activeSession.value;
  if (!session) {
    return;
  }
  const confirmed = await confirmDangerAction(
    t("closeSessionConfirmTitle"),
    t("closeSessionConfirmBody", {
      name: session.profileName || session.id,
    }),
    t("closeSession"),
  );
  if (!confirmed) {
    return;
  }
  await appLoading.withLoading(async () => {
    try {
      await api.closeSession(session.id);
      sessions.value = sessions.value.filter((s) => s.id !== session.id);
      activeSessionId.value = sessions.value[0]?.id ?? "";
      downloadsSessionId.value = activeSessionId.value;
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

function openExplicitPasteModal(): void {
  pasteText.value = "";
  pasteModalOpen.value = true;
}

async function submitExplicitPaste(): Promise<void> {
  const session = activeSession.value;
  if (!session || !pasteText.value) {
    return;
  }
  pasteBusy.value = true;
  try {
    const updated = await api.performAction(session.id, {
      action: "paste",
      text: pasteText.value,
    });
    upsertSession(updated);
    pasteModalOpen.value = false;
    pasteText.value = "";
    await feedback.tip.success(t("explicitPasteDoneTip"));
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    pasteBusy.value = false;
  }
}

async function triggerGrantedFileUpload(): Promise<void> {
  const session = activeSession.value;
  if (!session) {
    return;
  }
  try {
    const picked = await client.dialogs.openFile({
      title: t("uploadDialogTitle"),
    });
    if (!picked || !picked.grantToken) {
      return;
    }
    const uploaded = await api.uploadGrantedFile(session.id, picked.grantToken);
    await feedback.tip.success(t("uploadSuccessTip", { name: uploaded.fileName || picked.name }));
  } catch (error) {
    await feedback.notifyError(error, t("uploadFailedTip"));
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

async function toggleCurrentPageBookmark(): Promise<void> {
  const session = activeSession.value;
  if (!session || !session.currentUrl || session.currentUrl === "about:blank") {
    return;
  }
  try {
    if (activeBookmarkMatch.value) {
      const targetId = activeBookmarkMatch.value.id;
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
      intranetGrants.value = intranetGrants.value.filter((item) => item.profileId !== profile.id);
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

// Intranet Access Grants CRUD
function resetIntranetDraft(): void {
  intranetDraft.profileId = activeSession.value?.profileId ?? profiles.value[0]?.id ?? "";
  intranetDraft.hostOrCidr = "";
  intranetDraft.allowedPortsText = "80, 443";
  intranetDraft.ttlMinutes = 30;
  intranetDraft.reason = "";
}

function openIntranetModal(): void {
  resetIntranetDraft();
  intranetModalOpen.value = true;
}

async function submitIntranetGrant(): Promise<void> {
  const validation = validateIntranetGrantDraft({
    profileId: intranetDraft.profileId,
    hostOrCidr: intranetDraft.hostOrCidr,
    allowedPortsText: intranetDraft.allowedPortsText,
    ttlMinutes: Number(intranetDraft.ttlMinutes),
    reason: intranetDraft.reason,
  });
  if (!validation.valid) {
    await feedback.tip.warning(t(validation.reasonKey));
    return;
  }

  intranetBusy.value = true;
  try {
    const created = await api.createIntranetGrant(validation.payload);
    intranetGrants.value = [created, ...intranetGrants.value];
    intranetModalOpen.value = false;
    await feedback.tip.success(t("grantCreatedTip"));
  } catch (error) {
    await feedback.notifyError(error, t("loadStateFailed"));
  } finally {
    intranetBusy.value = false;
  }
}

async function confirmRevokeGrant(grant: BrowserIntranetGrant): Promise<void> {
  const confirmed = await confirmDangerAction(
    t("revokeGrantConfirmTitle"),
    t("revokeGrantConfirmBody", { target: grant.hostOrCidr }),
    t("actionRevokeGrant"),
  );
  if (!confirmed) {
    return;
  }
  await appLoading.withLoading(async () => {
    try {
      await api.revokeIntranetGrant(grant.id);
      intranetGrants.value = intranetGrants.value.filter((item) => item.id !== grant.id);
      await feedback.tip.success(t("grantRevokedTip"));
    } catch (error) {
      await feedback.notifyError(error, t("loadStateFailed"));
    }
  }, t("workingBusy"));
}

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

function resolveProfileName(profileId: string): string {
  return profiles.value.find((p) => p.id === profileId)?.name || profileId;
}

function isProfileRunning(profileId: string): boolean {
  return sessions.value.some((s) => s.profileId === profileId);
}

async function applyBrowserLaunchIntent(intent: BrowserLaunchIntent): Promise<void> {
  if (!isReady.value) {
    pendingLaunchIntent.value = intent;
    return;
  }
  if (intent.kind === "open-url") {
    await openUrlInActiveOrNewSession(intent.url);
    return;
  }
  if (intent.extractedUrl) {
    await openUrlInActiveOrNewSession(intent.extractedUrl);
    return;
  }
  activeSection.value = "live";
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
  if (cmdId === "new-tab") {
    activeSection.value = "live";
    if (activeSession.value && !scoutActive.value) {
      void runToolbarAction("new-tab");
    } else {
      void quickLaunchAnonymousSession();
    }
  } else if (cmdId === "new-anonymous-session") {
    void quickLaunchAnonymousSession();
  }
});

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
    await refreshState(false);
    if (pendingLaunchIntent.value) {
      const queued = pendingLaunchIntent.value;
      pendingLaunchIntent.value = null;
      await applyBrowserLaunchIntent(queued);
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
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
  <AppSidebarLayout
    v-else
    v-model="activeSection"
    v-model:collapsed="sidebarCollapsed"
    :items="navItems"
    :animated="false"
    :content-padding="false"
    :loading="appLoading.visible.value"
    :loading-text="appLoading.text.value"
    :aria-label="t('sidebarAriaLabel')"
    persistence-key="harbor-browser:sidebar"
  >
    <template #toolbar>
      <!-- The live view uses the SDK toolbar for both tabs and navigation. -->
      <div v-if="activeSection === 'live'" class="context-row live-toolbar">
        <div class="context-row__grow">
          <select
            v-if="sessions.length > 0"
            v-model="activeSessionId"
            class="session-picker"
            :title="activeSession?.profileName"
            :aria-label="t('toolbarSessionLabel')"
          >
            <option v-for="sess in sessions" :key="sess.id" :value="sess.id">
              {{ sess.profileName || sess.id }}
            </option>
          </select>

          <div
            v-if="activeSession && !isDesktop"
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
          <span v-if="isDesktop" class="security-card__status">{{ t("selkiesEngine") }}</span>
          <button
            v-if="activeSession && !scoutActive && !isDesktop"
            type="button"
            class="icon-btn"
            :aria-label="t('newTab')"
            :title="t('newTab')"
            @click="runToolbarAction('new-tab')"
          >
            <AppIcon name="lucide:plus" :size="16" />
          </button>
        </div>

        <template v-if="activeSession">
          <div v-if="!isDesktop" class="omnibox-nav-group">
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

          <form v-if="!isDesktop" class="omnibox-form" @submit.prevent="submitOmnibox">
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

          <button
            type="button"
            class="icon-btn more-tools"
            popovertarget="browser-tools"
            :aria-label="t('moreTools')"
            :title="t('moreTools')"
          >
            <AppIcon name="lucide:ellipsis" :size="16" />
          </button>
          <div
            id="browser-tools"
            class="toolbar-popover"
            popover="auto"
            role="group"
            :aria-label="t('moreTools')"
          >
            <button
              v-for="action in compactActions"
              :key="action.icon"
              class="button"
              type="button"
              popovertarget="browser-tools"
              popovertargetaction="hide"
              @click="action.run()"
            >
              <AppIcon :name="action.icon" :size="15" />
              {{ action.label }}
            </button>
          </div>

          <div class="omnibox-tools">
            <button
              type="button"
              class="button compact"
              :title="t('explicitPasteBtn')"
              :aria-label="t('explicitPasteBtn')"
              @click="openExplicitPasteModal"
            >
              <AppIcon name="lucide:clipboard-paste" :size="14" />
              <span>{{ t("explicitPasteBtn") }}</span>
            </button>
            <button
              v-if="!scoutActive"
              type="button"
              class="button compact"
              :title="t('uploadFileBtn')"
              :aria-label="t('uploadFileBtn')"
              @click="triggerGrantedFileUpload"
            >
              <AppIcon name="lucide:upload" :size="14" />
              <span>{{ t("uploadFileBtn") }}</span>
            </button>
          </div>
        </template>

        <div class="context-row__right">
          <div v-if="activeSession" class="cobrowse-cluster" :data-mode="activeCoBrowseMode">
            <EnumTag
              v-if="!activeSession.takeoverActive"
              class="cobrowse-status"
              :dictionaries="enumDictionaries"
              dictionary="browser.cobrowse"
              :value="activeCoBrowseMode"
              :unavailable-label="t('enumUnavailable')"
            />
            <button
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
              type="button"
              class="icon-btn"
              :aria-label="t('closeSession')"
              :title="t('closeSession')"
              @click="confirmCloseActiveSession"
            >
              <AppIcon name="lucide:power" :size="16" />
            </button>
          </div>
          <button
            v-else
            type="button"
            class="button primary compact"
            @click="quickLaunchAnonymousSession()"
          >
            <AppIcon name="lucide:zap" :size="14" />
            <span>{{ t("quickLaunchAnonymous") }}</span>
          </button>
        </div>
      </div>

      <!-- 2. Profiles & Proxy Context Toolbar -->
      <div v-else-if="activeSection === 'profiles'" class="context-row">
        <div class="context-row__grow">
          <button type="button" class="button primary" @click="openCreateProfileModal()">
            <AppIcon name="lucide:plus" :size="14" />
            <span>{{ t("createProfileBtn") }}</span>
          </button>
          <button type="button" class="button" @click="quickLaunchAnonymousSession()">
            <AppIcon name="lucide:zap" :size="14" />
            <span>{{ t("launchQuickAnonBtn") }}</span>
          </button>
        </div>
        <div class="context-row__right">
          <button
            type="button"
            class="button"
            :disabled="appLoading.isLoading.value"
            @click="refreshState(true)"
          >
            <AppIcon name="lucide:refresh-cw" :size="14" />
            <span>{{ t("refresh") }}</span>
          </button>
        </div>
      </div>

      <!-- 3. Quarantined Downloads Context Toolbar -->
      <div v-else-if="activeSection === 'downloads'" class="context-row">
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

      <!-- 4. Intranet Access Grants Context Toolbar -->
      <div v-else-if="activeSection === 'intranet'" class="context-row">
        <div class="context-row__grow">
          <button
            type="button"
            class="button primary"
            :disabled="profiles.length === 0"
            @click="openIntranetModal"
          >
            <AppIcon name="lucide:shield-check" :size="14" />
            <span>{{ t("newIntranetGrantBtn") }}</span>
          </button>
        </div>
        <div class="context-row__right">
          <button
            type="button"
            class="button"
            :disabled="appLoading.isLoading.value"
            @click="refreshState(true)"
          >
            <AppIcon name="lucide:refresh-cw" :size="14" />
            <span>{{ t("refresh") }}</span>
          </button>
        </div>
      </div>

      <div v-else-if="activeSection === 'scout'" class="context-row">
        <AppIcon name="lucide:compass" :size="16" />
        <strong>{{ t("navScout") }}</strong>
        <span class="field-hint">{{ t("scoutIntro") }}</span>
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

    <AppPageTransition :page-key="activeSection" direction="vertical">
      <!-- SECTION 1: Live Browser -->
      <div v-if="activeSection === 'live'" ref="workspace" class="live-workspace">
        <template v-if="activeSession">
          <BrowserViewportCanvas
            :session="activeSession"
            :create-stream-ticket="api.createSessionStreamTicket"
            @session-updated="upsertSession"
            @stream-error="(err) => feedback.tip.error(err.message || t('loadStateFailed'))"
            @auto-takeover="toggleHumanTakeover(true)"
          />
        </template>

        <EmptyState
          v-else
          icon="lucide:globe"
          :title="t('noSessionEmptyTitle')"
          :description="t('noSessionEmptyDesc')"
        >
          <button
            v-if="personalProfiles.length === 0"
            type="button"
            class="button primary"
            @click="openCreateProfileModal('authenticated')"
          >
            <AppIcon name="lucide:lock-keyhole" :size="14" />
            <span>{{ t("createPersonal") }}</span>
          </button>
          <button
            v-else-if="personalProfiles.length === 1"
            type="button"
            class="button primary"
            @click="launchProfileSession(personalProfiles[0]!)"
          >
            <AppIcon name="lucide:lock-keyhole" :size="14" />
            <span>{{ t("resumePersonal", { name: personalProfiles[0]!.name }) }}</span>
          </button>
          <button type="button" class="button" @click="quickLaunchAnonymousSession()">
            <AppIcon name="lucide:zap" :size="14" />
            <span>{{ t("quickLaunchAnonymous") }}</span>
          </button>
          <button type="button" class="button" @click="activeSection = 'profiles'">
            <AppIcon name="lucide:shield" :size="14" />
            <span>{{ t("manageProfilesBtn") }}</span>
          </button>
        </EmptyState>
      </div>

      <ScoutPod
        v-else-if="activeSection === 'scout'"
        :api="api"
        :confirm-danger="confirmDangerAction"
        :page-link="activeSession?.currentUrl"
        @open="showScoutSession"
        @changed="refreshState()"
        @error="(error) => feedback.notifyError(error, t('loadStateFailed'))"
      />
      <!-- SECTION 2: Profiles & Proxy -->
      <div v-else-if="activeSection === 'profiles'" ref="workspace" class="section-page">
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
          <button
            v-if="engine === 'selkies'"
            type="button"
            class="button"
            :disabled="savingEngine"
            @click="saveEngine('selkies')"
          >
            {{ t("engineReauthorize") }}
          </button>
        </div>
        <div class="security-cards-grid">
          <article class="security-card">
            <div class="security-card__top">
              <h2 class="security-card__title">{{ t("securityTierAnonTitle") }}</h2>
              <span class="security-card__status">{{ t("securityTierAnonState") }}</span>
            </div>
            <small>{{ t("securityTierAnonDesc") }}</small>
          </article>

          <article class="security-card">
            <div class="security-card__top">
              <h2 class="security-card__title">{{ t("securityTierAuthTitle") }}</h2>
              <span class="security-card__status">{{ t("securityTierAuthState") }}</span>
            </div>
            <small>{{ t("securityTierAuthDesc") }}</small>
          </article>

          <article class="security-card">
            <div class="security-card__top">
              <h2 class="security-card__title">{{ t("runtimeStatusTitle") }}</h2>
              <span class="security-card__status">
                {{ runtimeAvailable ? t("runtimeReadyBadge") : t("runtimeDegradedBadge") }}
              </span>
            </div>
            <small>{{ runtimeStatusDescription }}</small>
          </article>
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
        </EmptyState>
      </div>

      <!-- SECTION 3: Quarantined Downloads -->
      <div v-else-if="activeSection === 'downloads'" ref="workspace" class="section-page">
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
          <button type="button" class="button primary" @click="quickLaunchAnonymousSession()">
            <AppIcon name="lucide:zap" :size="14" />
            <span>{{ t("quickLaunchAnonymous") }}</span>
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

      <!-- SECTION 4: Intranet Access Grants -->
      <div v-else-if="activeSection === 'intranet'" ref="workspace" class="section-page">
        <article class="security-card">
          <div class="security-card__top">
            <h2 class="security-card__title">{{ t("intranetBaselineTitle") }}</h2>
            <span class="security-card__status">{{ t("intranetBaselineState") }}</span>
          </div>
          <small>{{ t("intranetBaselineDesc") }}</small>
        </article>

        <div v-if="intranetGrants.length > 0" class="data-card">
          <div class="table-scroll">
            <table class="fluent-table">
              <thead>
                <tr>
                  <th>{{ t("colHostOrCidr") }}</th>
                  <th>{{ t("colAllowedPorts") }}</th>
                  <th>{{ t("colProfileName") }}</th>
                  <th>{{ t("colReason") }}</th>
                  <th>{{ t("colExpiresAt") }}</th>
                  <th>{{ t("colStatus") }}</th>
                  <th>{{ t("colActions") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="grant in intranetGrants" :key="grant.id">
                  <td class="mono-cell cell-strong">{{ grant.hostOrCidr }}</td>
                  <td class="mono-cell tabular-cell">
                    {{ grant.allowedPorts.join(", ") }}
                  </td>
                  <td>{{ resolveProfileName(grant.profileId) }}</td>
                  <td>{{ grant.reason }}</td>
                  <td class="tabular-cell">
                    {{ formatters.formatDateTime(grant.expiresAt) }}
                  </td>
                  <td>
                    <EnumTag
                      :dictionaries="enumDictionaries"
                      dictionary="browser.grantStatus"
                      :value="isIntranetGrantExpired(grant) ? 'expired' : 'active'"
                      :unavailable-label="t('enumUnavailable')"
                    />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action is-danger"
                        @click="confirmRevokeGrant(grant)"
                      >
                        {{ t("actionRevokeGrant") }}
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
          icon="lucide:network"
          :title="t('intranetEmptyTitle')"
          :description="t('intranetEmptyDesc')"
        >
          <button
            v-if="profiles.length > 0"
            type="button"
            class="button primary"
            @click="openIntranetModal"
          >
            <AppIcon name="lucide:shield-check" :size="14" />
            <span>{{ t("newIntranetGrantBtn") }}</span>
          </button>
        </EmptyState>
      </div>

      <!-- SECTION 5: Bookmarks -->
      <div v-else ref="workspace" class="section-page">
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
    </AppPageTransition>
  </AppSidebarLayout>

  <!-- Explicit One-Way Paste Modal -->
  <FormModal
    :open="pasteModalOpen"
    :title="t('explicitPasteTitle')"
    :busy="pasteBusy"
    :busy-text="t('workingBusy')"
    :confirm-text="t('explicitPasteConfirm')"
    :confirm-disabled="!pasteText"
    :maximizable="false"
    :show-reset="false"
    @cancel="pasteModalOpen = false"
    @confirm="submitExplicitPaste"
  >
    <div class="form-stack">
      <p class="field-hint">{{ t("explicitPasteDesc") }}</p>
      <label class="field">
        <span class="field-label">{{ t("explicitPasteLabel") }}</span>
        <textarea
          v-model="pasteText"
          class="fluent-textarea"
          :placeholder="t('explicitPastePlaceholder')"
        />
      </label>
    </div>
  </FormModal>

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

  <!-- Issue Intranet Access Grant Modal -->
  <FormModal
    :open="intranetModalOpen"
    :title="t('intranetModalTitle')"
    :busy="intranetBusy"
    :busy-text="t('workingBusy')"
    :confirm-text="t('intranetModalConfirm')"
    :maximizable="false"
    @cancel="intranetModalOpen = false"
    @reset="resetIntranetDraft"
    @confirm="submitIntranetGrant"
  >
    <div class="form-stack">
      <label class="field">
        <span class="field-label">{{ t("fieldBoundProfile") }}</span>
        <select v-model="intranetDraft.profileId" class="fluent-select">
          <option v-for="prof in profiles" :key="prof.id" :value="prof.id">
            {{ prof.name }}
          </option>
        </select>
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldHostOrCidr") }}</span>
        <input
          v-model="intranetDraft.hostOrCidr"
          type="text"
          class="fluent-input is-mono"
          :placeholder="t('fieldHostOrCidrPlaceholder')"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldAllowedPorts") }}</span>
        <input
          v-model="intranetDraft.allowedPortsText"
          type="text"
          class="fluent-input is-mono"
          :placeholder="t('fieldAllowedPortsPlaceholder')"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldTtlMinutes") }}</span>
        <input
          v-model.number="intranetDraft.ttlMinutes"
          type="number"
          min="1"
          max="1440"
          class="fluent-input"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldGrantReason") }}</span>
        <input
          v-model="intranetDraft.reason"
          type="text"
          class="fluent-input"
          :placeholder="t('fieldGrantReasonPlaceholder')"
          maxlength="240"
        />
      </label>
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
