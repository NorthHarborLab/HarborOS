<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Server, ArrowRightLeft } from "lucide-vue-next";
import AppIcon from "./AppIcon.vue";
import type { Application } from "../definitions/types";
const props = defineProps<{
  items: Application[];
  selected?: Application;
  label: (id: string) => string;
  delays: Record<string, number>;
  manage: boolean;
  defaultExit: string;
}>();
const emit = defineEmits<{ select: [app: Application]; edit: [app: Application] }>();
const configured = ref(false),
  focus = ref("");
const paths = computed(() =>
  props.items.map((app) => ({
    app,
    targets: configured.value ? [app.binding || props.defaultExit] : app.actual,
  })),
);
const endpoints = computed(() => [...new Set(paths.value.flatMap((x) => x.targets))].sort());
watch(endpoints, (ids) => {
  if (!ids.includes(focus.value)) focus.value = "";
});
const rows = computed(() =>
  paths.value
    .filter((x) => !focus.value || x.targets.includes(focus.value))
    .sort(
      (a, b) =>
        (a.targets.length ? endpoints.value.indexOf(a.targets[0]!) : Infinity) -
        (b.targets.length ? endpoints.value.indexOf(b.targets[0]!) : Infinity),
    ),
);
const height = computed(() => Math.max(348, rows.value.length * 74, endpoints.value.length * 86));
const center = (i: number, n: number) => ((i + 0.5) * height.value) / n;
const links = computed(() =>
  rows.value.flatMap(({ app, targets }, i) =>
    targets.map((id) => {
      const from = center(i, rows.value.length),
        to = center(endpoints.value.indexOf(id), endpoints.value.length);
      return { id, path: app.path, d: "M0 " + from + " C 45 " + from + " 55 " + to + " 100 " + to };
    }),
  ),
);
function color(id: string) {
  if (id === "DIRECT") return "var(--text-muted)";
  if (id === "REJECT") return "var(--danger)";
  return ["var(--accent)", "var(--upload)", "var(--violet)", "var(--warning)", "var(--success)"][
    endpoints.value.indexOf(id) % 5
  ];
}
</script>
<template>
  <div class="flow">
    <div class="row">
      <strong>系统应用</strong
      ><button v-if="focus" class="text-action" @click="focus = ''">清除出口筛选</button>
      <button
        class="text-action push"
        @click="
          configured = !configured;
          focus = '';
        "
      >
        <ArrowRightLeft :size="14" />{{ configured ? "切换到实时流向" : "切换到配置关系" }}</button
      ><strong>{{ configured ? "配置出口" : "实际出口" }}</strong>
    </div>
    <div class="flow-scroll">
      <div class="map" :style="{ height: height + 'px' }">
        <div class="flow-column">
          <button
            v-for="{ app } in rows"
            :key="app.path"
            :class="{ chosen: app.path === selected?.path }"
            @click="emit('select', app)"
            :aria-description="app.path"
          >
            <AppIcon :name="app.icon || app.name" /><span>{{ app.name }}</span>
          </button>
        </div>
        <svg :viewBox="'0 0 100 ' + height" preserveAspectRatio="none" aria-hidden="true">
          <path
            v-for="line in links"
            :key="line.path + line.id"
            :d="line.d"
            fill="none"
            :stroke="color(line.id)"
            :stroke-width="line.path === selected?.path ? 3 : 1.8"
            :opacity="line.path === selected?.path ? 1 : 0.68"
            vector-effect="non-scaling-stroke"
          />
        </svg>
        <div class="flow-column">
          <button
            v-for="id in endpoints"
            :key="id"
            :class="{ chosen: focus === id }"
            @click="focus = focus === id ? '' : id"
          >
            <Server :style="{ color: color(id) }" /><span
              >{{ label(id)
              }}<small>{{
                id === "DIRECT"
                  ? "本地网络"
                  : delays[id]
                    ? delays[id] + " ms"
                    : configured
                      ? "出站策略"
                      : "活动连接"
              }}</small></span
            >
          </button>
          <small v-if="!endpoints.length">暂无{{ configured ? "配置" : "活动连接" }}</small>
        </div>
      </div>
    </div>
    <div v-if="selected" class="row flow-footer">
      <AppIcon :name="selected.name" :size="22" /><strong>{{ selected.name }}</strong
      ><small>{{ selected.path }}</small
      ><button
        v-if="manage"
        :disabled="!selected.path"
        class="text-action push"
        @click="emit('edit', selected)"
      >
        更改出口
      </button>
    </div>
  </div>
</template>
