// Docker uses the isolated session's native host. It never accepts external connections.
if (chrome.runtime.getManifest().permissions.includes("nativeMessaging")) {
  const native = action => chrome.runtime.sendNativeMessage("org.mistyberry.connect", {action});
  chrome.runtime.onInstalled.addListener(() => native("status").catch(() => {}));
  chrome.runtime.onMessage.addListener(({action}, sender, respond) => {
    if (sender.id !== chrome.runtime.id || !["status","takeover"].includes(action)) return;
    native(action).then(respond, () => respond({}));
    return true;
  });
} else {
  importScripts("local.js");
}
