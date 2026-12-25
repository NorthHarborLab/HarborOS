<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerOverview,
  DesktopHostDockerPruneResult,
  DesktopHostDockerPruneTarget,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle, CheckCircle2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { PRUNE_TARGET_MAP, PRUNE_TARGET_OPTIONS } from "../definitions/constants";
import { formatBytes } from "../helpers";

const props = defineProps<{
  open: boolean;
  initialTarget?: DesktopHostDockerPruneTarget;
  overview?: DesktopHostDockerOverview;
  busy?: boolean;
  lastResult?: DesktopHostDockerPruneResult;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [target: DesktopHostDockerPruneTarget];
}>();

const selectedTarget = ref<DesktopHostDockerPruneTarget>("containers");

watch(
  () => [props.open, props.initialTarget] as const,
  ([open, target]) => {
    if (open) {
      selectedTarget.value = target ?? "containers";
    }
  },
  { immediate: true },
);

const currentMeta = computed(() => PRUNE_TARGET_MAP[selectedTarget.value]);
</script>

<template>
  <FormModal
    :open="open"
    :title="t('清理闲置 Docker 资源 (Prune)')"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="busy ? t('正在清理…') : t('执行清理 ({0})', currentMeta.target)"
    :busy-text="t('正在清理…')"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm', selectedTarget)"
  >
    <div class="hd-form-stack">
      <div v-if="(overview?.reclaimableBytes ?? 0) > 0" class="hd-alert info">
        <span>
          {{ t("当前宿主机预计可回收闲置磁盘空间：") }}
          <strong class="hd-num">{{ formatBytes(overview?.reclaimableBytes) }}</strong>
        </span>
      </div>

      <div v-if="lastResult" class="hd-alert success" role="status">
        <CheckCircle2 :size="16" />
        <span class="hd-num">
          {{ t("上次清理（") }}{{ PRUNE_TARGET_MAP[lastResult.target]?.label ?? lastResult.target
          }}{{ t("）已完成：共移除") }} <strong>{{ lastResult.deletedCount }}</strong>
          {{ t("项，释放空间") }} <strong>{{ formatBytes(lastResult.reclaimedBytes) }}</strong
          >。
        </span>
      </div>

      <div class="hd-prune-grid" role="radiogroup" :aria-label="t('选择清理资源类别')">
        <label
          v-for="option in PRUNE_TARGET_OPTIONS"
          :key="option.target"
          class="hd-prune-option"
          :class="{ selected: selectedTarget === option.target }"
        >
          <input
            v-model="selectedTarget"
            type="radio"
            name="docker-prune-target"
            :value="option.target"
          />
          <div class="hd-prune-option-body">
            <div class="hd-prune-option-head">
              <strong>{{ option.label }}</strong>
              <span v-if="option.danger" class="hd-mini-tag" data-tone="warning">{{
                t("谨慎操作")
              }}</span>
            </div>
            <small>{{ option.description }}</small>
          </div>
        </label>
      </div>

      <div v-if="currentMeta.danger" class="hd-alert danger" role="alert">
        <AlertTriangle :size="16" />
        <span>
          {{
            selectedTarget === "volumes"
              ? t(
                  "警告：清理未使用数据卷会永久销毁当前未被任何容器挂载的持久化卷数据，执行前请确认没有临时停机容器依赖这些数据卷！",
                )
              : t(
                  "警告：全局系统清理将同时移除全部已停止容器、未使用自定义网络、悬空镜像与构建缓存。",
                )
          }}
        </span>
      </div>
    </div>
  </FormModal>
</template>
