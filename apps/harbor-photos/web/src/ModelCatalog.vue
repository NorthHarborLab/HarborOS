<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { Boxes, RefreshCw } from "lucide-vue-next";
import { request, useLibrary } from "./library";
import { readCatalog } from "./model-catalog";

const props = defineProps<{ revision: string }>();
const t = useLibrary().t;
const catalog = shallowRef<ReturnType<typeof readCatalog>>();
const open = ref(false);
const checking = ref(false);
const failed = ref(false);
const purpose = computed(() => ({
  tiny: t("轻量人脸检测", "Lightweight face detection"),
  ssd: t("人脸检测", "Face detection"),
  landmark: t("人脸关键点", "Face landmarks"),
  recognition: t("人脸特征", "Face embeddings"),
  privacy: t("隐私检查", "Privacy screening"),
  clip: t("中文搜图与物体分类", "Chinese image search and objects"),
}));
const status = computed(() => ({
  verified: t("已安装并校验", "Installed and verified"),
  invalid: t("校验失败", "Verification failed"),
  missing: t("未安装", "Not installed"),
  unreadable: t("无法读取", "Unreadable"),
  partial: t("可续传", "Resumable"),
}));
const number = computed(() => new Intl.NumberFormat(t("zh-CN", "en-US")));
let again = false;
async function refresh() {
  if (!open.value) return;
  if (checking.value) {
    again = true;
    return;
  }
  checking.value = true;
  failed.value = false;
  try {
    catalog.value = readCatalog(await request("/models"));
  } catch {
    catalog.value = undefined;
    failed.value = true;
  } finally {
    checking.value = false;
    if (again) {
      again = false;
      void refresh();
    }
  }
}
watch([open, () => props.revision], refresh);
</script>
<template>
  <details class="models" @toggle="open = ($event.target as HTMLDetailsElement).open">
    <summary><Boxes :size="18" />{{ t("本机模型", "Local models") }}</summary>
    <div class="top">
      <span>{{
        t(
          "安装模型后仍需单独启用分析。校验仅在本机进行。",
          "Installation and analysis permissions are separate. Verification is local.",
        )
      }}</span>
      <button :disabled="checking" @click="refresh">
        <RefreshCw :size="16" />{{
          checking ? t("正在校验", "Verifying") : t("重新校验", "Verify again")
        }}
      </button>
    </div>
    <p v-if="failed" role="alert">
      {{ t("无法读取模型目录，请重试。", "Could not load local models. Try again.") }}
    </p>
    <template v-if="catalog">
      <p v-if="catalog.paused">
        {{
          t(
            "后台分析已暂停，启用设置仍保留。",
            "Background analysis is paused. Your selections are saved.",
          )
        }}
      </p>
      <details v-for="item in catalog.models" :key="item.id" class="entry">
        <summary>
          {{ purpose[item.id] }} · {{ item.name }}
          <small
            >{{ item.downloading ? t("下载中", "Downloading") : status[item.status] }} ·
            {{ item.enabled ? t("已启用", "Enabled") : t("未启用", "Disabled") }} ·
            {{ item.available ? t("可用", "Available") : t("不可用", "Unavailable") }}</small
          >
        </summary>
        <p v-if="item.status === 'invalid'">
          {{
            item.id === "clip"
              ? t(
                  "请移除损坏的模型，再下载或导入。",
                  "Remove the damaged model, then download or import it again.",
                )
              : t("请重新安装相册以修复随包模型。", "Reinstall Photos to repair bundled models.")
          }}
        </p>
        <p v-else-if="item.installed && !item.available">
          {{
            t(
              "请检查人脸检测、关键点和特征模型是否均已安装。",
              "Check the face detector, landmarks and embeddings together.",
            )
          }}
        </p>
        <dl>
          <dt>{{ t("版本", "Version") }}</dt>
          <dd>{{ item.version }}</dd>
          <dt>{{ t("来源", "Source") }}</dt>
          <dd>{{ item.source }}</dd>
          <dt>{{ t("文件", "File") }}</dt>
          <dd>
            {{
              item.id === "clip"
                ? t("下载或离线导入", "Download or import")
                : t("随包安装", "Bundled")
            }}
            · {{ number.format(item.sizeBytes) }} B
          </dd>
          <template v-if="item.offset"
            ><dt>{{ t("续传位置", "Resume at") }}</dt>
            <dd>{{ number.format(item.offset) }} B</dd></template
          >
          <dt>{{ t("运行环境", "Runtime") }}</dt>
          <dd>{{ item.runtime }} · CPU × {{ item.cpuThreads }}</dd>
          <dt>{{ t("进程内存预算", "Worker budget") }}</dt>
          <dd>{{ item.memoryMiB }} MiB</dd>
          <dt>{{ t("软件包许可", "Package license") }}</dt>
          <dd>{{ item.license ?? t("权重许可待核实", "Weight license pending review") }}</dd>
          <dt>SHA-256</dt>
          <dd>{{ item.sha256 }}</dd>
          <template v-if="item.manifestSha256"
            ><dt>{{ t("布局 SHA-256", "Manifest SHA-256") }}</dt>
            <dd>{{ item.manifestSha256 }}</dd></template
          >
        </dl>
      </details>
    </template>
  </details>
</template>
<style scoped>
.models {
  margin-top: 12px;
  padding-inline: 12px;
  border: 1px solid var(--border);
  border-radius: 8px;
}
summary {
  cursor: pointer;
  padding-block: 10px;
  font-weight: 600;
}
summary svg {
  vertical-align: middle;
  margin-inline: 4px;
}
.top {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 10px;
}
.top span {
  flex: 1;
  min-width: min(180px, 100%);
}
.entry {
  border-top: 1px solid var(--border);
}
small {
  display: block;
  margin: 4px 0 0 16px;
  font-weight: 400;
}
dl {
  display: grid;
  grid-template-columns: minmax(0, min(35%, 140px)) minmax(0, 1fr);
  gap: 6px;
  overflow-wrap: anywhere;
  margin: 0 0 12px;
}
dd {
  margin: 0;
  user-select: text;
}
</style>
