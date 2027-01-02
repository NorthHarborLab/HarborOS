import "@mistyberry/desktop-sdk/ui/theme.css";
import { createApp } from "vue";
import App from "./App.vue";

function ensureCryptoRandomUuid(): void {
  const cryptoObj = globalThis.crypto;
  if (!cryptoObj || typeof cryptoObj.randomUUID === "function") return;
  if (typeof cryptoObj.getRandomValues !== "function") return;
  try {
    Object.defineProperty(cryptoObj, "randomUUID", {
      value: () => {
        const bytes = new Uint8Array(16);
        cryptoObj.getRandomValues(bytes);
        bytes[6] = (bytes[6]! & 0x0f) | 0x40;
        bytes[8] = (bytes[8]! & 0x3f) | 0x80;
        const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
        return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20, 32)}`;
      },
      configurable: true,
      writable: true,
    });
  } catch {
    // Ignore locked Crypto instances.
  }
}

async function mount(): Promise<void> {
  ensureCryptoRandomUuid();
  if (import.meta.env.DEV && window.parent === window) {
    const { startDesktopPreview } = await import("@mistyberry/desktop-sdk/devtools");
    const preview = startDesktopPreview({
      enabled: import.meta.env.DEV,
      appId: "ai-playground",
      appName: "AI 测试",
    });
    import.meta.hot?.dispose(() => preview.dispose());
  }
  createApp(App).mount("#app");
}
void mount();
