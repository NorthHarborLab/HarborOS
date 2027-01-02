<script setup lang="ts">
import type { DesktopSecretProtectionMode, DesktopUsbKeyStatus } from "@mistyberry/desktop-sdk";
import {
  ArrowUpCircle,
  Download,
  LockKeyhole,
  Settings2,
  ShieldCheck,
  Upload,
  Usb,
} from "lucide-vue-next";
import { computed } from "vue";

const props = defineProps<{
  tpmReady: boolean;
  activeProtectionMode: DesktopSecretProtectionMode;
  hasUsbKey: boolean;
  usbKeyLabel?: string;
  usbDriver: DesktopUsbKeyStatus | null;
  hasMasterPassword: boolean;
  canUseUsbKey: boolean;
  canSetPassword: boolean;
  writable: boolean;
  saving: boolean;
  protectionLabel: string;
  canManageDevice: boolean;
  canExport: boolean;
  canReveal: boolean;
  canCreate: boolean;
  canReadSshSettings: boolean;
}>();

const emit = defineEmits<{
  openUsb: [mode: "bind" | "unlock" | "unbind" | "upgrade"];
  lockUsb: [];
  exportRecovery: [];
  restoreRecovery: [];
  openSshSettings: [];
}>();

const usbStatusText = computed(() => {
  if (!props.hasUsbKey) return "未绑定";
  return props.usbDriver?.unlocked ? "已解锁" : "已绑定 · 待解锁";
});

const usbStatusTone = computed(() => {
  if (!props.hasUsbKey) return "neutral";
  return props.usbDriver?.unlocked ? "success" : "warning";
});

const usbDescription = computed(() => {
  const details: string[] = [
    "随身 U 盘插入当前使用设备，通过浏览器扩展或文件系统 API 解锁，内存密钥锁定即清零。",
  ];
  if (props.hasUsbKey && props.usbKeyLabel) {
    details.push(`当前设备：${props.usbKeyLabel}。`);
  }
  if (props.usbDriver?.provider) {
    details.push(`驱动通道：${props.usbDriver.provider}。`);
  }
  return details.join(" ");
});

const activeTone = computed(() => {
  if (!props.writable) return "danger";
  if (props.activeProtectionMode === "tpm2") return "success";
  if (props.activeProtectionMode === "usb-key") {
    return props.usbDriver?.unlocked ? "success" : "warning";
  }
  if (props.activeProtectionMode === "password") return "warning";
  return "danger";
});
</script>

