<script lang="ts">
  import { untrack } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { hostApi, type HostMountUsageDto } from "../../hostApi";
  import { ExternalLink } from "@lucide/svelte";

  interface Props {
    onopenapp: (appId: string) => void;
  }

  let { onopenapp }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let mounts = $state.raw<HostMountUsageDto[]>([]);
  const mountItems = $derived(
    mounts.map((m) => ({
      ...m,
      pct: m.totalBytes > 0 ? Math.min(100, (m.usedBytes / m.totalBytes) * 100) : 0,
    })),
  );

  async function refresh() {
    try {
      const snap = await hostApi.getResources();
      mounts = snap.mounts.slice(0, 3);
    } catch {
      // Non-fatal
    }
  }

  $effect(() => {
    untrack(() => void refresh());
    const timer = setInterval(() => void refresh(), 15000);
    return () => clearInterval(timer);
  });

  function fmtGiB(bytes: number): string {
    return `${(bytes / 1024 ** 3).toFixed(0)}G`;
  }
</script>

<div class="w-storage tabular-nums">
  <div class="mounts">
    {#each mountItems as m (m.mountPoint)}
      <div class="m-row">
        <div class="m-head">
          <span class="mp">{m.mountPoint}</span>
          <span class="ratio">{fmtGiB(m.usedBytes)} / {fmtGiB(m.totalBytes)}</span>
        </div>
        <div class="bar"><div class={["fill", { warn: m.pct > 85 }]} style={`width: ${m.pct}%;`}></div></div>
      </div>
    {:else}
      <span class="empty">{en ? "No mounts reported" : "暂无挂载信息"}</span>
    {/each}
  </div>
  <button type="button" class="open-btn" onclick={() => onopenapp("harbor-disks")}>
    <ExternalLink size={11} />
    {en ? "Disks" : "磁盘管理"}
  </button>
</div>

<style>
  .w-storage {
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    height: 100%;
    padding: 8px 12px;
    gap: 6px;
    font-size: 12px;
  }

  .mounts {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .m-row {
    display: grid;
    gap: 3px;
  }

  .m-head {
    display: flex;
    justify-content: space-between;
    gap: 6px;
  }

  .mp {
    font-family: var(--font-mono);
    font-size: 11px;
    color: var(--text-strong);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .ratio {
    font-size: 10px;
    color: var(--text-subtle);
    white-space: nowrap;
  }

  .bar {
    height: 4px;
    border-radius: 3px;
    background: var(--surface-subtle);
    overflow: hidden;
  }

  .fill {
    height: 100%;
    background: var(--accent);
  }

  .fill.warn {
    background: var(--warning);
  }

  .empty {
    color: var(--text-subtle);
    margin: auto;
  }

  .open-btn {
    display: inline-flex;
    align-items: center;
    gap: 3px;
    align-self: flex-end;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--accent);
    font-size: 11px;
    cursor: pointer;
  }
</style>
