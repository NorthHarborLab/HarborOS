<script setup lang="ts">
import type {
  DesktopMfaEnrollment,
  DesktopTelegramBindingVerification,
  DesktopProfileDetails,
  DesktopSelfDevice,
  DesktopSelfSession,
  DesktopSelfState,
  DesktopSudoStatus,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import TelegramBindModal from "./components/TelegramBindModal.vue";
import EnumTag from "@harbor/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid, type VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { RefreshCw } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import NotificationPolicyPanel from "./components/NotificationPolicyPanel.vue";
import MfaEditor from "./components/MfaEditor.vue";
import PasswordEditor from "./components/PasswordEditor.vue";
import ProfileEditor from "./components/ProfileEditor.vue";
import ProfileSidebar, { type ProfileSection } from "./components/ProfileSidebar.vue";
import PersonalProfilePanel from "./components/PersonalProfilePanel.vue";
import AccountSecurityPanel from "./components/AccountSecurityPanel.vue";
import { businessToday, type PersonalDetailsDraft } from "./definitions/personalDetails";
import { connectProfile } from "./api";
import { shanghaiDateTimeCell } from "./presentation";

type Row = DesktopSelfDevice | DesktopSelfSession;
const client = connectProfile();
const self = client.selfService;
const theme = bindModuleTheme(client);
const policyDirty = ref(false);
const state = ref<DesktopSelfState>();
const sudoStatus = ref<DesktopSudoStatus | null>(null);
const sudoBusy = ref(false);
const avatarUrl = ref("");
const section = ref<ProfileSection>("profile");
const gridView = computed(() => section.value === "devices" || section.value === "sessions");
const today = ref(businessToday());
const loading = ref(true);
const busy = ref(false);
const error = ref("");
const success = ref("");
const profileOpen = ref(false);
const telegramAction = ref<"bind" | "unbind">();
const passwordOpen = ref(false);
const mfaOpen = ref(false);
const enrollment = ref<DesktopMfaEnrollment>();
const deviceView = computed(() => section.value === "devices");
const columns = computed<VxeTableGridOptions<Row>["columns"]>(() => [
  {
    field: deviceView.value ? "name" : "sourceIp",
    title: deviceView.value ? "设备名称" : "来源地址",
    minWidth: 180,
  },
  {
    field: "createdAt",
    title: "建立时间",
    minWidth: 170,
    formatter: shanghaiDateTimeCell,
  },
  {
    field: "expiresAt",
    title: "到期时间",
    minWidth: 170,
    formatter: shanghaiDateTimeCell,
  },
  { field: "current", slots: { default: "state" }, title: "状态", width: 100 },
  {
    slots: { default: "actions" },
    title: "操作",
    width: 120,
    fixed: "right" as const,
  },
]);
const [SessionGrid, gridApi] = useVbenVxeGrid<Row>({
  gridOptions: {
    columns: columns.value,
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    proxyConfig: { ajax: { query: queryRows } },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
  },
});
let disposed = false;
async function queryRows(input: { page?: { currentPage?: number; pageSize?: number } }) {
  const page = input.page?.currentPage ?? 1;
  const pageSize = input.page?.pageSize ?? 20;
  try {
    const result = deviceView.value
      ? await self.devices({ page, pageSize })
      : await self.sessions({ page, pageSize });
    return { page: { total: result.total }, result: result.items };
  } catch (caught) {
    error.value = message(caught);
    return { page: { total: 0 }, result: [] };
  }
}
function message(caught: unknown) {
  return caught instanceof Error ? caught.message : "操作失败";
}
function sessionState(row: Row): "active" | "current" | "revoked" {
  if (row.revokedAt) return "revoked";
  return row.current ? "current" : "active";
}
function releaseAvatar() {
  if (avatarUrl.value) URL.revokeObjectURL(avatarUrl.value);
  avatarUrl.value = "";
}
async function loadAvatar() {
  releaseAvatar();
  const value = await self.avatar();
  if (value)
    avatarUrl.value = URL.createObjectURL(
      new Blob([new Uint8Array(value.bytes).buffer], {
        type: value.contentType,
      }),
    );
}
async function load() {
  today.value = businessToday();
  loading.value = true;
  error.value = "";
  try {
    const [nextState, nextSudo] = await Promise.all([
      self.state(),
      client.sudo.status().catch(() => null),
    ]);
    state.value = nextState;
    sudoStatus.value = nextSudo;
    if (state.value.hasAvatar) await loadAvatar();
    else releaseAvatar();
  } catch (caught) {
    state.value = undefined;
    sudoStatus.value = null;
    releaseAvatar();
    error.value = message(caught);
  } finally {
    loading.value = false;
  }
}

async function elevateSudo() {
  if (busy.value || sudoBusy.value) return;
  sudoBusy.value = true;
  error.value = "";
  success.value = "";
  try {
    const nextSudo = await client.sudo.requestElevation("个人中心手动验证 Sudo 提权");
    if (disposed) return;
    sudoStatus.value = nextSudo;
    state.value = await self.state();
    success.value = "当前会话已开启 Sudo 管理员提权";
  } catch (caught) {
    if (disposed) return;
    const code = caught instanceof Error ? Reflect.get(caught, "code") : undefined;
    if (code !== "USER_CANCELLED") {
      error.value = message(caught);
    }
  } finally {
    if (!disposed) sudoBusy.value = false;
  }
}

async function revokeSudo() {
  if (busy.value || sudoBusy.value) return;
  sudoBusy.value = true;
  error.value = "";
  success.value = "";
  try {
    const nextSudo = await client.sudo.revoke();
    if (disposed) return;
    sudoStatus.value = nextSudo;
    state.value = await self.state();
    success.value = "已退出当前会话 Sudo 提权";
  } catch (caught) {
    if (!disposed) error.value = message(caught);
  } finally {
    if (!disposed) sudoBusy.value = false;
  }
}
async function changeSection(next: typeof section.value) {
  if (busy.value || section.value === next) return;
  if (policyDirty.value) {
    error.value = "请先保存或重置通知策略";
    return;
  }
  error.value = "";
  success.value = "";
  section.value = next;
  if (gridView.value) {
    gridApi.setGridOptions({ columns: columns.value });
    await nextTick();
    if (gridApi.isMounted) await gridApi.reload();
  }
}
async function run(work: () => Promise<void>, done: string, reload = true) {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  success.value = "";
  try {
    await work();
    success.value = done;
    if (reload && !disposed) await load();
  } catch (caught) {
    error.value = message(caught);
  } finally {
    if (!disposed) busy.value = false;
  }
}
function openTelegram(action: "bind" | "unbind") {
  if (busy.value) return;
  error.value = "";
  success.value = "";
  telegramAction.value = action;
}
async function refreshTelegram(result?: DesktopTelegramBindingVerification) {
  if (!state.value || disposed) return;
  // 只更新账号状态，保留通知策略面板内尚未保存的选择。
  Object.assign(state.value, {
    telegramBound: result?.bound ?? false,
    telegramUsername: result?.telegramUsername ?? null,
    telegramDisplayName: result?.telegramDisplayName ?? null,
    telegramBoundAt: result?.telegramBoundAt ?? null,
  });
  telegramAction.value = undefined;
  try {
    const next = await self.state();
    if (state.value && !disposed) state.value = next;
  } catch (caught) {
    error.value = "刷新个人资料失败，" + message(caught);
  }
}
async function finishTelegramBinding(result: DesktopTelegramBindingVerification) {
  await run(() => refreshTelegram(result), "Telegram 绑定成功", false);
}
async function unbindTelegram() {
  await run(
    async () => {
      await self.unbindTelegram();
      await refreshTelegram();
    },
    "已解除 Telegram 绑定",
    false,
  );
}
function editProfile() {
  error.value = "";
  success.value = "";
  profileOpen.value = true;
}
async function saveProfile(value: PersonalDetailsDraft & { avatar?: File; removeAvatar: boolean }) {
  await run(async () => {
    const details: DesktopProfileDetails = {};
    for (const field of ["phoneNumber", "email"] as const) {
      const contact = value[field].trim() || null;
      if (contact !== (state.value?.[field] ?? null)) details[field] = contact;
    }
    const birthday = value.birthday || null;

    if (birthday !== (state.value?.birthday ?? null)) details.birthday = birthday;
    if (Object.keys(details).length) await self.updateProfile(value.displayName, details);
    else if (value.displayName !== state.value?.displayName)
      await self.updateProfile(value.displayName);
    if (value.removeAvatar) await self.removeAvatar();
    else if (value.avatar)
      await self.updateAvatar(
        new Uint8Array(await value.avatar.arrayBuffer()),
        value.avatar.type as "image/jpeg" | "image/png",
      );
    profileOpen.value = false;
  }, "个人资料已保存");
}
async function changePassword(currentPassword: string, newPassword: string) {
  await run(() => self.changePassword(currentPassword, newPassword), "密码已更新", false);
}
async function beginMfa(password: string, code: string | undefined, purpose: "enable" | "replace") {
  await run(
    async () => {
      enrollment.value = await self.beginMfa(password, code, purpose);
    },
    "请扫描二维码并确认",
    false,
  );
}
async function confirmMfa(code: string) {
  await run(() => self.confirmMfa(code), "MFA 已绑定", false);
}
async function disableMfa(password: string, code: string) {
  await run(async () => {
    await self.disableMfa(password, code);
    mfaOpen.value = false;
    enrollment.value = undefined;
  }, "MFA 已关闭");
}
async function restoreMfa(password: string, code: string) {
  await run(() => self.restoreMfa(password, code), "MFA 已恢复", false);
}
function closeMfa() {
  if (!busy.value) {
    mfaOpen.value = false;
    enrollment.value = undefined;
  }
}
watch([profileOpen, telegramAction, passwordOpen, mfaOpen, busy, policyDirty], (values) => {
  void client.window.setDirty(values.some(Boolean)).catch(() => undefined);
});
client.on("session-ended", () => {
  enrollment.value = undefined;
  profileOpen.value = false;
  telegramAction.value = undefined;
  passwordOpen.value = false;
  mfaOpen.value = false;
  state.value = undefined;
  sudoStatus.value = null;
  releaseAvatar();
});
async function revoke(row: Row) {
  await run(
    async () => {
      if (deviceView.value) await self.revokeDevice(row.id);
      else await self.revokeSession(row.id);
      if (gridApi.isMounted) await gridApi.query();
    },
    deviceView.value ? "设备信任已撤销" : "会话已结束",
    false,
  );
}
onMounted(async () => {
  const context = await client.ready();
  theme.initialize(context);
  await load();
});
onBeforeUnmount(() => {
  disposed = true;
  releaseAvatar();
  enrollment.value = undefined;
  theme.stop();
  client.destroy();
});
</script>
<template>
  <main class="personal-center" data-testid="personal-security">
    <header class="app-header">
      <p class="profile-header-note">管理个人资料、通知策略、安全设置、受信设备与登录会话</p>
      <div class="profile-header-actions">
        <button
          class="icon-button profile-refresh"
          aria-label="刷新"
          :disabled="loading || busy || policyDirty"
          @click="gridView ? gridApi.query() : load()"
        >
          <RefreshCw :size="14" /><span>刷新</span>
        </button>
        <time :datetime="today">{{ today }}</time>
      </div>
    </header>
    <div v-if="error && !profileOpen && !telegramAction" role="alert" class="error-banner">
      {{ error }}
    </div>
    <div v-if="success" role="status" class="success-banner">{{ success }}</div>
    <div class="personal-workspace">
      <ProfileSidebar
        :section="section"
        :avatar-url="avatarUrl"
        :display-name="state?.displayName || '个人账户'"
        :username="state?.username || ''"
        @select="changeSection"
      />
      <div v-if="!gridView" class="profile-content">
        <div v-if="loading" class="empty-state">正在读取个人资料…</div>
        <PersonalProfilePanel
          v-else-if="state && section === 'profile'"
          :state="state"
          :sudo-status="sudoStatus"
          :busy="busy"
          :sudo-busy="sudoBusy"
          @bind="openTelegram('bind')"
          @unbind="openTelegram('unbind')"
          @edit="editProfile"
          @security="changeSection('security')"
          @elevate-sudo="elevateSudo"
          @revoke-sudo="revokeSudo"
        />
        <NotificationPolicyPanel
          v-else-if="state && section === 'policy'"
          :state="state"
          :self="self"
          :busy="busy"
          @bind="openTelegram('bind')"
          @unbind="openTelegram('unbind')"
          @busy="busy = $event"
          @dirty="
            policyDirty = $event;
            error = '';
          "
        />
        <AccountSecurityPanel
          v-else-if="state"
          :state="state"
          :busy="busy"
          @mfa="mfaOpen = true"
          @password="passwordOpen = true"
        />
        <div v-else class="empty-state">暂时无法读取个人资料，请刷新重试</div>
      </div>
      <div v-else class="session-grid">
        <SessionGrid
          ><template #state="{ row }"
            ><EnumTag
              :dictionaries="client.enumDictionaries"
              dictionary="enum.identity-session-state"
              :value="sessionState(row)" /></template
          ><template #actions="{ row }"
            ><div class="table-row-actions">
              <div role="group" aria-label="行操作" class="table-row-actions">
                <button
                  data-danger="true"
                  type="button"
                  class="table-row-action"
                  :disabled="busy || Boolean(row.revokedAt)"
                  @click="revoke(row)"
                >
                  {{ deviceView ? "撤销信任" : "结束会话" }}
                </button>
              </div>
            </div></template
          ></SessionGrid
        >
      </div>
    </div>
    <TelegramBindModal
      v-if="telegramAction === 'bind'"
      :self="self"
      @cancel="telegramAction = undefined"
      @bound="finishTelegramBinding"
    />
    <FormModal
      v-if="telegramAction === 'unbind'"
      open
      title="解除 Telegram 绑定"
      confirm-text="确认解除"
      initial-focus="cancel"
      :maximizable="false"
      :show-reset="false"
      :busy="busy"
      :draft-error="error"
      @cancel="telegramAction = undefined"
      @confirm="unbindTelegram"
    >
      <p>解除绑定后，你将无法通过当前 Telegram 账号接收通知。确定解除绑定吗？</p>
    </FormModal>
    <ProfileEditor
      :open="profileOpen"
      :busy="busy"
      :display-name="state?.displayName || ''"
      :email="state?.email || ''"
      :phone-number="state?.phoneNumber || ''"
      :birthday="state?.birthday || ''"
      :has-avatar="Boolean(state?.hasAvatar)"
      :avatar-url="avatarUrl"
      :error="error"
      @cancel="profileOpen = false"
      @save="saveProfile"
    />
    <PasswordEditor
      :open="passwordOpen"
      :busy="busy"
      :min-length="state?.passwordPolicy.minLength || 12"
      :max-length="state?.passwordPolicy.maxLength || 128"
      @cancel="passwordOpen = false"
      @save="changePassword"
    />
    <MfaEditor
      :open="mfaOpen"
      :busy="busy"
      :enabled="Boolean(state?.mfaEnabled)"
      :required="Boolean(state?.mfaRequired)"
      :emergency-disabled="Boolean(state?.mfaEmergencyDisabled)"
      :enrollment="enrollment"
      @cancel="closeMfa"
      @begin="beginMfa"
      @confirm="confirmMfa"
      @disable="disableMfa"
      @restore="restoreMfa"
    />
  </main>
</template>
