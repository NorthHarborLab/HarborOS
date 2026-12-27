<script setup lang="ts">
import { desktopLocale } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { Archive, Trash2, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref } from "vue";
import { errorMessage, type LogsApi } from "../api";

const props = defineProps<{
  logs: LogsApi["logs"];
  elevate: LogsApi["elevate"];
  connected: boolean;
}>();
const emit = defineEmits<{ cleaned: [] }>();
const operation = ref<"backup" | "cleanup">("backup");
const visible = ref(false);
const cleaning = computed(() => operation.value === "cleanup");
const retainDays = ref(30);
const confirmed = ref(false);
const backupFirst = ref(true);
const phases = { elevate: "正在验证权限…", backup: "正在备份…", cleanup: "正在清理…" };
const pending = ref<keyof typeof phases>();
const error = ref("");
const outcome = ref("");
const unavailable = computed(() => !props.connected || Boolean(pending.value));
const disabled = computed(() => unavailable.value || (cleaning.value && !confirmed.value));
let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
});

function reset() {
  retainDays.value = 30;
  confirmed.value = false;
  backupFirst.value = true;
  error.value = "";
}

function open(action: "backup" | "cleanup") {
  reset();
  operation.value = action;
  visible.value = true;
}

async function submit() {
  if (disabled.value || !visible.value) return;
  error.value = "";
  outcome.value = "";
  try {
    pending.value = "elevate";
    await props.elevate(cleaning.value ? "清理整机过期归档日志" : "备份整机系统日志");
    if (disposed) return;
    if (!cleaning.value || backupFirst.value) {
      pending.value = "backup";
      const backup = await props.logs.backup();
      if (disposed) return;
      outcome.value = `备份已保存至 ${backup.archivePath}（${backup.sizeBytes.toLocaleString(desktopLocale.value)} 字节）`;
    }
    if (cleaning.value) {
      if (!props.connected) throw new Error("宿主代理连接已断开");
      pending.value = "cleanup";
      const result = await props.logs.cleanup({ retainDays: retainDays.value, confirmed: true });
      if (disposed) return;
      outcome.value += ` 已执行清理，保留最近 ${result.retainDays} 天的日志。`;
      emit("cleaned");
    }
    visible.value = false;
  } catch (cause) {
    const failures = {
      elevate: "未完成 Sudo 提权",
      backup: cleaning.value ? "备份失败，未执行清理" : "备份失败",
      cleanup: "清理未确认完成，请核对宿主机状态",
    };
    error.value = errorMessage(cause, failures[pending.value ?? "elevate"]);
    if (cleaning.value && outcome.value) backupFirst.value = false;
    confirmed.value = false;
  } finally {
    pending.value = undefined;
  }
}
</script>

<template>
  <Teleport defer to="#view-actions">
    <button
      type="button"
      class="button"
      :disabled="unavailable"
      :aria-description="connected ? '备份系统日志' : '需要连接宿主代理'"
      @click="open('backup')"
    >
      <Archive :size="14" />备份
    </button>
    <button
      type="button"
      class="button cleanup"
      :disabled="unavailable"
      :aria-description="connected ? '清理过期归档日志' : '需要连接宿主代理'"
      @click="open('cleanup')"
    >
      <Trash2 :size="14" />清理
    </button>
  </Teleport>
  <div v-if="outcome" role="status" class="outcome">
    <span>{{ outcome }}</span>
    <button class="button" aria-label="关闭操作结果" @click="outcome = ''"><X :size="14" /></button>
  </div>
  <FormModal
    :open="visible"
    :title="cleaning ? '清理归档日志' : '备份系统日志'"
    :confirm-text="cleaning ? '确认清理' : '开始备份'"
    :confirm-disabled="disabled"
    :busy="!!pending"
    :busy-text="pending && phases[pending]"
    :show-reset="cleaning"
    :maximizable="false"
    initial-focus="cancel"
    @cancel="visible = false"
    @reset="reset"
    @confirm="submit"
  >
    <p>操作范围为本机 Journald 的全部服务，忽略当前筛选条件。需要有效的 Sudo 提权。</p>
    <template v-if="cleaning">
      <label class="retention"
        >保留最近
        <select v-model="retainDays" @change="confirmed = false" :disabled="!!pending">
          <option v-for="days in [1, 3, 7, 14, 30, 60, 90, 180, 365]" :key="days" :value="days">
            {{ days }} 天
          </option>
        </select>
      </label>
      <p class="danger">仅删除超过保留期的归档文件。活动日志和已有备份会保留，删除后无法撤销。</p>
      <label class="live"
        ><input
          v-model="backupFirst"
          type="checkbox"
          :disabled="!!pending"
        />清理前先备份，备份失败时停止清理</label
      >
      <label class="live"
        ><input
          v-model="confirmed"
          type="checkbox"
          :disabled="!!pending"
        />确认清理所有服务的过期归档日志</label
      >
    </template>
    <p v-if="!cleaning || backupFirst">
      完整日志将压缩为 Journal Export 文件，保存在宿主机的
      <code>/var/backups/harbor-journal</code> 目录，仅 root 可读。
    </p>
    <p v-if="!connected" class="danger" role="alert">宿主代理连接已断开</p>
    <p v-if="error" class="danger" role="alert">{{ outcome }} {{ error }}</p>
  </FormModal>
</template>
