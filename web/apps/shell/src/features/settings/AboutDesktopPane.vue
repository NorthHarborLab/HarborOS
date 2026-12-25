<script setup lang="ts">
import { computed } from "vue";
import type { CurrentUser } from "../auth/types";
import { getShellLabels, isEnglish } from "./i18n";
import { formatUptime, type AggregatedKernelStatus, type SupportedLocale } from "./types";

const props = defineProps<{
  locale: SupportedLocale;
  status?: AggregatedKernelStatus;
  user?: CurrentUser;
}>();

const en = computed(() => isEnglish(props.locale));
const labels = computed(() => getShellLabels(props.locale));
const originHost = computed(() => window.location.hostname);
const originPort = computed(() => window.location.port || "80");
</script>

<template>
  <section
    id="settings-panel-about"
    class="settings-pane"
    role="tabpanel"
    aria-labelledby="settings-tab-about"
    data-testid="settings-panel-about"
  >
    <header class="pane-header">
      <div>
        <h2>{{ labels.tabs.about }}</h2>
        <p>
          {{
            en
              ? "HarborOS desktop environment, runtime architecture and active account summary."
              : "HarborOS 桌面环境版本、三源隔离架构与当前登录账号摘要。"
          }}
        </p>
      </div>
    </header>

    <div class="about-hero">
      <img class="about-mark" src="/login-assets/harbor-mark.png" alt="Harbor Desktop Logo" />
      <div>
        <h3>HarborOS Desktop</h3>
        <p>
          {{
            en
              ? `Kernel ${status?.kernelVersion || "0.1.0"} · Native AOT Zero-Reflection Base`
              : `微内核版本 ${status?.kernelVersion || "0.1.0"} · Native AOT 零反射基座`
          }}
        </p>
      </div>
    </div>

    <div class="info-grid">
      <article class="info-card">
        <h4>{{ en ? "Operating System" : "运行环境" }}</h4>
        <dl>
          <div>
            <dt>{{ en ? "OS" : "操作系统" }}</dt>
            <dd>{{ status?.osDescription || "Linux" }}</dd>
          </div>
          <div>
            <dt>{{ en ? "Architecture" : "指令架构" }}</dt>
            <dd>{{ status?.architecture || "—" }}</dd>
          </div>
          <div>
            <dt>{{ en ? "Uptime" : "运行时长" }}</dt>
            <dd>{{ status ? formatUptime(status.uptimeSeconds, locale) : "—" }}</dd>
          </div>
          <div>
            <dt>{{ en ? "Sandbox Origins" : "三源隔离端口" }}</dt>
            <dd>{{ originHost }}:{{ originPort }} / :82 / :83</dd>
          </div>
        </dl>
      </article>

      <article class="info-card">
        <h4>{{ en ? "Current Account" : "当前账号" }}</h4>
        <dl>
          <div>
            <dt>{{ en ? "Display Name" : "显示名称" }}</dt>
            <dd>{{ user?.displayName || user?.username || "—" }}</dd>
          </div>
          <div>
            <dt>{{ en ? "Username" : "登录账号" }}</dt>
            <dd>@{{ user?.username || "—" }}</dd>
          </div>
          <div>
            <dt>UID : GID</dt>
            <dd>
              {{
                user?.linuxUid !== undefined
                  ? `${user.linuxUid}:${user.linuxGid ?? user.linuxUid}`
                  : "—"
              }}
            </dd>
          </div>
          <div>
            <dt>{{ en ? "Home Directory" : "主目录" }}</dt>
            <dd>{{ user?.homeDirectory || "—" }}</dd>
          </div>
        </dl>
      </article>
    </div>

    <p class="about-note">
      {{
        en
          ? "Applications run isolated in the :82 package sandbox, keeping the :81 desktop shell lightweight and responsive."
          : "系统应用与第三方 .hpkg 软件包运行在独立的 :82 跨源沙箱中，:81 桌面外壳始终保持轻盈稳定。点击开始菜单“锁屏”将安全退出当前会话，重新登录需输入用户名与密码。"
      }}
    </p>
  </section>
</template>

<style scoped>
.settings-pane {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-height: 100%;
}
.pane-header h2 {
  margin: 0;
  color: var(--text-strong);
  font-size: 18px;
  font-weight: 600;
}
.pane-header p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 13px;
}
.about-hero {
  display: flex;
  align-items: center;
  gap: 16px;
  padding: 16px 18px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--surface-subtle);
}
.about-mark {
  width: 52px;
  height: 52px;
  object-fit: contain;
}
.about-hero h3 {
  margin: 0;
  color: var(--text-strong);
  font-size: 18px;
  font-weight: 600;
}
.about-hero p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 13px;
}
.info-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.info-card {
  padding: 14px 16px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--surface-subtle);
}
.info-card h4 {
  margin: 0 0 10px;
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.info-card dl {
  display: grid;
  gap: 8px;
  margin: 0;
}
.info-card dl div {
  display: flex;
  justify-content: space-between;
  gap: 12px;
  font-size: 13px;
}
.info-card dt {
  color: var(--text-muted);
  flex: none;
}
.info-card dd {
  margin: 0;
  color: var(--text-strong);
  text-align: right;
  word-break: break-word;
  font-variant-numeric: tabular-nums;
}
.about-note {
  margin: 0;
  color: var(--text-muted);
  font-size: 13px;
  line-height: 1.6;
}
@media (max-width: 720px) {
  .info-grid {
    grid-template-columns: 1fr;
  }
}
</style>
