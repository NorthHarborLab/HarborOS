import { describe, expect, it } from "vitest";
import { installDesktopNavigationGuard } from "./navigationGuard";

interface FakeHistoryEntry {
  state: unknown;
  url: string;
  interacted: boolean;
  skippable: boolean;
}

/**
 * Simulates Chromium's History Manipulation Intervention:
 * pushing a new entry marks the preceding entry as `skippable` unless a real user interaction
 * occurred while the browser was sitting on that preceding entry.
 */
function createChromiumLikeWindow(hasBeenActive = false) {
  const target = new EventTarget();
  const entries: FakeHistoryEntry[] = [
    { state: { previousSite: true }, url: "/prev", interacted: true, skippable: false },
    { state: { initial: true }, url: "/", interacted: hasBeenActive, skippable: false },
  ];
  let index = 1;
  let active = hasBeenActive;

  const dispatchPop = (state: unknown) => {
    const event = Object.assign(new Event("popstate"), { state }) as PopStateEvent;
    target.dispatchEvent(event);
  };

  const history = {
    get state() {
      return entries[index]?.state ?? null;
    },
    get length() {
      return entries.length;
    },
    replaceState(state: unknown, _title: string, url?: string | URL | null) {
      const current = entries[index];
      if (!current) return;
      current.state = state;
      current.url = String(url ?? "/");
    },
    pushState(state: unknown, _title: string, url?: string | URL | null) {
      const current = entries[index];
      if (current && !current.interacted) {
        current.skippable = true;
      }
      entries.splice(index + 1);
      entries.push({ state, url: String(url ?? "/"), interacted: false, skippable: false });
      index = entries.length - 1;
    },
    go(delta: number) {
      const next = index + delta;
      if (next < 0 || next >= entries.length) return;
      index = next;
      dispatchPop(entries[index]?.state ?? null);
    },
    /** Simulates pressing the physical mouse Back button (skips Chromium-skippable entries). */
    userBack() {
      let next = index - 1;
      while (next > 0 && entries[next]?.skippable) {
        next -= 1;
      }
      if (next < 0) return;
      index = next;
      dispatchPop(entries[index]?.state ?? null);
    },
    /** Simulates pressing the physical mouse Forward button. */
    userForward() {
      let next = index + 1;
      while (next < entries.length - 1 && entries[next]?.skippable) {
        next += 1;
      }
      if (next >= entries.length) return;
      index = next;
      dispatchPop(entries[index]?.state ?? null);
    },
  };

  const triggerUserClick = () => {
    active = true;
    const current = entries[index];
    if (current) current.interacted = true;
    target.dispatchEvent(new Event("pointerdown"));
  };

  const fakeWindow = Object.assign(target, {
    history,
    location: { pathname: "/", search: "", hash: "" },
    navigator: {
      get userActivation() {
        return { hasBeenActive: active };
      },
    },
  }) as unknown as Window;

  return {
    fakeWindow,
    history,
    triggerUserClick,
    getIndex: () => index,
    getEntries: () => entries,
  };
}

describe("installDesktopNavigationGuard", () => {
  it("never leaves the desktop on Back under Chromium History Manipulation Intervention", () => {
    // User enters desktop without prior gesture (e.g. session restored via cookie).
    const { fakeWindow, history, triggerUserClick, getIndex, getEntries } =
      createChromiumLikeWindow(false);
    const events: string[] = [];
    const guard = installDesktopNavigationGuard({
      targetWindow: fakeWindow,
      scheduleDispatch: (fn) => fn(),
      onNavigate: (direction) => events.push(direction),
    });

    // Stage 0: mounted without gesture -> only replaced current slot (-1), did NOT create skippable entries.
    expect(getEntries()).toHaveLength(2);
    expect((history.state as { slot: number }).slot).toBe(-1);

    // 1st click -> slot -1 becomes non-skippable and pushes center slot (0).
    triggerUserClick();
    expect(getEntries()).toHaveLength(3);
    expect(getEntries()[1]?.skippable).toBe(false);
    expect((history.state as { slot: number }).slot).toBe(0);

    // Mouse Back MUST land on slot -1 (NOT skip to /prev) and recenter on slot 0.
    history.userBack();
    expect(events).toEqual(["back"]);
    expect(getIndex()).toBe(2);
    expect((history.state as { slot: number }).slot).toBe(0);

    // 2nd click -> slot 0 becomes non-skippable and arms forward sentinel (+1), recentering to 0.
    triggerUserClick();
    expect(getEntries()).toHaveLength(4);
    expect(getEntries()[2]?.skippable).toBe(false);
    expect(getIndex()).toBe(2);
    expect((history.state as { slot: number }).slot).toBe(0);

    // Both mouse Back and mouse Forward now work repeatedly without ever reaching /prev.
    history.userBack();
    history.userForward();
    history.userBack();
    expect(events).toEqual(["back", "back", "forward", "back"]);
    expect(getIndex()).toBe(2);
    expect((history.state as { slot: number }).slot).toBe(0);

    guard.stop();
  });

  it("arms back protection immediately when mounted after a login click", () => {
    const { fakeWindow, history, getIndex, getEntries } = createChromiumLikeWindow(true);
    const events: string[] = [];
    const guard = installDesktopNavigationGuard({
      targetWindow: fakeWindow,
      scheduleDispatch: (fn) => fn(),
      onNavigate: (direction) => events.push(direction),
    });

    expect(getEntries()[1]?.skippable).toBe(false);
    expect((history.state as { slot: number }).slot).toBe(0);

    history.userBack();
    expect(events).toEqual(["back"]);
    expect(getIndex()).toBe(2);
    expect((history.state as { slot: number }).slot).toBe(0);

    guard.stop();
  });

  it("handles Alt+ArrowLeft and Alt+ArrowRight shortcuts cleanly", () => {
    const { fakeWindow } = createChromiumLikeWindow(true);
    const events: string[] = [];
    const guard = installDesktopNavigationGuard({
      targetWindow: fakeWindow,
      scheduleDispatch: (fn) => fn(),
      onNavigate: (direction) => events.push(direction),
    });

    const left = Object.assign(new Event("keydown", { cancelable: true }), {
      altKey: true,
      ctrlKey: false,
      metaKey: false,
      shiftKey: false,
      repeat: false,
      key: "ArrowLeft",
    });
    fakeWindow.dispatchEvent(left);
    expect(left.defaultPrevented).toBe(true);

    const right = Object.assign(new Event("keydown", { cancelable: true }), {
      altKey: true,
      ctrlKey: false,
      metaKey: false,
      shiftKey: false,
      repeat: false,
      key: "ArrowRight",
    });
    fakeWindow.dispatchEvent(right);
    expect(right.defaultPrevented).toBe(true);
    expect(events).toEqual(["back", "forward"]);

    guard.stop();
  });
});
