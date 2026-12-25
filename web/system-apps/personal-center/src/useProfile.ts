import type { DesktopProfile } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { connectProfile, type ProfileClient } from "./api";
import { profileError, validateDisplayName } from "./definitions/profile";

export function useProfile() {
  const profile = ref<DesktopProfile | null>(null);
  const loading = ref(false),
    ready = ref(false),
    canEdit = ref(false),
    saving = ref(false);
  const editorOpen = ref(false),
    initialName = ref(""),
    displayName = ref("");
  const error = ref(""),
    editorError = ref(""),
    success = ref("");
  const dirty = computed(() => editorOpen.value && displayName.value !== initialName.value);
  let client: ProfileClient | undefined;
  let disposed = false,
    revision = 0;
  const stops: Array<() => void> = [];

  async function load() {
    if (!client || disposed || saving.value || editorOpen.value) return;
    const expected = ++revision;
    loading.value = true;
    error.value = "";
    success.value = "";
    try {
      const [result, allowed] = await Promise.all([client.profile.get(), client.profile.canEdit()]);
      if (disposed || expected !== revision) return;
      profile.value = result;
      canEdit.value = allowed;
    } catch (reason) {
      if (disposed || expected !== revision) return;
      profile.value = null;
      canEdit.value = false;
      error.value = profileError(reason);
    } finally {
      if (!disposed && expected === revision) loading.value = false;
    }
  }

  async function initialize() {
    if (disposed || loading.value) return;
    loading.value = true;
    error.value = "";
    try {
      stops.splice(0).forEach((stop) => stop());
      client?.destroy();
      client = connectProfile();
      const theme = bindModuleTheme(client);
      stops.push(theme.stop);
      stops.push(
        client.on("session-ended", () => {
          disposed = true;
          revision++;
          profile.value = null;
          displayName.value = "";
          initialName.value = "";
          canEdit.value = false;
          ready.value = false;
          editorOpen.value = false;
          saving.value = false;
          loading.value = false;
          success.value = "";
          editorError.value = "";
          error.value = "会话已结束，请重新打开个人中心";
          stops.splice(0).forEach((stop) => stop());
          client?.destroy();
        }),
      );
      const context = await client.ready();
      if (disposed) return;
      theme.initialize(context);
      ready.value = true;
      await load();
    } catch (reason) {
      if (!disposed) {
        profile.value = null;
        canEdit.value = false;
        error.value = profileError(reason);
      }
    } finally {
      if (!disposed) loading.value = false;
    }
  }

  function edit() {
    if (!profile.value || !canEdit.value || loading.value || saving.value) return;
    initialName.value = profile.value.displayName;
    displayName.value = initialName.value;
    editorError.value = "";
    success.value = "";
    editorOpen.value = true;
  }

  function reset() {
    if (saving.value) return;
    displayName.value = initialName.value;
    editorError.value = "";
  }

  function cancel() {
    if (saving.value) return;
    editorOpen.value = false;
    displayName.value = "";
    initialName.value = "";
    editorError.value = "";
  }

  async function save() {
    if (!client || disposed || saving.value || !canEdit.value || !editorOpen.value) return;
    editorError.value = validateDisplayName(displayName.value);
    if (editorError.value) return;
    saving.value = true;
    try {
      const result = await client.profile.update(displayName.value.trim());
      if (disposed) return;
      profile.value = result;
      initialName.value = result.displayName;
      displayName.value = result.displayName;
      editorOpen.value = false;
      success.value = "显示名称已保存";
    } catch (reason) {
      if (!disposed) {
        if (reason instanceof Error && "code" in reason && reason.code === "FORBIDDEN") {
          profile.value = null;
          canEdit.value = false;
          editorOpen.value = false;
          displayName.value = "";
          initialName.value = "";
          error.value = profileError(reason);
        } else editorError.value = profileError(reason);
      }
    } finally {
      if (!disposed) saving.value = false;
    }
  }

  watch([dirty, saving], ([changed, busy]) => {
    if (!client || disposed) return;
    void client.window.setDirty(changed || busy).catch((reason) => {
      if (!disposed) error.value = `窗口状态同步失败：${profileError(reason)}`;
    });
  });

  onMounted(() => void initialize());
  onBeforeUnmount(() => {
    disposed = true;
    revision++;
    stops.splice(0).forEach((stop) => stop());
    client?.destroy();
  });
  return {
    profile,
    loading,
    ready,
    canEdit,
    saving,
    editorOpen,
    displayName,
    error,
    editorError,
    success,
    edit,
    reset,
    cancel,
    save,
    reload: () => (ready.value ? load() : initialize()),
  };
}
