<script setup lang="ts">
import type { DesktopHostFirewallPreviewResult } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  AlertTriangle,
  CheckCircle2,
  ChevronRight,
  ShieldAlert,
  ShieldCheck,
} from "lucide-vue-next";
import { computed, ref } from "vue";
import type { FirewallDiffSummary } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  loading: boolean;
  applying: boolean;
  canManage: boolean;
  ensureAntiLockout: boolean;
  diff: FirewallDiffSummary;
  preview?: DesktopHostFirewallPreviewResult;
  errorMessage?: string;
  preservedTables: readonly string[];
  preservedChains: readonly string[];
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
  "rerun-with-anti-lockout": [ensureAntiLockout: boolean];
}>();

const showRestoreText = ref(false);

const lockoutBlocked = computed(() =>
  Boolean(
    props.preview && (!props.preview.antiLockoutPassed || props.preview.blockingReasons.length > 0),
  ),
);

const canConfirmApply = computed(
  () =>
    !props.loading &&
    !props.applying &&
    props.canManage &&
    Boolean(
      props.preview &&
      props.preview.valid &&
      props.preview.blockingReasons.length === 0 &&
      props.preview.antiLockoutPassed,
    ),
);

function diffBadgeMeta(kind: "added" | "modified" | "removed"): {
  label: string;
  tone: "success" | "warning" | "danger";
} {
  if (kind === "added") return { label: "新增", tone: "success" };
  if (kind === "modified") return { label: "修改", tone: "warning" };
  return { label: "删除", tone: "danger" };
}
</script>

