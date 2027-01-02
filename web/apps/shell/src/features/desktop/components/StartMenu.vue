<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  ChevronDown,
  Ellipsis,
  LayoutGrid,
  LockKeyhole,
  Pin,
  Search,
  Settings,
  UserRound,
  X,
} from "lucide-vue-next";
import type { AppManifest } from "@desktop/core";
import AppIcon from "@desktop/ui/AppIcon.vue";
import { isGraphicAppIcon } from "@desktop/ui/appIcons";
import type { CurrentUser } from "../../auth/types";
import { getShellLabels } from "../../settings/i18n";
import { buildStartMenu, filterStartMenu } from "../menu";
import { vInteractive } from "@desktop/ui/interaction";
import { appIconStyle } from "@desktop/ui/appAppearance";
import { requestBlob } from "../../auth/api";

const props = defineProps<{
  apps: AppManifest[];
  shortcutAppIds: string[];
  badges: Record<string, number>;
  user?: CurrentUser;
  isHighestAdministrator?: boolean;
}>();
const avatarUrl = ref("");
watch(
  [() => props.user?.id, () => props.user?.hasAvatar] as const,
  ([id, hasAvatar], _previous, onCleanup) => {
    const controller = new AbortController();
    let objectUrl = "";
    avatarUrl.value = "";
    onCleanup(() => {
      controller.abort();
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      avatarUrl.value = "";
    });
    if (!id || hasAvatar === false) return;
    void requestBlob("/api/auth/avatar", { signal: controller.signal }, "image/png,image/jpeg")
      .then((blob) => {
        if (controller.signal.aborted) return;
        objectUrl = URL.createObjectURL(blob);
        avatarUrl.value = objectUrl;
      })
      .catch(() => {
        // 没有头像或读取失败时保留姓名首字母, 不显示失效图片
      });
  },
  { immediate: true },
);
const emit = defineEmits<{
  open: [app: AppManifest];
  pin: [app: AppManifest];
  newTab: [];
  profile: [];
  settings: [];
  lock: [];
  close: [];
}>();
const query = ref("");
const selected = ref("");
const searchInput = ref<HTMLInputElement>();
const categoryNav = ref<HTMLElement>();
const categoryMeasure = ref<HTMLElement>();
const visibleCategoryCount = ref(Number.MAX_SAFE_INTEGER);
const overflowButtonWidth = ref(0);
const overflowOpen = ref(false);
const groups = computed(() => buildStartMenu(props.apps));
const appCount = computed(() =>
  groups.value.reduce(
    (count, group) =>
      count + group.sections.reduce((total, section) => total + section.apps.length, 0),
    0,
  ),
);
const searched = computed(() => filterStartMenu(groups.value, query.value));
const displayed = computed(() =>
  query.value.trim() || !selected.value
    ? searched.value
    : searched.value.filter((group) => group.key === selected.value),
);
const visibleGroups = computed(() => groups.value.slice(0, visibleCategoryCount.value));
const overflowGroups = computed(() => groups.value.slice(visibleCategoryCount.value));
const selectedOverflowGroup = computed(() =>
  overflowGroups.value.find((group) => group.key === selected.value),
);
const labels = computed(() => getShellLabels(props.user?.preferredLocale));
const overflowLabel = computed(
  () => selectedOverflowGroup.value?.name ?? labels.value.moreCategories,
);
const displayName = computed(
  () => props.user?.displayName || props.user?.username || labels.value.defaultUser,
);
const initial = computed(() => displayName.value.slice(0, 1).toUpperCase());
const role = computed(() =>
  props.isHighestAdministrator ? labels.value.adminRole : labels.value.userRole,
);
const badgeText = (count: number) => (count > 99 ? "99+" : String(count));
const badge = (appId: string) => props.badges[appId] ?? 0;
const isPinned = (appId: string) => props.shortcutAppIds.includes(appId);
function select(key: string) {
  selected.value = key;
  query.value = "";
  closeOverflow();
}
function open(app: AppManifest) {
  emit("open", app);
  emit("close");
}
function measureCategories() {
  const nav = categoryNav.value;
  const measure = categoryMeasure.value;
  if (!nav || !measure) return;
  const sizes = new Map(
    Array.from(measure.querySelectorAll<HTMLElement>("[data-category-size]")).map((element) => [
      element.dataset.categorySize ?? "",
      element.getBoundingClientRect().width,
    ]),
  );
  const allWidth = sizes.get("all") ?? 0;
  const groupWidths = groups.value.map((group) => sizes.get(group.key) ?? 0);
  const gap = Number.parseFloat(getComputedStyle(nav).columnGap) || 0;
  const requiredWidth =
    allWidth + groupWidths.reduce((total, width) => total + width, 0) + gap * groups.value.length;
  if (requiredWidth <= nav.clientWidth) {
    visibleCategoryCount.value = groups.value.length;
    overflowButtonWidth.value = 0;
    overflowOpen.value = false;
    return;
  }
  const maximumTriggerWidth = Math.max(84, Math.min(148, nav.clientWidth * 0.34));
  const triggerWidth = Math.min(
    maximumTriggerWidth,
    Math.max(sizes.get("overflow") ?? 0, ...groupWidths.map((width) => width + 20)),
  );
  let usedWidth = allWidth + gap + triggerWidth;
  let count = 0;
  for (const width of groupWidths) {
    if (usedWidth + gap + width > nav.clientWidth) break;
    usedWidth += gap + width;
    count += 1;
  }
  visibleCategoryCount.value = count;
  overflowButtonWidth.value = triggerWidth;
}
function handleOverflowFocusOut(event: FocusEvent) {
  const next = event.relatedTarget;
  if (!(next instanceof Node) || !(event.currentTarget as HTMLElement).contains(next))
    closeOverflow();
}
let overflowCloseTimer: ReturnType<typeof setTimeout> | undefined;
function openOverflow() {
  if (overflowCloseTimer) clearTimeout(overflowCloseTimer);
  overflowCloseTimer = undefined;
  overflowOpen.value = true;
}
function closeOverflow() {
  if (overflowCloseTimer) clearTimeout(overflowCloseTimer);
  overflowCloseTimer = undefined;
  overflowOpen.value = false;
}
function scheduleOverflowClose() {
  if (overflowCloseTimer) clearTimeout(overflowCloseTimer);
  overflowCloseTimer = setTimeout(closeOverflow, 240);
}
let categoryResizeObserver: ResizeObserver | undefined;
watch(
  groups,
  (next) => {
    if (selected.value && !next.some((group) => group.key === selected.value)) selected.value = "";
    void nextTick(measureCategories);
  },
  { flush: "post" },
);
onMounted(() => {
  searchInput.value?.focus();
  categoryResizeObserver = new ResizeObserver(measureCategories);
  if (categoryNav.value) categoryResizeObserver.observe(categoryNav.value);
  void nextTick(measureCategories);
});
onBeforeUnmount(() => {
  categoryResizeObserver?.disconnect();
  if (overflowCloseTimer) clearTimeout(overflowCloseTimer);
});
</script>

