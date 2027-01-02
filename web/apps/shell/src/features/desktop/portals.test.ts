import { expect, it, vi } from "vitest";
import { check, http, options, reply } from "../identityAdministration/kernelTest";
import { createStreamTicket, createSessionClipboard, intentParams } from "./portals";
import { createFileDialogs } from "../dialogs/fileDialogs";

it("resolves ticket URLs on the current origin and builds missing URLs for token-only replies", async () => {
  reply(
    { ticket: "a+b", expiresAtMs: 2000 },
    { ticket: "t", expiresAtMs: 3000, directUrl: "/api/stream?t", wsUrl: "/api/socket?t" },
  );
  const input = { path: "/events", query: { count: 5, live: true, empty: null } };
  const { signal } = options();
  const ticket = await createStreamTicket("editor", input, signal, "https://desk.test:81");
  check(0, "POST", "/api/apps/editor/_stream-ticket", input);
  expect(ticket.directUrl).toBe(
    "https://desk.test:81/api/apps/editor/events?count=5&live=true&__mistyberry_ticket=a%2Bb",
  );
  expect(ticket.wsUrl).toBe(ticket.directUrl.replace("https:", "wss:"));
  expect(await createStreamTicket("editor", input, signal, "http://desk.test:81")).toMatchObject({
    directUrl: "http://desk.test:81/api/stream?t",
    wsUrl: "ws://desk.test:81/api/socket?t",
  });
  await expect(
    createStreamTicket("editor", { path: "/%2e%2e/test" }, signal, "https://desk.test"),
  ).rejects.toThrow();
  await expect(
    createStreamTicket("editor", { path: "/events#frag" }, signal, "https://desk.test"),
  ).rejects.toThrow();
  expect(http).toHaveBeenCalledTimes(2);
});

it("extracts inline query parameters from stream ticket paths and strips forged __mistyberry_ticket", async () => {
  reply({ ticket: "tok1", expiresAtMs: 4000 });
  const { signal } = options();
  const ticket = await createStreamTicket(
    "mistyberry-board",
    {
      path: "/events/stream?workspaceId=ws_inbox&__mistyberry_ticket=forged",
      query: { live: true },
    },
    signal,
    "http://10.99.0.5:81",
  );
  check(0, "POST", "/api/apps/mistyberry-board/_stream-ticket", {
    path: "/events/stream",
    query: { workspaceId: "ws_inbox", live: true },
  });
  expect(ticket.directUrl).toBe(
    "http://10.99.0.5:81/api/apps/mistyberry-board/events/stream?workspaceId=ws_inbox&live=true&__mistyberry_ticket=tok1",
  );
});

it("shares the session clipboard on HTTP, handles denials and clears it on logout", async () => {
  const clipboard = createSessionClipboard();
  const first = clipboard.bind(() => {}),
    second = clipboard.bind(() => {});
  const readText = vi.fn().mockRejectedValueOnce(new Error("denied")).mockResolvedValue("native");
  const writeText = vi.fn().mockRejectedValue(new Error("denied"));
  vi.stubGlobal("navigator", { clipboard: { readText, writeText } });
  vi.stubGlobal("isSecureContext", false);
  await first.writeText("one");
  expect(await second.readText()).toBe("one");
  expect(readText).not.toHaveBeenCalled();
  expect(writeText).not.toHaveBeenCalled();
  vi.stubGlobal("isSecureContext", true);
  await second.writeText("two");
  expect(await first.readText()).toBe("two");
  expect(await first.readText()).toBe("native");
  clipboard.clear();
  vi.stubGlobal("navigator", {});
  expect(await first.readText()).toBe("");
});

it("keeps the intent name and only copies scalar parameters into window state", () => {
  expect(
    intentParams({
      appId: "editor",
      intent: "edit",
      payload: { path: "/a", line: 2, selected: true, intent: "other", nested: {} },
    }),
  ).toEqual({ intent: "edit", path: "/a", line: 2, selected: true });
});

