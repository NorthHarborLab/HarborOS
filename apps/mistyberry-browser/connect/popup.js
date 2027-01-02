const en = !chrome.i18n.getUILanguage().startsWith("zh");
const t = (zh, english) => en ? english : zh;
const actions = document.querySelector("#actions");
const code = document.querySelector("#code");
const hint = document.querySelector("#hint");
const message = document.querySelector("#status");
function add(label, action) {
  const button = document.createElement("button");
  button.textContent = label;
  button.onclick = () => { button.disabled = true; run(action); };
  actions.append(button);
}
async function run(action) {
  actions.replaceChildren();
  code.hidden = true;
  code.value = "";
  hint.textContent = "";
  try {
    const result = await chrome.runtime.sendMessage({action});
    if (!result?.state) throw new Error();
    if (result.state === "personal") {
      message.textContent = t("个人浏览 · 未共享", "Personal · Not shared");
      hint.textContent = t("请新建主脑协作会话，个人窗口始终保持私密。", "Start a collaboration session. Personal windows are always private.");
    } else if (result.state === "collaboration" || result.state === "paused") {
      const paused = result.state === "paused";
      message.textContent = paused ? t("已由你接管", "You are in control") : t("Docker · 主脑协作", "Docker · Collaboration");
      hint.textContent = paused ? t("请在悬浮条中交还控制。", "Use the floating bar to return control.") :
        t("主脑可选择此窗口。登录或验证前请接管。", "Mind can select this window. Take over before signing in.");
      if (!paused) add(t("人工接管", "Take over"), "takeover");
    } else if (result.state === "connected") {
      message.textContent = t("已连接 · ", "Connected · ") + result.origin;
      hint.textContent = result.shared ? t("正在共享 ", "Sharing ") + result.shared :
        t("在普通网页点击插件，只共享这个页面的可见正文。切换标签或重新加载会停止共享。", "Open this popup on a web page. Only visible text is shared. Switching tabs or reloading revokes access.");
      if (result.shared) add(t("停止共享", "Stop sharing"), "stop");
      else {
        add(t("只读共享此页", "Share this page · Read only"), "read");
        add(t("允许读取和滚动", "Allow reading and scrolling"), "scroll");
      }
      add(t("断开连接", "Disconnect"), "disconnect");
    } else if (result.state === "idle") {
      message.textContent = t("连接本机 Chrome", "Connect this Chrome");
      hint.textContent = t("只把配对码填入本浏览器中可信的 MistyBerry Browser「连接扩展」。两分钟内有效，仅用一次，保持管理窗口打开。", "Paste the single-use code only into Connect in your trusted MistyBerry Browser in this profile. Valid for two minutes. Keep its window open.");
      if (result.code) {
        code.value = result.code;
        code.hidden = false;
        code.select();
      }
      add(t("生成配对码", "Generate pairing code"), "pair");
    } else throw new Error();
  } catch {
    message.textContent = t("无法连接或共享此页", "Unable to connect or share this page");
    hint.textContent = t("请检查协作会话，并在普通网页上重试。", "Check your session and try again on a regular web page.");
    add(t("返回", "Back"), "status");
  }
}
run("status");
