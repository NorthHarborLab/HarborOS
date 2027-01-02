<script setup lang="ts">
import {
  CopyButton,
  FormModal,
  useAppFeedback,
  type DesktopSecretListItem,
  type DesktopSshApplication,
  type DesktopSshCertificate,
  type DesktopSshGrant,
} from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime, formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { useVbenVxeGrid, type VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { ShieldCheck } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { desktop, readDirectory, secrets } from "../api";
import { secretStatusCode } from "../definitions/columns";
import { desktopLocale, t } from "../i18n";

const props = defineProps<{ canApply: boolean; canRevoke: boolean; mfa: boolean }>();
const emit = defineEmits<{ error: [reason: unknown] }>();
const feedback = useAppFeedback(desktop);

const keys = ref<DesktopSecretListItem[]>([]);
const open = ref(false);
const pending = ref<DesktopSshGrant>();
const issued = ref("");
const busy = ref(false);
const approval = ref("");
const count = ref(0);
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

function sshColumns(): NonNullable<VxeTableGridOptions<DesktopSshCertificate>["columns"]> {
  return [
    { field: "keyId", title: t("ssh.colKeyId"), minWidth: 200 },
    { field: "environment", title: t("ssh.colEnv"), width: 112 },
    {
      field: "validBefore",
      title: t("ssh.colValidBefore"),
      minWidth: 180,
      formatter: ({ row }) => formatDesktopDateTime(row.validBefore, { includeZoneLabel: false }),
    },
    { field: "isRevoked", title: t("ssh.colState"), width: 100, slots: { default: "state" } },
    { title: t("col.operations"), width: 96, fixed: "right", slots: { default: "operations" } },
  ];
}

const [Grid, api] = useVbenVxeGrid<DesktopSshCertificate>({
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    rowConfig: { keyField: "id", isHover: true },
    toolbarConfig: { enabled: false },
    columns: sshColumns(),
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

watch(desktopLocale, () => {
  api.setGridOptions({ columns: sshColumns() });
});

function stateCode(row: DesktopSshCertificate): "revoked" | "expired" | "valid" {
  if (row.isRevoked) return "revoked";
  return Date.parse(row.validBefore) <= Date.now() ? "expired" : "valid";
}

function stateLabel(row: DesktopSshCertificate): string {
  const code = stateCode(row);
  if (code === "revoked") return t("ssh.stateRevoked");
  if (code === "expired") return t("ssh.stateExpired");
  return t("ssh.stateValid");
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
      (row) => row.kind === "ssh" && !row.deleted && secretStatusCode(row) !== "expired",
    );
    if (!keys.value.length) throw new Error(t("ssh.noValidKey"));
    reset();
    open.value = true;
  });
}

const confirmText = computed(() =>
  issued.value
    ? t("ssh.done")
    : !pending.value
      ? t("ssh.submitRequest")
      : approval.value === "Approved"
        ? t("ssh.issueCert")
        : t("ssh.checkApproval"),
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
        throw new Error(t("ssh.invalidForm"));
      if (props.mfa && !/^\d{6}$/.test(form.value.mfaCode ?? ""))
        throw new Error(t("ssh.invalidMfa"));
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
      await feedback.tip.success(t("ssh.issuedSuccess"));
      await api.query();
    } else {
      const result = await secrets.checkSsh(pending.value.challengeId);
      approval.value = result.status;
      count.value = result.approvalsCount;
    }
  });
}

