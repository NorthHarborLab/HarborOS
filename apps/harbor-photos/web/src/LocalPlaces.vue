<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { MapPin, Map as MapIcon, Plus, Minus, LocateFixed, FolderOpen } from "lucide-vue-next";
import { request, useLibrary } from "./library";
import { namePins, pinLocations, readMap, type Pin } from "./places";
const emit = defineEmits<{ open: [place: string]; changed: [] }>();
const lib = useLibrary(),
  t = lib.t;
const pins = computed(() => pinLocations(lib.items));
const visible = ref(false),
  search = ref(""),
  selected = ref(""),
  name = ref("");
const importing = shallowRef<ReturnType<typeof readMap>>();
const file = ref<HTMLInputElement>();
const zoom = ref(1),
  radius = ref(25);
const problem = ref(""),
  success = ref(""),
  busy = ref(false);
const matches = computed(() => namePins(pins.value, importing.value?.names ?? [], radius.value));
const filtered = computed(() =>
  pins.value.filter((p) =>
    (p.place + " " + p.name + " " + (matches.value.get(p.place) || ""))
      .toLowerCase()
      .includes(search.value.trim().toLowerCase()),
  ),
);
const active = computed(
  () => filtered.value.find((p) => p.place === selected.value) ?? filtered.value[0],
);
watch(
  active,
  (p) => {
    name.value = p?.name ?? "";
  },
  { immediate: true },
);
const center = computed(() => {
  const x = active.value?.lon ?? 0,
    y = active.value?.lat ?? 0;
  const w = 360 / zoom.value,
    h = 180 / zoom.value;
  return {
    x: Math.min(180 - w, Math.max(-180, x - w / 2)),
    y: Math.min(90 - h, Math.max(-90, -y - h / 2)),
    w,
    h,
  };
});
const markers = computed(() => {
  const { x, y, w, h } = center.value;
  return filtered.value.filter(
    (p) => p.lon >= x && p.lon <= x + w && -p.lat >= y && -p.lat <= y + h,
  );
});
function position(pin: Pin) {
  const { x, y, w, h } = center.value;
  return { left: ((pin.lon - x) * 100) / w + "%", top: ((-pin.lat - y) * 100) / h + "%" };
}
async function read(e: Event) {
  const field = e.target as HTMLInputElement;
  const input = field.files?.[0];
  if (!input) return;
  field.value = "";
  problem.value = "";
  success.value = "";
  try {
    if (input.size > 4194304) throw Error();
    importing.value = readMap(await input.text());
  } catch {
    importing.value = undefined;
    problem.value = t(
      "请使用小于 4 MiB 的地名 CSV 或 GeoJSON 地图。",
      "Choose a CSV gazetteer or GeoJSON map up to 4 MiB.",
    );
  }
}
async function apply(rows: [string, string][]) {
  busy.value = true;
  problem.value = "";
  success.value = "";
  let saved = 0;
  try {
    for (let start = 0; start < rows.length; start += 256) {
      const batch = rows.slice(start, start + 256);
      await request("/places", "POST", {
        places: batch.map(([place, label]) => ({ place, name: label.trim() })),
      });
      saved += batch.length;
    }
    success.value = t("已更新地点", "Places updated") + " · " + saved;
  } catch {
    problem.value =
      t(
        "部分地点不可用，请刷新并重试。已保存",
        "Some places are unavailable. Refresh and retry. Saved",
      ) +
      " " +
      saved;
  } finally {
    busy.value = false;
    if (saved) emit("changed");
  }
}
</script>
<template>
  <details
    v-if="pins.length"
    class="local-map"
    @toggle="visible = ($event.target as HTMLDetailsElement).open"
  >
    <summary><MapIcon :size="17" /> {{ t("离线地图", "Offline map") }} · {{ pins.length }}</summary>
    <template v-if="visible">
      <div class="controls">
        <input
          v-model="search"
          type="search"
          :aria-label="t('筛选地点', 'Filter places')"
          :placeholder="t('地名或坐标', 'Name or coordinates')"
        />
        <button :aria-label="t('放大', 'Zoom in')" :disabled="zoom === 512" @click="zoom *= 2">
          <Plus />
        </button>
        <button :aria-label="t('缩小', 'Zoom out')" :disabled="zoom === 1" @click="zoom /= 2">
          <Minus />
        </button>
        <button :aria-label="t('查看全球', 'Show world')" @click="zoom = 1"><LocateFixed /></button>
        <button @click="file?.click()">
          <FolderOpen />{{ t("载入离线数据", "Load offline data") }}
        </button>
        <input ref="file" hidden type="file" accept=".csv,.json,.geojson" @change="read" />
      </div>
      <small>{{
        t(
          "地点精度约 0.1°。可载入经纬网底图和地名。GeoJSON 支持线、面与含 name 的点，CSV 按纬度、经度、名称排列。",
          "Rounded to 0.1°. Load GeoJSON lines, polygons or named points, or CSV rows of latitude, longitude, name.",
        )
      }}</small>
      <div v-if="importing" class="controls">
        <span>{{
          t(
            "仅在此窗口加载，地名只填补空白。",
            "Loaded locally. Only unnamed places will be matched.",
          )
        }}</span>
        <template v-if="importing.names.length">
          <select v-model="radius" :aria-label="t('匹配半径', 'Match radius')">
            <option v-for="km in [10, 25, 50]" :key="km" :value="km">{{ km }} km</option>
          </select>
          <button :disabled="busy || !matches.size" @click="apply([...matches])">
            {{ t("保存匹配地名", "Save matches") }} · {{ matches.size }}
          </button>
        </template>
        <button @click="importing = undefined">{{ t("卸载数据", "Unload data") }}</button>
      </div>
      <p v-if="problem" role="alert" class="danger">{{ problem }}</p>
      <p v-else-if="success" role="status">{{ success }}</p>
      <div class="place-content">
        <div class="plot">
          <svg
            :viewBox="[center.x, center.y, center.w, center.h].join(' ')"
            preserveAspectRatio="none"
            aria-hidden="true"
          >
            <path
              v-for="(path, i) in importing?.lines"
              :key="i"
              :d="path"
              vector-effect="non-scaling-stroke"
            />
            <path
              d="M-180 0H180M0 -90V90"
              vector-effect="non-scaling-stroke"
              stroke-dasharray="4 3"
            />
          </svg>
          <button
            v-for="pin in markers"
            :key="pin.place"
            class="pin"
            :style="position(pin)"
            :title="pin.name || pin.place"
            :aria-label="pin.place"
            :aria-pressed="active === pin"
            @click="selected = pin.place"
          >
            {{ pin.count }}
          </button>
          <small>{{ center.x.toFixed(1) }}°, {{ (-center.y).toFixed(1) }}°</small>
          <small
            >{{ (center.x + center.w).toFixed(1) }}°,
            {{ (-center.y - center.h).toFixed(1) }}°</small
          >
        </div>
        <div class="place-list">
          <button
            v-for="pin in filtered"
            :key="pin.place"
            :aria-pressed="active === pin"
            @click="selected = pin.place"
          >
            <span
              ><strong>{{ pin.name || matches.get(pin.place) || pin.place }}</strong
              ><small v-if="pin.name || matches.has(pin.place)">{{ pin.place }}</small></span
            >
            <b>{{ pin.count }}</b>
          </button>
        </div>
      </div>
      <div v-if="active" class="controls">
        <MapPin :size="16" /><strong>{{ active.place }}</strong>
        <input
          v-model="name"
          :aria-label="t('地名', 'Place name')"
          :placeholder="t('自定义地名，留空移除', 'Place name, blank to remove')"
          maxlength="100"
        />
        <button
          :disabled="busy || name.trim() === active.name"
          @click="apply([[active.place, name]])"
        >
          {{ t("保存地名", "Save name") }}
        </button>
        <button class="primary" @click="emit('open', active.place)">
          {{ t("查看照片", "View photos") }} · {{ active.count }}
        </button>
      </div>
      <p v-else>{{ t("没有匹配的地点。", "No matching places.") }}</p>
    </template>
  </details>
