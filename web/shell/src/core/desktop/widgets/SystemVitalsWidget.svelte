<script lang="ts">
  import { untrack } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { hostApi, type HostResourcesSnapshotDto } from "../../hostApi";
  import { ExternalLink } from "@lucide/svelte";

  interface Props {
    onopenapp: (appId: string) => void;
  }

  let { onopenapp }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let snapshot = $state.raw<HostResourcesSnapshotDto | null>(null);
  let error = $state("");

  async function refresh() {
    try {
      snapshot = await hostApi.getResources();
      error = "";
    } catch {
      error = en ? "Offline" : "离线";
    }
  }

  $effect(() => {
    untrack(() => void refresh());
    const timer = setInterval(() => void refresh(), 3000);
    return () => clearInterval(timer);
  });

  const memPct = $derived(
    snapshot && snapshot.memTotalBytes > 0
      ? (snapshot.memUsedBytes / snapshot.memTotalBytes) * 100
      : 0,
  );
  const swapPct = $derived(
    snapshot && snapshot.swapTotalBytes > 0
      ? (snapshot.swapUsedBytes / snapshot.swapTotalBytes) * 100
      : 0,
  );

  function fmtGiB(bytes: number): string {
    return (bytes / 1024 ** 3).toFixed(1);
  }
</script>

<div class="w-vitals tabular-nums">
  {#if snapshot}
    <div class="metric">
      <div class="row"><span>CPU</span><strong>{snapshot.cpuPercent.toFixed(1)}%</strong></div>
      <div class="bar"><div class="fill" style={`width: ${Math.min(100, snapshot.cpuPercent)}%;`}></div></div>
    </div>
    <div class="metric">
      <div class="row">
        <span>{en ? "Memory" : "内存"}</span>
        <strong>{memPct.toFixed(0)}%</strong>
      </div>
      <div class="bar"><div class="fill" style={`width: ${Math.min(100, memPct)}%;`}></div></div>
      <small>{fmtGiB(snapshot.memUsedBytes)} / {fmtGiB(snapshot.memTotalBytes)} GiB</small>
    </div>
    {#if snapshot.swapTotalBytes > 0}
      <div class="metric">
        <div class="row"><span>Swap</span><strong>{swapPct.toFixed(0)}%</strong></div>
        <div class="bar"><div class="fill warn" style={`width: ${Math.min(100, swapPct)}%;`}></div></div>
      </div>
    {/if}
    <div class="foot">
      <span>Load {snapshot.load1.toFixed(2)}</span>
      <button type="button" class="link-btn" onclick={() => onopenapp("harbor-resources")}>
        <ExternalLink size={11} />
        {en ? "Monitor" : "详情"}
      </button>
    </div>
  {:else}
    <div class="empty">{error || (en ? "Sampling…" : "采样中…")}</div>
  {/if}
</div>

<style>
  .w-vitals {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    height: 100%;
    padding: 10px 12px;
    gap: 8px;
    font-size: 12px;
  }

  .metric {
    display: grid;
    gap: 3px;
  }

  .row {
    display: flex;
    justify-content: space-between;
    color: var(--text-muted);
  }

  .row strong {
    color: var(--text-strong);
  }

  .bar {
    height: 5px;
    border-radius: 4px;
    background: var(--surface-subtle);
    overflow: hidden;
  }

  .fill {
    height: 100%;
    border-radius: 4px;
    background: var(--accent);
    transition: width 260ms ease;
  }

  .fill.warn {
    background: var(--warning);
  }

  small {
    font-size: 10px;
    color: var(--text-subtle);
  }

  .foot {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 11px;
    color: var(--text-subtle);
  }

  .link-btn {
    display: inline-flex;
    align-items: center;
    gap: 3px;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--accent);
    font-size: 11px;
    cursor: pointer;
  }

  .empty {
    margin: auto;
    color: var(--text-subtle);
  }
</style>
