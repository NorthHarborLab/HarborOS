<script setup lang="ts">
import { computed } from "vue";
import { CalendarClock, Clapperboard, Image, Images, Link2, ShieldCheck } from "lucide-vue-next";
import { requires, togglePermission, type MediaPermissions } from "./mediaPermissions";

const { locale, busy } = defineProps<{ locale: "zh-CN" | "en-US"; busy: boolean }>();
const permissions = defineModel<MediaPermissions>({ required: true });
const messages = {
  "zh-CN": {
    index: "后台索引",
    duration: "30 天",
    scope:
      "允许应用在窗口关闭后继续索引此文件夹及子文件夹的文件名、大小和修改时间。不含文件内容或 AI 分析。",
    optional: "可选权限",
    preview: "读取原件",
    previewHint: "使用应用时读取照片和视频，每项最多 128 MiB。智能分类和指定用户共享需另行操作。",
    derive: "后台处理",
    deriveHint: "关闭窗口后仍可读取媒体，生成缩略图和视频封面，并执行另行开启的本地分类。",
    largeVideo: "大视频分段读取",
    largeVideoHint: "分段读取超过 128 MiB 的视频，用于播放和已授权的封面生成。",
    allowPublish: "对外分享与收集",
    allowPublishHint: "创建限时外部预览和只写收集链接。需管理员配置独立的 HTTPS 入口。",
    needsPreview: "需读取原件",
    needsDerive: "需后台处理",
  },
  "en-US": {
    index: "Background indexing",
    duration: "30 days",
    scope:
      "Allow indexing names, sizes and modified times in this folder and subfolders, even when the app is closed. Excludes file contents and AI analysis.",
    optional: "Optional permissions",
    preview: "Read originals",
    previewHint:
      "Read photos and videos while in use, up to 128 MiB each. Analysis and sharing with users require separate actions.",
    derive: "Background processing",
    deriveHint:
      "Read media for thumbnails, video covers and separately enabled local analysis, even after closing.",
    largeVideo: "Stream large videos",
    largeVideoHint:
      "Read videos over 128 MiB in segments for playback and authorized cover generation.",
    allowPublish: "External links",
    allowPublishHint:
      "Create expiring preview and upload-only links. An admin must configure a dedicated HTTPS origin.",
    needsPreview: "Needs originals",
    needsDerive: "Needs processing",
  },
};
const text = computed(() => messages[locale]);
const options = [
  { key: "preview", icon: Image },
  { key: "derive", icon: Images },
  { key: "largeVideo", icon: Clapperboard },
  { key: "allowPublish", icon: Link2 },
] as const;
const rows = computed(() =>
  options.map((option) => {
    const parent = requires[option.key];
    const blocked = parent && !permissions.value[parent];
    return {
      ...option,
      hint: text.value[`${option.key}Hint` as const],
      reason: blocked
        ? parent === "preview"
          ? text.value.needsPreview
          : text.value.needsDerive
        : "",
    };
  }),
);
</script>

<template>
  <aside id="folder-permissions" class="permissions" tabindex="-1" aria-labelledby="index-title">
    <h3 id="index-title">
      <ShieldCheck :size="18" />
      {{ text.index }}
      <span class="duration"><CalendarClock :size="14" />{{ text.duration }}</span>
    </h3>
    <p id="index-scope">{{ text.scope }}</p>
    <h3 class="optional">{{ text.optional }}</h3>
    <label
      v-for="row in rows"
      :key="row.key"
      :class="{ blocked: row.reason, checked: permissions[row.key] }"
    >
      <span class="option">
        <component :is="row.icon" :size="16" />
        <span :id="row.key + '-permission'">{{ text[row.key] }}</span>
        <small v-if="row.reason" :id="row.key + '-reason'">{{ row.reason }}</small>
        <input
          type="checkbox"
          :aria-labelledby="row.key + '-permission'"
          :aria-describedby="row.key + '-hint' + (row.reason ? ' ' + row.key + '-reason' : '')"
          :disabled="busy || !!row.reason"
          :checked="permissions[row.key]"
          @change="permissions = togglePermission(permissions, row.key)"
        />
      </span>
      <span :id="row.key + '-hint'" class="hint">{{ row.hint }}</span>
    </label>
  </aside>
</template>

<style scoped>
.permissions {
  padding: 20px;
  overflow: auto;
  background: var(--surface-muted);
  border-left: 1px solid var(--border);
}
h3,
.option,
.duration {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 0;
}
h3 {
  color: var(--text-strong);
  font: 600 14px/20px var(--font-sans);
}
.duration,
h3 > svg,
.checked :deep(svg) {
  color: var(--accent);
}
.duration {
  margin-left: auto;
  font-size: 13px;
  gap: 4px;
  flex: none;
}
p,
.hint,
small {
  color: var(--text-muted);
  font-size: 12px;
  line-height: 18px;
  font-weight: 400;
}
p {
  margin: 8px 0 0;
}
.optional {
  border-top: 1px solid var(--border);
  padding-top: 16px;
  margin-top: 16px;
}
label {
  display: block;
  padding: 12px 8px;
  margin: 0 -8px;
  cursor: pointer;
  border-radius: 4px;
}
label:not(.blocked):hover {
  background: var(--control-hover);
}
.option {
  color: var(--text-strong);
  font-weight: 600;
  line-height: 20px;
}
.blocked {
  cursor: default;
}
.blocked .option {
  color: var(--text-muted);
}
small,
input {
  margin: 0 0 0 auto;
  flex: none;
}
input {
  width: 18px;
  height: 18px;
  accent-color: var(--accent);
}
small + input {
  margin-left: 0;
}
.hint {
  display: block;
  margin: 4px 0 0 24px;
}
@media (max-width: 880px), (max-height: 680px) {
  .permissions {
    padding: 12px 16px;
  }
  .optional {
    margin-top: 12px;
    padding-top: 12px;
  }
  label {
    padding-block: 8px;
  }
}
@media (max-width: 679px) {
  .permissions {
    overflow: visible;
    border-left: 0;
    border-top: 1px solid var(--border);
  }
}
</style>
