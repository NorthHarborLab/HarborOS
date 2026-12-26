<script setup lang="ts">
import type {
  DesktopMfaEnrollment,
  DesktopNavigationDirection,
  DesktopSelfDevice,
  DesktopSelfService,
  DesktopSelfSession,
  DesktopSelfState,
} from "@desktop/contracts";
import EnumTag from "@desktop/ui/EnumTag.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import { useVbenVxeGrid, type VxeTableGridOptions } from "@desktop/ui/grid";
import { useNavigationHistory } from "@desktop/ui/useNavigationHistory";
import WindowControls from "@desktop/ui/WindowControls.vue";
import { CircleUserRound, RefreshCw } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import type { CurrentUser } from "../auth/types";
import { request } from "../auth/api";
import { createSelfServiceBridge } from "../selfService/bridge";
import { useSudoStore } from "../sudo/store";
import { normalizeLocale, type SupportedLocale } from "../settings/types";
import AccountSecurityPanel from "./AccountSecurityPanel.vue";
import {
  businessToday,
  createSessionStateDictionaries,
  formatDateTimeCell,
  profileError,
  type PersonalDetailsDraft,
  type ProfileSection,
  type TpmStatusSummary,
} from "./definitions";
import MfaEditor from "./MfaEditor.vue";
import NotificationPolicyPanel from "./NotificationPolicyPanel.vue";
import PasswordEditor from "./PasswordEditor.vue";
import PersonalProfilePanel from "./PersonalProfilePanel.vue";
import ProfileEditor from "./ProfileEditor.vue";
import ProfileSidebar from "./ProfileSidebar.vue";
import TelegramBindModal from "./TelegramBindModal.vue";
import "./personalCenter.css";

const props = defineProps<{
  open: boolean;
  user?: CurrentUser;
}>();

const emit = defineEmits<{
  close: [];
  updated: [];
  signedOut: [];
}>();

const sudoStore = useSudoStore();
const locale = computed<SupportedLocale>(() => normalizeLocale(props.user?.preferredLocale));
const en = computed(() => locale.value === "en-US");
const sessionDictionaries = computed(() => createSessionStateDictionaries(locale.value));

const maximized = ref(false);
const section = ref<ProfileSection>("profile");
const policyDirty = ref(false);
const state = ref<DesktopSelfState>();
const tpmStatus = ref<TpmStatusSummary | null>(null);
const avatarUrl = ref("");
const today = ref(businessToday());
const loading = ref(false);
const busy = ref(false);
const sudoBusy = ref(false);
const error = ref("");
const success = ref("");

const profileOpen = ref(false);
const passwordOpen = ref(false);
const mfaOpen = ref(false);
const telegramOpen = ref(false);
const unbindTelegramOpen = ref(false);
const enrollment = ref<DesktopMfaEnrollment>();
const modalError = ref("");

const selfBridge = shallowRef<DesktopSelfService>();
let sessionController: AbortController | undefined;

const sessionColumns = computed<VxeTableGridOptions<DesktopSelfSession>["columns"]>(() => [
  {
    field: "sourceIp",
    title: en.value ? "Source IP" : "来源地址",
    minWidth: 160,
  },
  {
    field: "createdAt",
    title: en.value ? "Created At" : "建立时间",
    minWidth: 165,
    formatter: formatDateTimeCell,
  },
  {
    field: "expiresAt",
    title: en.value ? "Expires At" : "到期时间",
    minWidth: 165,
    formatter: formatDateTimeCell,
  },
  {
    field: "current",
    slots: { default: "state" },
    title: en.value ? "Status" : "状态",
    width: 108,
  },
  {
    slots: { default: "actions" },
    title: en.value ? "Actions" : "操作",
    width: 112,
    fixed: "right",
  },
]);

const deviceColumns = computed<VxeTableGridOptions<DesktopSelfDevice>["columns"]>(() => [
  {
    field: "name",
    title: en.value ? "Device Name" : "设备名称",
    minWidth: 180,
  },
  {
    field: "createdAt",
    title: en.value ? "Created At" : "建立时间",
    minWidth: 170,
    formatter: formatDateTimeCell,
  },
  {
    field: "expiresAt",
    title: en.value ? "Expires At" : "到期时间",
    minWidth: 170,
    formatter: formatDateTimeCell,
  },
  {
    slots: { default: "actions" },
    title: en.value ? "Actions" : "操作",
    width: 120,
    fixed: "right",
  },
]);

