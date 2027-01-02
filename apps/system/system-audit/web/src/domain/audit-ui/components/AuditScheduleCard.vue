<script setup lang="ts">
import { formatUtcToDesktopDateTime } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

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
      <strong v-if="!readable">{{ t("common.unauthorized") }}</strong>
      <strong v-else>{{ enabled ? t("schedule.enabled") : t("schedule.paused") }}</strong>
    </header>
    <small>
      <code>{{ task }}</code>
    </small>
    <template v-if="readable">
      <small>
        <template v-if="kind === 'interval'">
          {{ t("schedule.intervalSpec", { seconds: interval }) }}
        </template>
        <template v-else>
          {{ t("schedule.cronSpec") }} <code>{{ cron }}</code>
        </template>
        · {{ zone }}
      </small>
      <small>
        {{ t("schedule.nextRun") }} ·
        {{ nextAt ? formatUtcToDesktopDateTime(nextAt) : t("schedule.noPlan") }}<br />
        {{ t("schedule.lastStatus") }} · {{ status ?? t("schedule.neverRun") }}
      </small>
    </template>
  </article>
</template>
