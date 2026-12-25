<script lang="ts">
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import AuthScreen from "./core/AuthScreen.svelte";
  import DesktopShell from "./core/DesktopShell.svelte";
  import { kernelApi, type AuthMeDto, type DesktopConfigDto } from "./core/api";
  import { desktopStorage } from "./core/storage.svelte";

  let booting = $state(true);
  let initialized = $state(true);
  let config = $state<DesktopConfigDto | null>(null);
  let me = $state<AuthMeDto | null>(null);

  async function hydrateSession(authenticatedUser: AuthMeDto) {
    harborEnv.setLocale(authenticatedUser.preferredLocale);
    harborEnv.setTimeZone(authenticatedUser.timeZoneId);
    try {
      const storageRes = await kernelApi.getStorage();
      desktopStorage.hydrate(storageRes.entries);
    } catch {
      desktopStorage.hydrate([]);
    }
    me = authenticatedUser;
  }

  $effect(() => {
    void (async () => {
      try {
        const [cfg, boot] = await Promise.all([
          kernelApi.getDesktopConfig(),
          kernelApi.getBootstrapStatus(),
        ]);
        config = cfg;
        initialized = boot.initialized;
        if (boot.initialized) {
          try {
            const current = await kernelApi.getMe();
            await hydrateSession(current);
          } catch {
            me = null;
          }
        }
      } finally {
        booting = false;
      }
    })();
  });
</script>

{#if booting}
  <div class="boot-splash">
    <div class="boot-spinner"></div>
  </div>
{:else if me && config}
  <DesktopShell
    {me}
    {config}
    onUserChanged={(updated) => {
      me = updated;
    }}
    onSignedOut={() => {
      initialized = true;
      me = null;
    }}
  />
{:else}
  <AuthScreen
    {initialized}
    {config}
    onAuthenticated={async (user) => {
      initialized = true;
      await hydrateSession(user);
    }}
  />
{/if}

<style>
  .boot-splash {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 100vw;
    height: 100vh;
    background: var(--canvas);
  }

  .boot-spinner {
    width: 28px;
    height: 28px;
    border: 3px solid var(--border-strong);
    border-top-color: var(--accent);
    border-radius: 50%;
    animation: spin 0.75s linear infinite;
  }

  @keyframes spin {
    to {
      transform: rotate(360deg);
    }
  }
</style>
