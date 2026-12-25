<script setup lang="ts">
import type { DesktopSelfState } from "@harbor/desktop-sdk";
import { KeyRound, ShieldCheck } from "lucide-vue-next";
defineProps<{ state: DesktopSelfState; busy: boolean }>();
const emit = defineEmits<{ mfa: []; password: [] }>();
</script>
<template>
  <section class="account-security-panel" aria-labelledby="security-heading">
    <header class="profile-heading">
      <div>
        <h2 id="security-heading">账号安全</h2>
        <p>管理登录密码与多因素认证，保护你的账号</p>
      </div>
    </header>
    <div class="security-setting-row">
      <ShieldCheck :size="24" />
      <div>
        <h3>
          MFA {{ state.mfaEmergencyDisabled ? "应急禁用" : state.mfaEnabled ? "已启用" : "未启用" }}
        </h3>
        <p v-if="state.mfaRequired" class="security-warning">当前角色要求 MFA</p>
        <p v-else>使用身份验证器为登录提供额外保护</p>
      </div>
      <button class="button secondary" :disabled="busy" @click="emit('mfa')">管理 MFA</button>
    </div>
    <div class="security-setting-row">
      <KeyRound :size="24" />
      <div>
        <h3>登录密码</h3>
        <p>
          修改密码将通过 Linux PAM
          同步更新当前宿主机系统账号的登录密码；更新后全部会话与设备信任失效。
        </p>
      </div>
      <button class="button secondary" :disabled="busy" @click="emit('password')">修改密码</button>
    </div>
    <dl class="personal-fields">
      <div>
        <dt>会话上限</dt>
        <dd>{{ state.currentSessionLimit }}</dd>
      </div>
    </dl>
  </section>
</template>