async function querySessions(input: { page?: { currentPage?: number; pageSize?: number } }) {
  if (!selfBridge.value) return { page: { total: 0 }, result: [] };
  const page = input.page?.currentPage ?? 1;
  const pageSize = input.page?.pageSize ?? 20;
  try {
    const result = await selfBridge.value.sessions({ page, pageSize });
    return { page: { total: result.total }, result: result.items };
  } catch (caught) {
    error.value = profileError(caught, locale.value);
    return { page: { total: 0 }, result: [] };
  }
}

async function queryDevices(input: { page?: { currentPage?: number; pageSize?: number } }) {
  if (!selfBridge.value) return { page: { total: 0 }, result: [] };
  const page = input.page?.currentPage ?? 1;
  const pageSize = input.page?.pageSize ?? 20;
  try {
    const result = await selfBridge.value.devices({ page, pageSize });
    return { page: { total: result.total }, result: result.items };
  } catch (caught) {
    error.value = profileError(caught, locale.value);
    return { page: { total: 0 }, result: [] };
  }
}

const [SessionsGrid, sessionsGridApi] = useVbenVxeGrid<DesktopSelfSession>({
  persistenceKey: "personal-center-sessions",
  gridOptions: {
    columns: sessionColumns.value,
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    proxyConfig: { ajax: { query: querySessions } },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
  },
});

const [DevicesGrid, devicesGridApi] = useVbenVxeGrid<DesktopSelfDevice>({
  persistenceKey: "personal-center-devices",
  gridOptions: {
    columns: deviceColumns.value,
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    proxyConfig: { ajax: { query: queryDevices } },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
  },
});

watch(locale, () => {
  sessionsGridApi.setGridOptions({ columns: sessionColumns.value });
  devicesGridApi.setGridOptions({ columns: deviceColumns.value });
});

const gridView = computed(() => section.value === "sessions" || section.value === "devices");

function sessionState(row: DesktopSelfSession): "active" | "current" | "revoked" {
  if (row.revokedAt) return "revoked";
  return row.current ? "current" : "active";
}

function releaseAvatar() {
  if (avatarUrl.value) URL.revokeObjectURL(avatarUrl.value);
  avatarUrl.value = "";
}

function disposeBridge() {
  sessionController?.abort();
  sessionController = undefined;
  selfBridge.value = undefined;
  releaseAvatar();
}

function initBridge(): DesktopSelfService {
  disposeBridge();
  const controller = new AbortController();
  sessionController = controller;
  const bridge = createSelfServiceBridge({
    signal: controller.signal,
    active: () => props.open && !controller.signal.aborted,
    onChanged: async () => {
      emit("updated");
    },
    onSignedOut: async () => {
      emit("close");
      emit("signedOut");
    },
  });
  selfBridge.value = bridge;
  return bridge;
}

async function loadTpmStatus(signal: AbortSignal) {
  try {
    tpmStatus.value = await request<TpmStatusSummary>("/api/system/tpm/status", { signal });
  } catch {
    if (!signal.aborted) {
      tpmStatus.value = { available: false, devicePath: "/dev/tpmrm0" };
    }
  }
}

async function loadAvatar(bridge: DesktopSelfService, signal: AbortSignal) {
  releaseAvatar();
  try {
    const value = await bridge.avatar();
    if (signal.aborted) return;
    if (value) {
      avatarUrl.value = URL.createObjectURL(
        new Blob([new Uint8Array(value.bytes).buffer], { type: value.contentType }),
      );
    }
  } catch {
    if (!signal.aborted) releaseAvatar();
  }
}

