<script setup lang="ts">
import type { DesktopPreferences } from "@desktop/core";
import { useMotion } from "@desktop/ui/useMotion";
import { defaultTheme } from "@desktop/ui/theme";
import {
  ChevronRight,
  Eye,
  EyeOff,
  Fingerprint,
  LockKeyhole,
  Moon,
  Server,
  ShieldCheck,
  Smartphone,
  Sun,
  UserRound,
} from "lucide-vue-next";
import { computed, inject, onBeforeUnmount, reactive, ref, watch } from "vue";

import { useDesktopTheme } from "../../preferences/useDesktopTheme";
import { DEFAULT_LOGIN_PAGE, loginPageVariantKey } from "../loginAppearance";
import { useAuthStore } from "../store";

type LoginMode = "ciba" | "passkey" | "password";

const auth = useAuthStore();
const motion = useMotion();
const appearance = inject(loginPageVariantKey, DEFAULT_LOGIN_PAGE);
const host = window.location.host;
const themePreferences = ref<Pick<DesktopPreferences, "themeMode" | "accentColor">>({
  themeMode: "system",
  accentColor: defaultTheme.accentColor,
});
const theme = useDesktopTheme(themePreferences);
const dark = computed(() => theme.value.mode === "dark");
const themeLabel = computed(() => (dark.value ? "切换到浅色模式" : "切换到深色模式"));
const credentials = reactive({ identifier: "", password: "" });
const bootstrapForm = reactive({
  username: "admin",
  displayName: "系统管理员",
  password: "",
  confirm: "",
});
const password = reactive({ current: "", next: "", confirmation: "" });
const mfaCode = ref("");
const trustDevice = ref(false);
const passwordVisible = ref(false);
const localError = ref("");
const loginMode = ref<LoginMode>("password");
const remainingSeconds = ref(0);
let pollTimer: number | undefined;
let countdownTimer: number | undefined;

const availableModes = computed<Array<{ id: LoginMode; label: string }>>(() => {
  if (!auth.capabilities.webPasswordlessEnabled) return [{ id: "password", label: "密码" }];
  const modes: Array<{ id: LoginMode; label: string }> = [];
  if (auth.capabilities.passwordLoginEnabled) modes.push({ id: "password", label: "密码" });
  if (auth.capabilities.cibaLoginEnabled) modes.push({ id: "ciba", label: "设备确认" });
  if (auth.capabilities.passkeyLoginEnabled) modes.push({ id: "passkey", label: "通行密钥" });
  return modes.length ? modes : [{ id: "password", label: "密码" }];
});

watch(
  availableModes,
  (modes) => {
    if (!modes.some((m) => m.id === loginMode.value)) {
      loginMode.value = modes[0]?.id ?? "password";
    }
  },
  { immediate: true },
);

watch(
  () => auth.cibaChallenge,
  (challenge) => {
    stopCibaTimers();
    if (!challenge) {
      remainingSeconds.value = 0;
      return;
    }
    const deadlineMs = Date.parse(challenge.expiresAt);
    const updateRemaining = (): void => {
      remainingSeconds.value = Math.max(0, Math.ceil((deadlineMs - Date.now()) / 1000));
    };
    updateRemaining();
    countdownTimer = window.setInterval(updateRemaining, 1000);
    const intervalMs = Math.max(1500, (challenge.pollIntervalSeconds || 2) * 1000);
    pollTimer = window.setInterval(() => {
      void auth.pollCibaOnce();
    }, intervalMs);
  },
);

function stopCibaTimers(): void {
  if (pollTimer !== undefined) {
    window.clearInterval(pollTimer);
    pollTimer = undefined;
  }
  if (countdownTimer !== undefined) {
    window.clearInterval(countdownTimer);
    countdownTimer = undefined;
  }
}

