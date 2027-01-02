import {
  useAppFeedback,
  useAppLoading,
  type DesktopModulePermissionSnapshot,
  type DesktopResourceQuerySchema,
  type DesktopResourceSort,
} from "@mistyberry/desktop-sdk";
import {
  normalizeRemoteSort,
  remoteSortConfig,
  resourceQuery,
  type ResourceFilterDraft,
} from "@mistyberry/desktop-sdk/ui/query/resourceQuery";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { connectUserManagement, errorMessage, errorStatus } from "./api";
import { DEFAULT_LOGIN_SHELL, LOOKUP_PAGE_SIZE, PAGE_SIZE } from "./definitions/constants";
import { selectedUserId } from "./definitions/directory";
import { accessFor, type GovernanceKind } from "./definitions/governance";
import type { PersonAction } from "./definitions/permissions";
import type {
  CreatePersonInput,
  LookupItem,
  PersonDraft,
  PersonRow,
  SensitivePersonAction,
  SensitivePersonInput,
  UpdatePersonInput,
} from "./definitions/types";
import { t } from "./i18n";

const emptyDraft = (): PersonDraft => ({
  username: "",
  displayName: "",
  email: "",
  phoneNumber: "",
  birthday: "",
  roleIds: [],
  isActive: true,
  allowMultipleSessions: false,
  maxSessions: 5,
  loginShell: DEFAULT_LOGIN_SHELL,
  homeDirectory: "",
  isSuperAdmin: false,
  allowSudo: false,
});

