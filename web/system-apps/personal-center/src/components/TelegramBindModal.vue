<script setup lang="ts">
import {
  copyTextToClipboard,
  formatDesktopDateTime,
  type DesktopSelfService,
  type DesktopTelegramBindingChallenge,
  type DesktopTelegramBindingVerification,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { Copy, ExternalLink, RefreshCw } from "lucide-vue-next";
import { onBeforeUnmount, onMounted, ref } from "vue";
import { profileError } from "../definitions/profile";

const props = defineProps<{ self: DesktopSelfService }>();
const emit = defineEmits<{ cancel: []; bound: [result: DesktopTelegramBindingVerification] }>();
const challenge = ref<DesktopTelegramBindingChallenge>();
const loading = ref(false);
const verifying = ref(false);
const manual = ref(false);
const expired = ref(false);
const error = ref("");
const feedback = ref("");
let disposed = false;
let poll: number | undefined;
let expiry: number | undefined;

function stopTimers() {
  window.clearInterval(poll);
  window.clearTimeout(expiry);
}

function expire() {
  stopTimers();
  expired.value = true;
  feedback.value = "";
  error.value = "绑定口令已过期，请重新生成绑定口令";
}

async function generate() {
  if (loading.value || verifying.value) return;
  stopTimers();
  loading.value = true;
  expired.value = false;
  challenge.value = undefined;
  error.value = "";
  feedback.value = "";
  try {
    const next = await props.self.startTelegramBinding();
    if (disposed) return;
    const remaining = Date.parse(next.expiresAt) - Date.now();
    if (
      !Number.isFinite(remaining) ||
      !/^[a-zA-Z0-9_]+$/.test(next.botUsername) ||
      next.deepLinkUrl !==
        `https://t.me/${next.botUsername}?start=${encodeURIComponent(next.bindingCode)}`
    )
      throw new Error("机器人绑定信息无效，请重试");
    challenge.value = next;
    if (remaining <= 0) return expire();
    expiry = window.setTimeout(expire, remaining);
    poll = window.setInterval(() => {
      if (!document.hidden) void verify(false);
    }, 4000);
  } catch (reason) {
    if (!disposed) error.value = profileError(reason);
  } finally {
    loading.value = false;
  }
}

async function verify(requested: boolean) {
  const current = challenge.value;
  if (!current || expired.value || disposed) return;
  if (Date.parse(current.expiresAt) <= Date.now()) return expire();
  if (requested) {
    manual.value = true;
    feedback.value = "";
    error.value = "";
  }
  if (verifying.value) return;
  verifying.value = true;
  try {
    const result = await props.self.verifyTelegramBinding();
    if (disposed) return;
    if (result.bound) {
      stopTimers();
      emit("bound", result);
    } else if (manual.value && !expired.value) {
      feedback.value = `暂未收到您的绑定消息，请确认已在 Telegram 私聊向 @${current.botUsername} 发送口令 ${current.bindingCode}`;
    }
  } catch (reason) {
    if (disposed || expired.value) return;
    if (reason instanceof Error && Reflect.get(reason, "code") === "telegram-binding-expired")
      expire();
    else if (manual.value) error.value = profileError(reason);
  } finally {
    manual.value = false;
    verifying.value = false;
  }
}

async function copy(text: string, label: string) {
  const current = challenge.value;
  const copied = await copyTextToClipboard(text);
  if (current === challenge.value && !expired.value && !disposed)
    feedback.value = copied ? `${label}已复制` : "复制失败，请手动选择并复制";
}

onMounted(generate);
onBeforeUnmount(() => {
  disposed = true;
  stopTimers();
});
</script>

<template>
  <FormModal
    open
    class="telegram-modal"
    title="绑定 Telegram 机器人"
    :maximizable="false"
    :show-reset="false"
    :busy="manual"
    busy-text="正在验证…"
    :confirm-disabled="!challenge || expired"
    confirm-text="我已发送，立即验证"
    :draft-error="error"
    @cancel="emit('cancel')"
    @confirm="verify(true)"
  >
    <p v-if="loading" role="status">正在生成一次性绑定口令…</p>
    <button v-else-if="!challenge" type="button" class="button secondary" @click="generate">
      <RefreshCw :size="14" />重试
    </button>
    <ol v-else class="binding-steps">
      <li>
        <h3>关注机器人</h3>
        <p>{{ challenge.botDisplayName }} (@{{ challenge.botUsername }})</p>
        <div class="actions">
          <a
            v-if="!expired"
            :href="challenge.deepLinkUrl"
            target="_blank"
            rel="noopener noreferrer"
            class="button secondary"
          >
            <ExternalLink :size="14" />打开 Telegram 机器人
          </a>
          <button
            class="button secondary"
            type="button"
            @click="copy('@' + challenge.botUsername, '机器人账号')"
          >
            <Copy :size="14" />复制机器人账号
          </button>
        </div>
      </li>
      <li>
        <h3>发送绑定口令</h3>
        <p>在机器人私聊窗口发送该口令，或直接点击上方链接在 Telegram 中点开始。</p>
        <div class="actions">
          <code v-if="!expired">{{ challenge.bindingCode }}</code>
          <button
            class="button secondary"
            type="button"
            :disabled="expired"
            @click="copy(challenge.bindingCode, '口令')"
          >
            <Copy :size="14" />复制口令
          </button>
          <button class="button secondary" type="button" :disabled="verifying" @click="generate">
            <RefreshCw :size="14" />重新生成
          </button>
        </div>
        <small v-if="!expired"
          >一次性口令有效至
          <time :datetime="challenge.expiresAt">{{
            formatDesktopDateTime(challenge.expiresAt)
          }}</time
          >，请勿转发。</small
        >
      </li>
      <li>
        <h3>验证绑定</h3>
        <p role="status">
          {{
            expired
              ? "口令已失效，已停止检测。"
              : feedback || "每 4 秒自动检测一次，也可在发送后立即验证。"
          }}
        </p>
      </li>
    </ol>
  </FormModal>
</template>

<style scoped>
.form-modal.telegram-modal {
  width: min(520px, calc(100vw - 32px));
  overflow: hidden;
  font-size: 13px;
  line-height: 20px;
  font-variant-numeric: tabular-nums;
}
.binding-steps {
  margin: 0;
  padding-left: 20px;
  color: var(--text-muted);
  overflow-wrap: anywhere;
}
li + li {
  margin-top: 12px;
  padding-top: 12px;
  border-top: 1px solid var(--border);
}
li::marker {
  color: var(--accent-text);
  font-weight: 600;
}
h3 {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
  margin-bottom: 4px;
}
.actions {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 8px;
}
a {
  text-decoration: none;
}
a:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
code {
  padding: 6px 10px;
  font: 600 15px/20px var(--font-mono);
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
  color: var(--accent-text);
  user-select: all;
  border-radius: 4px;
}
small {
  display: block;
  font-size: 12px;
  margin-top: 6px;
}
</style>