async function load() {
  const bridge = selfBridge.value;
  const signal = sessionController?.signal;
  if (!bridge || !signal || signal.aborted) return;
  today.value = businessToday();
  loading.value = true;
  error.value = "";
  try {
    const [nextState] = await Promise.all([
      bridge.state(),
      sudoStore.refreshStatus(signal).catch(() => null),
      loadTpmStatus(signal),
    ]);
    if (signal.aborted) return;
    state.value = nextState;
    if (nextState.hasAvatar) await loadAvatar(bridge, signal);
    else releaseAvatar();
  } catch (caught) {
    if (signal.aborted) return;
    state.value = undefined;
    releaseAvatar();
    error.value = profileError(caught, locale.value);
  } finally {
    if (!signal.aborted) loading.value = false;
  }
}

async function refreshCurrent() {
  if (section.value === "sessions") {
    if (sessionsGridApi.isMounted) await sessionsGridApi.query();
    return;
  }
  if (section.value === "devices") {
    if (devicesGridApi.isMounted) await devicesGridApi.query();
    return;
  }
  await load();
}

watch(
  () => props.open,
  async (open) => {
    if (open) {
      maximized.value = false;
      section.value = "profile";
      policyDirty.value = false;
      error.value = "";
      success.value = "";
      modalError.value = "";
      profileOpen.value = false;
      passwordOpen.value = false;
      mfaOpen.value = false;
      telegramOpen.value = false;
      unbindTelegramOpen.value = false;
      enrollment.value = undefined;
      initBridge();
      await load();
    } else {
      profileOpen.value = false;
      passwordOpen.value = false;
      mfaOpen.value = false;
      telegramOpen.value = false;
      unbindTelegramOpen.value = false;
      enrollment.value = undefined;
      state.value = undefined;
      tpmStatus.value = null;
      disposeBridge();
    }
  },
  { immediate: true },
);

onBeforeUnmount(disposeBridge);

async function changeSection(next: ProfileSection) {
  if (busy.value || section.value === next) return;
  if (policyDirty.value) {
    error.value = en.value
      ? "Please save or reset your notification policy first."
      : "请先保存或重置通知策略";
    return;
  }
  error.value = "";
  success.value = "";
  section.value = next;
  await nextTick();
  if (next === "sessions" && sessionsGridApi.isMounted) {
    await sessionsGridApi.reload();
  } else if (next === "devices" && devicesGridApi.isMounted) {
    await devicesGridApi.reload();
  }
}

const sectionHistory = useNavigationHistory<ProfileSection>({
  source: () => section.value,
  enabled: () => props.open,
  apply: async (next) => {
    await changeSection(next);
    return section.value === next;
  },
});

watch(
  () => props.open,
  (open) => {
    if (open) sectionHistory.reset("profile");
  },
);

async function handleNavigation(direction: DesktopNavigationDirection): Promise<boolean> {
  if (!props.open) return false;
  if (direction === "back") {
    if (unbindTelegramOpen.value) {
      unbindTelegramOpen.value = false;
      return true;
    }
    if (telegramOpen.value) {
      telegramOpen.value = false;
      return true;
    }
    if (mfaOpen.value) {
      closeMfa();
      return true;
    }
    if (passwordOpen.value) {
      passwordOpen.value = false;
      return true;
    }
    if (profileOpen.value) {
      profileOpen.value = false;
      return true;
    }
  }
  return sectionHistory.navigate(direction);
}

defineExpose({ handleNavigation });

async function run(work: () => Promise<void>, done: string, reload = true, forModal = false) {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  modalError.value = "";
  success.value = "";
  try {
    await work();
    success.value = done;
    if (reload && props.open) await load();
  } catch (caught) {
    const msg = profileError(caught, locale.value);
    if (forModal) modalError.value = msg;
    else error.value = msg;
  } finally {
    busy.value = false;
  }
}

function editProfile() {
  error.value = "";
  modalError.value = "";
  success.value = "";
  profileOpen.value = true;
}