export function useUserManagement() {
  const editingUser = ref<PersonRow>();
  const client = connectUserManagement();
  const theme = bindModuleTheme(client);
  const feedback = useAppFeedback(client);
  const appLoading = useAppLoading({ delayMs: 100, initialLoading: true });
  const ready = ref(false);
  const search = ref("");
  const archived = ref(false);
  const currentUser = ref<{ isSuperAdmin: boolean }>({ isSuperAdmin: false });
  const syncingLinux = ref(false);
  const querySchema = ref<DesktopResourceQuerySchema | null>(null);
  const access = reactive({
    sessions: accessFor(undefined, "sessions"),
    devices: accessFor(undefined, "devices"),
  });

  function denyGovernance(kind: GovernanceKind, action: "read" | "revoke", message: string) {
    if (action === "read") {
      access[kind] = accessFor(undefined, kind);
      void feedback.tip.error(message);
      governanceTarget.value = undefined;
    } else {
      access[kind].revoke = false;
      void feedback.tip.error(message);
    }
  }

  const rows = ref<PersonRow[]>([]);
  const total = ref(0);
  const page = ref(1);
  const loading = ref(false);
  const selectedId = ref<string>();
  const selected = computed(() => rows.value.find((row) => row.id === selectedId.value));
  const sort = ref<DesktopResourceSort[]>([]);
  const queryOpen = ref(false);
  const governanceTarget = ref<{ kind: GovernanceKind; row: PersonRow }>();
  let request = 0;
  let rolesLoaded = false;
  let previousPermissions = "";

  function personPermissions(snapshot?: DesktopModulePermissionSnapshot) {
    return JSON.stringify(
      snapshot?.entries.filter(
        (entry) => entry.resource === "identity.person" || entry.resource === "identity.role",
      ),
    );
  }

  const stopPermissions = client.permissions.subscribe((snapshot) => {
    access.sessions = accessFor(snapshot, "sessions");
    access.devices = accessFor(snapshot, "devices");
    if (governanceTarget.value && !access[governanceTarget.value.kind].read) {
      governanceTarget.value = undefined;
    }
    const next = personPermissions(snapshot);
    if (!ready.value || previousPermissions === next) return;
    previousPermissions = next;
    clearProtectedState(false);
    for (const action of Object.keys(actions) as PersonAction[]) {
      actions[action] = snapshot.entries.some(
        (entry) => entry.resource === "identity.person" && entry.action === action,
      );
    }
    canReadRoles.value = snapshot.entries.some(
      (entry) => entry.resource === "identity.role" && entry.action === "read",
    );
    querySchema.value =
      snapshot.entries.find(
        (entry) => entry.resource === "identity.person" && entry.action === "read",
      )?.querySchema ?? null;
    queryDraft.value = {};
    sort.value = querySchema.value ? normalizeRemoteSort({}, querySchema.value) : [];
    if (actions.read) {
      void feedback.tip.warning(t("permissionsChangedRefresh"));
    } else {
      void feedback.tip.error(t("readPermissionRevoked"));
    }
  });
  onBeforeUnmount(stopPermissions);

  const queryDraft = ref<ResourceFilterDraft>({});
  const actions = reactive<Record<PersonAction, boolean>>({
    read: false,
    create: false,
    edit: false,
    archive: false,
    "reset-password": false,
    "reset-mfa": false,
    unlock: false,
    "create-highest": false,
  });
  const editorOpen = ref(false);
  const creating = ref(false);
  const editingId = ref("");
  const editableFields = ref<string[]>([]);
  const readableFields = ref<string[]>([]);
  const draft = ref<PersonDraft>(emptyDraft());
  const initialDraft = ref<PersonDraft>(emptyDraft());
  const roles = ref<LookupItem[]>([]);
  const saving = ref(false);
  const sensitiveOpen = ref(false);
  const sensitiveAction = ref<SensitivePersonAction>("unlock");
  const sensitiveTarget = ref<PersonRow>();
  const temporaryPassword = ref("");
  const passwordOpen = ref(false);
  const canReadRoles = ref(false);
  let disposed = false;
  let generation = 0;

  const dirty = computed(
    () =>
      passwordOpen.value ||
      sensitiveOpen.value ||
      (editorOpen.value &&
        (saving.value || JSON.stringify(draft.value) !== JSON.stringify(initialDraft.value))),
  );
  watch(dirty, (value) => void client.window.setDirty(value).catch(() => undefined), {
    immediate: true,
  });

  onMounted(() => void initialize());
  onBeforeUnmount(() => {
    disposed = true;
    generation += 1;
    temporaryPassword.value = "";
    appLoading.reset();
    theme.stop();
    void client.window.setDirty(false).catch(() => undefined);
    client.destroy();
  });

  async function initialize(): Promise<void> {
    const current = ++generation;
    try {
      const context = await client.ready();
      theme.initialize(context);
      previousPermissions = personPermissions(context.permissionSnapshot);
      access.sessions = accessFor(context.permissionSnapshot, "sessions");
      access.devices = accessFor(context.permissionSnapshot, "devices");
      const [checks, roleRead, schema, sudoStatus] = await Promise.all([
        Promise.all(
          (Object.keys(actions) as PersonAction[]).map(
            async (action) =>
              [action, await client.permissions.can("identity.person", action)] as const,
          ),
        ),
        client.permissions.can("identity.role", "read"),
        client.resourceQueries.schema("identity.person", "read"),
        client.sudo.status().catch(() => null),
      ]);
      if (!isCurrent(current)) return;
      for (const [action, allowed] of checks) actions[action] = allowed;
      canReadRoles.value = roleRead;
      querySchema.value = schema;
      currentUser.value = { isSuperAdmin: Boolean(sudoStatus?.isSuperAdmin) };
      sort.value = schema ? normalizeRemoteSort({}, schema) : [];
      ready.value = true;
      if (actions.read) {
        await queryUsers(1);
      }
    } catch (caught) {
      if (isCurrent(current)) {
        ready.value = true;
        void feedback.tip.error(errorMessage(caught));
      }
    } finally {
      appLoading.reset();
    }
  }

  async function queryUsers(targetPage = page.value): Promise<void> {
    if (!actions.read) {
      void feedback.tip.error(t("noReadPermission"));
      return;
    }
    const current = ++request;
    loading.value = true;
    const releaseOverlay = appLoading.start(t("loadingDirectory"));
    try {
      const [result] = await Promise.all([
        client.users.list({
          page: targetPage,
          pageSize: PAGE_SIZE,
          search: search.value.trim() || undefined,
          archived: archived.value,
          ...(querySchema.value
            ? {
                resourceQuery: resourceQuery(querySchema.value, queryDraft.value, {
                  code: "query",
                  sorts: remoteSortConfig(sort.value).defaultSort,
                }),
              }
            : {}),
        }),
        canReadRoles.value && !rolesLoaded ? loadLookups(generation) : undefined,
      ]);
      if (disposed || current !== request) return;
      const lastPage = Math.max(1, Math.ceil(result.total / PAGE_SIZE));
      if (targetPage > lastPage) return await queryUsers(lastPage);
      page.value = targetPage;
      total.value = result.total;
      rows.value = result.items;
      selectedId.value = selectedUserId(result.items, selectedId.value);
    } catch (caught) {
      if (disposed || current !== request) return;
      if (errorStatus(caught) === 403) {
        clearProtectedState(false);
        actions.read = false;
      } else {
        rows.value = [];
        selectedId.value = undefined;
        total.value = 0;
      }
      void feedback.tip.error(errorMessage(caught));
    } finally {
      releaseOverlay();
      if (current === request) loading.value = false;
    }
  }

  async function beginCreate(): Promise<void> {
    if (!actions.create || saving.value) return;
    const current = ++generation;
    const releaseOverlay = appLoading.start();
    try {
      const [createAcc] = await Promise.all([client.users.createAccess(), loadLookups(current)]);
      if (!isCurrent(current)) return;
      creating.value = true;
      editingId.value = "";
      draft.value = emptyDraft();
      editingUser.value = undefined;
      editableFields.value = createAcc.editableFields;
      readableFields.value = [...new Set(["username", ...createAcc.editableFields])];
      initialDraft.value = cloneDraft(draft.value);
      editorOpen.value = true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
    } finally {
      releaseOverlay();
    }
  }

  async function beginEdit(row: PersonRow): Promise<void> {
    if (!actions.edit || saving.value) return;
    const current = ++generation;
    const releaseOverlay = appLoading.start();
    try {
      const [detail, editAcc] = await Promise.all([
        client.users.get(row.id),
        client.users.editAccess(row.id),
        loadLookups(current),
      ]);
      if (!isCurrent(current)) return;
      creating.value = false;
      editingId.value = row.id;
      editableFields.value = editAcc.editableFields;
      readableFields.value = Object.keys(detail);
      editingUser.value = detail;
      draft.value = draftFrom({ ...detail });
      initialDraft.value = cloneDraft(draft.value);
      editorOpen.value = true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
    } finally {
      releaseOverlay();
    }
  }

  async function loadLookups(expected: number): Promise<void> {
    const roleItems = canReadRoles.value
      ? await loadAll((p) => client.users.roles({ page: p, pageSize: LOOKUP_PAGE_SIZE }))
      : [];
    if (!isCurrent(expected)) return;
    roles.value = roleItems;
    rolesLoaded = true;
  }

  async function save(): Promise<boolean> {
    if (saving.value || !editorOpen.value) return false;
    saving.value = true;
    const current = generation;
    try {
      if (creating.value) {
        const result = await client.users.create(
          buildCreateInput(draft.value, editableFields.value, currentUser.value.isSuperAdmin),
        );
        if (!isCurrent(current)) return false;
        temporaryPassword.value = result.temporaryPassword;
        passwordOpen.value = true;
      } else {
        const changes = buildChangedInput(
          draft.value,
          initialDraft.value,
          editableFields.value,
          currentUser.value.isSuperAdmin,
        );
        if (Object.keys(changes).length) await client.users.update(editingId.value, changes);
        if (!isCurrent(current)) return false;
      }
      editorOpen.value = false;
      void feedback.tip.success(creating.value ? t("userCreated") : t("userUpdated"));
      return true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
      return false;
    } finally {
      if (isCurrent(current)) saving.value = false;
    }
  }

  async function setActive(row: PersonRow, active: boolean): Promise<boolean> {
    if (!actions.edit || !row.editableFields.includes("isActive") || saving.value) return false;
    return mutate(
      async () => client.users.update(row.id, { isActive: active }),
      active ? t("userEnabled") : t("userDisabled"),
    );
  }

  function beginSensitive(action: SensitivePersonAction, row: PersonRow): void {
    if (!actions[action] || saving.value) return;
    sensitiveAction.value = action;
    sensitiveTarget.value = row;
    sensitiveOpen.value = true;
  }

  async function submitSensitive(input: SensitivePersonInput): Promise<boolean> {
    const target = sensitiveTarget.value;
    if (!target || saving.value) return false;
    saving.value = true;
    const current = generation;
    try {
      const result = await runSensitive(client.users, sensitiveAction.value, target.id, input);
      if (!isCurrent(current)) return false;
      if (sensitiveAction.value === "reset-password" && "temporaryPassword" in result) {
        temporaryPassword.value = result.temporaryPassword;
        passwordOpen.value = true;
      }
      sensitiveOpen.value = false;
      void feedback.tip.success(t("sensitiveCompleted"));
      return true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
      return false;
    } finally {
      if (isCurrent(current)) saving.value = false;
    }
  }

  async function syncLinuxUsers(): Promise<boolean> {
    if ((!actions.create && !actions.edit) || saving.value || syncingLinux.value) return false;
    syncingLinux.value = true;
    const current = generation;
    const releaseOverlay = appLoading.start(t("syncingLinux"));
    try {
      const result = await client.users.syncLinuxUsers();
      if (!isCurrent(current)) return false;
      const msg = t("linuxUsersSynced", {
        synced: result.syncedCount,
        created: result.createdCount,
        updated: result.updatedCount,
      });
      void feedback.tip.success(msg);
      return true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
      return false;
    } finally {
      releaseOverlay();
      if (isCurrent(current)) syncingLinux.value = false;
    }
  }

  async function mutate(operation: () => Promise<unknown>, message: string): Promise<boolean> {
    saving.value = true;
    const current = generation;
    try {
      await operation();
      if (!isCurrent(current)) return false;
      void feedback.tip.success(message);
      return true;
    } catch (caught) {
      if (isCurrent(current)) {
        if (errorStatus(caught) === 403) clearProtectedState(false);
        void feedback.tip.error(errorMessage(caught));
      }
      return false;
    } finally {
      if (isCurrent(current)) saving.value = false;
    }
  }

  function closeEditor(): void {
    if (!saving.value) editorOpen.value = false;
  }
  function resetEditor(): void {
    if (!saving.value) draft.value = cloneDraft(initialDraft.value);
  }
  function closeSensitive(): void {
    if (!saving.value) sensitiveOpen.value = false;
  }
  function closePassword(): void {
    temporaryPassword.value = "";
    passwordOpen.value = false;
  }
  function isCurrent(expected: number): boolean {
    return !disposed && expected === generation;
  }

  function clearProtectedState(notifyTip = true): void {
    generation++;
    request++;
    loading.value = false;
    saving.value = false;
    syncingLinux.value = false;
    queryOpen.value = false;
    governanceTarget.value = undefined;
    rows.value = [];
    selectedId.value = undefined;
    total.value = 0;
    if (notifyTip) {
      void feedback.tip.warning(t("permissionsChangedRefresh"));
    }
    editableFields.value = [];
    readableFields.value = [];
    roles.value = [];
    rolesLoaded = false;
    draft.value = emptyDraft();
    initialDraft.value = emptyDraft();
    editingUser.value = undefined;
    editorOpen.value = false;
    sensitiveOpen.value = false;
    sensitiveTarget.value = undefined;
    temporaryPassword.value = "";
    passwordOpen.value = false;
  }

  return {
    client,
    feedback,
    appLoading,
    currentUser,
    syncingLinux,
    ready,
    search,
    archived,
    querySchema,
    queryDraft,
    actions,
    access,
    denyGovernance,
    editorOpen,
    creating,
    editableFields,
    readableFields,
    editingUser,
    draft,
    roles,
    canReadRoles,
    saving,
    sensitiveOpen,
    sensitiveAction,
    sensitiveTarget,
    temporaryPassword,
    passwordOpen,
    queryUsers,
    queryOpen,
    governanceTarget,
    selectedId,
    selected,
    rows,
    page,
    total,
    sort,
    loading,
    beginCreate,
    beginEdit,
    save,
    setActive,
    syncLinuxUsers,
    beginSensitive,
    submitSensitive,
    closeEditor,
    resetEditor,
    closeSensitive,
    closePassword,
  };
}

