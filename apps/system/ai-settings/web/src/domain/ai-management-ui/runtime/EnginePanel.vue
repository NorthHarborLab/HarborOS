<script setup lang="ts">
import { copyTextToClipboard, type DesktopAiProvider } from "@mistyberry/desktop-sdk";
import { ChevronRight, Copy, Cpu, KeyRound, Server, ShieldCheck, Terminal } from "lucide-vue-next";
import { computed } from "vue";
import { t } from "./labels";
import { authState, names, targets, type Manager, type Target, type Snapshot } from "./profile";

const props = defineProps<{ manager: Manager; snapshot?: Snapshot; auth: boolean }>();
const emit = defineEmits<{
  engine: [target: Target];
  providers: [];
  provider: [provider: DesktopAiProvider];
}>();
const providers = computed(() => props.manager.snapshot.value?.providers ?? []);
const featureKeys = [
  "workspace",
  "cleanroom",
  "resume",
  "history",
  "archive",
  "fork",
  "steer",
  "interrupt",
  "approval",
  "userInput",
  "tools",
  "plugins",
  "hooks",
  "availableCommands",
  "modes",
] as const;
function describeFeatures(features: string[]) {
  const result = featureKeys.filter((key) => features.includes(key)).map((key) => t(key));
  if (features.includes("hooks.read")) result.push(t("readHooks"));
  return result;
}
const engines = computed(() =>
  targets.map((id) => {
    const live = props.manager.cliProbe.value?.engines.find((row) => row.engine === id);
    const setting = props.manager.cliEngineSettings.value.find((row) => row.code === id);
    const catalog = props.manager.cliCatalogs.value[id];
    const definition = props.snapshot?.engines.find((row) => row.id === id);
    const status: ReturnType<typeof authState> | "available" | "missing" | "disabled" =
      setting?.enabled === false
        ? "disabled"
        : !live
          ? "unknown"
          : !live.available
            ? "missing"
            : props.auth || catalog?.loginRequired
              ? authState(catalog)
              : "available";
    const commands = {
      codex: {
        login: "codex login --device-auth",
        check: "codex login status",
        logout: "codex logout",
      },
      agy: { login: "agy login --no-browser", check: "agy login --status", logout: "agy logout" },
      opencode: {
        login: "opencode auth login",
        check: "opencode auth list",
        logout: "opencode auth logout",
      },
      "deepseek-harness": { providerSetup: "dsh web" },
      cursor: {
        login: "cursor-agent login",
        check: "cursor-agent status",
        logout: "cursor-agent logout",
      },
    }[id];
    const features = describeFeatures(definition?.features ?? []);
    return { id, live, setting, catalog, definition, status, commands, features };
  }),
);
const oauth = computed(
  () =>
    props.snapshot?.profile.mcp.filter(
      (server) =>
        server.targets.includes("codex") &&
        server.url &&
        !server.bearerTokenEnv &&
        /^[A-Za-z0-9][A-Za-z0-9_-]{0,79}$/.test(server.name),
    ) ?? [],
);

