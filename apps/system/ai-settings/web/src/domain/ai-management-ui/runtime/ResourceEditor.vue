<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import SquareSwitch from "@mistyberry/desktop-sdk/ui/SquareSwitch.vue";
import { Plus, Trash2 } from "lucide-vue-next";
import { computed, reactive, ref } from "vue";
import { t } from "./labels";
import {
  names,
  targets,
  validEntry,
  type Entry,
  type Kind,
  type Profile,
  type Server,
  type Skill,
  type Target,
} from "./profile";

const props = defineProps<{
  kind: Kind;
  profile: Profile;
  index: number;
  busy: boolean;
  error: string;
}>();
const emit = defineEmits<{ cancel: []; save: [value: Entry] }>();
const initial = props.profile[props.kind][props.index];
const skill = (initial && "body" in initial ? initial : undefined) as Skill | undefined;
const server = (initial && !("body" in initial) ? initial : undefined) as Server | undefined;
const draft = reactive({
  name: initial?.name ?? "",
  targets: [...(initial?.targets ?? [])],
  description: skill?.description ?? "",
  body: skill?.body ?? "",
  variants: { ...skill?.variants },
  files: Object.entries(skill?.files ?? {}).map(([path, text]) => ({ path, text })),
  transport: server?.command ? "stdio" : "http",
  url: server?.url ?? "",
  env: server?.bearerTokenEnv ?? "",
  command: server?.command ?? "",
  args: server?.args?.join("\n") ?? "",
});
const issue = ref("");
const title = computed(() =>
  props.kind === "skills"
    ? t(initial ? "editSkill" : "addSkill")
    : t(initial ? "editServer" : "addServer"),
);

function toggleVariant(target: Target, enabled: boolean) {
  if (enabled) draft.variants[target] = draft.body;
  else delete draft.variants[target];
}
function submit() {
  if (props.busy) return;
  const basic = { name: draft.name.trim(), targets: [...draft.targets] };
  let value: Entry;
  if (props.kind === "skills") {
    const files = Object.fromEntries(draft.files.map((file) => [file.path.trim(), file.text]));
    if (
      draft.files.length > 32 ||
      Object.keys(files).length !== draft.files.length ||
      Object.keys(files).some(
        (path) =>
          !/^(references|assets|scripts)\/(?:[a-z0-9][a-z0-9._-]*\/){0,4}[a-z0-9][a-z0-9._-]*\.(md|txt|json|ya?ml|py|sh|m?js|ts)$/i.test(
            path,
          ),
      )
    ) {
      issue.value = t("badFile");
      return;
    }
    value = {
      ...basic,
      description: draft.description.trim(),
      body: draft.body,
      variants: Object.fromEntries(
        Object.entries(draft.variants).filter(([key]) => draft.targets.includes(key as Target)),
      ),
      files,
    };
  } else if (draft.transport === "http") {
    const env = draft.env.trim();
    value = { ...basic, url: draft.url.trim(), ...(env ? { bearerTokenEnv: env } : {}) };
  } else {
    value = {
      ...basic,
      command: draft.command.trim(),
      args: draft.args ? draft.args.split("\n") : [],
    };
  }
  issue.value = validEntry(value, props.profile[props.kind], props.index);
  if (!issue.value) emit("save", value);
}
</script>
<template>
  <FormModal
    :open="true"
    :title="title"
    :busy="busy"
    :busy-text="t('busy')"
    :confirm-text="t('save')"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="runtime-form" @input="issue = ''">
      <label class="field"
        ><span>{{ t("name") }}</span>
        <input
          v-model="draft.name"
          name="resourceName"
          maxlength="80"
          autocomplete="off"
          spellcheck="false"
        />
      </label>
      <fieldset class="runtime-targets">
        <legend>{{ t("platforms") }}</legend>
        <label v-for="target in targets" :key="target">
          <input v-model="draft.targets" type="checkbox" :value="target" />{{ names[target] }}
        </label>
      </fieldset>
      <template v-if="kind === 'skills'">
        <label class="field"
          ><span>{{ t("description") }}</span>
          <input v-model="draft.description" name="description" maxlength="1024" />
        </label>
        <label class="field"
          ><span>{{ t("body") }}</span>
          <textarea
            v-model="draft.body"
            name="body"
            rows="7"
            maxlength="65536"
            spellcheck="false"
          />
        </label>
        <template v-for="target in draft.targets" :key="target">
          <SquareSwitch
            :label="t('variant', { name: names[target] })"
            :model-value="draft.variants[target] !== undefined"
            @update:model-value="toggleVariant(target, $event)"
          />
          <textarea
            v-if="draft.variants[target] !== undefined"
            v-model="draft.variants[target]"
            :aria-label="names[target]"
            :name="'variant-' + target"
            rows="5"
            maxlength="65536"
            spellcheck="false"
          />
        </template>
        <details :open="draft.files.length > 0">
          <summary>{{ t("files") }} ({{ draft.files.length }})</summary>
          <p class="muted">{{ t("filesHint") }}</p>
          <div v-for="(file, i) in draft.files" :key="i" class="runtime-file">
            <input v-model="file.path" :aria-label="t('filePath')" :placeholder="t('filePath')" />
            <button
              type="button"
              class="icon-button"
              :aria-label="t('delete')"
              @click="draft.files.splice(i, 1)"
            >
              <Trash2 :size="14" />
            </button>
            <textarea v-model="file.text" :aria-label="t('fileText')" rows="3" maxlength="262144" />
          </div>
          <button
            type="button"
            class="button"
            :disabled="draft.files.length >= 32"
            @click="draft.files.push({ path: '', text: '' })"
          >
            <Plus :size="14" />{{ t("addFile") }}
          </button>
        </details>
      </template>
      <template v-else>
        <label class="field"
          ><span>{{ t("transport") }}</span>
          <select v-model="draft.transport" name="transport">
            <option value="http">{{ t("http") }}</option>
            <option value="stdio">{{ t("stdio") }}</option>
          </select>
        </label>
        <template v-if="draft.transport === 'http'">
          <label class="field"
            ><span>{{ t("url") }}</span>
            <input
              v-model="draft.url"
              name="url"
              autocomplete="off"
              maxlength="4096"
              spellcheck="false"
            />
          </label>
          <label class="field"
            ><span>{{ t("env") }}</span>
            <input
              v-model="draft.env"
              name="env"
              autocomplete="off"
              maxlength="128"
              spellcheck="false"
              :disabled="draft.targets.some((id) => id !== 'codex') && !draft.env"
            />
            <small class="muted">{{ t("envHint") }}</small>
          </label>
        </template>
        <template v-else>
          <label class="field"
            ><span>{{ t("command") }}</span>
            <input
              v-model="draft.command"
              name="command"
              autocomplete="off"
              maxlength="4096"
              spellcheck="false"
            />
          </label>
          <label class="field"
            ><span>{{ t("args") }}</span>
            <textarea v-model="draft.args" name="args" rows="5" spellcheck="false" />
            <small class="muted">{{ t("stdioNote") }}</small>
          </label>
        </template>
      </template>
      <small class="muted">{{ t("noSecrets") }}</small>
      <p v-if="issue || error" role="alert" class="runtime-error">{{ issue || error }}</p>
    </div>
  </FormModal>
</template>
