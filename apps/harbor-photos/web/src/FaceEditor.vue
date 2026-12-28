<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { ScanFace, Undo2, X, CircleCheck, SquareDashed } from "lucide-vue-next";
import FaceModel from "./FaceModel.vue";
import FaceCanvas from "./FaceCanvas.vue";
import MediaView from "./MediaView.vue";
import { request, useLibrary, identity, reference, type Asset } from "./library";
import { markMatches, type FaceBox, type FaceMark } from "./faces-data";

const props = defineProps<{ item?: Asset }>();
const emit = defineEmits<{ changed: [] }>();
const lib = useLibrary(),
  t = lib.t;
const title = computed(() =>
  props.item ? t("标记人物", "Tag faces") : t("人物管理", "Manage people"),
);
const dialog = ref<HTMLDialogElement>();
const albums = shallowRef<Asset[]>([]);
const page = ref(0);
const size = 48;
const batchPage = ref(0);
const filter = ref("all"),
  search = ref("");
const busy = ref(false),
  error = ref(""),
  notice = ref("");
const chosen = ref(""),
  target = ref(""),
  name = ref(""),
  alias = ref("");
const marked = ref<string[]>([]);
const editing = ref<"crop" | "draw" | null>(null),
  pending = ref<"merge" | "ignore" | null>(null);