onBeforeUnmount(stopCibaTimers);
const title = computed(() => {
  if (auth.phase === "bootstrap") return "初始化 MistyBerry";
  if (auth.phase === "change-password") return "设置新密码";
  if (auth.phase === "bind-mfa") return "绑定身份验证器";
  if (auth.phase === "verify-mfa") return "验证动态码";
  if (auth.phase === "initializing") return auth.error ? "无法恢复会话" : "正在恢复会话…";
  if (auth.phase === "authenticated") return auth.error ? "无法打开桌面" : "正在打开桌面…";
  if (auth.cibaChallenge) return "确认登录";
  return "登录你的 Linux 桌面";
});
const description = computed(() => {
  if (auth.phase === "bootstrap") return "首次启动，请创建首位系统管理员账号。";
  if (auth.phase === "change-password")
    return "首次登录需要更换临时密码。新密码至少需要 12 个字符。";
  if (auth.phase === "bind-mfa") {
    if (!auth.mfaSetup) return "请先打开手机上的身份验证器，准备添加账号。";
    return auth.mfaSetup.qrImage
      ? "用身份验证器扫描二维码，或手动添加下方密钥。"
      : "在身份验证器中手动添加下方密钥。";
  }
  if (auth.phase === "verify-mfa") return "请输入身份验证器中当前显示的动态码。";
  if (auth.cibaChallenge) return "请在已绑定的手机或终端上核对下方数字，一致后再确认登录。";
  return "";
});

function selectMode(mode: LoginMode) {
  if (mode === loginMode.value) return;
  localError.value = "";
  passwordVisible.value = false;
  trustDevice.value = false;
  auth.cancelCiba();
  loginMode.value = mode;
}

async function submitBootstrap(): Promise<void> {
  localError.value = "";
  if (bootstrapForm.password.length < 8) {
    localError.value = "管理员密码至少需要 8 个字符";
    return;
  }
  if (bootstrapForm.password !== bootstrapForm.confirm) {
    localError.value = "两次输入的密码不一致";
    return;
  }
  try {
    await auth.bootstrap({
      username: bootstrapForm.username.trim(),
      displayName: bootstrapForm.displayName.trim() || bootstrapForm.username.trim(),
      password: bootstrapForm.password,
    });
  } catch {
    /* store presents the error */
  }
}

async function submitLogin(): Promise<void> {
  localError.value = "";
  const identifier = credentials.identifier.trim();
  if (loginMode.value !== "passkey" && !identifier) {
    localError.value = "请输入用户名或邮箱";
    return;
  }
  try {
    if (loginMode.value === "ciba") await auth.startCiba(identifier);
    else if (loginMode.value === "passkey") await auth.loginWithPasskey(identifier || undefined);
    else await auth.login(identifier, credentials.password);
  } catch {
    /* store presents the error */
  }
}

async function submitPassword(): Promise<void> {
  localError.value = "";
  if (password.next !== password.confirmation) {
    localError.value = "两次输入的新密码不一致";
    return;
  }
  try {
    await auth.changeInitialPassword(password.current, password.next);
  } catch {
    /* store presents the error */
  }
}

async function beginMfa(): Promise<void> {
  try {
    await auth.startMfa();
  } catch {
    /* store presents the error */
  }
}

async function submitMfa(): Promise<void> {
  try {
    if (auth.phase === "bind-mfa") await auth.confirmMfa(mfaCode.value.trim());
    else await auth.verifyMfa(mfaCode.value.trim(), trustDevice.value);
  } catch {
    /* store presents the error */
  }
}
</script>