async function copy(text: string) {
  if (await copyTextToClipboard(text)) await props.manager.feedback.tip.success(t("copied"));
  else await props.manager.feedback.tip.warning(t("copyFail"));
}
async function open(app: string) {
  try {
    await props.manager.client.window.open(app);
  } catch (error) {
    await props.manager.feedback.notifyError(error, t("unavailable"));
  }
}
</script>
<template>
  <section class="runtime-group">
    <div class="runtime-line">
      <h3>{{ t("local") }}</h3>
      <button v-if="auth" type="button" class="button" @click="open('host-terminal')">
        <Terminal :size="15" />{{ t("terminal") }}
      </button>
    </div>
    <p v-if="auth" class="muted">{{ t("authSteps") }}</p>
    <article
      v-for="item in engines"
      :key="item.id"
      class="runtime-card"
      :data-testid="'engine-' + item.id"
    >
      <div class="runtime-line">
        <span class="runtime-symbol"><component :is="auth ? ShieldCheck : Cpu" :size="19" /></span>
        <div class="runtime-grow">
          <div class="runtime-title">
            <strong>{{ item.setting?.displayName || names[item.id] }}</strong>
            <span
              class="cli-state-pill"
              :data-tone="
                ['available', 'authenticated'].includes(item.status)
                  ? 'positive'
                  : item.status === 'signIn'
                    ? 'warning'
                    : 'muted'
              "
              >{{ t(item.status) }}</span
            >
            <span v-if="item.catalog?.accountType" class="protocol-badge">{{
              item.catalog.accountType
            }}</span>
          </div>
          <div class="runtime-meta muted">
            <code>{{ item.id }}</code>
            <span v-if="item.live?.version">{{ item.live.version }}</span>
            <span>{{ item.definition?.protocol || item.catalog?.protocol }}</span>
            <span v-if="auth && item.catalog">{{
              t(item.catalog.fromCache ? "cached" : "live")
            }}</span>
          </div>
        </div>
        <button class="button" type="button" @click="emit('engine', item.id)">
          {{ t("configure") }}<ChevronRight :size="14" />
        </button>
      </div>
      <p v-if="auth && item.id === 'deepseek-harness'" class="muted">{{ t("dshAuth") }}</p>
      <p v-if="!auth && item.id !== 'agy' && item.id !== 'codex'" class="muted">
        {{ t("acpNative") }}
      </p>
      <div v-if="auth" class="runtime-commands">
        <div v-for="(command, key) in item.commands" :key="key" class="runtime-line">
          <span class="muted">{{ t(key) }}</span
          ><code class="runtime-grow">{{ command }}</code>
          <button
            class="icon-button"
            type="button"
            :aria-label="t('copy') + ' ' + command"
            :title="t('copy')"
            @click="command && copy(command)"
          >
            <Copy :size="14" />
          </button>
        </div>
      </div>
      <div v-else class="runtime-engine-detail">
        <div class="runtime-title">
          <span v-for="feature in item.features" :key="feature" class="protocol-badge">{{
            feature
          }}</span>
        </div>
        <code v-if="item.live?.executablePath || item.setting?.executablePath" class="muted">{{
          item.live?.executablePath || item.setting?.executablePath
        }}</code>
      </div>
    </article>
  </section>
  <section v-if="auth && oauth.length" class="runtime-group">
    <h3>{{ t("oauth") }}</h3>
    <p class="muted">{{ t("oauthHint") }}</p>
    <div class="runtime-card">
      <div v-for="server in oauth" :key="server.name" class="runtime-line">
        <code class="runtime-grow">{{ "codex mcp login " + server.name }}</code>
        <button class="button" type="button" @click="copy('codex mcp login ' + server.name)">
          <Copy :size="14" />{{ t("copy") }}
        </button>
      </div>
    </div>
  </section>
  <section v-if="manager.readable('providers')" class="runtime-group">
    <div class="runtime-line">
      <h3>{{ t("api") }}</h3>
      <button v-if="auth" type="button" class="button" @click="open('secret-management')">
        <KeyRound :size="14" />{{ t("vault") }}
      </button>
    </div>
    <div v-if="!auth" class="runtime-card runtime-line">
      <span class="runtime-symbol"><Server :size="19" /></span>
      <div class="runtime-grow">
        <strong>{{ t("apiCounts", { count: providers.length }) }}</strong>
        <p class="muted">{{ t("apiNote") }}</p>
      </div>
      <button type="button" class="button" @click="emit('providers')">
        {{ t("provider") }}<ChevronRight :size="14" />
      </button>
    </div>
    <template v-else>
      <div v-for="provider in providers" :key="provider.code" class="runtime-card runtime-line">
        <span class="runtime-symbol"><KeyRound :size="16" /></span>
        <div class="runtime-grow">
          <strong>{{ provider.displayName || provider.code }}</strong>
          <p class="muted">
            {{ t(provider.secretReference ? "secretSet" : "secretUnset") }}
            <code>{{ provider.secretReference }}</code>
          </p>
        </div>
        <button
          v-if="manager.editable('providers')"
          type="button"
          class="button"
          @click="emit('provider', provider)"
        >
          {{ t("edit") }}
        </button>
      </div>
      <p v-if="!providers.length" class="muted">{{ t("noProviders") }}</p>
    </template>
  </section>
</template>
