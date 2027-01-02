<script setup lang="ts">
import type {
  DesktopSshApplication,
  DesktopSshGrant,
  DesktopSecretListItem,
  DesktopSshCertificate,
} from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime, formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ShieldCheck } from "lucide-vue-next";
import { computed, ref, watch, onMounted, onBeforeUnmount } from "vue";
import { secrets, readDirectory } from "../api";
import { status } from "../definitions/columns";
const props = defineProps<{ canApply: boolean; canRevoke: boolean; mfa: boolean }>();
const emit = defineEmits<{ error: [reason: unknown] }>();
const keys = ref<DesktopSecretListItem[]>([]);
const open = ref(false),
  pending = ref<DesktopSshGrant>(),
  issued = ref(""),
  busy = ref(false),
  approval = ref(""),
  count = ref(0),
  revoking = ref<DesktopSshCertificate>();
const form = ref(empty());
let disposed = false;
function empty(): DesktopSshApplication {
  return {
    path: "",
    version: 0,
    environment: "dev",
    principal: "",
    sourceAddressCidr: "",
    ttlMinutes: 15,
    mfaCode: "",
  };
}
const selected = computed(() => keys.value.find((row) => row.path === form.value.path));
const double = computed(
  () =>
    form.value.environment === "prod" ||
    ["root", "sshd", "daemon", "postgres", "mistyberry"].includes(form.value.principal),
);
const [Grid, api] = useVbenVxeGrid<DesktopSshCertificate>({
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    rowConfig: { keyField: "id" },
    toolbarConfig: { enabled: false },
    columns: [
      { field: "keyId", title: "证书标识", minWidth: 200 },
      { field: "environment", title: "环境", width: 100 },
      {
        field: "validBefore",
        title: "到期时间",
        minWidth: 180,
        formatter: ({ row }) => formatDesktopDateTime(row.validBefore, { includeZoneLabel: false }),
      },
      { field: "isRevoked", title: "状态", width: 90, slots: { default: "state" } },
      { title: "操作", width: 88, fixed: "right", slots: { default: "operations" } },
    ],
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          try {
            const result = await secrets.certificates();
            const start = (page.currentPage - 1) * page.pageSize;
            return {
              result: result.slice(start, start + page.pageSize),
              page: { total: result.length },
            };
          } catch (error) {
            emit("error", error);
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});
function state(row: DesktopSshCertificate) {
  return row.isRevoked ? "已吊销" : Date.parse(row.validBefore) <= Date.now() ? "已过期" : "有效";
}
async function run(task: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  try {
    await task();
  } catch (e) {
    if (!disposed) emit("error", e);
  } finally {
    busy.value = false;
  }
}
function reset() {
  form.value = empty();
}
function close() {
  if (busy.value) return;
  open.value = false;
  pending.value = undefined;
  issued.value = "";
  approval.value = "";
  count.value = 0;
  reset();
}
watch(
  () => props.canApply,
  (allowed) => {
    if (!allowed) {
      open.value = false;
      pending.value = undefined;
      issued.value = "";
      keys.value = [];
      reset();
    }
  },
);
function begin() {
  void run(async () => {
    keys.value = (await readDirectory("keys")).filter(
      (row) => row.kind === "ssh" && !row.deleted && status(row) !== "已过期",
    );
    if (!keys.value.length) throw new Error("请先在密钥管理中新建有效的 SSH 密钥对");
    reset();
    open.value = true;
  });
}
const confirm = computed(() =>
  issued.value
    ? "完成"
    : !pending.value
      ? "提交申请"
      : approval.value === "Approved"
        ? "签发证书"
        : "检查审批",
);
function submit() {
  if (issued.value) {
    close();
    return;
  }
  void run(async () => {
    if (!pending.value) {
      if (
        !selected.value?.version ||
        !/^[a-z_][a-z0-9_-]{0,31}$/.test(form.value.principal) ||
        !form.value.sourceAddressCidr.includes("/") ||
        !Number.isInteger(form.value.ttlMinutes) ||
        form.value.ttlMinutes < 1 ||
        form.value.ttlMinutes > 1440
      )
        throw new Error("请检查密钥对、登录账号、来源网段和有效期");
      if (props.mfa && !/^\d{6}$/.test(form.value.mfaCode ?? ""))
        throw new Error("请输入六位动态码");
      try {
        pending.value = await secrets.startSsh({
          ...form.value,
          masterPassword:
            selected.value.protectionMode === "password" ? form.value.masterPassword : undefined,
          version: selected.value.version,
          mfaCode: form.value.mfaCode || undefined,
        });
        approval.value = "Pending";
      } finally {
        form.value.mfaCode = "";
        form.value.masterPassword = undefined;
      }
    } else if (approval.value === "Approved") {
      const result = await secrets.issueSsh(pending.value.challengeId);
      if (disposed) return;
      issued.value = result.certificateLine;
      await api.query();
    } else {
      const result = await secrets.checkSsh(pending.value.challengeId);
      approval.value = result.status;
      count.value = result.approvalsCount;
    }
  });
}
function revoke() {
  void run(async () => {
    if (revoking.value && (await secrets.revokeSsh(revoking.value.id))) {
      revoking.value = undefined;
      await api.query();
    }
  });
}
async function reload() {
  if (api.isMounted) await api.query();
}
defineExpose({ begin, reload });
onMounted(() => {
  if (api.isMounted) void api.reload();
});
onBeforeUnmount(() => {
  disposed = true;
  reset();
  pending.value = undefined;
  issued.value = "";
});
</script>
<template>
  <section class="grid-shell ca-grid">
    <Grid>
      <template #state="{ row }">{{ state(row) }}</template>
      <template #operations="{ row }"
        ><div class="table-row-actions">
          <button
            v-if="canRevoke && state(row) === '有效'"
            type="button"
            class="table-row-action"
            data-danger="true"
            @click="revoking = row"
          >
            吊销
          </button>
        </div></template
      >
    </Grid>
    <FormModal
      title="申请 SSH 证书"
      :open="open"
      :busy="busy"
      :show-reset="!pending"
      :confirm-text="confirm"
      :confirm-disabled="['Rejected', 'Expired', 'Consumed'].includes(approval)"
      @reset="reset"
      @cancel="close"
      @confirm="submit"
    >
      <div class="secret-form">
        <template v-if="issued"
          ><label>已签发的 OpenSSH 用户证书<textarea readonly rows="7" :value="issued" /></label>
          <p class="form-help">
            将此公有证书保存为对应私钥旁的 -cert.pub 文件。关闭后不再显示正文。
          </p></template
        >
        <template v-else-if="pending">
          <strong
            >{{
              approval === "Approved"
                ? "审批已通过"
                : approval === "Pending"
                  ? "等待终端审批"
                  : "审批已结束"
            }}
            · {{ count }} / {{ pending.requiredApprovals }}</strong
          >
          <p>
            {{ form.path }} · {{ form.environment }} · {{ form.principal }} ·
            {{ form.ttlMinutes }} 分钟 · {{ form.sourceAddressCidr }}
          </p>
          <p>
            请在已绑定的终端核对并批准请求。确认码 <strong>{{ pending.bindingCode }}</strong>
          </p>
          <code
            >mistyberry-auth approve --challenge {{ pending.challengeId }} --code
            {{ pending.bindingCode }}</code
          >
          <p class="form-help">
            截止
            {{ formatDesktopTime(pending.expiresAt) }}。关闭窗口将丢弃本次签发上下文。
          </p>
        </template>
        <template v-else>
          <label
            >SSH 密钥对<select v-model="form.path">
              <option value="" disabled>请选择密钥对</option>
              <option v-for="row in keys" :key="row.path" :value="row.path">{{ row.path }}</option>
            </select></label
          >
          <div class="material-options">
            <label
              >目标环境<select v-model="form.environment">
                <option value="dev">开发环境</option>
                <option value="test">测试环境</option>
                <option value="prod">生产环境</option>
              </select></label
            >
            <label
              >登录账号<input v-model.trim="form.principal" placeholder="已授权的系统账号"
            /></label>
            <label
              >有效期（分钟）<input
                type="number"
                min="1"
                max="1440"
                v-model.number="form.ttlMinutes"
            /></label>
            <label
              >来源网段<input v-model.trim="form.sourceAddressCidr" placeholder="例如 192.0.2.1/32"
            /></label>
            <label v-if="selected?.protectionMode === 'password'"
              >个人主密码<input
                type="password"
                v-model="form.masterPassword"
                autocomplete="current-password"
                maxlength="256"
            /></label>
            <label v-if="mfa"
              >动态码<input
                v-model="form.mfaCode"
                maxlength="6"
                autocomplete="one-time-code"
                inputmode="numeric"
            /></label>
          </div>
          <strong><ShieldCheck :size="16" /> {{ double ? "双人审批" : "终端审批" }}</strong>
          <p class="form-help">
            证书适用于信任该环境 CA 且允许此账号的主机。签发时会验证密钥持有证明与审批参数。
          </p>
        </template>
      </div>
    </FormModal>
    <FormModal
      title="吊销 SSH 证书"
      :open="!!revoking"
      :busy="busy"
      :maximizable="false"
      :show-reset="false"
      confirm-text="吊销"
      @cancel="revoking = undefined"
      @confirm="revoke"
      ><p>确认吊销 {{ revoking?.keyId }}？目标主机同步吊销列表后生效。</p></FormModal
    >
  </section>
</template>
