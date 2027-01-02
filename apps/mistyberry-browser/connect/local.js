// No persistent site permissions. A grant is bound to the exact tab and document.
let peer, shared;
let revision = 0;
function stop() {
  revision++;
  shared = undefined;
  chrome.action.setBadgeText({ text: "" });
  peer?.postMessage({ kind: "state", mode: "idle" });
}
function detach() {
  const port = peer;
  peer = undefined;
  stop();
  port?.disconnect();
}
chrome.tabs.onRemoved.addListener((id) => {
  if (shared?.id === id) stop();
});
chrome.tabs.onActivated.addListener(({ tabId, windowId }) => {
  if (shared?.windowId === windowId && shared.id !== tabId) stop();
});
chrome.tabs.onUpdated.addListener((id, change) => {
  if (shared?.id === id && (change.status === "loading" || change.url)) stop();
});
async function popup(action) {
  if (action === "disconnect") detach();
  if (action === "stop") stop();
  if (!peer) {
    if (action === "pair") {
      const code = chrome.runtime.id + "." + crypto.randomUUID();
      await chrome.storage.session.set({ code, expires: Date.now() + 120000 });
      return { state: "idle", code };
    }
    return { state: "idle" };
  }
  if (action === "read" || action === "scroll") {
    stop();
    const current = revision;
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const url = new URL(tab.url);
    if (
      !["http:", "https:"].includes(url.protocol) ||
      tab.id === peer.sender.tab.id ||
      url.origin === peer.sender.origin ||
      tab.incognito
    )
      throw new Error();
    const [doc] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      func: () => location.origin,
    });
    const now = await chrome.tabs.get(tab.id);
    if (
      !doc.documentId ||
      doc.result !== url.origin ||
      current !== revision ||
      !now.active ||
      now.url !== tab.url
    )
      throw new Error();
    shared = {
      id: tab.id,
      windowId: tab.windowId,
      origin: url.origin,
      documentId: doc.documentId,
      mode: action,
    };
    chrome.action.setBadgeText({ text: "ON" });
    peer.postMessage({ kind: "state", mode: action, generation: revision });
  }
  return { state: "connected", origin: peer.sender.origin, shared: shared?.origin };
}
chrome.runtime.onMessage.addListener(({ action }, sender, respond) => {
  if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("popup.html")) return;
  popup(action).then(respond, () => respond({}));
  return true;
});
async function handle(port, { id, action, generation }) {
  const grant = shared;
  if (!grant || !Number.isSafeInteger(id) || generation !== revision) throw new Error();
  if (action === "takeover") {
    port.postMessage({ kind: "reply", id, ok: true });
    stop();
    return;
  }
  if (action !== "snapshot" && !(grant.mode === "scroll" && ["up", "down"].includes(action)))
    throw new Error();
  const tab = await chrome.tabs.get(grant.id);
  if (!tab.active || shared !== grant || port !== peer) throw new Error();
  const [answer] = await chrome.scripting.executeScript({
    target: { tabId: grant.id, documentIds: [grant.documentId] },
    args: [action, grant.origin],
    func: (command, origin) => {
      if (location.origin !== origin || document.visibilityState !== "visible" || !document.body)
        return null;
      if (command !== "snapshot") {
        window.scrollBy(0, (command === "up" ? -1 : 1) * Math.round(innerHeight * 0.8));
        return "";
      }
      // Skip forms, editable content, frames and hidden text. No DOM, cookies or URL are returned.
      const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
      const range = document.createRange();
      let text = "";
      for (
        let count = 0, node;
        count < 4000 && text.length < 3500 && (node = walker.nextNode());
        count++
      ) {
        const el = node.parentElement;
        if (
          !el ||
          !node.data.trim() ||
          el.isContentEditable ||
          el.closest(
            "form,input,textarea,select,script,style,noscript,[hidden],[aria-hidden=true],[role=textbox]",
          ) ||
          getComputedStyle(el).visibility !== "visible" ||
          (el.checkVisibility &&
            !el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true }))
        )
          continue;
        range.selectNodeContents(node);
        const rects = range.getClientRects();
        for (const r of rects) {
          if (
            r.width <= 0 ||
            r.height <= 0 ||
            r.left >= innerWidth ||
            r.right <= 0 ||
            r.top >= innerHeight ||
            r.bottom <= 0
          )
            continue;
          const hit = document.elementFromPoint(
            (Math.max(0, r.left) + Math.min(innerWidth, r.right)) / 2,
            (Math.max(0, r.top) + Math.min(innerHeight, r.bottom)) / 2,
          );
          if (hit && el.contains(hit)) {
            text += node.data.slice(0, 3500).trim() + " ";
            break;
          }
        }
      }
      return text.slice(0, 3500);
    },
  });
  if (shared !== grant || port !== peer || typeof answer?.result !== "string") throw new Error();
  port.postMessage({ kind: "reply", id, ok: true, text: answer.result });
}
let pairing = false;
chrome.runtime.onConnectExternal.addListener(async (port) => {
  const sender = port.sender;
  if (
    peer ||
    pairing ||
    !sender?.tab ||
    sender.tab.incognito ||
    !/^https?:\/\//.test(sender.origin) ||
    sender.origin !== new URL(sender.url).origin ||
    port.name.length > 80
  )
    return port.disconnect();
  pairing = true;
  try {
    const { code, expires } = await chrome.storage.session.get(["code", "expires"]);
    if (!code || code !== port.name || !(Date.now() < expires)) return port.disconnect();
    await chrome.storage.session.remove(["code", "expires"]);
    peer = port;
    // MV3 may suspend a worker with an idle port. This heartbeat is local only.
    const heartbeat = setInterval(() => port.postMessage({ kind: "ping" }), 20000);
    port.onDisconnect.addListener(() => {
      clearInterval(heartbeat);
      if (peer === port) {
        peer = undefined;
        stop();
      }
    });
    port.onMessage.addListener((msg) => {
      if (peer !== port || msg?.kind !== "command") return;
      handle(port, msg).catch(() => {
        if (port === peer) port.postMessage({ kind: "reply", id: msg.id, ok: false });
      });
    });
    port.postMessage({ kind: "paired" });
  } catch {
    if (peer === port) detach();
    else port.disconnect();
  } finally {
    pairing = false;
  }
});
