<script setup lang="ts">
import { formatUtcToDesktopDateTime } from "@mistyberry/desktop-sdk";
defineProps<{
  title: string;
  task: string;
  readable: boolean;
  enabled?: boolean;
  kind?: "cron" | "interval";
  cron?: string | null;
  interval?: number;
  zone?: string;
  nextAt?: string | null;
  status?: string | null;
}>();
</script>

<template>
  <article class="retention-card schedule">
    <header>
      <h2>{{ title }}</h2>
      <strong v-if="!readable">无权查看</strong>
      <strong v-else>{{ enabled ? "已启用" : "已暂停" }}</strong>
    </header>
    <small
      ><code>{{ task }}</code></small
    >
    <template v-if="readable">
      <small>
        <template v-if="kind === 'interval'">固定间隔 · 每 {{ interval }} 秒</template>
        <template v-else
          >Cron 表达式 · <code>{{ cron }}</code></template
        >
        · {{ zone }}
      </small>
      <small
        >下次执行 · {{ nextAt ? formatUtcToDesktopDateTime(nextAt) : "暂无计划" }}<br />最近状态 ·
        {{ status ?? "尚未执行" }}</small
      >
    </template>
  </article>
</template>