const crop = ref<FaceBox>([0.3, 0.3, 0.4, 0.4]);
const override = ref(false);
const entries = computed(() =>
  albums.value.flatMap((photo) => photo.people.map((mark) => ({ photo, mark }))),
);
const available = computed(() => entries.value.filter(({ mark }) => !mark.hidden && !mark.ignored));
const people = computed(() =>
  Array.from(new Map(available.value.map(({ mark }) => [mark.id, mark])).values()),
);
const face = computed(() => entries.value.find((row) => row.mark.face === chosen.value));
const current = computed(() => face.value?.mark);
const photo = computed(
  () =>
    face.value?.photo ??
    (props.item && albums.value.find((x) => identity(x) === identity(props.item!))),
);
const personName = (p: FaceMark) => (p.name || t("未命名", "Unnamed")) + " · " + p.id.slice(0, 6);
const overlap = computed(
  () =>
    albums.value.filter(
      (item) =>
        item.people.some((p) => p.id === current.value?.id) &&
        item.people.some((p) => p.id === target.value),
    ).length,
);
const related = computed(() =>
  people.value.filter((p) => p.id !== current.value?.id || editing.value === "draw"),
);
const samePerson = computed(() =>
  current.value
    ? entries.value.filter(
        (x) => x.mark.id === current.value?.id && !x.mark.ignored && !x.mark.hidden,
      )
    : [],
);
const sections = computed(() => ({
  all: t("人物", "People"),
  single: t("单次发现", "Seen once"),
  unnamed: t("未命名", "Unnamed"),
  pending: t("待复核", "Review"),
  hidden: t("已隐藏", "Hidden"),
  ignored: t("已忽略", "Ignored"),
}));
const results = computed(() =>
  entries.value.filter(
    ({ mark }) =>
      markMatches(mark, filter.value) &&
      (personName(mark) + " " + (mark.alias || ""))
        .toLocaleLowerCase()
        .includes(search.value.trim().toLocaleLowerCase()),
  ),
);
const pageEntries = computed(() => results.value.slice(page.value * size, (page.value + 1) * size));
watch([search, filter], () => {
  page.value = 0;
  select();
});
function select(mark?: FaceMark) {
  chosen.value = mark?.face || "";
  name.value = mark?.name ?? "";
  alias.value = mark?.alias ?? "";
  target.value =
    mark?.suggestion && people.value.some((x) => x.id === mark.suggestion) ? mark.suggestion : "";
  marked.value = mark?.face ? [mark.face] : [];
  batchPage.value = Math.max(
    0,
    Math.floor(samePerson.value.findIndex((row) => row.mark.face === mark?.face) / size),
  );
  editing.value = null;
  pending.value = null;
  override.value = false;
}
let generation = 0;
function clear() {
  generation++;
  albums.value = [];
  error.value = "";
  notice.value = "";
  search.value = "";
  page.value = 0;
  filter.value = "all";
  select();
}
async function load() {
  const revision = ++generation;
  busy.value = true;
  const items: Asset[] = [];
  try {
    let cursor = "";
    do {
      const data = JSON.parse(
        await request("/gallery", "GET", undefined, { review: "1", cursor }),
      ) as { items: Asset[]; next?: string };
      if (revision !== generation) return;
      for (const item of data.items)
        if (item.people.length || (props.item && identity(item) === identity(props.item)))
          items.push(item);
      cursor = data.next || "";
    } while (cursor);
    albums.value = items;
    const original = props.item && items.find((x) => identity(x) === identity(props.item!));
    select(
      entries.value.find((x) => x.mark.face === chosen.value)?.mark ??
        original?.people.find((p) => !p.hidden && !p.ignored),
    );
    page.value = Math.min(page.value, Math.max(0, Math.ceil(results.value.length / size) - 1));
  } catch {
    if (revision === generation) {
      albums.value = [];
      error.value = t(
        "无法加载人物，请检查目录权限。",
        "Unable to load people. Check folder access.",
      );
    }
  } finally {
    if (revision === generation) busy.value = false;
  }
}
function open() {
  clear();
  dialog.value?.showModal();
  void load();
}
watch(
  () => lib.sources.map((s) => s.id).join(),
  () => {
    if (dialog.value?.open) dialog.value.close();
  },
);
function box(mode: "draw" | "crop") {
  editing.value = mode;
  crop.value = mode === "draw" ? [0.3, 0.3, 0.4, 0.4] : current.value!.crop;
  target.value = "";
  if (mode === "draw") name.value = "";
}
async function redetect() {
  const item = photo.value;
  if (busy.value || !item) return;
  busy.value = true;
  error.value = "";
  notice.value = "";
  const revision = generation;
  const ac = new AbortController();
  const cancel = () => ac.abort();
  dialog.value?.addEventListener("close", cancel, { once: true });
  try {
    const image = await lib.preview(item, true, ac.signal);
    const { analyze } = await import("./analysis");
    const {
      faces,
      detector,
      revision: profileRevision,
    } = await analyze(image, { people: true, scene: false, place: false });
    if (ac.signal.aborted || revision !== generation) return;
    await request("/analysis", "POST", {
      ...reference(item),
      faces,
      detector,
      revision: profileRevision,
      recheck: true,
    });
    emit("changed");
    if (revision === generation) {
      notice.value = t(
        "重检完成。已保留现有的人脸框和标注。",
        "Scan complete. Existing boxes and labels were retained.",
      );
      await load();
    }
  } catch {
    if (revision === generation)
      error.value = t(
        "无法在本机重检，请检查原件权限。",
        "Local scan failed. Check photo permissions.",
      );
  } finally {
    dialog.value?.removeEventListener("close", cancel);
    if (revision === generation) busy.value = false;
  }
}
async function save(action: string) {
  if (busy.value) return;
  busy.value = true;
  error.value = "";
  notice.value = "";
  const item = photo.value;
  const revision = generation;
  try {
    const batch = ["split", "move", "dismiss", "confirm"].includes(action);
    await request("/organize", "POST", {
      action,
      id: current.value?.id,
      face: batch ? undefined : chosen.value,
      faces: batch ? marked.value : undefined,
      ...(item && reference(item)),
      target: target.value,
      name: action === "split" ? "" : name.value,
      alias: alias.value,
      crop: crop.value,
      override: override.value,
    });
    emit("changed");
    if (revision !== generation) return;
    notice.value =
      action === "undo" ? t("已撤销上一次修改。", "Last edit undone.") : t("已保存。", "Saved.");
    await load();
  } catch {
    if (revision === generation)
      error.value =
        action === "undo"
          ? t("没有可撤销的修改。", "No edit available to undo.")
          : t(
              "无法保存。请核对授权和人物选择。曾拒绝合并的人物需要再次确认。",
              "Could not save. Check access and selection. Previously rejected merges need confirmation.",
            );
  } finally {
    if (revision === generation) busy.value = false;
  }
}
</script>
<template>
  <button :title="title" :aria-label="title" @click="open">
    <ScanFace /><template v-if="!item">{{ title }}</template>
  </button>
  <Teleport to="body">
    <dialog ref="dialog" class="people-review" :aria-label="title" @close="clear" @keydown.stop>
      <div class="review-tools">
        <h1>{{ title }}</h1>
        <button :disabled="busy" @click="save('undo')">
          <Undo2 />{{ t("撤销上次纠错", "Undo last edit") }}
        </button>
        <button :aria-label="t('关闭', 'Close')" @click="dialog?.close()"><X /></button>
      </div>
      <p v-if="error" role="alert" class="danger">{{ error }}</p>
      <p v-else-if="busy" role="status">
        {{ t("正在核对可见照片…", "Checking available photos…") }}
      </p>
      <p v-else-if="notice" role="status">{{ notice }}</p>
      <template v-if="!photo">
        <FaceModel
          v-if="!item"
          @rebuilt="
            emit('changed');
            load();
          "
        />
        <p>
          {{
            t(
              "人物页仅显示已确认或在多张照片中识别到的人物。单次发现和待复核的面孔可在这里确认。",
              "People shows confirmed faces and those seen across photos. Confirm single sightings and uncertain matches here.",
            )
          }}
        </p>
        <div class="review-tools">
          <button
            v-for="(label, key) in sections"
            :key="key"
            :aria-pressed="filter === key"
            @click="filter = key"
          >
            {{ label }}
          </button>
          <input
            v-model="search"
            type="search"
            :aria-label="t('查找人物', 'Find people')"
            :placeholder="t('姓名或别名', 'Name or alias')"
          />
        </div>
        <p v-if="!busy && !results.length" class="empty-review">
          {{
            t(
              "没有匹配的人脸。可在查看照片时手动标记，或在智能分类中选择人物。",
              "No matching faces. Tag a photo manually or enable People in Smart albums.",
            )
          }}
        </p>
        <div class="faces">
          <button
            v-for="{ mark, photo: asset } in pageEntries"
            :key="mark.face"
            class="card"
            @click="select(mark)"
          >
            <span class="cover portrait"><MediaView :item="asset" :crop="mark.crop" /></span>
            <strong>{{ personName(mark) }}</strong>
            <small>{{
              mark.ignored
                ? t("已忽略", "Ignored")
                : mark.hidden
                  ? t("已隐藏", "Hidden")
                  : mark.confirmed
                    ? t("已确认", "Confirmed")
                    : mark.publication === "single"
                      ? t("单次发现", "Seen once")
                      : mark.publication === "review"
                        ? t("待复核", "Review")
                        : t("自动归类", "Grouped")
            }}</small>
          </button>
        </div>
        <div v-if="results.length > size" class="review-tools">
          <button :disabled="page === 0" @click="page--">{{ t("上一页", "Previous") }}</button>
          {{ page + 1 }} / {{ Math.ceil(results.length / size) }}
          <button :disabled="(page + 1) * size >= results.length" @click="page++">
            {{ t("下一页", "Next") }}
          </button>
        </div>
      </template>
      <template v-else>
        <div class="review-tools">
          <button v-if="!item" @click="select()">{{ t("返回列表", "Back") }}</button>
          <strong>{{ photo.path }}</strong>
          <small v-if="current?.detector">{{
            current.detector === "manual"
              ? t("手动标注", "Manual")
              : current.detector === "ssd"
                ? "SSD MobileNet v1"
                : "Tiny Face Detector"
          }}</small>
          <button
            v-if="!editing && lib.access(photo) === 'original'"
            :disabled="busy"
            @click="redetect"
          >
            {{ t("重检并保存人脸特征", "Scan and save face descriptors") }}
          </button>
          <button v-if="!editing" @click="box('draw')">
            <SquareDashed />{{ t("补画人脸", "Add face") }}
          </button>
        </div>
        <FaceCanvas
          :photo="photo"
          :active="chosen"
          :editing="!!editing"
          v-model="crop"
          @select="select"
        />
        <fieldset :disabled="busy">
          <template v-if="editing">
            <p>
              {{
                t(
                  "拖动绘制新框，或聚焦框后用方向键移动，Shift 加方向键调整大小。",
                  "Drag to draw. Focus the box and use arrows to move, Shift + arrows to resize.",
                )
              }}
            </p>
            <div class="review-tools">
              <template v-if="editing === 'draw'">
                <select v-model="target" :aria-label="t('所属人物', 'Person')">
                  <option value="">{{ t("新人物", "New person") }}</option>
                  <option v-for="p in related" :key="p.id" :value="p.id">
                    {{ personName(p) }}
                  </option>
                </select>
                <input
                  v-if="!target"
                  v-model="name"
                  maxlength="80"
                  :aria-label="t('人物姓名', 'Name')"
                  :placeholder="t('姓名，可留空', 'Name (optional)')"
                />
              </template>
              <button @click="select(current)">{{ t("取消", "Cancel") }}</button>
              <button
                class="primary"
                :disabled="crop[2] < 0.001 || crop[3] < 0.001"
                @click="save(editing)"
              >
                {{ t("保存人脸框", "Save box") }}
              </button>
            </div>
          </template>
          <template v-else-if="current">
            <div class="review-tools">
              <button
                v-for="p in photo.people.filter(
                  (p) => (!p.ignored && !p.hidden) || p.face === chosen,
                )"
                :key="p.face"
                :aria-pressed="p.face === chosen"
                @click="select(p)"
              >
                {{ personName(p) }}
              </button>
            </div>
            <div v-if="pending" class="warning">
              <p v-if="pending === 'merge'">
                {{ personName(current) }} →
                {{ personName(related.find((p) => p.id === target)!) }} ·
                {{ t("同框照片", "Shared photos") }} {{ overlap }}.
                {{
                  t(
                    "保留双方人脸框，合并后沿用目标人物的姓名和封面。可撤销最近一次纠错。",
                    "Both boxes remain. The target's name and cover are kept. You can undo the last edit.",
                  )
                }}
              </p>
              <p v-else>
                {{
                  t(
                    "永久移除此标记及其本机特征，不能撤销。原件保留。",
                    "Permanently delete this mark and its local descriptor? This cannot be undone. The original is kept.",
                  )
                }}
              </p>
              <label v-if="pending === 'merge'"
                ><input type="checkbox" v-model="override" />{{
                  t("即使曾拒绝，也确认合并", "Override any previous rejection")
                }}</label
              >
              <div class="review-tools">
                <button @click="pending = null">{{ t("取消", "Cancel") }}</button>
                <button class="primary" @click="save(pending)">
                  {{
                    pending === "merge"
                      ? t("确认合并", "Confirm merge")
                      : t("永久删除标记", "Delete permanently")
                  }}
                </button>
              </div>
            </div>
            <button v-else-if="current.hidden" @click="save('show')">
              {{ t("恢复此人物", "Unhide person") }}
            </button>
            <button v-else-if="current.ignored" @click="save('restore')">
              {{ t("恢复此人脸", "Restore face") }}
            </button>
            <template v-else>
              <div class="review-tools">
                <input
                  v-model="name"
                  maxlength="80"
                  :aria-label="t('人物姓名', 'Name')"
                  :placeholder="t('姓名', 'Name')"
                />
                <input
                  v-model="alias"
                  maxlength="80"
                  :aria-label="t('人物别名', 'Alias')"
                  :placeholder="t('别名', 'Alias')"
                />
                <button @click="save('profile')">
                  {{ t("保存姓名与别名", "Save name and alias") }}
                </button>
                <button @click="box('crop')">{{ t("调整人脸框", "Adjust box") }}</button>
                <button :disabled="!!current.cover" @click="save('cover')">
                  {{
                    current.cover
                      ? t("已设为封面", "Cover selected")
                      : t("设为人物封面", "Use as cover")
                  }}
                </button>
                <button @click="save('hide')">{{ t("隐藏人物", "Hide person") }}</button>
                <button @click="pending = 'ignore'">
                  {{ t("删除人脸特征", "Delete face data") }}
                </button>
              </div>
              <div v-if="samePerson.length > 1" class="batch">
                <label
                  v-for="{ mark, photo: asset } in samePerson.slice(
                    batchPage * size,
                    (batchPage + 1) * size,
                  )"
                  :key="mark.face"
                >
                  <span class="portrait cover"><MediaView :item="asset" :crop="mark.crop" /></span>
                  <input
                    v-model="marked"
                    type="checkbox"
                    :value="mark.face"
                    :aria-label="asset.path"
                  />
                </label>
              </div>
              <div class="review-tools">
                <template v-if="samePerson.length > size">
                  <button :disabled="!batchPage" @click="batchPage--">
                    {{ t("上一页", "Previous") }}
                  </button>
                  {{ batchPage + 1 }}/{{ Math.ceil(samePerson.length / size) }}
                  <button
                    :disabled="(batchPage + 1) * size >= samePerson.length"
                    @click="batchPage++"
                  >
                    {{ t("下一页", "Next") }}
                  </button>
                </template>
                <b>{{ t("已选", "Selected") }} {{ marked.length }}</b>
                <button :disabled="!marked.length" @click="save('confirm')">
                  <CircleCheck />{{ t("确认归类", "Confirm") }}
                </button>
                <button :disabled="!marked.length" @click="save('split')">
                  {{ t("拆分为新人物", "Split off") }}
                </button>
                <button :disabled="!marked.length" @click="save('dismiss')">
                  {{ t("忽略误检", "Ignore faces") }}
                </button>
              </div>
              <div v-if="related.length" class="review-tools">
                <small v-if="target && target === current.suggestion">{{
                  t("相似人物建议", "Suggested match")
                }}</small>
                <select v-model="target" :aria-label="t('目标人物', 'Target person')">
                  <option value="">{{ t("选择目标人物", "Choose a person") }}</option>
                  <option v-for="p in related" :key="p.id" :value="p.id">
                    {{ personName(p) }}
                  </option>
                </select>
                <button :disabled="!target || !marked.length" @click="save('move')">
                  {{ t("改派已选人脸", "Move selected") }}
                </button>
                <button :disabled="!target" @click="pending = 'merge'">
                  {{ t("合并两个人物", "Merge people") }}
                </button>
                <button :disabled="!target" @click="save('reject')">
                  {{ t("不是同一个人", "Different people") }}
                </button>
              </div>
            </template>
          </template>
        </fieldset>
      </template>
    </dialog>
  </Teleport>
