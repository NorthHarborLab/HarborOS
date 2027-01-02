<script setup lang="ts">
import type { DesktopHostLogItem } from "@mistyberry/desktop-sdk";
import { ChevronRight } from "lucide-vue-next";
import { computed, ref } from "vue";
import { t } from "../i18n";
import { priorityTone, timestamp } from "../journal";
import { describeMessage, highlight } from "../message";

const props = defineProps<{ item: DesktopHostLogItem }>();
const expanded = ref(false);
const raw = ref(false);
const message = computed(() => describeMessage(props.item.message));
const preview = computed(() => highlight(message.value.preview.slice(0, 512)));
const body = computed(() => highlight(message.value.body));
const localTime = computed(() => timestamp(props.item.timestamp));
const fields = computed(() => [
  { label: t("fieldTimestamp"), value: props.item.timestamp },
  { label: t("fieldUnit"), value: props.item.unit || "—" },
  { label: t("fieldProcess"), value: props.item.identifier || "—" },
  { label: "PID", value: props.item.pid?.toString() ?? "—" },
  ...message.value.fields.map((field) => ({
    ...field,
    segments: highlight(field.value, field.label),
  })),
  { label: t("fieldCursor"), value: props.item.cursor || "—" },
]);
function toggle(event: Event) {
  if (event.target instanceof HTMLDetailsElement) expanded.value = event.target.open;
}
</script>

<template>
  <details name="entry" @toggle="toggle">
    <summary class="log-line" :class="priorityTone(item.priority)">
      <ChevronRight :size="14" />
      <time :datetime="item.timestamp">
        <span class="log-date">{{ localTime.slice(0, 11) }}</span
        >{{ localTime.slice(11) }}
      </time>
      <span class="badge" :class="priorityTone(item.priority)">{{ item.priority }}</span>
      <span class="origin">{{ item.unit || "—" }}</span>
      <span class="process">
        <span>{{ item.identifier || "—" }}</span
        ><span v-if="item.pid !== null" class="pid">[{{ item.pid }}]</span>
      </span>
      <span class="message">
        <span v-for="(token, index) in preview" :key="index" :class="token.tone">{{
          token.value
        }}</span>
      </span>
    </summary>
    <div v-if="expanded" class="detail">
      <div class="detail-header">
        <strong>{{ raw ? t("rawLogTitle") : t("detailLogTitle") }}</strong>
        <button type="button" class="button" :aria-pressed="raw" @click="raw = !raw">
          {{ raw ? t("backToDetails") : t("viewRaw") }}
        </button>
      </div>
      <pre v-if="raw">{{ item.message }}</pre>
      <template v-else>
        <div v-if="body.length" class="log-body">
          <span v-for="(token, index) in body" :key="index" :class="token.tone">{{
            token.value
          }}</span>
        </div>
        <dl class="log-fields">
          <div v-for="(field, index) in fields" :key="index">
            <dt>{{ field.label }}</dt>
            <dd v-if="'segments' in field">
              <span v-for="(token, i) in field.segments" :key="i" :class="token.tone">{{
                token.value
              }}</span>
            </dd>
            <dd v-else>{{ field.value }}</dd>
          </div>
        </dl>
      </template>
    </div>
  </details>
</template>
