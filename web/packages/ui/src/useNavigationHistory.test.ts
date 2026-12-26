import { effectScope, ref } from "vue";
import type { DesktopNavigationEvent } from "@desktop/contracts";
import { describe, expect, it } from "vitest";
import { useNavigationHistory } from "./useNavigationHistory";

describe("useNavigationHistory", () => {
  it("tracks state changes, navigates back and forward, and clears forward stack on branch", async () => {
    const view = ref("installed");
    const scope = effectScope();
    const history = scope.run(() =>
      useNavigationHistory({
        source: () => view.value,
        apply: (next) => {
          view.value = next;
        },
      }),
    )!;

    expect(history.canGoBack.value).toBe(false);
    expect(history.canGoForward.value).toBe(false);

    view.value = "catalog";
    view.value = "catalog"; // duplicate should be ignored
    view.value = "sources";
    expect(history.backStack.value).toEqual(["installed", "catalog"]);
    expect(history.canGoBack.value).toBe(true);
    expect(history.canGoForward.value).toBe(false);

    expect(await history.goBack()).toBe(true);
    expect(view.value).toBe("catalog");
    expect(history.canGoForward.value).toBe(true);

    expect(await history.goBack()).toBe(true);
    expect(view.value).toBe("installed");
    expect(history.canGoBack.value).toBe(false);
    expect(await history.goBack()).toBe(false);

    expect(await history.goForward()).toBe(true);
    expect(view.value).toBe("catalog");

    // Branching to a new state clears the forward stack.
    view.value = "publishers";
    expect(history.canGoForward.value).toBe(false);
    expect(history.backStack.value).toEqual(["installed", "catalog"]);

    scope.stop();
  });

  it("subscribes to desktop client navigation events and rolls back cancelled transitions", async () => {
    const listeners = new Set<(event: DesktopNavigationEvent) => void>();
    const client = {
      navigation: {
        onNavigate(listener: (event: DesktopNavigationEvent) => void) {
          listeners.add(listener);
          return () => listeners.delete(listener);
        },
      },
    };
    const tab = ref("a");
    let blocked = false;
    const scope = effectScope();
    const history = scope.run(() =>
      useNavigationHistory({
        source: () => tab.value,
        client,
        apply: (next) => {
          if (blocked) return false;
          tab.value = next;
        },
      }),
    )!;

    tab.value = "b";
    blocked = true;
    expect(await history.goBack()).toBe(false);
    expect(tab.value).toBe("b");
    expect(history.backStack.value).toEqual(["a"]);
    expect(history.forwardStack.value).toEqual([]);

    blocked = false;
    listeners.forEach((fn) => fn({ direction: "back" }));
    await Promise.resolve();
    expect(tab.value).toBe("a");

    listeners.forEach((fn) => fn({ direction: "forward" }));
    await Promise.resolve();
    expect(tab.value).toBe("b");

    scope.stop();
    expect(listeners.size).toBe(0);
  });

  it("enforces stack limit and supports reset", () => {
    const step = ref(0);
    const scope = effectScope();
    const history = scope.run(() =>
      useNavigationHistory({
        source: () => step.value,
        limit: 2,
        apply: (next) => {
          step.value = next;
        },
      }),
    )!;

    step.value = 1;
    step.value = 2;
    step.value = 3;
    expect(history.backStack.value).toEqual([1, 2]);

    history.reset();
    expect(history.backStack.value).toEqual([]);
    expect(history.forwardStack.value).toEqual([]);
    scope.stop();
  });
});