<template>
  <FormModal
    :open="open"
    class="hf-wide-modal"
    title="防火墙规则预检与变更审阅"
    :busy="applying"
    busy-text="正在原子应用…"
    :show-reset="false"
    :confirm-disabled="!canConfirmApply"
    confirm-text="应用变更"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div class="hf-preview-modal-stack">
      <div v-if="loading" class="hf-loading-box" role="status">
        正在对宿主机连接路径执行防自锁死包路径模拟预检…
      </div>

      <div v-else-if="errorMessage" class="hf-alert-banner danger" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ errorMessage }}</span>
      </div>

      <template v-else-if="preview">
        <div
          v-if="lockoutBlocked"
          class="hf-alert-banner danger"
          role="alert"
          data-testid="lockout-blocked-banner"
        >
          <ShieldAlert :size="18" />
          <div class="hf-alert-stack">
            <strong>防自锁死安全拦截：已阻止可能导致当前管理会话或 SSH 断联的规则变更！</strong>
            <ul class="hf-bullet-list">
              <li v-for="(reason, idx) in preview.blockingReasons" :key="idx">
                {{ reason }}
              </li>
            </ul>
            <div class="hf-inline-actions">
              <button
                type="button"
                class="button"
                data-testid="auto-prepend-anti-lockout"
                @click="emit('rerun-with-anti-lockout', true)"
              >
                <ShieldCheck :size="14" />
                自动补齐免锁保护规则并重新预检
              </button>
            </div>
          </div>
        </div>

        <div
          v-else-if="preview.valid"
          class="hf-alert-banner success"
          role="status"
          data-testid="preflight-passed-banner"
        >
          <CheckCircle2 :size="18" />
          <div class="hf-alert-stack">
            <strong>管理连接预检通过。应用后请确认仍能正常访问。</strong>
            <span>
              应用后将立即开启
              <strong>30 秒确认倒计时</strong>。未按时确认将自动恢复原规则。
            </span>
          </div>
        </div>

        <div v-else class="hf-alert-banner danger" role="alert">预检未通过，请检查规则条件。</div>
        <div v-if="preview.warnings.length > 0" class="hf-alert-banner warning" role="status">
          <AlertTriangle :size="16" />
          <ul class="hf-bullet-list">
            <li v-for="(warn, idx) in preview.warnings" :key="idx">{{ warn }}</li>
          </ul>
        </div>

        <div class="hf-preserve-row">
          <label class="square-switch-row">
            <input
              type="checkbox"
              class="square-switch-input"
              :checked="ensureAntiLockout"
              @change="emit('rerun-with-anti-lockout', ($event.target as HTMLInputElement).checked)"
            />
            <strong>{{ ensureAntiLockout ? "已开启" : "已关闭" }}</strong>
            <span class="hf-muted"
              >自动在链首补齐 lo 回环、ESTABLISHED 回包与当前管理端口免锁规则</span
            >
          </label>
        </div>

        <section class="hf-diff-section" aria-label="本次规则变更摘要">
          <div class="hf-diff-head">
            <strong>规则变更摘要</strong>
            <span class="hf-muted hf-num">共 {{ diff.totalChanges }} 项本地草稿调整</span>
          </div>

          <div v-if="!diff.hasChanges && !ensureAntiLockout" class="hf-muted-note">
            当前草稿与宿主机运行规则一致，未检测到差异项（仍可执行原子重装校验）。
          </div>

          <ul v-else class="hf-diff-list">
            <li v-for="p in diff.policyChanges" :key="`policy-${p.chain}`" class="hf-diff-item">
              <span class="hf-status-pill" data-tone="warning">默认策略</span>
              <span>
                <strong>{{ p.chain }}</strong> 链默认策略由
                <code class="hf-inline-code">{{ p.before ?? "—" }}</code>
                变更为
                <code class="hf-inline-code">{{ p.after ?? "—" }}</code>
              </span>
            </li>

            <li
              v-for="chainName in diff.reorderedChains"
              :key="`order-${chainName}`"
              class="hf-diff-item"
            >
              <span class="hf-status-pill" data-tone="info">顺序调整</span>
              <span
                ><strong>{{ chainName }}</strong> 链内规则匹配优先级顺序已重新排列</span
              >
            </li>

            <li v-for="(item, idx) in diff.ruleChanges" :key="`rule-${idx}`" class="hf-diff-item">
              <span class="hf-status-pill" :data-tone="diffBadgeMeta(item.kind).tone">
                {{ diffBadgeMeta(item.kind).label }}
              </span>
              <div class="hf-diff-copy">
                <span>
                  <strong class="hf-mono">[{{ item.chain }} #{{ item.index }}]</strong>
                  {{ item.humanSummary }}
                </span>
                <small v-if="item.previousSummary" class="hf-muted">
                  原规则：{{ item.previousSummary }}
                </small>
              </div>
            </li>
          </ul>
        </section>

        <section
          v-if="preview.humanSummaries.length > 0"
          class="hf-diff-section"
          aria-label="生效后 INPUT 链白话清单"
        >
          <div class="hf-diff-head">
            <strong>预编译后 INPUT 链生效顺序（共 {{ preview.humanSummaries.length }} 条）</strong>
            <span v-if="preservedTables.length > 0 || preservedChains.length > 0" class="hf-muted">
              无损保留：{{ [...preservedTables, ...preservedChains].slice(0, 5).join(", ") }}
            </span>
          </div>
          <ol class="hf-compiled-summary-list hf-num">
            <li v-for="(line, idx) in preview.humanSummaries" :key="idx">
              {{ line }}
            </li>
          </ol>
        </section>

        <div class="hf-collapse-box">
          <button
            type="button"
            class="hf-collapse-toggle"
            :aria-expanded="showRestoreText"
            @click="showRestoreText = !showRestoreText"
          >
            <ChevronRight :size="16" :class="{ rotated: showRestoreText }" />
            <span>iptables-save / iptables-restore 原子快照原始文本预览</span>
          </button>
          <div v-show="showRestoreText" class="hf-collapse-body">
            <pre
              class="hf-code-block hf-restore-preview hf-mono"
              data-testid="iptables-restore-preview"
              >{{ preview.compiledRestoreText }}</pre>
          </div>
        </div>
      </template>
    </div>
  </FormModal>
</template>
