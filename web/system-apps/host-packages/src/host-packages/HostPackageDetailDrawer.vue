<script setup lang="ts">
import type { DesktopHostPackageDetail } from "@mistyberry/desktop-sdk";
import { PackageCheck, RefreshCw, ShieldAlert, X } from "lucide-vue-next";
import { onBeforeUnmount, onMounted } from "vue";
import type { PackageText } from "./catalog";
import { formatBytes } from "./helpers";

const props = defineProps<{
  open: boolean;
  packageName: string | null;
  detail?: DesktopHostPackageDetail;
  text?: PackageText;
  loading: boolean;
}>();

const emit = defineEmits<{
  close: [];
  refresh: [];
}>();

function handleKeydown(event: KeyboardEvent): void {
  if (props.open && event.key === "Escape") {
    event.stopPropagation();
    emit("close");
  }
}

onMounted(() => {
  window.addEventListener("keydown", handleKeydown);
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleKeydown);
});
</script>

<template>
  <Transition name="hp-drawer-fade">
    <div v-if="open" class="hp-drawer-backdrop" @click.self="emit('close')">
      <aside
        class="hp-detail-drawer"
        role="dialog"
        aria-modal="true"
        :aria-label="packageName ? `软件包详情 ${packageName}` : '软件包详情'"
        data-testid="host-packages-detail-drawer"
      >
        <header class="hp-drawer-header">
          <div class="hp-drawer-heading">
            <PackageCheck :size="16" />
            <h2 class="hp-mono">{{ detail?.name ?? packageName ?? "软件包详情" }}</h2>
            <span
              v-if="detail"
              class="hp-status-pill"
              :data-tone="detail.installed ? 'success' : 'neutral'"
            >
              {{ detail.installed ? "已安装" : "未安装" }}
            </span>
            <span v-if="detail?.protected" class="hp-status-pill" data-tone="warning">
              核心生存保护
            </span>
          </div>

          <div class="hp-drawer-actions">
            <button
              type="button"
              class="button"
              :disabled="loading"
              aria-description="刷新软件包元数据"
              @click="emit('refresh')"
            >
              <RefreshCw :size="14" :class="{ 'hp-spin': loading }" />
              刷新
            </button>
            <button
              type="button"
              class="hp-icon-btn"
              aria-label="关闭详情抽屉"
              @click="emit('close')"
            >
              <X :size="16" />
            </button>
          </div>
        </header>

        <div class="hp-drawer-body">
          <div v-if="loading && !detail" class="hp-empty-panel">正在读取软件包元数据与依赖树…</div>

          <div v-else-if="detail" class="hp-detail-content">
            <div v-if="detail.protected" class="hp-alert-banner warning">
              <ShieldAlert :size="16" />
              <span>
                {{
                  detail.rawOutput ||
                  "该软件包属于宿主机核心系统生存或远程运维保护组件，已启用卸载保护黑名单。"
                }}
              </span>
            </div>

            <div class="hp-kv-grid">
              <div class="hp-kv-card">
                <span class="hp-kv-label">当前展示版本</span>
                <strong class="hp-mono hp-num">{{ detail.version || "—" }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">已安装版本</span>
                <strong class="hp-mono hp-num">{{ detail.installedVersion || "—" }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">候选最新版本</span>
                <strong class="hp-mono hp-num">{{ detail.candidateVersion || "—" }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">体系架构</span>
                <strong class="hp-mono">{{ detail.architecture || "—" }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">已安装体积</span>
                <strong class="hp-num">{{ formatBytes(detail.installedSizeBytes) }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">归档下载体积</span>
                <strong class="hp-num">{{ formatBytes(detail.downloadSizeBytes) }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">软件分类 (Section)</span>
                <strong class="hp-mono">{{ detail.section || "—" }}</strong>
              </div>
              <div class="hp-kv-card">
                <span class="hp-kv-label">系统优先级 (Priority)</span>
                <strong class="hp-mono">{{ detail.priority || "—" }}</strong>
              </div>
              <div class="hp-kv-card hp-span-2">
                <span class="hp-kv-label">维护者 (Maintainer)</span>
                <strong class="hp-break">{{ detail.maintainer || "—" }}</strong>
              </div>
              <div v-if="detail.homepage" class="hp-kv-card hp-span-2">
                <span class="hp-kv-label">上游项目主页 (Homepage)</span>
                <strong class="hp-mono hp-break">{{ detail.homepage }}</strong>
              </div>
            </div>

            <section class="hp-detail-section">
              <h3 v-if="text">软件名称</h3>
              <p v-if="text" class="hp-detail-summary hp-break">
                {{ text.nameZh }}
                <span v-if="text.name !== text.nameZh" lang="en">（{{ text.name }}）</span>
              </p>
              <h3>功能简介</h3>
              <p v-if="text?.summaryZh" class="hp-detail-summary hp-break">
                <span v-if="text.source === 'machine'" class="hp-translation-label">机译</span>
                {{ text.summaryZh }}
              </p>
              <p v-if="text" class="hp-detail-summary hp-break" lang="en">{{ text.summary }}</p>
              <p
                v-if="!text || (detail.summary && detail.summary !== text.summary)"
                class="hp-detail-summary hp-break"
              >
                <span v-if="text" class="hp-muted">软件源原文 · </span>{{ detail.summary || "—" }}
              </p>
            </section>

            <section v-if="detail.description" class="hp-detail-section">
              <h3>详细描述</h3>
              <pre class="hp-detail-desc">{{ detail.description }}</pre>
            </section>

            <section class="hp-detail-section">
              <h3>
                直接依赖项
                <span class="hp-count-chip hp-num">{{ detail.depends.length }}</span>
              </h3>
              <div v-if="detail.depends.length" class="hp-dep-list">
                <span v-for="(dep, idx) in detail.depends" :key="idx" class="hp-dep-chip hp-mono">
                  {{ dep }}
                </span>
              </div>
              <p v-else class="hp-muted-note">无显式直接依赖项声明</p>
            </section>
          </div>

          <div v-else class="hp-empty-panel">未读取到该软件包的元数据信息</div>
        </div>
      </aside>
    </div>
  </Transition>
</template>