async function requestRevoke(row: DesktopSshCertificate) {
  if (busy.value) return;
  const result = await feedback.message.confirm({
    type: "warning",
    title: t("ssh.revokeTitle"),
    content: t("ssh.revokeBody", { keyId: row.keyId }),
    buttons: [
      { id: "cancel", label: t("common.cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("ssh.revokeAction"), variant: "danger" },
    ],
  });
  if (result.buttonId !== "confirm" || disposed) return;
  await run(async () => {
    if (await secrets.revokeSsh(row.id)) {
      await feedback.tip.success(t("ssh.revokedSuccess"));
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
      <template #state="{ row }">{{ stateLabel(row) }}</template>
      <template #operations="{ row }">
        <div role="group" :aria-label="t('row.actions')" class="table-row-actions">
          <button
            v-if="canRevoke && stateCode(row) === 'valid'"
            type="button"
            class="table-row-action"
            data-danger="true"
            @click="requestRevoke(row)"
          >
            {{ t("ssh.revokeAction") }}
          </button>
        </div>
      </template>
    </Grid>

    <FormModal
      :title="t('ssh.applyTitle')"
      :open="open"
      :busy="busy"
      :show-reset="!pending && !issued"
      :confirm-text="confirmText"
      :confirm-disabled="['Rejected', 'Expired', 'Consumed'].includes(approval)"
      @reset="reset"
      @cancel="close"
      @confirm="submit"
    >
      <div class="secret-form">
        <template v-if="issued">
          <label>
            {{ t("ssh.issuedLabel") }}
            <textarea readonly rows="7" :value="issued" />
          </label>
          <div class="ssh-issued-actions">
            <CopyButton
              :value="issued"
              :label="t('common.copy')"
              :copied-label="t('common.copied')"
            />
          </div>
          <p class="form-help">
            {{ t("ssh.issuedHelp") }}
          </p>
        </template>
        <template v-else-if="pending">
          <strong>
            {{
              approval === "Approved"
                ? t("ssh.approvalApproved")
                : approval === "Pending"
                  ? t("ssh.approvalPending")
                  : t("ssh.approvalEnded")
            }}
            · {{ count }} / {{ pending.requiredApprovals }}
          </strong>
          <p>
            {{ form.path }} · {{ form.environment }} · {{ form.principal }} ·
            {{ t("ssh.minutesUnit", { minutes: form.ttlMinutes }) }} · {{ form.sourceAddressCidr }}
          </p>
          <p>
            {{ t("ssh.bindingPrompt") }} <strong>{{ pending.bindingCode }}</strong>
          </p>
          <code>
            mistyberry-auth approve --challenge {{ pending.challengeId }} --code
            {{ pending.bindingCode }}
          </code>
          <p class="form-help">
            {{ t("ssh.expiresHelp", { time: formatDesktopTime(pending.expiresAt) }) }}
          </p>
        </template>
        <template v-else>
          <label>
            {{ t("ssh.keyPairLabel") }}
            <select v-model="form.path">
              <option value="" disabled>{{ t("ssh.selectKeyPair") }}</option>
              <option v-for="row in keys" :key="row.path" :value="row.path">
                {{ row.path }}
              </option>
            </select>
          </label>
          <div class="material-options">
            <label>
              {{ t("ssh.envLabel") }}
              <select v-model="form.environment">
                <option value="dev">{{ t("ssh.envDev") }}</option>
                <option value="test">{{ t("ssh.envTest") }}</option>
                <option value="prod">{{ t("ssh.envProd") }}</option>
              </select>
            </label>
            <label>
              {{ t("ssh.principalLabel") }}
              <input v-model.trim="form.principal" :placeholder="t('ssh.principalPlaceholder')" />
            </label>
            <label>
              {{ t("ssh.ttlLabel") }}
              <input v-model.number="form.ttlMinutes" type="number" min="1" max="1440" />
            </label>
            <label>
              {{ t("ssh.cidrLabel") }}
              <input
                v-model.trim="form.sourceAddressCidr"
                :placeholder="t('ssh.cidrPlaceholder')"
              />
            </label>
            <label v-if="selected?.protectionMode === 'password'">
              {{ t("vaultModal.personalMasterLabel") }}
              <input
                v-model="form.masterPassword"
                type="password"
                autocomplete="current-password"
                maxlength="256"
              />
            </label>
            <label v-if="mfa">
              {{ t("ssh.mfaShortLabel") }}
              <input
                v-model="form.mfaCode"
                maxlength="6"
                autocomplete="one-time-code"
                inputmode="numeric"
              />
            </label>
          </div>
          <strong class="ssh-approval-badge">
            <ShieldCheck :size="16" />
            {{ double ? t("ssh.dualApproval") : t("ssh.terminalApproval") }}
          </strong>
          <p class="form-help">
            {{ t("ssh.formHelp") }}
          </p>
        </template>
      </div>
    </FormModal>
  </section>
</template>
