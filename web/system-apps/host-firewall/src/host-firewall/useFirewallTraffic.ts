import type { DesktopHostFirewallState } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, ref, shallowRef, watch, type Ref } from "vue";
import {
  measureChain,
  sameConfiguration,
  sampleInterval,
  windowMs,
  type TrafficSample,
} from "./definitions/traffic";

export function useFirewallTraffic(
  read: () => Promise<DesktopHostFirewallState>,
  state: Ref<DesktopHostFirewallState | undefined>,
  chainName: Ref<string>,
  enabled: Ref<boolean>,
) {
  const paused = ref(false);
  const visible = ref(!document.hidden);
  const history = shallowRef<TrafficSample[]>([]);

  const failed = ref(false);
  const changed = ref(false);
  const current = shallowRef<DesktopHostFirewallState>();
  const counters = computed(
    () =>
      new Map(
        current.value?.chains
          .find((c) => c.name === chainName.value)
          ?.rules.map((rule) => [rule.id, rule]),
      ),
  );
  function visibility() {
    visible.value = !document.hidden;
  }
  document.addEventListener("visibilitychange", visibility);
  onBeforeUnmount(() => document.removeEventListener("visibilitychange", visibility));
  watch(
    state,
    () => {
      changed.value = false;
      failed.value = false;
      paused.value = false;
    },
    { flush: "sync" },
  );
  watch(
    chainName,
    () => {
      paused.value = false;
    },
    { flush: "sync" },
  );
  watch(
    [state, chainName, enabled, visible, paused],
    ([base, name, active, shown, stopped], previousValues, cleanup) => {
      let cancelled = false;
      let timer: number;
      cleanup(() => {
        cancelled = true;
        window.clearTimeout(timer);
      });
      if (stopped && active && shown && base) return;
      history.value = [];
      current.value = changed.value ? undefined : base;
      if (!base || !active || !shown || changed.value || !base.available) return;
      let previous = previousValues[0] !== base ? base : undefined;
      let lastTime = Date.now();
      async function sample() {
        if (!base || cancelled) return;
        try {
          const next = await read();
          if (cancelled) return;
          if (!next.available) throw new Error("iptables 未就绪");
          failed.value = false;
          if (
            !sameConfiguration(base.chains, next.chains) ||
            next.canManage !== base.canManage ||
            next.hostAgentConnected !== base.hostAgentConnected ||
            next.pendingRollback.active !== base.pendingRollback.active
          ) {
            changed.value = true;
            history.value = [];
            current.value = undefined;
            return;
          }
          const now = Date.now();
          const before = previous?.chains.find((chain) => chain.name === name);
          const after = next.chains.find((chain) => chain.name === name);
          const point = before && after && measureChain(before, after, now - lastTime, now);
          history.value = point
            ? [...history.value.filter((p) => p.time > now - windowMs), point]
            : [];
          previous = next;
          current.value = next;
          lastTime = now;
        } catch {
          if (cancelled) return;
          failed.value = true;
          previous = undefined;
          current.value = undefined;
          history.value = [];
        }
        timer = window.setTimeout(sample, sampleInterval);
      }
      if (previous) timer = window.setTimeout(sample, sampleInterval);
      else void sample();
    },
    { immediate: true },
  );
  return { history, counters, paused, failed, changed };
}
