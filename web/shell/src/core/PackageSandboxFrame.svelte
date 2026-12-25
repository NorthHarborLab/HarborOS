<script lang="ts">
  import type {
    HarborAppContext,
    HarborAppRequestInput,
    HarborBridgeEnvelope,
    HarborLaunchIntent,
    HarborWidgetContext,
  } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import type { DesktopConfigDto } from "./api";

  interface Props {
    appId: string;
    instanceId: string;
    entryUrl: string;
    config: DesktopConfigDto;
    widgetContext?: HarborWidgetContext;
    initialIntent?: HarborLaunchIntent;
    intentSequence?: number;
  }

  let {
    appId,
    instanceId,
    entryUrl,
    config,
    widgetContext,
    initialIntent,
    intentSequence = 0,
  }: Props = $props();

  let iframeEl = $state<HTMLIFrameElement | null>(null);
  let readyCompleted = $state(false);
  let lastDispatchedSeq = 0;

  const safeOrigin = $derived.by(() => {
    try {
      const parsed = new URL(entryUrl);
      if (parsed.origin === config.packageOrigin && parsed.origin !== window.location.origin) {
        return parsed.origin;
      }
      return null;
    } catch {
      return null;
    }
  });

  function buildContextSnapshot(): HarborAppContext {
    return {
      appId,
      instanceId,
      locale: harborEnv.locale,
      theme: harborEnv.theme,
      accentColor: harborEnv.accentColor,
      timeZoneId: harborEnv.timeZoneId,
      gpuProfile: harborEnv.gpuProfile,
      motionLevel: harborEnv.effectiveMotion,
      ...(widgetContext ? { widget: widgetContext } : {}),
      ...(initialIntent ? { intent: initialIntent } : {}),
    };
  }

  // Broadcast live language, theme, accent, motionLevel, and GPU profile changes to running .hpkg iframe
  $effect(() => {
    const snapshot = buildContextSnapshot();
    if (!readyCompleted || !iframeEl?.contentWindow || !safeOrigin) {
      return;
    }
    const eventFrame: HarborBridgeEnvelope = {
      channel: "harbor-os:v1",
      kind: "event",
      method: "context-changed",
      payload: snapshot,
    };
    iframeEl.contentWindow.postMessage(eventFrame, safeOrigin);
  });

  // Deliver live launch intents to already-running .hpkg windows
  $effect(() => {
    const seq = intentSequence;
    const intent = initialIntent;
    if (!readyCompleted || !intent || seq === lastDispatchedSeq || !iframeEl?.contentWindow || !safeOrigin) {
      return;
    }
    lastDispatchedSeq = seq;
    const frame: HarborBridgeEnvelope = {
      channel: "harbor-os:v1",
      kind: "event",
      method: "launch-intent",
      payload: intent,
    };
    iframeEl.contentWindow.postMessage(frame, safeOrigin);
  });

  $effect(() => {
    if (typeof window === "undefined" || !safeOrigin) {
      return;
    }

    const handleMessage = async (event: MessageEvent<HarborBridgeEnvelope>) => {
      if (
        !iframeEl ||
        event.source !== iframeEl.contentWindow ||
        event.origin !== safeOrigin ||
        event.data?.channel !== "harbor-os:v1" ||
        event.data.kind !== "request" ||
        !event.data.id
      ) {
        return;
      }

      const reqId = event.data.id;
      const reply = (ok: boolean, payload?: unknown, error?: { code: string; message: string }) => {
        iframeEl?.contentWindow?.postMessage(
          {
            channel: "harbor-os:v1",
            kind: "response",
            id: reqId,
            ok,
            payload,
            error,
          } satisfies HarborBridgeEnvelope,
          safeOrigin,
        );
      };

      if (event.data.method === "app.handshake") {
        readyCompleted = true;
        lastDispatchedSeq = intentSequence;
        reply(true, buildContextSnapshot());
        return;
      }

      if (event.data.method === "widget.popover") {
        reply(true, { ok: true });
        return;
      }

      if (event.data.method === "app.backend.request") {
        const input = event.data.payload as HarborAppRequestInput | undefined;
        const cleanPath = (input?.path ?? "").replace(/^\/+/, "");
        if (!input || cleanPath.includes("..")) {
          reply(false, undefined, { code: "invalid_app_path", message: "Invalid app backend path" });
          return;
        }

        try {
          const resp = await fetch(`/api/apps/${encodeURIComponent(appId)}/${cleanPath}`, {
            method: input.method,
            headers: {
              "Accept-Language": harborEnv.locale,
              ...(input.body !== undefined ? { "Content-Type": "application/json" } : {}),
            },
            credentials: "same-origin",
            body: input.body !== undefined ? JSON.stringify(input.body) : undefined,
          });
          const text = await resp.text();
          const parsed = text ? JSON.parse(text) : null;
          if (!resp.ok) {
            reply(false, undefined, {
              code: parsed?.code ?? `http_${resp.status}`,
              message: parsed?.message ?? `HTTP ${resp.status}`,
            });
          } else {
            reply(true, parsed);
          }
        } catch (err) {
          reply(false, undefined, {
            code: "app_gateway_error",
            message: err instanceof Error ? err.message : "Gateway request failed",
          });
        }
        return;
      }

      reply(false, undefined, { code: "unknown_method", message: "Unsupported bridge method" });
    };

    window.addEventListener("message", handleMessage);
    return () => {
      window.removeEventListener("message", handleMessage);
    };
  });
</script>

{#if safeOrigin}
  <iframe
    bind:this={iframeEl}
    class="sandbox-frame"
    src={entryUrl}
    title={appId}
    sandbox="allow-scripts allow-same-origin allow-forms allow-downloads"
  ></iframe>
{:else}
  <div class="sandbox-blocked">Blocked untrusted package origin: {entryUrl}</div>
{/if}

<style>
  .sandbox-frame {
    width: 100%;
    height: 100%;
    border: none;
    background: var(--surface);
  }

  .sandbox-blocked {
    display: flex;
    align-items: center;
    justify-content: center;
    height: 100%;
    padding: 16px;
    color: var(--danger);
    font-size: 13px;
  }
</style>