</template>
<style scoped>
.local-map {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 0 12px;
  margin-top: 12px;
}
summary {
  cursor: pointer;
  line-height: 40px;
  font-weight: 600;
}
summary svg {
  vertical-align: middle;
  margin-inline: 4px;
}
.controls {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
  padding-block: 10px;
}
.controls input {
  flex: 1 1 140px;
  min-width: 0;
}
.place-content {
  display: grid;
  grid-template-columns: minmax(0, 1fr) min(30%, 215px);
  gap: 12px;
  margin-top: 12px;
}
.plot {
  position: relative;
  aspect-ratio: 2;
  border: 1px solid var(--border);
  border-radius: 6px;
  background:
    linear-gradient(90deg, var(--border) 1px, transparent 1px) center / 8.333% 100%,
    linear-gradient(var(--border) 1px, transparent 1px) center / 100% 16.667%,
    var(--accent-subtle);
}
.plot svg {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  fill: none;
  stroke: var(--text-muted);
  stroke-width: 1;
}
.plot small {
  position: absolute;
  inset: 0 auto auto 3px;
  font-variant-numeric: tabular-nums;
  pointer-events: none;
}
.plot small:last-child {
  inset: auto 3px 0 auto;
}
.plot button.pin {
  transform: translate(-50%, -50%);
  position: absolute;
  padding: 3px;
  min-height: 26px;
  min-width: 26px;
  border-radius: 20px;
  font-weight: 600;
  font-size: 12px;
  background: var(--surface);
  border-color: var(--accent);
}
.plot button.pin[aria-pressed="true"] {
  z-index: 1;
  background: var(--accent);
  color: var(--on-accent);
}
.place-list {
  display: flex;
  flex-direction: column;
  min-height: 100%;
  height: 0;
  overflow: auto;
  gap: 3px;
}
.place-list button {
  justify-content: space-between;
  text-align: left;
  min-height: max-content;
  padding: 7px;
  border: none;
  background: transparent;
}
.place-list button[aria-pressed="true"] {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.place-list span {
  min-width: 0;
}
.place-list small,
.place-list strong {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
}
</style>
