<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { LockKeyhole, LogOut } from "lucide-vue-next";
import { formatDesktopTime, toDesktopZonedParts } from "@desktop/ui/dateTime";
import { WEEKDAY_NAMES } from "../calendar/calendar";

const props = defineProps<{
  name: string;
  background: string;
  busy: boolean;
  error: string;
}>();
const emit = defineEmits<{ unlock: [password: string]; logout: [] }>();
const dialog = ref<HTMLDialogElement>();
const passwordInput = ref<HTMLInputElement>();
const password = ref("");
const now = ref(new Date());
let timer = 0;
const time = computed(() => formatDesktopTime(now.value, { includeSeconds: false }));
const date = computed(() => {
  const parts = toDesktopZonedParts(now.value);
  if (!parts) return "";
  return `${parts.month}月${parts.day}日 ${WEEKDAY_NAMES[parts.weekdayIndex] ?? ""}`;
});

function submit() {
  if (!props.busy && password.value) emit("unlock", password.value);
}

function keepOpen(event: Event) {
  event.preventDefault();
}

watch(
  () => props.error,
  async (value, previous) => {
    if (!value || value === previous) return;
    password.value = "";
    await nextTick();
    passwordInput.value?.focus();
  },
);

onMounted(async () => {
  now.value = new Date();
  timer = window.setInterval(() => (now.value = new Date()), 1_000);
  await nextTick();
  if (dialog.value && !dialog.value.open) dialog.value.showModal();
  passwordInput.value?.focus();
});
onBeforeUnmount(() => window.clearInterval(timer));
</script>

<template>
  <dialog
    ref="dialog"
    class="lock-screen"
    :style="{ background }"
    aria-labelledby="lock-screen-title"
    @cancel="keepOpen"
  >
    <div class="lock-shade" />
    <main class="lock-content">
      <section class="lock-clock" aria-label="当前时间">
        <time>{{ time }}</time>
        <p>{{ date }}</p>
      </section>
      <form class="unlock-card" @submit.prevent="submit">
        <span class="lock-avatar" aria-hidden="true"><LockKeyhole :size="28" /></span>
        <h1 id="lock-screen-title">{{ name }}</h1>
        <p class="lock-caption">桌面已锁定</p>
        <div class="unlock-field">
          <label for="local-unlock-password" class="sr-only">锁屏密码</label>
          <input
            id="local-unlock-password"
            ref="passwordInput"
            v-model="password"
            type="password"
            maxlength="64"
            autocomplete="current-password"
            placeholder="输入本机锁屏密码"
            :disabled="busy"
          />
          <button type="submit" :disabled="busy || !password">
            {{ busy ? "验证中…" : "解锁" }}
          </button>
        </div>
        <p v-if="error" class="unlock-error" role="alert">{{ error }}</p>
        <p class="local-note">这是当前标签页的本机遮挡，不代替账号权限。</p>
        <button type="button" class="logout-button" :disabled="busy" @click="emit('logout')">
          <LogOut :size="14" />忘记密码？退出重新登录
        </button>
      </form>
    </main>
  </dialog>
</template>

<style scoped>
.lock-screen {
  width: 100vw;
  max-width: none;
  height: 100vh;
  max-height: none;
  margin: 0;
  padding: 0;
  color: #fff;
  border: 0;
  overflow: hidden;
}
.lock-screen::backdrop {
  background: #202020;
}
.lock-shade {
  position: absolute;
  inset: 0;
  background:
    radial-gradient(circle at 50% 42%, transparent 0, rgb(0 0 0 / 20%) 48%, rgb(0 0 0 / 56%) 100%),
    linear-gradient(180deg, rgb(0 0 0 / 16%), rgb(0 0 0 / 42%));
  backdrop-filter: blur(12px) saturate(120%);
}
.lock-content {
  position: relative;
  z-index: 1;
  display: grid;
  grid-template-rows: 1fr auto 1fr;
  width: 100%;
  height: 100%;
  padding: clamp(28px, 5vw, 72px);
  box-sizing: border-box;
}
.lock-clock {
  align-self: end;
  justify-self: center;
  margin-bottom: 32px;
  text-align: center;
  text-shadow: 0 2px 16px rgb(0 20 47 / 30%);
}
.lock-clock time {
  font-size: clamp(56px, 9vw, 96px);
  font-weight: 250;
  line-height: 1;
  letter-spacing: -0.04em;
  font-variant-numeric: tabular-nums;
}
.lock-clock p {
  margin: 12px 0 0;
  font-size: 16px;
  letter-spacing: 0.04em;
}
.unlock-card {
  align-self: center;
  justify-self: center;
  display: flex;
  flex-direction: column;
  align-items: center;
  width: min(360px, calc(100vw - 40px));
  padding: 28px 30px 24px;
  background: rgb(32 32 32 / 64%);
  border: 1px solid rgb(255 255 255 / 16%);
  border-radius: 12px;
  box-shadow: var(--shadow-elevated);
  backdrop-filter: blur(24px) saturate(180%);
  box-sizing: border-box;
}
.lock-avatar {
  display: grid;
  place-items: center;
  width: 58px;
  height: 58px;
  margin-bottom: 13px;
  color: #f5faff;
  background: rgb(255 255 255 / 14%);
  border: 1px solid rgb(255 255 255 / 22%);
  border-radius: 999px;
}
.unlock-card h1 {
  margin: 0;
  font-size: 20px;
  font-weight: 600;
}
.lock-caption {
  margin: 5px 0 20px;
  color: rgb(255 255 255 / 70%);
  font-size: 13px;
}
.unlock-field {
  display: flex;
  width: 100%;
  overflow: hidden;
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  box-shadow: var(--shadow-soft);
}
.unlock-field:focus-within {
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.unlock-field input {
  min-width: 0;
  flex: 1;
  height: 40px;
  padding: 0 12px;
  color: var(--text);
  background: transparent;
  border: 0;
  outline: none;
}
.unlock-field button {
  min-width: 70px;
  color: var(--on-accent);
  background: var(--accent);
  border: 0;
  cursor: pointer;
}
.unlock-field button:hover:not(:disabled) {
  background: var(--accent-hover);
}
.unlock-field button:disabled,
.logout-button:disabled {
  cursor: default;
  opacity: 0.62;
}
.unlock-error {
  margin: 12px 0 0;
  color: #ffe1e1;
  font-size: 13px;
  text-align: center;
}
.local-note {
  margin: 18px 0 8px;
  color: rgb(255 255 255 / 66%);
  font-size: 12px;
  text-align: center;
}
.logout-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  padding: 5px 8px;
  color: rgb(255 255 255 / 86%);
  background: transparent;
  border: 0;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
}
.logout-button > svg {
  display: block;
  flex: none;
}
.logout-button:hover:not(:disabled) {
  color: #fff;
  text-decoration: underline;
}
.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  padding: 0;
  margin: -1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}
@media (max-height: 620px) {
  .lock-content {
    grid-template-rows: auto 1fr;
  }
  .lock-clock {
    align-self: center;
    margin-bottom: 18px;
  }
  .lock-clock time {
    font-size: 44px;
  }
  .unlock-card {
    padding-block: 20px;
  }
}
</style>
