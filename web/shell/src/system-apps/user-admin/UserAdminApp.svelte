<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { AppIcon, DataGrid, FormModal, Switch } from "@harbor/ui";
  import { Plus, RefreshCw } from "@lucide/svelte";
  import {
    HarborApiError, kernelApi, type AdminUserItemDto, type AssignableAppOptionDto, type AuthMeDto,
  } from "../../core/api";
  import { t } from "../../i18n/messages";

  interface Props { me: AuthMeDto }
  let { me }: Props = $props();

  type Row = { [K in keyof AdminUserItemDto]: AdminUserItemDto[K] };
  type Mode = "create" | "edit" | "reset" | "toggle";
  const en = $derived(harborEnv.locale === "en-US");
  let users = $state<Row[]>([]);
  let assignableApps = $state<AssignableAppOptionDto[]>([]);
  let loading = $state(false);
  let saving = $state(false);
  let loadError = $state("");
  let error = $state("");
  let mode = $state<Mode | null>(null);
  let target = $state<Row>();
  let username = $state("");
  let displayName = $state("");
  let password = $state("");
  let linuxUid = $state<number>();
  let isAdmin = $state(false);
  let allowSudo = $state(false);
  let grantedAppIds = $state<string[]>([]);
  let requestId = 0;

  const columns = $derived([
    { key: "username", title: t("users.col.username") },
    { key: "displayName", title: t("users.col.displayName") },
    { key: "isAdmin", title: t("users.col.role"), width: "124px",
      render: (row: Row) => t(row.isAdmin ? "users.role.admin" : "users.role.user") },
    { key: "allowSudo", title: t("users.col.sudo"), width: "92px",
      render: (row: Row) => t(row.allowSudo ? "common.yes" : "common.no") },
    { key: "grantedAppIds", title: t("users.col.apps"), width: "164px",
      render: (row: Row) => row.isAdmin ? t("users.allApps") :
        t("users.appCount", { count: row.grantedAppIds.length }) },
    { key: "status", title: t("users.col.status"), width: "90px",
      render: (row: Row) => t(row.status === "active" ? "common.enabled" : "common.disabled") },
  ]);
  const title = $derived(mode === "create" ? t("users.create") :
    mode === "reset" ? t("users.resetPwdPrompt", { username }) :
    mode === "toggle" ? t(target?.status === "active" ? "users.toggleDisable" : "users.toggleEnable") :
    t("users.edit"));

  function describe(cause: unknown) {
    return cause instanceof HarborApiError ? cause.message : (en ? "Request failed. Try again." : "请求失败，请重试。");
  }

  async function refresh() {
    const id = ++requestId;
    loading = true;
    loadError = "";
    try {
      const result = await kernelApi.listUsers();
      if (id !== requestId) return;
      users = result.users;
      assignableApps = result.assignableApps;
    } catch (cause) {
      if (id === requestId) loadError = describe(cause);
    } finally {
      if (id === requestId) loading = false;
    }
  }

  $effect(() => {
    void harborEnv.locale;
    void refresh();
  });

  function open(next: Mode, row?: Row) {
    target = row;
    username = row?.username ?? "";
    displayName = row?.displayName ?? "";
    password = error = "";
    linuxUid = row?.linuxUid ?? undefined;
    isAdmin = row?.isAdmin ?? false;
    allowSudo = row?.allowSudo ?? false;
    grantedAppIds = [...(row?.grantedAppIds ?? [])];
    mode = next;
  }

  function close() {
    mode = null;
    target = undefined;
    password = error = "";
  }

  async function confirm() {
    if (saving || !mode) return;
    saving = true;
    error = "";
    try {
      const fields = {
        displayName: displayName.trim(), linuxUid: linuxUid ?? null,
        isAdmin, allowSudo, grantedAppIds: [...grantedAppIds],
      };
      if (mode === "create") {
        await kernelApi.createUser({ ...fields, username: username.trim(), password });
      } else if (target) {
        if (mode === "reset") {
          await kernelApi.resetUserPassword(target.id, password);
        } else {
          const status = mode === "toggle" ?
            (target.status === "active" ? "disabled" : "active") : target.status;
          await kernelApi.updateUser(target.id, { ...fields, status });
        }
      }
      close();
      await refresh();
    } catch (cause) {
      error = describe(cause);
    } finally {
      saving = false;
    }
  }
</script>

