<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon } from "@harbor/ui";
  import type { AuthMeDto, DesktopConfigDto } from "../core/api";
  import { t } from "../i18n/messages";

  interface Props {
    config: DesktopConfigDto;
    me: AuthMeDto;
  }

  let { config, me }: Props = $props();
  const secure = $derived(config.isHttps || (typeof window !== "undefined" && window.isSecureContext));
  const details = $derived([
    [t("info.architecture"), t("info.archValue")],
    [t("users.col.username"), `${me.displayName} (@${me.username})`],
    [t("users.col.role"), t(me.isAdmin ? "users.role.admin" : "users.role.user")],
    [t("info.shellOrigin"), config.shellOrigin],
    [t("info.packageOrigin"), config.packageOrigin],
    [t("info.previewOrigin"), config.devPreviewOrigin],
    [t("info.transport"), t(secure ? "info.transportHttps" : "info.transportHttpIp")],
  ]);
</script>

<section class="tabular-nums">
  <header>
    <AppIcon icon="info" color="var(--accent)" />
    <strong>{config.osName || t("os.title")}</strong>
    <span>{harborEnv.locale === "en-US" ? "Version" : "版本"} {config.version}</span>
  </header>
  <dl>
    {#each details as [label, value]}
      <div><dt>{label}</dt><dd>{value}</dd></div>
    {/each}
  </dl>
</section>

<style>
  section { height: 100%; overflow: auto; background: var(--canvas); }
  header { display: flex; align-items: center; gap: 10px; height: 44px; padding: 0 16px; background: var(--surface-muted); }
  strong { font-size: 16px; color: var(--text-strong); }
  span, dt { color: var(--text-muted); }
  dl { margin: 12px; background: var(--surface); border: 1px solid var(--border); border-radius: 6px; }
  div { display: grid; grid-template-columns: 34% 1fr; gap: 12px; padding: 12px 14px; overflow-wrap: anywhere; }
  div + div { border-top: 1px solid var(--border); }
  dd { margin: 0; color: var(--text); user-select: text; }
</style>