</template>
<style scoped>
.people-review {
  padding: 18px;
  width: min(900px, 96vw);
  max-height: 94dvh;
  overflow: auto;
}
.review-tools {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  margin-block: 10px;
}
.review-tools:first-child {
  margin-top: 0;
}
.review-tools strong {
  flex: 1;
}
.review-tools select,
.review-tools input {
  min-width: 0;
  max-width: 100%;
  flex: 1 1 140px;
}
.review-tools [aria-pressed="true"] {
  background: var(--accent-soft);
  color: var(--accent-text);
  border-color: var(--accent);
}
.faces {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(112px, 1fr));
  gap: 16px;
  padding-block: 16px;
}
.empty-review {
  padding: 42px;
  text-align: center;
}
fieldset {
  margin: 0;
  padding: 0;
  border: 0;
  min-width: 0;
}
.batch {
  display: flex;
  gap: 8px;
  overflow-x: auto;
  padding-block: 8px;
}
.batch label {
  position: relative;
  width: 62px;
  flex-shrink: 0;
  cursor: pointer;
}
.batch input {
  position: absolute;
  bottom: 0;
  right: 0;
  accent-color: var(--accent);
}
.warning {
  padding: 12px;
  background: var(--surface-subtle);
  border-radius: 8px;
}
</style>