<div class="admin tabular-nums">
  <DataGrid rows={users} {columns} rowKey={row => row.id} {loading}
    emptyText={en ? "No users" : "暂无用户"} actionsTitle={t("common.actions")} actionsWidth={en ? "254px" : "192px"}>
    {#snippet toolbar()}
      <button class="button primary" disabled={loading || saving || !!loadError} onclick={() => open("create")}>
        <Plus size={15} />{t("users.create")}
      </button>
      {#if loadError}<span role="alert">{loadError}</span>{/if}
      <button class="button" disabled={loading || saving} onclick={refresh}><RefreshCw size={14} />{t("common.refresh")}</button>
    {/snippet}
    {#snippet actions(row)}
      <button class="table-row-action" disabled={loading || saving || !!loadError} onclick={() => open("edit", row)}>{t("common.edit")}</button>
      <button class="table-row-action" disabled={loading || saving} onclick={() => open("reset", row)}>{t("users.resetPwd")}</button>
      <button class={["table-row-action", { danger: row.status === "active" }]}
        disabled={loading || saving || !!loadError} onclick={() => open("toggle", row)}>
        {t(row.status === "active" ? "users.toggleDisable" : "users.toggleEnable")}
      </button>
    {/snippet}
  </DataGrid>

  <FormModal open={mode !== null} {title} {saving} onclose={close} onconfirm={confirm}
    cancelLabel={t("common.cancel")} confirmLabel={t(mode === "toggle" ? "common.confirm" : "common.save")}>
    {#if error}<p role="alert">{error}</p>{/if}
    <fieldset disabled={saving}>
      {#if mode === "toggle"}
        <strong>{title} · {displayName} (@{username})</strong>
        {#if target?.id === me.id}
          <span>{en ? "This will sign you out." : "此操作将注销当前会话。"}</span>
        {/if}
      {:else if mode === "reset"}
        <label>{t("settings.newPwd")}<input type="password" autocomplete="new-password" required minlength="8" bind:value={password} /></label>
      {:else}
        <div class="fields">
          <label>{t("auth.username")}<input required readonly={mode === "edit"} autocomplete="off" bind:value={username} /></label>
          <label>{t("auth.displayName")}<input required bind:value={displayName} /></label>
          {#if mode === "create"}
            <label>{t("settings.newPwd")}<input required minlength="8" type="password" autocomplete="new-password" bind:value={password} /></label>
          {/if}
          <label>{t("users.linuxUid")}<input class="tabular-nums" type="number" min="0" step="1" bind:value={linuxUid} /></label>
        </div>
        <Switch bind:checked={isAdmin} label={t("users.isAdmin")} />
        <Switch bind:checked={allowSudo} label={t("users.allowSudo")} />
        {#if !isAdmin}
          <h2>{t("users.appGrantsTitle")}</h2>
          <div class="grants">
            {#each assignableApps as app (app.id)}
              <label>
                <input type="checkbox" value={app.id} bind:group={grantedAppIds} />
                <AppIcon icon={app.icon} color="var(--accent)" />
                {app.name}
              </label>
            {/each}
          </div>
        {/if}
      {/if}
    </fieldset>
  </FormModal>
</div>

<style>
  .admin { height: 100%; min-height: 0; position: relative; }
  .admin :global(.harbor-grid) { min-width: 1000px; }
  .admin :global(.modal-backdrop) { position: absolute; padding: 12px; }
  .admin :global(.modal-panel) { max-height: 100%; max-width: 100%; }
  .admin :global(.switch-label) { white-space: normal; }
  fieldset { display: grid; gap: 14px; border: none; min-width: 0; padding: 0; margin: 0; }
  .fields, .grants { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
  .fields label { display: grid; gap: 4px; align-content: end; }
  h2 { font-size: 14px; margin: 0; border-top: 1px solid var(--border); padding-top: 12px; color: var(--text-strong); }
  .grants { grid-template-columns: repeat(auto-fit, minmax(195px, 1fr)); gap: 6px; }
  .grants label { display: flex; gap: 8px; align-items: center; padding: 9px; background: var(--surface-muted); border-radius: 5px; border: 1px solid var(--border); cursor: pointer; overflow-wrap: anywhere; }
  .grants label:has(:checked) { background: var(--accent-subtle); border-color: var(--accent-border); }
  [role=alert] { color: var(--danger); overflow-wrap: anywhere; }
</style>
