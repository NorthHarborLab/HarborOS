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
  type Mode = "create" | "edit" | "reset" | "toggle" | "grants";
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

  let search = $state("");
  let role = $state("");
  let statusFilter = $state("");
  let selected = $state("");
  const rows = $derived(users.filter(user =>
    (!role || user.isAdmin === (role === "admin")) &&
    (!statusFilter || user.status === statusFilter) &&
    [user.username, user.displayName].some(v => v.toLowerCase().includes(search.trim().toLowerCase()))));
  const detail = $derived(rows.find(row => row.id === selected));
  let menu: HTMLDivElement;
  let menuRow = $state<Row>();
  function more(button: HTMLButtonElement, row: Row) {
    menuRow = row;
    menu.showPopover();
    const rect = button.getBoundingClientRect();
    const height = menu.offsetHeight;
    menu.style.left = Math.max(4, Math.min(innerWidth - menu.offsetWidth - 4, rect.right - menu.offsetWidth)) + "px";
    menu.style.top = Math.max(4, rect.bottom + height + 6 > innerHeight ? rect.top - height - 4 : rect.bottom + 4) + "px";
    menu.querySelector("button")?.focus();
  }

  function selectRow(node: HTMLElement) {
    function click(event: MouseEvent) {
      if (!(event.target instanceof Element) || event.target.closest("button,input,label") || window.getSelection()?.toString()) return;
      event.target.closest("tbody tr")?.querySelector<HTMLButtonElement>("[data-detail]")?.click();
    }
    function dismiss() {
      if (menu?.matches(":popover-open")) menu.hidePopover();
    }
    node.addEventListener("scroll", dismiss, true);
    window.addEventListener("resize", dismiss);
    node.addEventListener("click", click);
    return () => {
      node.removeEventListener("click", click);
      node.removeEventListener("scroll", dismiss, true);
      window.removeEventListener("resize", dismiss);
    };
  }

  const columns = $derived([
    { key: "username", title: t("users.col.username") },
    { key: "displayName", title: t("users.col.displayName") },
    { key: "isAdmin", title: t("users.col.role"), width: "124px",
      render: (row: Row) => t(row.isAdmin ? "users.role.admin" : "users.role.user") },
    { key: "grantedAppIds", title: t("users.col.apps"), width: "164px",
      render: (row: Row) => row.isAdmin ? t("users.allApps") :
        t("users.appCount", { count: row.grantedAppIds.length }) },
    { key: "status", title: t("users.col.status"), width: "90px",
      render: (row: Row) => t(row.status === "active" ? "common.enabled" : "common.disabled") },
  ]);
  const title = $derived(mode === "create" ? t("users.create") :
    mode === "grants" ? (en ? "App access" : "软件授权") :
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
    if (menu.matches(":popover-open")) menu.hidePopover();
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
  <div class="directory" {@attach selectRow}>
  <DataGrid {rows} {columns} rowKey={row => row.id} {loading}
    emptyText={en ? "No users" : "暂无用户"} actionsTitle={t("common.actions")} actionsWidth={en ? "228px" : "202px"}>
    {#snippet toolbar()}
      <input type="search" bind:value={search} placeholder={en ? "Search users" : "搜索用户名或显示名称"} />
      <select aria-label={t("users.col.role")} bind:value={role}>
        <option value="">{en ? "All roles" : "全部角色"}</option>
        <option value="admin">{t("users.role.admin")}</option><option value="user">{t("users.role.user")}</option>
      </select>
      <select aria-label={t("users.col.status")} bind:value={statusFilter}>
        <option value="">{en ? "All statuses" : "全部状态"}</option>
        <option value="active">{t("common.enabled")}</option><option value="disabled">{t("common.disabled")}</option>
      </select>
      <small>{rows.length} / {users.length}</small>
      <button class="button primary" disabled={loading || saving || !!loadError} onclick={() => open("create")}>
        <Plus size={15} />{t("users.create")}
      </button>
      {#if loadError}<span role="alert">{loadError}</span>{/if}
      <button class="button" disabled={loading || saving} onclick={refresh}><RefreshCw size={14} />{t("common.refresh")}</button>
    {/snippet}
    {#snippet actions(row)}
      <button class="table-row-action" disabled={loading || saving || !!loadError} onclick={() => open("edit", row)}>{t("common.edit")}</button>
      <button class={["table-row-action", { danger: row.status === "active" }]}
        disabled={loading || saving || !!loadError} onclick={() => open("toggle", row)}>
        {t(row.status === "active" ? "users.toggleDisable" : "users.toggleEnable")}
      </button>
      <button class="table-row-action" disabled={loading || saving || !!loadError} aria-haspopup="true"
        onclick={event => more(event.currentTarget, row)}>{en ? "More" : "更多"} ▾</button>
      <button class="inspect" data-detail onclick={() => selected = row.id}>{en ? "Details" : "详情"}</button>
    {/snippet}
  </DataGrid>
  </div>
  <div class="menu" popover="auto" bind:this={menu}>
    <button onclick={() => open("reset", menuRow)}>{t("users.resetPwd")}</button>
    <button onclick={() => open("grants", menuRow)}>{en ? "App access" : "软件授权"}</button>
  </div>
  {#if detail}
    <aside>
      <button class="button" style="float:right" aria-label={en ? "Close" : "关闭"} onclick={() => selected = ""}>×</button>
      <strong>{detail.displayName}</strong>
      <p>@{detail.username}</p>
      <p>{t(detail.isAdmin ? "users.role.admin" : "users.role.user")} · {t(detail.status === "active" ? "common.enabled" : "common.disabled")}</p>
      <p>UID {detail.linuxUid ?? "—"} · Sudo {t(detail.allowSudo ? "common.yes" : "common.no")}</p>
      <p>{en ? "Active sessions" : "活跃会话"} · {detail.activeSessions}</p>
      <p>TOTP · {t(detail.totpEnabled ? "common.enabled" : "common.disabled")}</p>
      <p>{en ? "Language" : "语言"} · {detail.preferredLocale}</p>
      <h2>{t("users.appGrantsTitle")}</h2>
      {#if detail.isAdmin}<p>{t("users.allApps")}</p>
      {:else}{#each detail.grantedAppIds as appId}<p>{assignableApps.find(app => app.id === appId)?.name ?? appId}</p>{:else}—{/each}{/if}
    </aside>
  {/if}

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
        {#if mode === "grants"}
          <strong>{displayName} · @{username}</strong>
          {#if isAdmin}{t("users.allApps")}{/if}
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
        {/if}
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
  .directory { min-width:0; flex:1; }
  .directory :global(.grid-toolbar) { flex-wrap:wrap; }
  .directory :global(tbody tr) { cursor:pointer; }
  .directory :global(td:last-child:not(:first-child)), .directory :global(th:last-child) { position:sticky; right:0; background:var(--surface); }
  .directory :global(th:last-child) { z-index:3; background:var(--surface-muted); }
  .directory input { flex:1; min-width:120px; }
  select { width:auto; }
  aside { width:230px; background:var(--surface); border:1px solid var(--border); border-radius:8px; padding:16px; overflow:auto; overflow-wrap:anywhere; }
  @container (max-width:680px) { aside { position:absolute; inset:0 0 0 auto; z-index:3; box-shadow:0 6px 24px #0002; } }
  .menu { position:fixed; inset:auto; margin:0; width:170px; padding:5px; background:var(--surface); border:1px solid var(--border); border-radius:8px; box-shadow:0 6px 24px #0003; }
  .menu button { width:100%; padding:9px; text-align:left; border:0; border-radius:5px; color:var(--text); background:transparent; cursor:pointer; }
  .menu button:hover { background:var(--accent-subtle); }
  .inspect:not(:focus) { position:absolute; clip-path:inset(100%); width:1px; }
  .admin { display:flex; gap:10px; container-type:inline-size; height: 100%; min-height: 0; position: relative; }
  .admin :global(.harbor-grid) { min-width: 800px; }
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
