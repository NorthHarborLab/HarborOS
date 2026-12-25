<script setup lang="ts">
import { ref, watch } from "vue";
import FormModal from "@desktop/ui/FormModal.vue";
import TimeZoneSelect from "@desktop/ui/TimeZoneSelect.vue";
import type { DesktopPreferences } from "@desktop/core";
import { wallpapers } from "./constants";
import ThemeFields from "./ThemeFields.vue";

const props = defineProps<{
  open: boolean;
  value: DesktopPreferences;
  busy: boolean;
  error: string;
  hasLockPassword?: boolean;
}>();
const emit = defineEmits<{
  close: [];
  save: [DesktopPreferences];
  reload: [];
  configureLock: [];
}>();

const draft = ref<DesktopPreferences>({ ...props.value });
let snapshot: DesktopPreferences = { ...props.value };

watch(
  () => props.open,
  (open) => {
    if (open) {
      snapshot = { ...props.value, shortcutAppIds: [...props.value.shortcutAppIds] };
      draft.value = structuredClone(snapshot);
    }
  },
);

function reset() {
  draft.value = structuredClone(snapshot);
}
function select(id: string) {
  draft.value.wallpaperId = id;
}
</script>
<template>
  <FormModal
    :open="open"
    title="桌面个性化"
    :busy="busy"
    :maximizable="false"
    @cancel="emit('close')"
    @confirm="emit('save', draft)"
    @reset="reset"
  >
    <p class="section-description">外观、主题色、显示时区、壁纸和快捷方式均实时保存到服务器。</p>
    <ThemeFields v-model:mode="draft.themeMode" v-model:accent="draft.accentColor" />
    <div class="pref-field-group">
      <label class="field-label" for="desktop-timezone-select">显示时区</label>
      <TimeZoneSelect
        v-model="draft.timeZone"
        input-id="desktop-timezone-select"
        aria-label="显示时区"
        :include-system="true"
        :show-quick-actions="true"
        :show-preview="true"
      />
    </div>
    <fieldset class="wallpaper-fieldset">
      <legend>选择壁纸</legend>
      <div class="wallpaper-options">
        <button
          v-for="wallpaper in wallpapers"
          :key="wallpaper.id"
          type="button"
          class="wallpaper-option"
          :class="{ selected: draft.wallpaperId === wallpaper.id }"
          :aria-pressed="draft.wallpaperId === wallpaper.id"
          @click="select(wallpaper.id)"
        >
          <span class="wallpaper-preview" :style="{ background: wallpaper.background }" /><span>{{
            wallpaper.name
          }}</span>
        </button>
      </div>
    </fieldset>
    <label v-if="draft.wallpaperId === 'solid'" class="field-label"
      >背景颜色<input v-model="draft.backgroundColor" type="color"
    /></label>
    <div class="lock-password-row">
      <div class="lock-password-info">
        <strong>锁屏密码</strong>
        <span>{{
          hasLockPassword
            ? "已设置锁屏密码，已加密保存到服务器并跨浏览器保留。"
            : "尚未设置锁屏密码。"
        }}</span>
      </div>
      <button type="button" class="text-button" @click="emit('configureLock')">
        {{ hasLockPassword ? "修改锁屏密码" : "设置锁屏密码" }}
      </button>
    </div>
    <p class="settings-note">
      窗口布局、应用数据和锁屏校验信息在登录后自动加载到浏览器 SQLite
      缓存，并在变更时实时双写到服务器。
    </p>
    <div v-if="error" class="error-box" role="alert">
      {{ error
      }}<button type="button" class="text-button" @click="emit('reload')">
        重新加载服务端设置
      </button>
    </div>
  </FormModal>
</template>
<style scoped>
.pref-field-group {
  display: grid;
  gap: 6px;
  margin-bottom: 14px;
}
.lock-password-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin: 12px 0;
  padding: 10px 12px;
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.lock-password-info {
  display: grid;
  gap: 2px;
  font-size: 13px;
}
.lock-password-info span {
  color: var(--text-muted);
  font-size: 12px;
}
</style>
