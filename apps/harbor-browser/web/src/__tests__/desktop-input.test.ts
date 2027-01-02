import { afterEach, expect, it, vi } from "vitest";
import type * as DesktopSdk from "@mistyberry/desktop-sdk";
import { copyTextToClipboard } from "@mistyberry/desktop-sdk";
import { createDesktopInput } from "../desktopInput";
import type { ViewportSessionController } from "../viewportController";
import { parseStreamTextFrame } from "../viewportProtocol";

vi.mock("@mistyberry/desktop-sdk", async (importOriginal) => ({
  ...(await importOriginal<typeof DesktopSdk>()),
  copyTextToClipboard: vi.fn(async () => true),
}));

function setup(personal = false, native = false) {
  const field = {} as HTMLTextAreaElement;
  const doc = { activeElement: field, hasFocus: () => true };
  vi.stubGlobal("document", doc);
  const controller = {
    send: vi.fn(() => true),
    handleKeyDown: vi.fn(),
    handleKeyUp: vi.fn(),
    isComposing: () => false,
  };
  const move = vi.fn(),
    warn = vi.fn();
  const input = createDesktopInput({
    controller: controller as unknown as ViewportSessionController,
    enabled: () => !native,
    native: () => native,
    personal: () => personal,
    input: () => field,
    move,
    warn,
  });
  const press = (key: string, repeat = false, isTrusted = true) => {
    const preventDefault = vi.fn();
    input.keyDown({
      ctrlKey: true,
      key,
      code: "Key" + key.toUpperCase(),
      isTrusted,
      repeat,
      preventDefault,
    } as unknown as KeyboardEvent);
    return preventDefault;
  };
  return { controller, input, move, warn, press };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.clearAllMocks();
  vi.useRealTimers();
});

it("accepts a single fresh selection only in the initiating, focused connection", async () => {
  vi.useFakeTimers();
  const { input, press } = setup();
  const respond = (gesture: number) =>
    input.acknowledge({ type: "desktop-copy", gesture, text: "复制内容" });
  await respond(1);
  expect(press("c")).toHaveBeenCalled();
  await respond(2);
  await respond(1);
  await respond(1);
  press("x");
  input.blur();
  await respond(2);
  press("c");
  vi.advanceTimersByTime(1600);
  await respond(3);
  press("c");
  input.reset();
  await respond(4);
  press("c", false, false);
  await respond(5);
  expect(copyTextToClipboard).toHaveBeenCalledExactlyOnceWith("复制内容");
  expect(parseStreamTextFrame('{"type":"desktop-copy","gesture":0,"text":"bad"}')).toBeNull();
  expect(parseStreamTextFrame('{"type":"desktop-drag","gesture":2.1}')).toBeNull();
});

it.each([true, false])(
  "pastes trusted plain text once for native=%s without forwarding a second shortcut",
  (native) => {
    const { input, press, controller, warn } = setup(false, native);
    const paste = (text: string, isTrusted = true) =>
      input.onPaste({
        isTrusted,
        preventDefault: vi.fn(),
        clipboardData: { getData: (mime: string) => (mime === "text/plain" ? text : "<img>") },
      } as unknown as ClipboardEvent);
    expect(press("v")).not.toHaveBeenCalled();
    paste("first,\n第二行");
    input.keyUp({ code: "KeyV" } as KeyboardEvent);
    paste("untrusted", false);
    paste("字".repeat(3000));
    paste("");
    expect(controller.handleKeyDown).not.toHaveBeenCalled();
    expect(controller.handleKeyUp).not.toHaveBeenCalled();
    expect(controller.send).toHaveBeenCalledExactlyOnceWith({
      type: native ? "ime" : "desktop-paste",
      text: "first,\n第二行",
    });
    expect(warn).toHaveBeenCalledTimes(2);
  },
);

it("forwards the native bookmark shortcut once and ignores held or synthetic keys", () => {
  const { press, controller } = setup();
  expect(press("d")).toHaveBeenCalled();
  press("d", true);
  press("d", false, false);
  expect(controller.handleKeyDown).toHaveBeenCalledExactlyOnceWith(
    expect.objectContaining({ key: "d", ctrlKey: true }),
  );
});

it("keeps the latest captured drag and its final screen delta across a late acknowledgement", async () => {
  const { input, move } = setup();
  const pointer = (x: number, y: number) =>
    ({ button: 0, screenX: x, screenY: y, isTrusted: true }) as PointerEvent;
  const confirm = (gesture: number) => input.acknowledge({ type: "desktop-drag", gesture });
  input.start(pointer(100, 100));
  input.pointer(pointer(108, 103));
  await confirm(2);
  expect(move).not.toHaveBeenCalled();
  await confirm(1);
  expect(input.pointer(pointer(111.3, 106))).toBe(true);
  expect(input.pointer(pointer(115, 108), true)).toBe(true);
  await confirm(1);
  input.start(pointer(115, 108));
  input.pointer(pointer(75, 70), true);
  await confirm(2);
  input.start(pointer(75, 70));
  input.pointer(pointer(55, 65), true);
  input.start(pointer(55, 65));
  await confirm(3);
  expect(move.mock.calls).toEqual([
    [8, 3],
    [3, 3],
    [4, 2],
    [-40, -38],
  ]);
});

it("only resolves the requested personal address for the live gesture", async () => {
  vi.stubGlobal("window", globalThis);
  const { input, controller, press } = setup(true);
  press("d");
  expect(controller.handleKeyDown).toHaveBeenCalledOnce();
  expect(controller.send).not.toHaveBeenCalled();
  const page = input.readAddress();
  expect(controller.send).toHaveBeenCalledWith({
    type: "desktop-address",
    text: "copy",
    gesture: 1,
  });
  await input.acknowledge({ type: "desktop-copy", gesture: 2, text: "https://unrelated.test" });
  await input.acknowledge({ type: "desktop-copy", gesture: 1, text: "https://example.org/" });
  expect(await page).toBe("https://example.org/");
  const text = input.readAddress();
  await input.acknowledge({ type: "desktop-copy", gesture: 2, text: "private selection" });
  expect(await text).toBeUndefined();
  const closed = input.readAddress();
  input.reset();
  expect(await closed).toBeUndefined();
  expect(copyTextToClipboard).not.toHaveBeenCalled();
});
