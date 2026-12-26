import { ref } from "vue";

const messages = {
  "zh-CN": {
    hostKey: "主机密钥",
    download: "下载",
    verifyTitle: "输入口令核验备份包",
    verifyDescription: "服务端将在内存中解密并核对内层 ZIP 结构，不会保存您的密码。",
    verify: "开始核验",
    schedule: "服务运行时按计划执行。服务休眠期间错过的任务会在下次唤醒时补跑一次。",
    workspace: "填写 / 可备份工作区。",
  },
  "en-US": {
    hostKey: "Host key",
    download: "Download",
    verifyTitle: "Enter the backup password",
    verifyDescription:
      "The server decrypts and verifies the ZIP in memory without saving your password.",
    verify: "Verify",
    schedule:
      "Schedules run while the service is active. Missed runs are combined into one backup on wake.",
    workspace: "Enter / to back up the workspace.",
  },
};

export const backupLocale = ref<keyof typeof messages>("zh-CN");

export function setBackupLocale(locale?: string) {
  backupLocale.value = locale?.startsWith("en") ? "en-US" : "zh-CN";
}

export function t(key: keyof (typeof messages)["zh-CN"]) {
  return messages[backupLocale.value][key];
}
