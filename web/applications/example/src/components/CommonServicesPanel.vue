<script setup lang="ts">
import { formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { onBeforeUnmount, ref } from "vue";
import type { DesktopAttachment, DesktopReminder } from "@mistyberry/desktop-sdk";
import type { DesktopClient, RecordResult } from "../definitions/types";

const props = defineProps<{ client: DesktopClient; record: RecordResult }>();
const busy = ref("");
const reminder = ref<DesktopReminder>();
const attachment = ref<DesktopAttachment>();
const workspaceName = ref(
  `实验室工作区 ${formatDesktopTime(new Date(), { includeSeconds: false })}`,
);
const resource = ref("laboratory.sample");
const description = ref("桌面实验室反馈测试：请核对诊断报告是否已脱敏。");
const stops = [
  props.client.reminders.onFired((value) => props.record("common.reminders.fired", "event", value)),
  props.client.dataLinks.subscribe((value) =>
    props.record("common.dataLinks.changed", "event", value),
  ),
];
onBeforeUnmount(() => stops.forEach((stop) => stop()));

async function run(id: string, action: () => Promise<unknown>) {
  if (busy.value) return;
  busy.value = id;
  try {
    props.record(id, "passed", await action());
  } catch (error) {
    props.record(id, "failed", error);
  } finally {
    busy.value = "";
  }
}
async function schedule() {
  await run("common.reminders.schedule", async () => {
    reminder.value = await props.client.reminders.schedule({
      title: "桌面实验室提醒",
      body: "公共提醒服务已到期，可打开来源应用或稍后提醒。",
      dueAt: new Date(Date.now() + 5_000).toISOString(),
      openParams: { source: "common-services-test" },
    });
    return reminder.value;
  });
}
async function pick() {
  await run("common.attachments.pick", async () => {
    const values = await props.client.attachments.pick({
      title: "实验室附件选择",
      accept: ["image/*", "application/pdf", "text/plain"],
      maxFileBytes: 5 * 1024 * 1024,
    });
    attachment.value = values[0];
    return values.map((value) => ({
      id: value.id,
      name: value.name,
      type: value.type,
      size: value.blob.size,
      lastModified: value.lastModified,
    }));
  });
}
async function previewSelected() {
  if (!attachment.value) return;
  await run("common.attachments.preview", () =>
    props.client.attachments.preview(attachment.value!),
  );
}
</script>

<template>
  <section class="common-services">
    <header>
      <h2>桌面公共服务</h2>
      <p>验证公共提醒、跨模块数据联动、附件、命名工作区和脱敏诊断。</p>
    </header>
    <div class="cards">
      <article>
        <h3>公共提醒服务</h3>
        <p>5 秒后触发桌面提醒；刷新桌面后仍能补发。</p>
        <div class="actions">
          <button type="button" :disabled="!!busy" @click="schedule">创建提醒</button
          ><button
            type="button"
            :disabled="!!busy"
            @click="run('common.reminders.list', () => client.reminders.list())"
          >
            查询</button
          ><button type="button" @click="client.reminders.openCenter()">提醒中心</button>
        </div>
      </article>
      <article>
        <h3>跨模块数据联动</h3>
        <p>广播资源失效信号，其他模块收到后按自身权限重新查询。</p>
        <label><span>资源名称</span><input v-model="resource" maxlength="120" /></label>
        <button
          type="button"
          :disabled="!!busy"
          @click="run('common.dataLinks.publish', () => client.dataLinks.publish(resource))"
        >
          发布变更
        </button>
      </article>
      <article>
        <h3>统一附件选择与预览</h3>
        <p>类型、数量和大小由发起模块声明，选择器由桌面统一呈现。</p>
        <div class="actions">
          <button type="button" :disabled="!!busy" @click="pick">选择附件</button
          ><button type="button" :disabled="!attachment" @click="previewSelected">预览所选</button>
        </div>
        <small v-if="attachment">{{ attachment.name }} · {{ attachment.size }} bytes</small>
      </article>
      <article>
        <h3>命名工作区</h3>
        <p>保存桌面图标布局和当前应用窗口，之后可一键恢复。</p>
        <label><span>名称</span><input v-model="workspaceName" maxlength="60" /></label>
        <div class="actions">
          <button
            type="button"
            :disabled="!!busy || !workspaceName.trim()"
            @click="run('common.workspaces.save', () => client.workspaces.save(workspaceName))"
          >
            保存当前</button
          ><button
            type="button"
            :disabled="!!busy"
            @click="run('common.workspaces.list', () => client.workspaces.list())"
          >
            查询</button
          ><button type="button" @click="client.workspaces.openManager()">管理</button>
        </div>
      </article>
      <article>
        <h3>桌面诊断与问题反馈</h3>
        <p>仅包含版本、状态和容量信息，不收集令牌、密码或业务数据。</p>
        <label
          ><span>问题描述</span><textarea v-model="description" maxlength="2000" rows="3" />
        </label>
        <div class="actions">
          <button
            type="button"
            :disabled="!!busy"
            @click="run('common.diagnostics.report', () => client.diagnostics.report())"
          >
            读取报告</button
          ><button type="button" @click="client.diagnostics.openFeedback(description)">
            打开反馈</button
          ><button type="button" @click="client.diagnostics.download()">直接下载</button>
        </div>
      </article>
    </div>
  </section>
</template>

<style scoped>
.common-services > header {
  margin-bottom: 16px;
}
.common-services h2,
.common-services h3 {
  margin: 0;
}
.common-services p {
  color: var(--text-muted);
}
.cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(300px, 100%), 1fr));
  gap: 14px;
}
.cards article {
  padding: 16px;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--surface);
}
.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
label {
  display: grid;
  gap: 6px;
  margin: 12px 0;
}
input,
textarea {
  width: 100%;
  box-sizing: border-box;
  padding: 8px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 7px;
  background: var(--control);
  color: inherit;
  font: inherit;
}
button {
  min-height: 34px;
  padding: 0 12px;
  border: 1px solid var(--border-strong);
  border-radius: 7px;
  background: var(--control);
  color: inherit;
  cursor: pointer;
}
button:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}
small {
  display: block;
  margin-top: 10px;
  color: var(--text-muted);
}
</style>
