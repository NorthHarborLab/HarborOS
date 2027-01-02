<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref, shallowRef } from "vue";
import { LockKeyhole, ShieldCheck, X } from "lucide-vue-next";
import { client, feedback, request, useLibrary } from "./library";
import {
  base64,
  binary,
  metadata,
  proof,
  restore,
  retrieve,
  seal,
  unwrap,
  wrap,
  type Entry,
  type Info,
  type Original,
  type Result,
} from "./vault";

const props = defineProps<{ items: Original[] }>();
const emit = defineEmits<{ sealed: [Original]; changed: [] }>();
const t = useLibrary().t;
const key = shallowRef<Uint8Array>();
const entries = ref<(Entry & { info: Info })[]>([]);
const offset = ref(0);
const password = ref(""),
  again = ref(""),
  code = ref(""),
  secret = ref("");
const header = ref(""),
  account = ref(""),
  busy = ref(false),
  recovering = ref(false);
const progress = ref(""),
  confirmed = ref(false),
  backupSecret = ref(""),
  useCode = ref(false);
const backup = ref<HTMLInputElement>();
const viewer = ref(""),
  movie = ref(false),
  rotate = ref(false);
let controller = new AbortController(),
  timer = 0;
function clearViewer() {
  if (viewer.value) URL.revokeObjectURL(viewer.value);
  viewer.value = "";
}
function lock() {
  controller.abort();
  controller = new AbortController();
  clearTimeout(timer);
  clearViewer();
  key.value?.fill(0);
  key.value = undefined;
  entries.value = [];
  password.value =
    again.value =
    code.value =
    secret.value =
    backupSecret.value =
    progress.value =
      "";
  confirmed.value = busy.value = rotate.value = recovering.value = false;
  offset.value = 0;
}
function touch() {
  clearTimeout(timer);
  timer = window.setTimeout(lock, 300000);
}
function visibility() {
  if (document.hidden) lock();
}
onMounted(() => {
  document.addEventListener("visibilitychange", visibility);
  window.addEventListener("pagehide", lock);
  void run(async (signal) => {
    const result = JSON.parse(await request("/vault", "POST", { action: "header" }));
    signal.throwIfAborted();
    header.value = result.header ?? "";
    account.value = result.account;
  });
});
onBeforeUnmount(() => {
  document.removeEventListener("visibilitychange", visibility);
  window.removeEventListener("pagehide", lock);
  lock();
});
async function run(task: (signal: AbortSignal) => Promise<void>) {
  if (busy.value) return;
  const signal = controller.signal;
  busy.value = true;
  touch();
  progress.value = "";
  try {
    await task(signal);
  } catch {
    if (!signal.aborted)
      void feedback.tip.error(
        t(
          "操作未完成。请检查口令、备份完整性、文件权限或空间。原件不会被自动删除。",
          "Could not finish. Check credentials, backup, permissions or space. Originals are never deleted automatically.",
        ),
      );
  } finally {
    progress.value = "";
    if (!signal.aborted) busy.value = false;
  }
}
function api(signal: AbortSignal) {
  return async (action: string, body?: Record<string, unknown>): Promise<Result> => {
    signal.throwIfAborted();
    const result = JSON.parse(
      await request("/vault", "POST", { action, proof: proof(key.value!), ...body }),
    );
    signal.throwIfAborted();
    return result;
  };
}
async function list(signal: AbortSignal, pos = 0) {
  const data = await api(signal)("list", { offset: pos });
  entries.value = data.items!.map((e) => ({ ...e, info: metadata(key.value!, e) }));
  offset.value = pos;
}
async function login(signal: AbortSignal) {
  const create = !header.value;
  const resetting = create || recovering.value || rotate.value;
  if (resetting && (password.value !== again.value || password.value.length < 12))
    throw Error("password");
  const master = rotate.value
    ? key.value!
    : create
      ? crypto.getRandomValues(new Uint8Array(32))
      : await unwrap(
          header.value,
          recovering.value ? secret.value : password.value,
          recovering.value,
          account.value,
        );
  try {
    signal.throwIfAborted();
    if (resetting) {
      const result = await wrap(account.value, password.value, master);
      signal.throwIfAborted();
      await request("/vault", "POST", {
        action: create ? "create" : "rewrap",
        header: result.header,
        proof: proof(master),
      });
      signal.throwIfAborted();
      header.value = result.header;
      code.value = result.recovery;
    }
    key.value = master;
    password.value = again.value = secret.value = "";
    rotate.value = recovering.value = false;
    await list(signal);
  } finally {
    if (master !== key.value) master.fill(0);
  }
}