function runSensitive(
  users: ReturnType<typeof connectUserManagement>["users"],
  action: SensitivePersonAction,
  id: string,
  input: SensitivePersonInput,
) {
  if (action === "reset-password") return users.resetPassword(id, input);
  if (action === "reset-mfa") return users.resetMfa(id, input);
  if (action === "archive") return users.archive(id, input);
  return users.unlock(id, input);
}

async function loadAll(
  read: (page: number) => Promise<{ items: LookupItem[]; total: number }>,
): Promise<LookupItem[]> {
  const items: LookupItem[] = [];
  for (let page = 1; ; page += 1) {
    const result = await read(page);
    items.push(...result.items);
    if (items.length >= result.total) return items;
    if (result.items.length === 0) throw new Error(t("paginationEndedEarly"));
  }
}

function draftFrom(row: PersonRow): PersonDraft {
  return {
    username: row.username ?? "",
    displayName: row.displayName ?? "",
    email: row.email ?? "",
    phoneNumber: row.phoneNumber ?? "",
    birthday: row.birthday ?? "",
    roleIds: row.roleIds ?? [],
    isActive: row.isActive ?? false,
    allowMultipleSessions: row.allowMultipleSessions ?? false,
    maxSessions: row.maxSessions ?? 5,
    loginShell: row.loginShell || DEFAULT_LOGIN_SHELL,
    homeDirectory: row.homeDirectory ?? "",
    isSuperAdmin: row.isSuperAdmin ?? false,
    allowSudo: row.allowSudo ?? false,
  };
}