<template>
  <main class="login-screen" :class="`login-screen--${appearance}`">
    <section class="auth-panel" aria-labelledby="login-title">
      <div class="brand">
        <img src="/login-assets/mistyberry-mark.png" alt="" width="38" height="38" />
        <strong>MistyBerry</strong>
        <button
          class="icon-button"
          type="button"
          :aria-label="themeLabel"
          @click="themePreferences.themeMode = dark ? 'light' : 'dark'"
        >
          <Sun v-if="dark" :size="16" />
          <Moon v-else :size="16" />
        </button>
      </div>

      <Transition
        :css="false"
        @enter="(element, done) => motion.enter(element, done)"
        @enter-cancelled="motion.stop"
      >
        <div :key="auth.phase" class="auth-body">
          <header>
            <h1 id="login-title">{{ title }}</h1>
            <p v-if="description">{{ description }}</p>
            <p v-else-if="auth.phase === 'login'" class="host">
              <Server :size="14" aria-hidden="true" />
              <span>{{ host }}</span>
            </p>
          </header>

          <form v-if="auth.phase === 'bootstrap'" @submit.prevent="submitBootstrap">
            <label for="boot-user">管理员用户名</label>
            <div class="input-shell">
              <UserRound :size="16" aria-hidden="true" />
              <input
                id="boot-user"
                v-model="bootstrapForm.username"
                autocomplete="username"
                required
              />
            </div>
            <label for="boot-name">显示名称</label>
            <div class="input-shell">
              <input id="boot-name" v-model="bootstrapForm.displayName" required />
            </div>
            <label for="boot-pwd">密码</label>
            <div class="input-shell">
              <LockKeyhole :size="16" aria-hidden="true" />
              <input
                id="boot-pwd"
                v-model="bootstrapForm.password"
                type="password"
                minlength="8"
                autocomplete="new-password"
                required
              />
            </div>
            <label for="boot-confirm">确认密码</label>
            <div class="input-shell">
              <LockKeyhole :size="16" aria-hidden="true" />
              <input
                id="boot-confirm"
                v-model="bootstrapForm.confirm"
                type="password"
                minlength="8"
                autocomplete="new-password"
                required
              />
            </div>
            <button class="button primary" :disabled="auth.busy" type="submit">
              {{ auth.busy ? "正在初始化…" : "创建并进入桌面" }}
              <ChevronRight :size="16" aria-hidden="true" />
            </button>
          </form>

          <template v-else-if="auth.phase === 'login'">
            <div v-if="availableModes.length > 1" class="modes" role="group" aria-label="登录方式">
              <button
                v-for="mode in availableModes"
                :key="mode.id"
                class="button"
                type="button"
                :aria-pressed="loginMode === mode.id"
                :disabled="auth.busy"
                @click="selectMode(mode.id)"
              >
                {{ mode.label }}
              </button>
            </div>

            <div v-if="auth.cibaChallenge" class="challenge" role="status">
              <output aria-label="登录确认码">{{ auth.cibaChallenge.bindingCode }}</output>
              <p>等待设备确认，剩余 {{ remainingSeconds }} 秒</p>
              <button class="button secondary" type="button" @click="auth.cancelCiba">
                取消确认
              </button>
            </div>
            <form v-else @submit.prevent="submitLogin">
              <label for="identifier">用户名或邮箱</label>
              <div class="input-shell">
                <UserRound :size="16" aria-hidden="true" />
                <input
                  id="identifier"
                  v-model="credentials.identifier"
                  :autocomplete="loginMode === 'passkey' ? 'username webauthn' : 'username'"
                  :placeholder="
                    loginMode === 'passkey' ? '可留空，直接选择通行密钥' : '请输入用户名或邮箱'
                  "
                  :required="loginMode !== 'passkey'"
                  autocapitalize="none"
                  :spellcheck="false"
                />
              </div>
              <template v-if="loginMode === 'password'">
                <label for="login-password">密码</label>
                <div class="input-shell">
                  <LockKeyhole :size="16" aria-hidden="true" />
                  <input
                    id="login-password"
                    v-model="credentials.password"
                    autocomplete="current-password"
                    placeholder="请输入密码"
                    required
                    :type="passwordVisible ? 'text' : 'password'"
                  />
                  <button
                    class="icon-button"
                    type="button"
                    :aria-label="passwordVisible ? '隐藏密码' : '显示密码'"
                    @click="passwordVisible = !passwordVisible"
                  >
                    <EyeOff v-if="passwordVisible" :size="16" />
                    <Eye v-else :size="16" />
                  </button>
                </div>
                <label class="trust-option">
                  <input v-model="trustDevice" type="checkbox" aria-describedby="trust-note" />
                  <span>信任此设备 7 天</span>
                </label>
                <p id="trust-note">仅限私人设备，验证动态码后生效。</p>
                <button class="button primary" :disabled="auth.busy" type="submit">
                  {{ auth.busy ? "正在登录…" : "登录" }}
                  <ChevronRight :size="16" aria-hidden="true" />
                </button>
              </template>
              <button
                v-else-if="loginMode === 'ciba'"
                class="button primary"
                :disabled="auth.busy"
                type="submit"
              >
                <Smartphone :size="16" />
                {{ auth.busy ? "正在发送…" : "发送登录请求" }}
              </button>
              <button v-else class="button primary" :disabled="auth.busy" type="submit">
                <Fingerprint :size="16" />
                {{ auth.busy ? "正在等待验证…" : "使用通行密钥登录" }}
              </button>
            </form>
          </template>

          <form v-else-if="auth.phase === 'change-password'" @submit.prevent="submitPassword">
            <label for="current-password">当前临时密码</label>
            <div class="input-shell">
              <input
                id="current-password"
                v-model="password.current"
                autocomplete="current-password"
                required
                type="password"
              />
            </div>
            <label for="new-password">新密码</label>
            <div class="input-shell">
              <input
                id="new-password"
                v-model="password.next"
                autocomplete="new-password"
                minlength="12"
                required
                type="password"
              />
            </div>
            <label for="confirm-password">确认新密码</label>
            <div class="input-shell">
              <input
                id="confirm-password"
                v-model="password.confirmation"
                autocomplete="new-password"
                required
                type="password"
              />
            </div>
            <button class="button primary" :disabled="auth.busy" type="submit">确认并继续</button>
          </form>

          <template v-else-if="auth.phase === 'bind-mfa'">
            <button
              v-if="!auth.mfaSetup"
              class="button primary"
              :disabled="auth.busy"
              type="button"
              @click="beginMfa"
            >
              开始绑定
            </button>
            <form v-else @submit.prevent="submitMfa">
              <img
                v-if="auth.mfaSetup.qrImage"
                :src="auth.mfaSetup.qrImage"
                alt="身份验证器绑定二维码"
                class="mfa-qr"
              />
              <output aria-label="身份验证器密钥">{{ auth.mfaSetup.secret }}</output>
              <label for="bind-code">6 位动态码</label>
              <div class="input-shell code-shell">
                <input
                  id="bind-code"
                  v-model="mfaCode"
                  autocomplete="one-time-code"
                  inputmode="numeric"
                  maxlength="6"
                  pattern="[0-9]{6}"
                  placeholder="000000"
                  required
                />
              </div>
              <button class="button primary" :disabled="auth.busy" type="submit">完成绑定</button>
            </form>
          </template>

          <form v-else-if="auth.phase === 'verify-mfa'" @submit.prevent="submitMfa">
            <label for="verify-code">6 位动态码</label>
            <div class="input-shell code-shell">
              <input
                id="verify-code"
                v-model="mfaCode"
                autofocus
                autocomplete="one-time-code"
                inputmode="numeric"
                maxlength="6"
                pattern="[0-9]{6}"
                placeholder="000000"
                required
              />
            </div>
            <p v-if="trustDevice" class="trust-summary">
              <ShieldCheck :size="16" />验证成功后将信任此设备 7 天
            </p>
            <button class="button primary" :disabled="auth.busy" type="submit">
              {{ auth.busy ? "正在验证…" : "验证并登录" }}
            </button>
          </form>

          <button
            v-else-if="auth.error"
            class="button secondary"
            :disabled="auth.busy"
            type="button"
            @click="auth.initialize"
          >
            重试
          </button>
          <div v-else role="status" class="spinner" aria-label="正在加载" />
        </div>
      </Transition>
      <p v-if="localError || auth.error" class="error-box" role="alert">
        {{ localError || auth.error }}
      </p>
    </section>
  </main>
