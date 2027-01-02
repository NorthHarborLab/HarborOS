<script setup lang="ts">
import { watch } from "vue";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Check, Copy, KeyRound, Plus, RefreshCw, ShieldCheck } from "lucide-vue-next";
import type { SshKeyGenerateDraft, SshKeyGenerateErrors } from "../helpers/sshKeys";
import type { DesktopDevSshKeyItem } from "@mistyberry/desktop-sdk";
import { formatShortTime } from "../helpers/gitReview";

const feedback = useAppFeedback();
const props = defineProps<{
  open: boolean;
  sshDirectory: string;
  keys: DesktopDevSshKeyItem[];
  loading: boolean;
  generating: boolean;
  canManageProject: boolean;
  allowPickForProject: boolean;
  selectedProjectKeyName: string;
  draft: SshKeyGenerateDraft;
  errors: SshKeyGenerateErrors;
}>();

watch(
  () => props.errors,
  (errors) => {
    const messages = Object.values(errors).filter(Boolean);
    if (props.open && messages.length) void feedback.tip.error(messages.join("\n"));
  },
);

const emit = defineEmits<{
  close: [];
  refresh: [];
  "update:draft": [value: SshKeyGenerateDraft];
  generate: [];
  "copy-public-key": [item: DesktopDevSshKeyItem];
  "pick-for-project": [keyName: string];
}>();

function updateField<K extends keyof SshKeyGenerateDraft>(
  key: K,
  value: SshKeyGenerateDraft[K],
): void {
  emit("update:draft", {
    ...props.draft,
    [key]: value,
  });
}
</script>

<template>
  <FormModal
    class="hw-compact-modal dw-ssh-center-modal"
    :open="open"
    title="SSH 密钥与凭据中心"
    :busy="generating"
    :show-reset="false"
    confirm-text="完成"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="dw-ssh-center-body">
      <!-- 顶部目录说明与刷新 -->
      <div class="dw-ssh-summary">
        <div class="dw-ssh-summary-text">
          <span class="dw-section-title">
            <ShieldCheck :size="16" />
            <span>本机 SSH 公钥清单</span>
            <em class="dw-count-badge dw-num">{{ keys.length }}</em>
          </span>
          <small class="dw-muted">
            扫描目录：<code class="dw-inline-code">{{ sshDirectory || "~/.ssh" }}</code
            >（仅读取 `.pub` 公钥与指纹元数据，私钥永不出宿主机）
          </small>
        </div>
        <button
          type="button"
          class="button dw-compact-cta"
          :disabled="loading"
          data-testid="refresh-ssh-keys-btn"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" :class="{ 'dw-spin': loading }" />
          <span>刷新列表</span>
        </button>
      </div>

      <!-- 在线生成无口令 ed25519 密钥对表单 -->
      <section
        v-if="canManageProject"
        class="dw-ssh-generate-card"
        aria-label="在线生成 ed25519 SSH 密钥对"
      >
        <div class="dw-section-title">
          <KeyRound :size="14" />
          <span>在线生成新的 ed25519 密钥对</span>
        </div>
        <div class="dw-ssh-generate-grid">
          <label class="dw-field">
            <span class="dw-field-label">密钥文件名称 <em>*</em></span>
            <input
              type="text"
              maxlength="40"
              class="dw-mono"
              :disabled="generating"
              :aria-invalid="Boolean(errors.name)"
              :value="draft.name"
              placeholder="id_ed25519_mistyberry"
              data-testid="ssh-key-name-input"
              @input="updateField('name', ($event.target as HTMLInputElement).value)"
            />
          </label>

          <label class="dw-field">
            <span class="dw-field-label">公钥备注 Comment（可选）</span>
            <input
              type="text"
              maxlength="256"
              :disabled="generating"
              :aria-invalid="Boolean(errors.comment)"
              :value="draft.comment"
              placeholder="例如：mistyberry-workbench@dev-host"
              data-testid="ssh-key-comment-input"
              @input="updateField('comment', ($event.target as HTMLInputElement).value)"
            />
          </label>

          <div class="dw-ssh-generate-cta">
            <button
              type="button"
              class="button primary"
              :disabled="generating || !draft.name.trim()"
              data-testid="generate-ssh-key-btn"
              @click="emit('generate')"
            >
              <Plus :size="14" />
              <span>{{ generating ? "生成中…" : "生成 ed25519 密钥对" }}</span>
            </button>
          </div>
        </div>
      </section>

      <!-- 公钥列表（算法、SHA256 指纹、注释、一键复制公钥全文） -->
      <div v-if="loading && keys.length === 0" class="dw-pane-empty" role="status">
        正在读取本机 ~/.ssh 公钥目录…
      </div>
      <div v-else-if="keys.length === 0" class="dw-inline-empty">
        <span>当前宿主机 ~/.ssh 目录暂无 `.pub` 公钥文件</span>
        <small
          >在上方输入密钥名称即可一键调用 ssh-keygen 生成安全的 ed25519 密钥对，并复制公钥部署至
          GitHub / GitLab Deploy Keys。</small
        >
      </div>
      <div v-else class="dw-ssh-key-list" role="list">
        <article
          v-for="item in keys"
          :key="item.name"
          role="listitem"
          class="dw-ssh-key-card"
          :data-testid="`ssh-key-card-${item.name}`"
        >
          <div class="dw-ssh-key-top">
            <div class="dw-ssh-key-title">
              <KeyRound :size="14" />
              <strong class="dw-mono">{{ item.name }}</strong>
              <span class="dw-tag" data-tone="info">{{ item.algorithm }}</span>
              <span class="dw-tag" :data-tone="item.hasPrivateKey ? 'success' : 'warning'">
                {{ item.hasPrivateKey ? "私钥就绪" : "仅公钥" }}
              </span>
            </div>

            <div class="dw-ssh-key-actions">
              <button
                v-if="allowPickForProject && item.hasPrivateKey"
                type="button"
                class="button dw-compact-cta"
                :class="{ active: selectedProjectKeyName === item.name }"
                :data-testid="`pick-ssh-key-${item.name}`"
                @click="emit('pick-for-project', item.name)"
              >
                <Check v-if="selectedProjectKeyName === item.name" :size="14" />
                <span>{{
                  selectedProjectKeyName === item.name ? "已绑定表单" : "选为项目密钥"
                }}</span>
              </button>
              <button
                type="button"
                class="button dw-compact-cta"
                :data-testid="`copy-ssh-pubkey-${item.name}`"
                @click="emit('copy-public-key', item)"
              >
                <Copy :size="14" />
                <span>复制公钥全文</span>
              </button>
            </div>
          </div>

          <div class="dw-ssh-key-meta">
            <span class="dw-mono">指纹: {{ item.fingerprint }}</span>
            <span v-if="item.comment">备注: {{ item.comment }}</span>
            <span class="dw-spacer" />
            <time class="dw-num">更新于 {{ formatShortTime(item.updatedAt) }}</time>
          </div>

          <pre class="dw-ssh-pubkey-preview dw-mono">{{ item.publicKey }}</pre>
        </article>
      </div>
    </div>
  </FormModal>
</template>