export function buildCreateInput(
  value: PersonDraft,
  editableFields: string[],
  actorIsSuperAdmin = true,
): CreatePersonInput {
  const result: CreatePersonInput = { username: value.username };
  const assign = <K extends Exclude<keyof CreatePersonInput, "username">>(
    key: K,
    next: CreatePersonInput[K],
  ) => {
    if (editableFields.includes(key)) result[key] = next;
  };
  if (value.displayName.trim()) assign("displayName", value.displayName.trim());
  if (value.email.trim()) assign("email", value.email.trim());
  if (value.phoneNumber.trim()) assign("phoneNumber", value.phoneNumber.trim());
  if (value.birthday) assign("birthday", value.birthday);
  if (value.roleIds.length) assign("roleIds", [...value.roleIds]);
  if (value.allowMultipleSessions) assign("allowMultipleSessions", true);
  if (value.maxSessions !== 5) assign("maxSessions", value.maxSessions);
  if (value.loginShell.trim()) assign("loginShell", value.loginShell.trim());
  if (value.homeDirectory.trim()) assign("homeDirectory", value.homeDirectory.trim());
  if (actorIsSuperAdmin && value.isSuperAdmin) assign("isSuperAdmin", true);
  if (actorIsSuperAdmin && value.allowSudo) assign("allowSudo", true);
  return result;
}