async function protect(signal: AbortSignal) {
  const items = [...props.items];
  confirmed.value = false;
  for (const [index, { source, key: version }] of items.entries()) {
    signal.throwIfAborted();
    progress.value =
      t("正在校验并加密", "Checking and encrypting") + " " + (index + 1) + " / " + items.length;
    const root = "/media/" + source + "/" + version + "/";
    const info = JSON.parse(await request(root + "info")) as Info;
    const origin = { source, key: version };
    let thumb: string | undefined;
    try {
      const ticket = await client.appBackend.createStreamTicket({
        path: "/render/" + source + "/" + version + "/thumb",
      });
      if (ticket.directUrl) {
        const res = await fetch(ticket.directUrl, {
          signal,
          credentials: "omit",
          cache: "no-store",
        });
        if (res.ok) {
          const bytes = new Uint8Array(await res.arrayBuffer());
          if (bytes.length < 90000) thumb = base64(bytes);
        }
      }
    } catch {
      signal.throwIfAborted();
    }
    let cache: Uint8Array = new Uint8Array();
    await seal(
      key.value!,
      api(signal),
      { name: info.name, size: info.size, type: info.type, origin, thumb },
      async (part) => {
        if (part % 8 === 0) {
          cache.fill(0);
          cache = binary(await request(root + Math.floor(part / 8)));
          signal.throwIfAborted();
          progress.value =
            t("正在校验并加密", "Checking and encrypting") +
            " " +
            (index + 1) +
            " / " +
            items.length +
            " · " +
            Math.floor(((part * 131072) / info.size) * 100) +
            "%";
        }
        const start = (part % 8) * 131072;
        return cache.subarray(start, start + 131072);
      },
      signal,
    );
    cache.fill(0);
    signal.throwIfAborted();
    emit("sealed", origin);
    emit("changed");
  }
  await list(signal);
  void feedback.tip.success(
    t(
      "加密副本已校验。请在 Files 确认处理明文原件。",
      "Encrypted copies verified. Review plaintext originals in Files.",
    ),
  );
}
async function read(
  signal: AbortSignal,
  item: Entry & { info: Info },
  mode: "view" | "backup" | "export",
) {
  clearViewer();
  const blob = await retrieve(
    key.value!,
    api(signal),
    item,
    signal,
    mode === "backup" ? header.value : undefined,
  );
  signal.throwIfAborted();
  const url = URL.createObjectURL(blob);
  if (mode === "view") {
    movie.value = item.info.type.startsWith("video/");
    viewer.value = url;
  } else {
    const a = document.createElement("a");
    a.download = mode === "backup" ? item.id + ".hvault" : item.info.name.replace(/[/\\]/g, "_");
    a.href = url;
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
}
async function recoverFile(signal: AbortSignal) {
  const file = backup.value?.files?.[0];
  if (!file) throw Error("file");
  await restore(key.value!, api(signal), file, backupSecret.value, useCode.value, signal);
  signal.throwIfAborted();
  backupSecret.value = "";
  if (backup.value) backup.value.value = "";
  await list(signal);
  void feedback.tip.success(t("已恢复为新的加密副本", "Restored a new encrypted copy"));
}
async function trash(origin: Original) {
  await client.intents.send({
    appId: "local-files",
    intent: "review-files",
    payload: { action: "trash", library: "photos", provider: "mistyberry-photos", files: [origin] },
  });
  lock();
}
</script>
<template>
  <section class="vault" @pointerdown="touch" @keydown="touch">
    <div class="line">
      <LockKeyhole /><strong>{{ t("私密相册", "Private album") }}</strong>
      <button v-if="key" @click="lock">{{ t("立即锁定", "Lock now") }}</button>
      <button v-if="key && !code" :disabled="busy" @click="rotate = !rotate">
        {{ rotate ? t("返回", "Back") : t("更换口令", "Change password") }}
      </button>
    </div>
    <p>
      {{
        t(
          "离开窗口页面、关闭或闲置 5 分钟后锁定。请在可信设备和连接上使用。",
          "Locks when the page is hidden, closed or idle for 5 minutes. Use a trusted device and connection.",
        )
      }}
    </p>
    <small v-if="busy && progress">{{ progress }}</small>
    <form v-if="!key || rotate" @submit.prevent="run(login)">
      <p v-if="!header || recovering || rotate">
        {{
          t(
            "请设置至少 12 位的独立口令。口令和恢复码同时丢失后无法找回。",
            "Choose a separate password of at least 12 characters. Losing both password and recovery code is irreversible.",
          )
        }}
      </p>
      <input
        v-if="recovering"
        v-model="secret"
        type="password"
        autocomplete="off"
        :placeholder="t('恢复码', 'Recovery code')"
        required
      />
      <input
        v-model="password"
        type="password"
        minlength="12"
        required
        :autocomplete="header && !recovering && !rotate ? 'current-password' : 'new-password'"
        :placeholder="t('私密相册口令', 'Private album password')"
      />
      <input
        v-if="!header || recovering || rotate"
        v-model="again"
        type="password"
        autocomplete="new-password"
        required
        :placeholder="t('确认新口令', 'Confirm new password')"
      />
      <div class="line">
        <button class="primary" :disabled="busy || !account">
          {{
            !header
              ? t("创建私密相册", "Create private album")
              : recovering || rotate
                ? t("保存新口令", "Save new password")
                : t("解锁", "Unlock")
          }}
        </button>
        <button
          v-if="header && !rotate"
          type="button"
          :disabled="busy"
          @click="recovering = !recovering"
        >
          {{
            recovering
              ? t("使用口令", "Use password")
              : t("使用恢复码重置", "Reset with recovery code")
          }}
        </button>
      </div>
    </form>
    <div v-else-if="code" class="box">
      <strong>{{
        t("请离线保存恢复码，仅显示一次", "Save this recovery code offline. It appears only once.")
      }}</strong>
      <p class="code">{{ code }}</p>
      <p>
        {{
          t(
            "更换口令会生成新恢复码。旧备份仍需原口令或原恢复码。",
            "Changing your password generates a new code. Earlier backups still require the original password or code.",
          )
        }}
      </p>
      <button @click="code = ''">{{ t("已妥善保存", "I saved it") }}</button>
    </div>
    <template v-else>
      <div v-if="viewer" class="box">
        <button @click="clearViewer"><X />{{ t("关闭预览", "Close preview") }}</button>
        <video v-if="movie" :src="viewer" controls playsinline /><img v-else :src="viewer" alt="" />
      </div>
      <template v-else>
        <p>
          {{
            t(
              "加密会撤销相册共享并移除普通索引。Files 原件、回收站和既有备份仍可能保留明文，请另行核对和清理。",
              "Encryption revokes photo shares and removes regular indexes. Check Files, trash and existing backups separately for plaintext.",
            )
          }}
        </p>
        <div v-if="items.length" class="box line">
          <label
            ><input v-model="confirmed" type="checkbox" />{{
              t("确认撤销共享并加密", "Revoke shares and encrypt")
            }}
            · {{ items.length }}</label
          >
          <button class="primary" :disabled="busy || !confirmed" @click="run(protect)">
            <ShieldCheck />{{ t("加密保存", "Encrypt and save") }}
          </button>
        </div>
        <details>
          <summary>{{ t("从加密备份恢复", "Restore encrypted backup") }}</summary>
          <form @submit.prevent="run(recoverFile)">
            <input ref="backup" type="file" accept=".hvault" required />
            <label
              ><input v-model="useCode" type="checkbox" />{{
                t("使用备份时的恢复码", "Use original recovery code")
              }}</label
            >
            <input
              v-model="backupSecret"
              type="password"
              autocomplete="off"
              required
              :placeholder="t('备份时的口令或恢复码', 'Original password or code')"
            />
            <button :disabled="busy">{{ t("验证并恢复副本", "Verify and restore copy") }}</button>
          </form>
        </details>
        <p v-if="!entries.length && !busy">
          {{ t("此页没有加密项目", "No encrypted items on this page") }}
        </p>
        <div v-for="e in entries" :key="e.id" class="row">
          <img v-if="e.info.thumb" :src="'data:image/jpeg;base64,' + e.info.thumb" alt="" />
          <div>
            <strong>{{ e.info.name }}</strong>
            <div class="line">
              <button :disabled="busy" @click="run((s) => read(s, e, 'view'))">
                {{ t("预览", "View") }}
              </button>
              <button :disabled="busy" @click="run((s) => read(s, e, 'backup'))">
                {{ t("加密备份", "Encrypted backup") }}
              </button>
              <button :disabled="busy" @click="run((s) => read(s, e, 'export'))">
                {{ t("导出明文副本", "Export plaintext copy") }}
              </button>
              <button
                v-if="e.info.origin"
                :disabled="busy"
                @click="run(() => trash(e.info.origin!))"
              >
                {{ t("去 Files 核对原件", "Review original in Files") }}
              </button>
            </div>
          </div>
        </div>
        <div class="line">
          <button v-if="offset" :disabled="busy" @click="run((s) => list(s, offset - 24))">
            {{ t("上一页", "Previous") }}
          </button>
          <button
            v-if="entries.length === 24"
            :disabled="busy"
            @click="run((s) => list(s, offset + 24))"
          >
            {{ t("下一页", "Next") }}
          </button>
        </div>
      </template>
    </template>
  </section>
</template>
<style scoped>
.vault {
  display: grid;
  gap: 12px;
  overflow-wrap: anywhere;
}
form,
.box {
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  padding: 16px;
  border-radius: 8px;
  min-width: 0;
}
input {
  min-width: 0;
  max-width: 100%;
}
.code {
  font-family: monospace;
  user-select: all;
}
p {
  margin: 0;
  color: var(--text-muted);
}
.row {
  display: flex;
  align-items: center;
  gap: 14px;
  padding-block: 10px;
  border-top: 1px solid var(--border);
}
.row img {
  width: 76px;
  height: 76px;
  object-fit: cover;
  border-radius: 6px;
}
.box img,
video {
  width: 100%;
  max-height: 49vh;
  object-fit: contain;
}
.line {
  flex-wrap: wrap;
  gap: 8px;
}
summary {
  cursor: pointer;
  color: var(--accent);
}
</style>