</template>

<style scoped>
.login-screen {
  min-height: 100dvh;
  display: grid;
  align-items: center;
  grid-template-columns: minmax(0, 1fr);
  padding: 32px max(24px, calc(26vw - 216px));
  background: var(--canvas) right center / cover no-repeat;
  font-variant-numeric: tabular-nums;
}
.login-screen--graphite-gateway {
  background-image: url("/login-assets/graphite-gateway.png");
}
.login-screen--quiet-console {
  background-image: url("/login-assets/quiet-console.png");
  background-position-x: 75%;
}
.login-screen--deep-harbor {
  background-image: url("/login-assets/deep-harbor.png");
  background-position-x: left;
  justify-items: end;
}
.auth-panel {
  width: min(100%, 432px);
  padding: 36px;
  color: var(--text);
  background: color-mix(in srgb, var(--surface-glass) 65%, var(--surface));
  border: 1px solid var(--border-strong);
  border-radius: 12px;
  box-shadow: var(--shadow-elevated);
  backdrop-filter: blur(28px) saturate(150%);
  font-size: 14px;
  line-height: 20px;
}
.brand,
.host,
.trust-option,
.trust-summary,
.input-shell {
  display: flex;
  align-items: center;
  gap: 9px;
}
.brand {
  color: var(--text-strong);
  font-size: 18px;
  letter-spacing: -0.02em;
  margin-bottom: 30px;
}
.brand strong {
  font-weight: 600;
}
.brand img {
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}
.icon-button {
  margin-left: auto;
  flex: none;
  color: var(--text-muted);
}
h1 {
  margin: 0;
  font-size: 28px;
  line-height: 36px;
  letter-spacing: -0.01em;
  font-weight: 600;
  color: var(--text-strong);
}
header {
  margin-bottom: 24px;
}
p {
  margin: 0;
  color: var(--text-muted);
}
header p {
  margin-top: 8px;
  line-height: 22px;
  font-size: 15px;
}
.host {
  font: 13px/20px var(--font-mono);
  gap: 7px;
}
svg {
  flex: none;
}
form,
.challenge {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 8px;
}
.modes {
  display: grid;
  grid-auto-flow: column;
  grid-auto-columns: 1fr;
  padding: 3px;
  border-radius: 6px;
  margin-bottom: 20px;
  background: var(--surface-subtle);
  border: 1px solid var(--border);
}
.modes button {
  min-width: 0;
  padding: 0 4px;
  font-size: 13px;
  color: var(--text-muted);
  background: transparent;
}
.modes button:hover:enabled {
  background: var(--control-hover);
}
.modes button:active:enabled {
  background: var(--control-active);
}
.modes button[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--surface-elevated);
  border-color: var(--accent-border);
  box-shadow: var(--shadow-soft);
  font-weight: 600;
}
label {
  font-size: 13px;
  font-weight: 500;
  color: var(--text-strong);
}
.input-shell + label,
output + label {
  margin-top: 10px;
}
.input-shell {
  height: 44px;
  padding: 0 5px 0 12px;
  gap: 10px;
  color: var(--text-muted);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-bottom-color: var(--text-subtle);
  border-radius: 4px;
}
.input-shell:hover {
  border-color: var(--text-subtle);
}
.input-shell:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.input-shell input {
  width: 100%;
  min-width: 0;
  height: 100%;
  padding: 0;
  background: transparent;
  color: var(--text-strong);
  border: 0;
  outline: none;
}
.input-shell input::placeholder {
  color: var(--text-muted);
}
.trust-option {
  width: fit-content;
  cursor: pointer;
  white-space: nowrap;
}
.trust-option input {
  width: 18px;
  height: 18px;
  margin: 0;
  accent-color: var(--accent);
  cursor: pointer;
}
#trust-note {
  font-size: 12px;
  line-height: 18px;
  margin: -4px 0 0 27px;
}
.auth-body .button:is(.primary, .secondary) {
  width: 100%;
  min-height: 44px;
  font-size: 14px;
  font-weight: 600;
  gap: 10px;
}
form .button,
.challenge .button {
  margin-top: 16px;
}
.trust-summary {
  font-size: 13px;
  margin-top: 8px;
}
output {
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 4px;
  overflow-wrap: anywhere;
  font: 13px/20px var(--font-mono);
}
.mfa-qr {
  width: min(100%, 180px);
  margin: 0 auto 6px;
  border-radius: 4px;
}
.challenge {
  text-align: center;
}
.challenge output,
.code-shell input {
  font: 600 20px/28px var(--font-mono);
  text-align: center;
  letter-spacing: 0.3em;
}
.error-box {
  margin-top: 16px;
}
@media (max-width: 840px) {
  .login-screen {
    justify-items: center;
    padding: 24px 16px;
  }
}
@media (max-width: 480px), (max-height: 600px) {
  .auth-panel {
    padding: 24px clamp(16px, 5vw, 28px);
  }
  .brand {
    font-size: 16px;
    margin-bottom: 20px;
  }
  h1 {
    font-size: 24px;
    line-height: 32px;
  }
  header {
    margin-bottom: 18px;
  }
  .input-shell input {
    font-size: 16px;
  }
}
@media (forced-colors: active) {
  .login-screen {
    background-image: none;
  }
  .input-shell:focus-within,
  .modes button[aria-pressed="true"] {
    outline: 2px solid Highlight;
  }
}
</style>