export function buildChangedInput(
  value: PersonDraft,
  initial: PersonDraft,
  editableFields: string[],
  actorIsSuperAdmin = true,
): UpdatePersonInput {
  const result: UpdatePersonInput = {};
  const assign = <K extends keyof UpdatePersonInput>(key: K, next: UpdatePersonInput[K]) => {
    if (editableFields.includes(key) && JSON.stringify(next) !== JSON.stringify(initial[key])) {
      result[key] = next;
    }
  };
  if (
    editableFields.includes("displayName") &&
    value.displayName.trim() !== initial.displayName.trim()
  ) {
    result.displayName = value.displayName.trim();
  }
  if (
    editableFields.includes("email") &&
    (value.email.trim() || null) !== (initial.email.trim() || null)
  ) {
    result.email = value.email.trim() || null;
  }
  for (const key of ["phoneNumber", "birthday"] as const) {
    const next = value[key].trim() || null;
    if (editableFields.includes(key) && next !== (initial[key].trim() || null)) result[key] = next;
  }
  assign("roleIds", [...value.roleIds]);
  assign("isActive", value.isActive);
  assign("allowMultipleSessions", value.allowMultipleSessions);
  assign("maxSessions", value.maxSessions);
  if (
    editableFields.includes("loginShell") &&
    value.loginShell.trim() &&
    value.loginShell.trim() !== initial.loginShell.trim()
  ) {
    result.loginShell = value.loginShell.trim();
  }
  if (
    editableFields.includes("homeDirectory") &&
    value.homeDirectory.trim() !== initial.homeDirectory.trim()
  ) {
    result.homeDirectory = value.homeDirectory.trim();
  }
  if (actorIsSuperAdmin) {
    assign("isSuperAdmin", value.isSuperAdmin);
    assign("allowSudo", value.allowSudo);
  }
  return result;
}

function cloneDraft(value: PersonDraft): PersonDraft {
  return {
    ...value,
    roleIds: [...value.roleIds],
  };
}