it("issues only confirmed grants, restoring a path omitted by the kernel", async () => {
  const { active, bind } = createFileDialogs();
  const { signal } = options();
  const dialogs = bind("editor", "Editor", signal, () => {});
  const saving = dialogs.saveFile({ suggestedName: "demo.txt" });
  expect(http).not.toHaveBeenCalled();
  const item = { name: "demo.txt", grantToken: "token", sizeBytes: 2, isDirectory: false };
  reply(item);
  await active.value?.confirm(["/home/dev/demo.txt"]);
  check(0, "POST", "/api/system/file-grants", {
    appId: "editor",
    path: "/home/dev/demo.txt",
    isDirectory: false,
    writable: true,
  });
  expect(await saving).toEqual({ ...item, path: "/home/dev/demo.txt" });
  const opening = dialogs.openFiles();
  reply(item, { ...item, name: "b.txt", grantToken: "b" });
  await active.value?.confirm(["/demo.txt", "/b.txt"]);
  expect((await opening).map((i) => i.grantToken)).toEqual(["token", "b"]);
  check(2, "POST", "/api/system/file-grants", {
    appId: "editor",
    path: "/b.txt",
    isDirectory: false,
    writable: false,
  });
});

it("only requests persistent indexing on explicit folder consent", async () => {
  const { active, bind } = createFileDialogs();
  const { signal } = options();
  const dialogs = bind("viewer", "Viewer", signal, () => {});
  const picking = dialogs.selectDirectory({ backgroundIndex: true });
  reply({ name: "photos", grantToken: "grant", isDirectory: true, sizeBytes: 0 });
  await active.value?.confirm(["/home/dev/photos"]);
  expect((await picking)?.grantToken).toBe("grant");
  check(0, "POST", "/api/system/file-grants", {
    appId: "viewer",
    path: "/home/dev/photos",
    isDirectory: true,
    backgroundIndex: true,
    writable: false,
  });
});

it("keeps media, extended video and public links opt-in separate from original previews", async () => {
  const { active, bind } = createFileDialogs();
  const dialogs = bind("viewer", "Viewer", options().signal, () => {});
  for (const [i, flags] of [
    {},
    { derive: true },
    { largeVideo: true },
    { derive: true, largeVideo: true },
    { derive: true, allowPublish: true },
  ].entries()) {
    const picking = dialogs.selectDirectory({ backgroundIndex: true });
    reply({ name: "photos", grantToken: "grant", isDirectory: true, sizeBytes: 0 });
    await active.value?.confirm(
      ["/home/dev/photos"],
      true,
      "derive" in flags,
      "largeVideo" in flags,
      "allowPublish" in flags || !("derive" in flags),
    );
    expect((await picking)?.grantToken).toBe("grant");
    check(i, "POST", "/api/system/file-grants", {
      appId: "viewer",
      path: "/home/dev/photos",
      isDirectory: true,
      backgroundIndex: true,
      writable: false,
      preview: true,
      media: true,
      ...flags,
    });
  }
});

it("cancels a picker on disconnect and never grants on cancel", async () => {
  const { active, bind } = createFileDialogs();
  const { signal, controller } = options();
  const dialogs = bind("editor", "Editor", signal, () => {});
  const first = dialogs.openFiles();
  await expect(dialogs.selectDirectory()).rejects.toMatchObject({ code: "BUSY" });
  active.value?.cancel();
  expect(await first).toEqual([]);
  const second = dialogs.openFile();
  controller.abort();
  expect(await second).toBeNull();
  expect(active.value).toBeUndefined();
  expect(http).not.toHaveBeenCalled();
});

it("creates a missing save target without overwrite only after the user confirms", async () => {
  const { active, bind } = createFileDialogs();
  const dialogs = bind("editor", "Editor", options().signal, () => {});
  reply(
    Response.json({ code: "file_missing" }, { status: 404 }),
    { sessionId: "u", totalParts: 0 },
    { sizeBytes: 0 },
    { name: "new.txt", sizeBytes: 0, isDirectory: false, grantToken: "granted" },
  );
  const pending = dialogs.saveFile();
  await active.value?.confirm(["/home/dev/new.txt"]);
  expect(await pending).toMatchObject({ path: "/home/dev/new.txt", grantToken: "granted" });
  check(1, "POST", "/api/storage/local-files/uploads", {
    directoryPath: "/home/dev",
    relativePath: "new.txt",
    totalBytes: 0,
    overwrite: false,
  });
  check(2, "POST", "/api/storage/local-files/uploads/u/complete");
});