async function saveProfile(value: PersonalDetailsDraft & { avatar?: File; removeAvatar: boolean }) {
  const bridge = selfBridge.value;
  if (!bridge || !state.value) return;
  await run(
    async () => {
      const details: { email?: string | null; phoneNumber?: string | null; birthday?: string | null } = {};
      for (const field of ["phoneNumber", "email"] as const) {
        const contact = value[field].trim() || null;
        if (contact !== (state.value?.[field] ?? null)) details[field] = contact;
      }
      const birthday = value.birthday || null;
      if (birthday !== (state.value?.birthday ?? null)) details.birthday = birthday;
      if (Object.keys(details).length) await bridge.updateProfile(value.displayName, details);
      else if (value.displayName !== state.value?.displayName)
        await bridge.updateProfile(value.displayName);
      if (value.removeAvatar) await bridge.removeAvatar();
      else if (value.avatar) {
        await bridge.updateAvatar(
          new Uint8Array(await value.avatar.arrayBuffer()),
          value.avatar.type as "image/jpeg" | "image/png",
        );
      }
      profileOpen.value = false;
    },
    en.value ? "Profile saved" : "个人资料已保存",
    true,
    true,
  );
}

async function changePassword(currentPassword: string, newPassword: string) {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.changePassword(currentPassword, newPassword);
      passwordOpen.value = false;
    },
    en.value ? "Password updated" : "密码已更新",
    false,
    true,
  );
}

async function beginMfa(password: string, code: string | undefined, purpose: "enable" | "replace") {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      if (purpose === "replace" && state.value?.mfaEnabled) {
        await bridge.disableMfa(password, code ?? "");
        state.value = { ...state.value, mfaEnabled: false };
      }
      enrollment.value = await bridge.beginMfa(password, code, "enable");
    },
    en.value ? "Scan the QR code and confirm" : "请扫描二维码并确认",
    false,
    true,
  );
}

async function confirmMfa(code: string) {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.confirmMfa(code);
      enrollment.value = undefined;
      mfaOpen.value = false;
    },
    en.value ? "MFA enabled" : "MFA 已绑定",
    true,
    true,
  );
}

async function disableMfa(password: string, code: string) {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.disableMfa(password, code);
      mfaOpen.value = false;
      enrollment.value = undefined;
    },
    en.value ? "MFA disabled" : "MFA 已关闭",
    true,
    true,
  );
}

function closeMfa() {
  if (busy.value) return;
  mfaOpen.value = false;
  enrollment.value = undefined;
  modalError.value = "";
}

async function handleTelegramBound() {
  telegramOpen.value = false;
  success.value = en.value ? "Telegram bound successfully" : "Telegram 已绑定";
  if (props.open) await load();
}

async function confirmUnbindTelegram() {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.unbindTelegram();
      unbindTelegramOpen.value = false;
    },
    en.value ? "Telegram unbound" : "已解除 Telegram 绑定",
    true,
    true,
  );
}

async function elevateSudo() {
  if (busy.value || sudoBusy.value) return;
  sudoBusy.value = true;
  error.value = "";
  success.value = "";
  try {
    await sudoStore.requestElevation({
      appName: en.value ? "Personal Center" : "个人中心",
      reason: en.value ? "Manual Sudo elevation" : "个人中心手动验证 Sudo 提权",
      signal: sessionController?.signal,
    });
    if (props.open) await load();
    success.value = en.value ? "Sudo elevation enabled" : "当前会话已开启 Sudo 管理员提权";
  } catch (caught) {
    const code = caught instanceof Error ? Reflect.get(caught, "code") : undefined;
    if (code !== "USER_CANCELLED" && props.open) {
      error.value = profileError(caught, locale.value);
    }
  } finally {
    sudoBusy.value = false;
  }
}

async function revokeSudoSession() {
  if (busy.value || sudoBusy.value) return;
  sudoBusy.value = true;
  error.value = "";
  success.value = "";
  try {
    await sudoStore.revoke(sessionController?.signal);
    if (props.open) await load();
    success.value = en.value ? "Sudo elevation revoked" : "已退出当前会话 Sudo 提权";
  } catch (caught) {
    if (props.open) error.value = profileError(caught, locale.value);
  } finally {
    sudoBusy.value = false;
  }
}

async function revokeSession(row: DesktopSelfSession) {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.revokeSession(row.id);
      if (sessionsGridApi.isMounted) await sessionsGridApi.query();
    },
    en.value ? "Session revoked" : "会话已结束",
    false,
  );
}

