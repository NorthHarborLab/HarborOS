<script setup lang="ts">
import type { DesktopHostInstalledPackageItem } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle, ShieldAlert } from "lucide-vue-next";
import { computed } from "vue";
import { formatBytes } from "./helpers";

export type PackageConfirmMode = "remove" | "upgrade-all";

const props = defineProps<{
  open: boolean;
  mode: PackageConfirmMode;
  target?: DesktopHostInstalledPackageItem;
  upgradableCount?: number;
  securityCount?: number;
  busy?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();

const modalTitle = computed(() =>
  props.mode === "remove" ? "确认卸载软件包" : "确认一键升级全部可更新包",
);

const confirmLabel = computed(() => (props.mode === "remove" ? "确认卸载" : "确认全部升级"));
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="confirmLabel"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="mode === 'remove' && target" class="hp-confirm-stack">
      <p class="hp-confirm-lead">
        即将通过非交互事务卸载宿主机软件包
        <code class="hp-inline-code">{{ target.name }}</code>
        （当前版本 <code class="hp-inline-code">{{ target.version }}</code
        >，释放约 <strong class="hp-num">{{ formatBytes(target.installedSizeBytes) }}</strong
        >）。
      </p>
      <p v-if="target.summary" class="hp-confirm-desc">功能简介：{{ target.summary }}</p>
      <div class="hp-alert-banner danger" role="alert">
        <AlertTriangle :size="16" />
        <span>
          此操作将在后台执行非交互
          <code>apt-get remove -y</code> 并记录审计发件箱。若有其他上层软件包依赖
          {{ target.name }}，包管理器可能连带移除受影响依赖项，请仔细核对终端输出。
        </span>
      </div>
    </div>

    <div v-else-if="mode === 'upgrade-all'" class="hp-confirm-stack">
      <p class="hp-confirm-lead">
        即将对宿主机当前全部
        <strong class="hp-num">{{ upgradableCount ?? 0 }}</strong>
        个可更新软件包执行一键非交互升级。
      </p>
      <div v-if="(securityCount ?? 0) > 0" class="hp-alert-banner info">
        <ShieldAlert :size="16" />
        <span>
          本次批量升级包含 <strong class="hp-num">{{ securityCount }}</strong> 个安全更新补丁。
        </span>
      </div>
      <div class="hp-alert-banner warning">
        <AlertTriangle :size="16" />
        <span>
          升级期间系统软件源锁（dpkg/apt）将被占用，部分守护进程或共享库更新后可能自动平滑重启。
        </span>
      </div>
    </div>
  </FormModal>
</template>