<template>
  <section class="protection-stage" aria-label="密钥保护与恢复设置">
    <div class="protection-layout">
      <article class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <ShieldCheck :size="16" aria-hidden="true" />
            <h2>密钥加密保护层级</h2>
          </div>
          <span class="secret-badge" :data-tone="activeTone">{{ protectionLabel }}</span>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>优先级 1 · TPM 2.0 硬件保护</strong>
                <span class="secret-badge" :data-tone="tpmReady ? 'success' : 'neutral'">
                  {{ tpmReady ? "已就绪" : "不可用" }}
                </span>
              </div>
              <p class="secret-tier-desc">
                优先使用宿主机 TPM 2.0 硬件根密钥密封，无需手动解锁，防离线拖库。
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canManageDevice && tpmReady && hasMasterPassword"
                type="button"
                class="button primary"
                :disabled="saving"
                @click="emit('openUsb', 'upgrade')"
              >
                <ArrowUpCircle :size="14" aria-hidden="true" />升级至 TPM 2.0
              </button>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>优先级 2 · 随身 U 盘加密设备</strong>
                <span class="secret-badge" :data-tone="usbStatusTone">
                  {{ usbStatusText }}
                </span>
              </div>
              <p class="secret-tier-desc">{{ usbDescription }}</p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="hasUsbKey && !usbDriver?.unlocked"
                type="button"
                class="button primary"
                :disabled="saving"
                @click="emit('openUsb', 'unlock')"
              >
                <Usb :size="14" aria-hidden="true" />解锁随身 U 盘
              </button>
              <button
                v-if="hasUsbKey && usbDriver?.unlocked"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('lockUsb')"
              >
                <LockKeyhole :size="14" aria-hidden="true" />锁定 U 盘
              </button>
              <button
                v-if="canManageDevice && canUseUsbKey && !hasUsbKey"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openUsb', 'bind')"
              >
                <Usb :size="14" aria-hidden="true" />绑定随身 U 盘
              </button>
              <button
                v-if="canManageDevice && !tpmReady && hasUsbKey && hasMasterPassword"
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openUsb', 'upgrade')"
              >
                <ArrowUpCircle :size="14" aria-hidden="true" />升级至随身 U 盘
              </button>
              <button
                v-if="canManageDevice && hasUsbKey"
                type="button"
                class="button danger-soft"
                :disabled="saving"
                @click="emit('openUsb', 'unbind')"
              >
                解绑 U 盘
              </button>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>优先级 3 · 兜底主密码</strong>
                <span class="secret-badge" :data-tone="hasMasterPassword ? 'warning' : 'neutral'">
                  {{ hasMasterPassword ? "已配置" : "未配置" }}
                </span>
              </div>
              <p class="secret-tier-desc">
                仅在无 TPM 2.0 且未绑定随身 U 盘时作为兜底加密方式；主密码遗忘无法重置或找回。
              </p>
            </div>
            <div class="secret-tier-actions">
              <span
                v-if="!tpmReady && !hasUsbKey && canSetPassword && !hasMasterPassword"
                class="secret-hint"
              >
                首次创建密钥时设置
              </span>
            </div>
          </div>
        </div>
      </article>

      <article class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <Download :size="16" aria-hidden="true" />
            <h2>加密恢复包备份与迁移</h2>
          </div>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>导出加密恢复包</strong>
              </div>
              <p class="secret-tier-desc">
                使用独立恢复密码导出个人文件夹与密钥快照（.mistyberryvault），跨设备恢复不依赖原硬件。
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canExport && canReveal"
                type="button"
                class="button"
                :disabled="saving || (!tpmReady && !hasUsbKey && !hasMasterPassword)"
                @click="emit('exportRecovery')"
              >
                <Download :size="14" aria-hidden="true" />导出恢复包
              </button>
              <span v-else class="secret-hint">需导出与查看权限</span>
            </div>
          </div>

          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>导入加密恢复包</strong>
              </div>
              <p class="secret-tier-desc">
                在根目录下新建恢复文件夹并用当前保护方式重新加密写入，不会覆盖已有密钥。
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                v-if="canCreate"
                type="button"
                class="button"
                :disabled="saving || !writable"
                @click="emit('restoreRecovery')"
              >
                <Upload :size="14" aria-hidden="true" />导入恢复包
              </button>
              <span v-else class="secret-hint">需新建权限</span>
            </div>
          </div>
        </div>
      </article>

      <article v-if="canReadSshSettings" class="secret-settings-card">
        <header class="secret-card-header">
          <div class="secret-card-heading">
            <Settings2 :size="16" aria-hidden="true" />
            <h2>OpenSSH CA 全局策略</h2>
          </div>
        </header>

        <div class="secret-tier-list">
          <div class="secret-tier-row">
            <div class="secret-tier-main">
              <div class="secret-tier-title">
                <strong>签发有效期、来源网段与审批策略</strong>
              </div>
              <p class="secret-tier-desc">
                管理分环境 OpenSSH 短期证书默认 TTL、最大 TTL、硬件 Step-Up 审批与来源 CIDR 约束。
              </p>
            </div>
            <div class="secret-tier-actions">
              <button
                type="button"
                class="button"
                :disabled="saving"
                @click="emit('openSshSettings')"
              >
                <Settings2 :size="14" aria-hidden="true" />CA 策略设置
              </button>
            </div>
          </div>
        </div>
      </article>
    </div>
  </section>
</template>
