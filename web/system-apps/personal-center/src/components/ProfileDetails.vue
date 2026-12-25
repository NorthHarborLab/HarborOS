<script setup lang="ts">
import type { DesktopSelfState } from "@harbor/desktop-sdk";
import { computed } from "vue";
import TelegramAccount from "./TelegramAccount.vue";
const props = defineProps<{ state: DesktopSelfState; busy: boolean }>();
const emit = defineEmits<{ bind: []; unbind: [] }>();
const birthdayText = computed(
  () => props.state.birthday?.replaceAll("-", " / ") || "未设置（选填）",
);
</script>
<template>
  <dl class="personal-fields">
    <div>
      <dt>显示名称</dt>
      <dd>{{ state.displayName }}</dd>
    </div>
    <div>
      <dt>用户名</dt>
      <dd>{{ state.username }}</dd>
    </div>
    <div>
      <dt>电子邮箱</dt>
      <dd>{{ state.email || "未设置" }}</dd>
    </div>
    <div>
      <dt>手机号</dt>
      <dd>{{ state.phoneNumber || "未设置（选填）" }}</dd>
    </div>
    <div>
      <dt>Telegram</dt>
      <dd>
        <TelegramAccount
          :state="state"
          :busy="busy"
          @bind="emit('bind')"
          @unbind="emit('unbind')"
        />
      </dd>
    </div>
    <div>
      <dt>生日</dt>
      <dd>{{ birthdayText }}</dd>
    </div>
  </dl>
</template>
<style scoped>
dd {
  overflow-wrap: anywhere;
}
</style>