async function revokeDevice(row: DesktopSelfDevice) {
  const bridge = selfBridge.value;
  if (!bridge) return;
  await run(
    async () => {
      await bridge.revokeDevice(row.id);
      if (devicesGridApi.isMounted) await devicesGridApi.query();
    },
    en.value ? "Device trust revoked" : "设备信任已撤销",
    false,
  );
}

function handleBackdropEsc() {
  if (busy.value) return;
  if (document.querySelector("dialog[open]")) return;
  emit("close");
}

function tryClose() {
  if (busy.value) return;
  emit("close");
}

function titleDoubleClick(event: MouseEvent) {
  if (
    event.target instanceof Element &&
    event.target.closest("button, input, select, textarea, a, [contenteditable], [role=button]")
  ) {
    return;
  }
  maximized.value = !maximized.value;
}
</script>

<template>
  <Teleport to="body">
    <div
      v-if="open"
      class="pc-backdrop"
      @pointerdown.self="tryClose"
      @keydown.esc.stop="handleBackdropEsc"
    >
      <main
        class="pc-modal personal-center"
        :class="{ expanded: maximized }"
        role="dialog"
        aria-modal="true"
        :aria-label="en ? 'Personal Center' : '个人中心'"
        data-testid="personal-center-modal"
        tabindex="-1"
      >
        <div class="pc-titlebar" @dblclick="titleDoubleClick">
          <div class="pc-titlebar-id">
            <CircleUserRound :size="18" aria-hidden="true" />
            <strong>{{ en ? "Personal Center" : "个人中心" }}</strong>
          </div>
          <WindowControls
            :maximized="maximized"
            :maximizable="true"
            :busy="busy"
            @maximize="maximized = !maximized"
            @close="tryClose"
          />
        </div>

        <header class="app-header">
          <p class="profile-header-note">
            {{
              en
                ? "Manage your profile, notifications, security, trusted devices and sessions"
                : "管理个人资料、通知策略、安全设置、受信设备与登录会话"
            }}
          </p>
          <div class="profile-header-actions">
            <button
              type="button"
              class="profile-refresh"
              :aria-label="en ? 'Refresh' : '刷新'"
              :disabled="loading || busy || policyDirty"
              @click="refreshCurrent"
            >
              <RefreshCw :size="14" />
              <span>{{ en ? "Refresh" : "刷新" }}</span>
            </button>
            <time :datetime="today">{{ today }}</time>
          </div>
        </header>

        <div v-if="error && !profileOpen && !passwordOpen && !mfaOpen" role="alert" class="error-banner">
          {{ error }}
        </div>
        <div v-if="success" role="status" class="success-banner">{{ success }}</div>

        <div class="personal-workspace">
          <ProfileSidebar
            :section="section"
            :avatar-url="avatarUrl"
            :display-name="state?.displayName || user?.displayName || (en ? 'Personal Account' : '个人账号')"
            :username="state?.username || user?.username || ''"
            :locale="locale"
            @select="changeSection"
          />

          <div v-if="!gridView" class="profile-content">
            <div v-if="loading && !state" class="empty-state">
              {{ en ? "Loading profile…" : "正在读取个人资料…" }}
            </div>
            <PersonalProfilePanel
              v-else-if="state && section === 'profile'"
              :state="state"
              :sudo-status="sudoStore.status"
              :busy="busy"
              :sudo-busy="sudoBusy"
              :locale="locale"
              @edit="editProfile"
              @security="changeSection('security')"
              @elevate-sudo="elevateSudo"
              @revoke-sudo="revokeSudoSession"
              @bind-telegram="
                modalError = '';
                telegramOpen = true;
              "
              @unbind-telegram="
                modalError = '';
                unbindTelegramOpen = true;
              "
            />
            <NotificationPolicyPanel
              v-else-if="selfBridge && state && section === 'policy'"
              :self="selfBridge"
              :state="state"
              :busy="busy"
              :locale="locale"
              @busy="busy = $event"
              @dirty="
                policyDirty = $event;
                error = '';
              "
              @bind-telegram="
                modalError = '';
                telegramOpen = true;
              "
              @unbind-telegram="
                modalError = '';
                unbindTelegramOpen = true;
              "
            />
            <AccountSecurityPanel
              v-else-if="state && section === 'security'"
              :state="state"
              :tpm-status="tpmStatus"
              :busy="busy"
              :locale="locale"
              @mfa="
                modalError = '';
                mfaOpen = true;
              "
              @password="
                modalError = '';
                passwordOpen = true;
              "
            />
            <div v-else class="empty-state">
              {{
                en
                  ? "Unable to load profile. Please refresh and try again."
                  : "暂时无法读取个人资料，请刷新重试"
              }}
            </div>
          </div>

          <div v-else-if="section === 'sessions'" class="session-grid" data-testid="personal-center-sessions-grid">
            <SessionsGrid>
              <template #state="{ row }">
                <EnumTag
                  :dictionaries="sessionDictionaries"
                  dictionary="enum.identity-session-state"
                  :value="sessionState(row)"
                />
              </template>
              <template #actions="{ row }">
                <div class="table-row-actions">
                  <button
                    data-danger="true"
                    type="button"
                    class="table-row-action"
                    :disabled="busy || Boolean(row.revokedAt)"
                    @click="revokeSession(row)"
                  >
                    {{ en ? "Revoke" : "结束会话" }}
                  </button>
                </div>
              </template>
            </SessionsGrid>
          </div>

          <div v-else class="session-grid" data-testid="personal-center-devices-grid">
            <DevicesGrid>
              <template #actions="{ row }">
                <div class="table-row-actions">
                  <button
                    data-danger="true"
                    type="button"
                    class="table-row-action"
                    :disabled="busy || Boolean(row.revokedAt)"
                    @click="revokeDevice(row)"
                  >
                    {{ en ? "Revoke" : "撤销信任" }}
                  </button>
                </div>
              </template>
            </DevicesGrid>
          </div>
        </div>
      </main>
    </div>

    <ProfileEditor
      :open="profileOpen"
      :busy="busy"
      :display-name="state?.displayName || ''"
      :email="state?.email || ''"
      :phone-number="state?.phoneNumber || ''"
      :birthday="state?.birthday || ''"
      :has-avatar="Boolean(state?.hasAvatar)"
      :avatar-url="avatarUrl"
      :locale="locale"
      :error="modalError"
      @cancel="profileOpen = false"
      @save="saveProfile"
    />
    <PasswordEditor
      :open="passwordOpen"
      :busy="busy"
      :min-length="state?.passwordPolicy.minLength || 8"
      :max-length="state?.passwordPolicy.maxLength || 128"
      :locale="locale"
      :error="modalError"
      @cancel="passwordOpen = false"
      @save="changePassword"
    />
    <MfaEditor
      :open="mfaOpen"
      :busy="busy"
      :enabled="Boolean(state?.mfaEnabled)"
      :required="Boolean(state?.mfaRequired)"
      :enrollment="enrollment"
      :locale="locale"
      :error="modalError"
      @cancel="closeMfa"
      @begin="beginMfa"
      @confirm="confirmMfa"
      @disable="disableMfa"
    />
    <TelegramBindModal
      v-if="telegramOpen && selfBridge"
      :self="selfBridge"
      :locale="locale"
      @cancel="telegramOpen = false"
      @bound="handleTelegramBound"
    />
    <FormModal
      v-if="unbindTelegramOpen"
      open
      :maximizable="false"
      :show-reset="false"
      :busy="busy"
      :title="en ? 'Unbind Telegram' : '解除 Telegram 绑定'"
      :confirm-text="en ? 'Unbind' : '解除绑定'"
      :draft-error="modalError"
      @cancel="unbindTelegramOpen = false"
      @confirm="confirmUnbindTelegram"
    >
      <p>
        {{
          en
            ? "Are you sure you want to unbind your Telegram account? External Telegram alerts will stop immediately."
            : "确认解除当前账号与 Telegram 的绑定吗？解除后将停止向该私聊推送外部通知。"
        }}
      </p>
    </FormModal>
  </Teleport>
</template>
