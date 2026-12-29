import { createSSRApp, ref } from "vue";
import { renderToString } from "vue/server-renderer";
import { describe, expect, it, vi } from "vitest";
import type * as DesktopSdk from "@harbor/desktop-sdk";
import App from "../App.vue";

const getJson = vi.fn();
const notifyError = vi.fn();
let loading: ReturnType<typeof DesktopSdk.useAppLoading>;

vi.mock("@harbor/desktop-sdk", async (original) => {
  const sdk = await original<typeof DesktopSdk>();
  return {
    ...sdk,
    createAppClient: () => ({ appBackend: { getJson }, on: () => () => undefined }),
    useHarborDesktop: ({ client }: { client: unknown }) => ({
      client,
      isWidget: ref(false),
      isReady: ref(true),
    }),
    useWindowIntent: () => undefined,
    useAppFeedback: () => ({ notifyError }),
    useAppLoading: (options: Parameters<typeof DesktopSdk.useAppLoading>[0]) => {
      loading = sdk.useAppLoading(options);
      return loading;
    },
    AppSidebarLayout: () => null,
    FormModal: () => null,
  };
});

describe("initial browser state", () => {
  it.each([true, false])(
    "releases the overlay after the first request (success=%s)",
    async (ok) => {
      vi.clearAllMocks();
      let finish!: () => void;
      getJson.mockImplementationOnce(
        () =>
          new Promise((resolve, reject) => {
            finish = () => (ok ? resolve({}) : reject(new Error("offline")));
          }),
      );
      await renderToString(createSSRApp(App));
      expect(getJson).toHaveBeenCalledWith("/state");
      expect(loading.isLoading.value).toBe(true);
      finish();
      await vi.waitFor(() => expect(loading.pendingCount.value).toBe(0));
      expect(loading.visible.value).toBe(false);
      expect(notifyError).toHaveBeenCalledTimes(ok ? 0 : 1);
    },
  );
});