<template>
  <section class="start-menu" aria-label="开始菜单" @keydown.esc.stop="emit('close')">
    <aside class="start-account">
      <button
        type="button"
        class="account-profile"
        data-testid="start-menu-profile-card"
        @click="emit('profile')"
      >
        <span class="account-avatar">
          <img v-if="avatarUrl" :src="avatarUrl" alt="我的头像" @error="avatarUrl = ''" />
          <span v-else aria-hidden="true">{{ initial }}</span>
        </span>
        <strong>{{ displayName }}</strong>
        <span class="account-role">{{ role }}</span>
        <span v-if="user" class="account-username"
          >@{{ user.username
          }}<template v-if="user.linuxUid !== undefined"> · UID {{ user.linuxUid }}</template></span
        >
        <span v-if="user?.email" class="account-email">{{ user.email }}</span>
      </button>
      <div class="account-actions">
        <button type="button" data-testid="start-menu-profile" @click="emit('profile')">
          <UserRound :size="18" />{{ labels.profile }}
        </button>
        <button type="button" data-testid="start-menu-settings" @click="emit('settings')">
          <Settings :size="18" />{{ labels.settings }}
        </button>
        <button type="button" data-testid="start-menu-lock" @click="emit('lock')">
          <LockKeyhole :size="18" />{{ labels.lock }}
        </button>
      </div>
    </aside>
    <div class="start-content">
      <header class="start-heading">
        <strong>{{ labels.applications }}</strong>
        <button type="button" class="button" @click="emit('newTab')">
          {{ labels.newBrowserTab }}
        </button>
        <button
          type="button"
          class="icon-button"
          :aria-label="labels.closeStartMenu"
          @click="emit('close')"
        >
          <X :size="18" />
        </button>
      </header>
      <label class="start-search"
        ><Search :size="18" /><input
          ref="searchInput"
          v-model="query"
          :aria-label="labels.searchLabel"
          :placeholder="labels.searchPlaceholder" /><button
          v-if="query"
          type="button"
          :aria-label="labels.clearSearch"
          @click="query = ''"
        >
          <X :size="14" /></button
      ></label>
      <div class="start-browser">
        <nav ref="categoryNav" class="start-categories" aria-label="应用分类">
          <button
            type="button"
            :class="{ active: !selected }"
            :aria-pressed="!selected"
            @click="select('')"
          >
            <LayoutGrid :size="16" /><span>{{ labels.allApps }}</span
            ><span class="category-count">{{ appCount }}</span>
          </button>
          <button
            v-for="group in visibleGroups"
            :key="group.key"
            type="button"
            :class="{ active: selected === group.key }"
            :aria-pressed="selected === group.key"
            @click="select(group.key)"
          >
            <AppIcon :name="group.icon" :size="16" /><span>{{ group.name }}</span>
          </button>
          <div
            v-if="overflowGroups.length"
            class="category-overflow"
            @mouseenter="openOverflow"
            @mouseleave="scheduleOverflowClose"
            @focusin="openOverflow"
            @focusout="handleOverflowFocusOut"
          >
            <button
              type="button"
              class="category-overflow-trigger"
              :class="{ active: selectedOverflowGroup }"
              :style="{ width: `${overflowButtonWidth}px` }"
              aria-haspopup="menu"
              :aria-expanded="overflowOpen"
              aria-controls="start-overflow-categories"
              data-testid="category-overflow"
              @click="openOverflow"
              @keydown.down.prevent="openOverflow"
              @keydown.esc.stop="closeOverflow"
            >
              <AppIcon v-if="selectedOverflowGroup" :name="selectedOverflowGroup.icon" :size="16" />
              <Ellipsis v-else :size="16" />
              <span class="category-label">{{ overflowLabel }}</span>
              <ChevronDown :size="14" class="category-chevron" />
            </button>
            <div
              v-if="overflowOpen"
              id="start-overflow-categories"
              class="category-overflow-menu"
              role="menu"
              aria-label="更多分类"
            >
              <button
                v-for="group in overflowGroups"
                :key="group.key"
                type="button"
                role="menuitem"
                :class="{ active: selected === group.key }"
                @click="select(group.key)"
              >
                <AppIcon :name="group.icon" :size="16" /><span>{{ group.name }}</span>
              </button>
            </div>
          </div>
          <div ref="categoryMeasure" class="category-measure" aria-hidden="true" inert>
            <button type="button" data-category-size="all">
              <LayoutGrid :size="16" /><span>{{ labels.allApps }}</span
              ><span class="category-count">{{ appCount }}</span>
            </button>
            <button
              v-for="group in groups"
              :key="group.key"
              type="button"
              :data-category-size="group.key"
            >
              <AppIcon :name="group.icon" :size="16" /><span>{{ group.name }}</span>
            </button>
            <button type="button" data-category-size="overflow">
              <Ellipsis :size="16" /><span>{{ labels.moreCategories }}</span
              ><ChevronDown :size="14" />
            </button>
          </div>
        </nav>
        <div class="start-apps">
          <p v-if="!displayed.length" class="start-empty">
            {{ query ? labels.emptySearch : labels.emptyApps }}
          </p>
          <section
            v-for="group in displayed"
            :key="group.key"
            class="start-group"
            :aria-label="group.name"
          >
            <h2>{{ group.name }}</h2>
            <section v-for="section in group.sections" :key="section.key" class="start-section">
              <h3 v-if="section.key !== group.key">{{ section.name }}</h3>
              <div v-for="app in section.apps" :key="app.id" class="start-app-row">
                <button
                  v-interactive
                  type="button"
                  class="start-app"
                  :data-app-id="app.id"
                  @click="open(app)"
                >
                  <span
                    class="small-app-icon"
                    :class="{
                      'is-graphic': isGraphicAppIcon({
                        name: app.icon,
                        appId: app.id,
                        src: app.iconUrl,
                      }),
                      'has-custom-bg': Boolean(app.iconBackground),
                    }"
                    :style="appIconStyle(app.icon, app.iconBackground)"
                    ><AppIcon
                      :app-id="app.id"
                      :name="app.icon"
                      :src="app.iconUrl"
                      :frameless="Boolean(app.iconBackground)"
                      :size="
                        isGraphicAppIcon({ name: app.icon, appId: app.id, src: app.iconUrl })
                          ? 36
                          : 22
                      "
                    /><span v-if="badge(app.id)" class="menu-badge">{{
                      badgeText(badge(app.id))
                    }}</span></span
                  >
                  <span class="start-app-copy"
                    ><strong>{{ app.name }}</strong
                    ><small>{{ app.description }}</small></span
                  >
                </button>
                <button
                  type="button"
                  class="start-pin"
                  :aria-label="
                    isPinned(app.id) ? `${app.name} 已在桌面` : `固定 ${app.name} 到桌面`
                  "
                  :disabled="isPinned(app.id)"
                  @click="emit('pin', app)"
                >
                  <svg
                    v-if="isPinned(app.id)"
                    class="start-pin-filled"
                    data-icon="pin-filled"
                    viewBox="0 0 24 24"
                    aria-hidden="true"
                  >
                    <path d="M16 12V4h1V2H7v2h1v8l-2 2v2h5v6h2v-6h5v-2l-2-2Z" />
                  </svg>
                  <Pin v-else :size="14" />
                </button>
              </div>
            </section>
          </section>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.start-menu {
  position: fixed;
  left: 12px;
  bottom: 48px;
  z-index: 10001;
  display: grid;
  grid-template-columns: 180px minmax(0, 1fr);
  width: min(780px, calc(100vw - 24px));
  height: min(550px, calc(100dvh - 70px));
  padding: 0;
  overflow: hidden;
  color: var(--text);
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  box-shadow: var(--shadow-elevated);
}
.start-account {
  display: flex;
  flex-direction: column;
  min-width: 0;
  padding: 22px 12px 12px;
  background: linear-gradient(165deg, var(--surface-muted), var(--surface-subtle));
  border-right: 1px solid var(--border);
}
.account-profile {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
  width: 100%;
  min-width: 0;
  padding: 8px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: inherit;
  text-align: left;
  cursor: pointer;
}
.account-profile:hover {
  background: var(--control-hover);
}
.account-avatar {
  overflow: hidden;
  display: grid;
  width: 44px;
  height: 44px;
  margin-bottom: 6px;
  place-items: center;
  border-radius: 999px;
  background: linear-gradient(
    140deg,
    color-mix(in srgb, var(--accent) 82%, var(--accent-shade)),
    var(--accent)
  );
  color: var(--on-accent);
  font-size: 20px;
  font-weight: 600;
}
.account-avatar img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
}
.account-profile strong {
  max-width: 100%;
  overflow-wrap: anywhere;
  color: var(--text-strong);
  font-size: 15px;
}
.account-role {
  font-size: 12px;
  color: var(--accent-text);
}
.account-username,
.account-email {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  color: var(--text-muted);
}
.account-actions {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin-top: auto;
  padding-top: 20px;
}
.account-actions button {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 36px;
  padding: 0 10px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1;
  text-align: left;
  transition:
    background-color var(--motion-fast, 120ms)
      var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1)),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
}
.account-actions button > svg {
  display: block;
  flex: none;
}
.account-actions button:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.start-content {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  padding: 20px;
}
.start-heading {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 12px;
  color: var(--text-strong);
}
.start-heading strong {
  margin-right: auto;
  font-size: 15px;
}
.start-search {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  margin-bottom: 16px;
  padding: 8px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text-subtle);
}
.start-search input {
  min-width: 0;
  width: 100%;
  padding: 0;
  border: 0;
  outline: none;
  background: transparent;
  color: var(--text);
  font-size: 13px;
}
.start-search input::placeholder {
  color: var(--text-subtle);
}
.start-search:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.start-search input:focus-visible {
  box-shadow: none;
}
.start-search button,
.icon-button {
  display: grid;
  place-items: center;
  padding: 4px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
}
.start-search button:hover,
.icon-button:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.start-browser {
  display: grid;
  grid-template-rows: auto minmax(0, 1fr);
  gap: 12px;
  flex: 1;
  min-height: 0;
}
.start-categories {
  position: relative;
  display: flex;
  flex-wrap: nowrap;
  align-items: center;
  gap: 6px;
  overflow: visible;
  min-width: 0;
  padding-bottom: 10px;
  border-bottom: 1px solid var(--border);
}
.start-categories button {
  display: flex;
  align-items: center;
  gap: 7px;
  flex: none;
  max-width: 100%;
  min-height: 34px;
  padding: 6px 10px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  text-align: left;
  font-size: 12px;
  transition:
    background-color var(--motion-fast, 120ms)
      var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1)),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
}
.start-categories button span {
  white-space: nowrap;
}
.start-categories button svg {
  flex: none;
}
.start-categories .category-count {
  flex: none;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent-text);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
}
.start-categories button.active {
  background: var(--accent-soft);
  color: var(--accent-text);
  box-shadow: inset 0 -2px var(--accent);
}
.start-categories button:hover,
.start-app-row:hover {
  background: var(--control-hover);
}
.category-overflow {
  position: relative;
  flex: none;
}
.start-categories .category-overflow-trigger {
  min-width: 84px;
  max-width: 148px;
}
.category-label {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
}
.category-chevron {
  margin-left: auto;
}
.category-overflow-menu {
  position: absolute;
  top: calc(100% + 6px);
  right: 0;
  z-index: 3;
  display: grid;
  min-width: 184px;
  max-height: 280px;
  padding: 6px;
  overflow-y: auto;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  background: var(--surface-elevated);
  box-shadow: var(--shadow-elevated);
}
.start-categories .category-overflow-menu button {
  width: 100%;
  min-height: 34px;
}
.category-measure {
  position: fixed;
  top: -10000px;
  left: -10000px;
  display: flex;
  gap: 6px;
  width: max-content;
  visibility: hidden;
  pointer-events: none;
}
.start-categories .category-measure button {
  max-width: none;
}
.start-apps {
  overflow-y: auto;
  min-height: 0;
  padding: 0 2px 12px 0;
}
.start-group + .start-group {
  margin-top: 20px;
}
.start-group h2 {
  margin: 1px 0 10px;
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
}
.start-section h3 {
  margin: 12px 0 5px;
  color: var(--text-muted);
  font-size: 12px;
  font-weight: 500;
}
.start-app-row {
  display: flex;
  align-items: center;
  gap: 4px;
  border-radius: 6px;
  transition: background-color var(--motion-fast, 120ms)
    var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
}
.start-app {
  display: flex;
  align-items: center;
  gap: 10px;
  flex: 1;
  min-width: 0;
  padding: 8px 6px;
  border: 0;
  background: transparent;
  color: inherit;
  text-align: left;
}
.small-app-icon {
  position: relative;
  display: grid;
  flex: none;
  width: 36px;
  height: 36px;
  place-items: center;
  border-radius: 8px;
  background: linear-gradient(145deg, var(--app-start, #60b7ff), var(--app-end, #0067c0));
  box-shadow: inset 0 1px 0 rgb(255 255 255 / 26%);
  color: #f5faff;
}
.small-app-icon.is-graphic:not(.has-custom-bg) {
  background: transparent;
  box-shadow: none;
}
.small-app-icon.is-graphic > .mistyberry-app-icon {
  width: 100%;
  height: 100%;
  border-radius: 8px;
}
.start-app-copy {
  min-width: 0;
}
.start-app strong,
.start-app small {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.start-app strong {
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 500;
}
.start-app small {
  margin-top: 2px;
  color: var(--text-muted);
  font-size: 12px;
}
.start-pin {
  display: grid;
  flex: none;
  width: 28px;
  height: 28px;
  place-items: center;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
}
.start-pin:disabled {
  color: var(--accent-text);
}
.start-pin-filled {
  width: 17px;
  height: 17px;
  fill: currentColor;
}
.start-pin:hover {
  background: var(--control-hover);
}
.menu-badge {
  position: absolute;
  top: -5px;
  right: -6px;
  min-width: 17px;
  height: 17px;
  padding: 0 4px;
  border-radius: 999px;
  background: var(--danger-solid, #c42b1c);
  color: var(--on-danger, #ffffff);
  font-size: 10px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  line-height: 17px;
  text-align: center;
}
.start-empty {
  padding: 24px 4px;
  color: var(--text-muted);
  font-size: 12px;
}
button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
@media (max-width: 600px) {
  .start-menu {
    grid-template-columns: 125px minmax(0, 1fr);
  }
  .start-account {
    padding: 18px 6px 10px;
  }
  .start-content {
    padding: 12px 8px;
  }
  .start-browser {
    grid-template-columns: 1fr;
    gap: 8px;
  }
  .start-categories {
    gap: 4px;
  }
  .start-categories .category-count {
    display: none;
  }
}
@media (prefers-reduced-motion: reduce) {
  .account-actions button,
  .start-categories button,
  .start-app-row {
    transition: none;
  }
}
</style>
