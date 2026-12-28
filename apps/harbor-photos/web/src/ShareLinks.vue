<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { Link2, Inbox } from "lucide-vue-next";
import { client, request, useLibrary, type Asset } from "./library";

type Link = { id: string; source: string; key: string | null; backup: boolean; expires: number };
type Incoming = {
  id: string;
  received: number;
  size: number;
  extension: ".jpg" | ".png" | ".webp" | ".avif" | ".heic" | ".heif" | ".mp4" | ".mov" | null;
};
const props = defineProps<{ asset?: Asset }>();
const lib = useLibrary();
const t = lib.t;
const preview = ref("");
const previewing = ref("");
const dialog = ref<HTMLDialogElement>();
const busy = ref(false);
const data = ref<{ enabled: boolean; folders: string[]; items: Link[]; inbox: Incoming[] }>();
const source = ref("");
const days = ref(7);
const code = ref(false);
const backup = ref(false);
const incoming = computed(() => data.value?.inbox.find((item) => item.id === previewing.value));
const result = ref<{ url: string; code: string }>();
const problem = ref("");
const folders = computed(() => lib.sources.filter((s) => data.value?.folders.includes(s.id)));
const allowed = computed(
  () =>
    !!data.value?.enabled &&
    folders.value.some((s) => s.id === (props.asset?.source ?? source.value)),
);
const title = computed(() =>
  props.asset ? t("创建预览外链", "Create preview link") : t("外链与收件箱", "Links and inbox"),
);
const date = (v: number) => new Date(v).toLocaleString(t("zh-CN", "en-US"), { timeZone: lib.zone });
function clear() {
  result.value = undefined;
  if (preview.value) URL.revokeObjectURL(preview.value);
  preview.value = "";
  previewing.value = "";
}
onBeforeUnmount(clear);
async function run(action: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  problem.value = "";
  try {
    await action();
  } catch {
    problem.value = t(
      "请求未完成，请检查目录授权、有效期或保存位置。",
      "Request failed. Check folder access, expiry or destination.",
    );
  } finally {
    busy.value = false;
  }
}
async function load() {
  data.value = JSON.parse(await request("/links"));
  if (!folders.value.some((s) => s.id === source.value)) source.value = folders.value[0]?.id ?? "";
}
function show() {
  clear();
  data.value = undefined;
  days.value = 7;
  code.value = false;
  backup.value = false;
  dialog.value?.showModal();
  void run(load);
}
function issue() {
  if (!allowed.value || result.value || preview.value) return;
  return run(async () => {
    result.value = JSON.parse(
      await request("/links", "POST", {
        kind: props.asset ? "view" : backup.value ? "backup" : "drop",
        source: props.asset?.source ?? source.value,
        key: props.asset?.key,
        days: days.value,
        code: backup.value || code.value,
      }),
    );
    await load();
  });
}
function revoke(id: string) {
  return run(async () => {
    await request("/links/" + id, "DELETE");
    clear();
    await load();
  });
}
function inspect(id: string) {
  return run(async () => {
    clear();
    const ticket = await client.appBackend.createStreamTicket({ path: "/inbox/" + id });
    if (!ticket.directUrl) throw new Error("ticket");
    const response = await fetch(ticket.directUrl, { credentials: "omit", cache: "no-store" });
    if (!response.ok) throw new Error("preview");
    const blob = await response.blob();
    if (!dialog.value?.open) return;
    preview.value = URL.createObjectURL(blob);
    previewing.value = id;
  });
}
function handle(save: boolean) {
  return run(async () => {
    const id = previewing.value;
    if (save) {
      if (!incoming.value) return;
      const extension = incoming.value.extension ?? ".jpg";
      const chosen = await client.dialogs.saveFile({
        suggestedName: "photo-" + id.slice(0, 8) + extension,
        accept: extension === ".jpg" ? [".jpg", ".jpeg"] : [extension],
      });
      if (!chosen?.grantToken) return;
      await request("/inbox/" + id, "POST", { grantToken: chosen.grantToken });
    } else await request("/inbox/" + id, "DELETE");
    clear();
    await load();
  });
}
</script>
<template>
  <button type="button" :title="title" :aria-label="title" @click="show">
    <Link2 v-if="asset" /><template v-else><Inbox />{{ title }}</template>
  </button>
  <Teleport to="body">
    <dialog
      ref="dialog"
      :aria-label="title"
      @close="clear"
      @cancel="busy && $event.preventDefault()"
    >
      <form @submit.prevent="issue">
        <h2>{{ title }}</h2>
        <template v-if="data">
          <p v-if="!data.enabled">
            {{
              t(
                "外链默认关闭。需要管理员配置独立 HTTPS 域名。",
                "External links are off. Ask an administrator to configure a dedicated HTTPS origin.",
              )
            }}
          </p>
          <p v-else-if="!allowed">
            {{
              t(
                "请先在相册目录选择器中明确允许后台读取和限时外链。",
                "In the folder picker, allow background reads and external links first.",
              )
            }}
          </p>
          <template v-else-if="result">
            <strong v-if="backup"
              >{{ t("目录校验码", "Folder code") }} ·
              {{ result.url.split("/").at(-1)?.slice(0, 8) }}</strong
            >
            <p v-if="backup">
              {{
                t(
                  "请在本人手机的 Termux 客户端运行 setup，分别输入链接和访问码，核对域名与照片目录后运行 schedule。凭证仅在此处显示一次。",
                  "Run setup in your Termux client, enter the link and code separately and verify the host and photo folders. Run schedule to enable automatic uploads. The credentials are shown only once.",
                )
              }}
            </p>
            <p v-else>
              {{
                t(
                  "持有链接的人可在有效期内使用。关闭窗口后无法再次查看链接。",
                  "Anyone with this link can use it until expiry. The link is shown only once.",
                )
              }}
            </p>
            <input
              readonly
              :value="result.url"
              :aria-label="t('外链', 'Link')"
              @focus="($event.target as HTMLInputElement).select()"
            />
            <label v-if="result.code"
              >{{ t("请单独发送访问码", "Send this code separately")
              }}<input
                readonly
                :value="result.code"
                @focus="($event.target as HTMLInputElement).select()"
            /></label>
          </template>
          <template v-else>
            <strong v-if="asset">{{ asset.path }}</strong>
            <label v-else
              >{{ t("关联目录授权", "Folder permission") }}
              <select v-model="source">
                <option v-for="s in folders" :key="s.id" :value="s.id">{{ s.root }}</option>
              </select>
            </label>
            <label v-if="!asset">
              {{ t("收件方式", "Upload mode") }}
              <select v-model="backup" :disabled="busy">
                <option :value="false">
                  {{ t("普通收集 · 移除元数据", "Standard · strip metadata") }}
                </option>
                <option :value="true">
                  {{ t("手机备份 · 保留原件", "Mobile backup · keep originals") }}
                </option>
              </select>
            </label>
            <p v-if="backup">
              {{
                t(
                  "仅供本人手机使用，强制访问码。支持 JPEG、PNG、WebP、HEIC、HEIF、AVIF 和 MP4、MOV 短视频。原件可能包含位置和设备信息。每件最多 64 MiB，手机备份区含分片和预览最多 100 件、512 MiB。请逐项审核并另存。",
                  "For your own phone only. A code is required. JPEG, PNG, WebP, HEIC, HEIF, AVIF, MP4 and MOV originals can include location and device data. Up to 64 MiB per file. Mobile backup holds 100 items and 512 MiB including partial uploads and previews. Review and save each file.",
                )
              }}
            </p>
            <p v-else>
              {{
                asset
                  ? t(
                      "外部访客只能获取重新编码后不含位置的预览图或视频封面，仍可保存预览。",
                      "Visitors can save a re-encoded preview or video poster without location metadata.",
                    )
                  : t(
                      "收集链接只允许提交 JPEG、PNG 或 WebP，每张最多 8 MiB。收件箱上限 100 张、64 MiB。审核另存时仅保留重新编码的 JPEG。",
                      "The upload-only link accepts JPEG, PNG or WebP up to 8 MiB each. Inbox limits are 100 images and 64 MiB. Review and save re-encoded JPEGs.",
                    )
              }}
            </p>
            <label
              >{{ t("有效期", "Expires in") }}
              <select v-model="days">
                <option v-for="n in [1, 7, 30]" :key="n" :value="n">
                  {{ n }}{{ t(" 天", " days") }}
                </option>
              </select>
            </label>
            <label v-if="!backup"
              ><input type="checkbox" v-model="code" />{{
                t("另设随机访问码", "Require a separate random code")
              }}</label
            >
            <button class="primary" :disabled="busy">
              {{
                asset
                  ? title
                  : backup
                    ? t("生成手机备份凭证", "Create mobile credentials")
                    : t("创建只写收集链接", "Create upload-only link")
              }}
            </button>
          </template>
          <template v-if="!asset">
            <h3>{{ t("有效链接", "Active links") }} · {{ data.items.length }}</h3>
            <div v-for="link in data.items" :key="link.id" class="line">
              <strong>{{
                link.key
                  ? (lib.items.find((a) => a.source === link.source && a.key === link.key)?.path ??
                    t("预览", "Preview"))
                  : link.backup
                    ? t("手机备份", "Mobile backup") + " · " + link.id.slice(0, 8)
                    : t("只写收集", "Upload only")
              }}</strong>
              <small>{{ date(link.expires) }}</small>
              <button type="button" :disabled="busy" @click="revoke(link.id)">
                {{ t("撤回", "Revoke") }}
              </button>
            </div>
            <h3>{{ t("待审核", "Review") }} · {{ data.inbox.length }}</h3>
            <div class="line" v-for="item in data.inbox" :key="item.id">
              <span
                >{{
                  item.extension
                    ? t("原件", "Original") + " " + item.extension.slice(1).toUpperCase() + " · "
                    : ""
                }}{{ date(item.received) }} · {{ Math.ceil(item.size / 1024) }} KiB</span
              >
              <button type="button" :disabled="busy" @click="inspect(item.id)">
                {{ t("审核", "Review") }}
              </button>
            </div>
            <template v-if="preview">
              <p v-if="incoming?.extension">
                {{
                  t(
                    "这里仅显示首帧审核图。另存将保留原件、定位信息和视频声音。请仅接收可信文件，选择尚不存在的新文件名。",
                    "Only the first frame is shown. Saving retains the original, including any location data and audio. Accept trusted files only and choose a new filename.",
                  )
                }}
              </p>
              <img :src="preview" :alt="t('待审核图片', 'Incoming image')" />
              <div class="line">
                <button type="button" class="danger" :disabled="busy" @click="handle(false)">
                  {{ t("拒收并移除", "Reject and remove") }}
                </button>
                <button type="button" :disabled="busy" @click="handle(true)">
                  {{ t("审核通过并另存", "Approve and save as") }}
                </button>
              </div>
            </template>
          </template>
        </template>
        <p role="alert" v-if="problem" class="danger">{{ problem }}</p>
        <footer>
          <button type="button" :disabled="busy" @click="dialog?.close()">
            {{ t("关闭", "Close") }}
          </button>
        </footer>
      </form>
    </dialog>
  </Teleport>
</template>
<style scoped>
dialog {
  width: min(30rem, 94vw);
  max-width: 94vw;
  max-height: 90vh;
  overflow: auto;
}
form select,
form input {
  min-width: 0;
}
form select {
  flex: 1;
}
h3 {
  font-size: 15px;
  margin: 0;
}
img {
  max-height: 45vh;
  object-fit: contain;
  max-width: 100%;
}
</style>
