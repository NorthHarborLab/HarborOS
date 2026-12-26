<script setup lang="ts">
import { AlertTriangle, Ban, CircleCheck, ListChecks } from "lucide-vue-next";
import { computed } from "vue";
import { SCENARIO_PRESETS } from "../definitions/constants";
import type { BuiltPresetOutcome } from "../definitions/presets";
import type { ScenarioPresetId, ScenarioPresetParams } from "../definitions/types";

const props = defineProps<{
  presetId: ScenarioPresetId;
  previewOutcome: BuiltPresetOutcome;
  params: ScenarioPresetParams;
}>();

const emit = defineEmits<{
  "update:presetId": [value: ScenarioPresetId];
  "update:params": [value: ScenarioPresetParams];
}>();

const activeMeta = computed(
  () => SCENARIO_PRESETS.find((item) => item.id === props.presetId) ?? SCENARIO_PRESETS[0]!,
);

function patchParam<K extends keyof ScenarioPresetParams>(
  key: K,
  value: ScenarioPresetParams[K],
): void {
  emit("update:params", {
    ...props.params,
    [key]: value,
  });
}
</script>

<template>
  <div class="hf-preset-layout">
    <div class="hf-preset-cards" role="group" aria-label="常用模板">
      <button
        v-for="item in SCENARIO_PRESETS"
        :key="item.id"
        type="button"
        class="hf-preset-card"
        :class="{ active: presetId === item.id }"
        :aria-pressed="presetId === item.id"
        :data-testid="`preset-card-${item.id}`"
        @click="emit('update:presetId', item.id)"
      >
        {{ item.shortLabel }}
      </button>
    </div>
    <p class="hf-section-hint">{{ activeMeta.description }}</p>
    <div v-if="presetId === 'docker-user-restrict'" class="hf-alert-banner info">
      Docker 规则链由系统维护，仅可预览，无法加入草稿。
    </div>
    <section
      v-if="presetId === 'subnet-port'"
      class="hf-preset-form-box"
      aria-label="内网网段与端口参数"
    >
      <div class="hf-form-grid">
        <label class="field">
          <span>允许访问的内网 / VPN 网段 (CIDR)</span>
          <input
            :value="params.subnetCidr"
            placeholder="例如 10.99.0.0/24 或 192.168.1.0/24"
            data-testid="preset-subnet-cidr"
            @input="patchParam('subnetCidr', ($event.target as HTMLInputElement).value)"
          />
          <small>支持单个固定 IP（如 10.99.0.5）或子网掩码段</small>
        </label>

        <label class="field">
          <span>受保护的服务端口号</span>
          <input
            :value="params.targetPort"
            placeholder="例如 5432、6379 或 8000:8010"
            data-testid="preset-target-port"
            @input="patchParam('targetPort', ($event.target as HTMLInputElement).value)"
          />
          <small>支持单端口、逗号分隔多端口或冒号区间</small>
        </label>

        <label class="field">
          <span>传输协议</span>
          <select
            :value="params.protocol"
            @change="
              patchParam('protocol', ($event.target as HTMLSelectElement).value as 'tcp' | 'udp')
            "
          >
            <option value="tcp">TCP 协议（Web / 数据库 / 缓存）</option>
            <option value="udp">UDP 协议（DNS / WireGuard / 语音）</option>
          </select>
        </label>

        <div class="field">
          <span>公网隔离策略</span>
          <label class="square-switch-row">
            <input
              type="checkbox"
              class="square-switch-input"
              :checked="params.dropOtherSources"
              @change="patchParam('dropOtherSources', ($event.target as HTMLInputElement).checked)"
            />
            <strong>{{ params.dropOtherSources ? "已开启" : "已关闭" }}</strong>
            <span class="hf-muted">同时追加“丢弃其余非内网来源访问该端口”</span>
          </label>
        </div>
      </div>
    </section>

    <section
      v-else-if="presetId === 'block-ip'"
      class="hf-preset-form-box"
      aria-label="封禁可疑 IP 参数"
    >
      <div class="hf-form-grid">
        <label class="field">
          <span>需要封禁的可疑 IP 或攻击网段</span>
          <input
            :value="params.suspiciousSource"
            placeholder="例如 203.0.113.45 或 198.51.100.0/24"
            data-testid="preset-suspicious-source"
            @input="patchParam('suspiciousSource', ($event.target as HTMLInputElement).value)"
          />
          <small>在入站规则首位丢弃匹配的请求</small>
        </label>

        <label class="field">
          <span>仅封禁指定 TCP 端口（可选）</span>
          <input
            :value="params.suspiciousPorts"
            placeholder="留空禁行全部协议和端口"
            @input="patchParam('suspiciousPorts', ($event.target as HTMLInputElement).value)"
          />
          <small>填写端口时仅匹配 TCP</small>
        </label>
      </div>
    </section>

    <section
      v-else-if="presetId === 'docker-user-restrict'"
      class="hf-preset-form-box"
      aria-label="Docker 映射端口防护参数"
    >
      <div class="hf-form-grid">
        <label class="field">
          <span>允许直连容器的受信内网 / VPN 网段</span>
          <input
            :value="params.dockerAllowedSubnet"
            placeholder="例如 10.99.0.0/24"
            data-testid="preset-docker-subnet"
            @input="patchParam('dockerAllowedSubnet', ($event.target as HTMLInputElement).value)"
          />
          <small>该网段与本机已建立连接的数据回包将正常放行</small>
        </label>

        <label class="field">
          <span>公网入站网卡名（可选）</span>
          <input
            :value="params.dockerExternalInterface"
            placeholder="例如 eth0（留空则按非受信网段拦截）"
            @input="
              patchParam('dockerExternalInterface', ($event.target as HTMLInputElement).value)
            "
          />
          <small>指定公网网卡可避免误伤本机 docker0 / br-* 容器互访流量</small>
        </label>

        <label class="field span-two">
          <span>限制的容器映射端口（可选）</span>
          <input
            :value="params.dockerContainerPorts"
            placeholder="留空表示保护全部 -p 映射端口，或输入如 3306,6379,9000"
            @input="patchParam('dockerContainerPorts', ($event.target as HTMLInputElement).value)"
          />
        </label>
      </div>
    </section>

    <div v-if="previewOutcome.validationError" class="hf-alert-banner danger" role="alert">
      <AlertTriangle :size="16" />
      <span>{{ previewOutcome.validationError }}</span>
    </div>

    <section v-else class="hf-preview-card" aria-label="模板效果预览">
      <div class="hf-preview-card-head">
        <ListChecks :size="14" />
        <strong
          >{{ activeMeta.targetChain }} ·
          {{ activeMeta.placement === "prepend" ? "置顶" : "追加至末尾" }}（共
          {{ previewOutcome.rules.length }} 条）</strong
        >
      </div>
      <ul class="hf-preview-rule-list">
        <li v-for="(rule, index) in previewOutcome.rules" :key="index">
          <CircleCheck v-if="rule.target === 'ACCEPT'" data-kind="allow" :size="16" /><Ban
            v-else
            data-kind="block"
            :size="16"
          />
          <div class="hf-preview-rule-copy">
            <span>{{ rule.humanSummary }}</span>
            <code class="hf-mono">{{ rule.rawSpec }}</code>
          </div>
        </li>
      </ul>
    </section>
  </div>
</template>
