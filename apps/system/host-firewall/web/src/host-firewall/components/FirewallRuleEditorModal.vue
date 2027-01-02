<script setup lang="ts">
import type { DesktopHostFirewallProtocol, DesktopHostFirewallTarget } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ChevronRight, ShieldCheck, Ban, CircleCheck, Layers, Settings2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import {
  createDefaultScenarioParams,
  CONNTRACK_STATE_OPTIONS,
  PROTOCOL_OPTIONS,
  SERVICE_PRESET_OPTIONS,
  TARGET_OPTIONS,
} from "../definitions/constants";
import {
  buildClientHumanSummary,
  compilePreviewRawSpec,
  composeAddressByMode,
  validateRuleEditorForm,
} from "../definitions/formatters";
import type {
  FirewallChainDraft,
  ScenarioPresetId,
  ScenarioPresetParams,
  RuleEditorFormModel,
  RulePlacement,
  RuleSourceMode,
  ServicePresetKey,
} from "../definitions/types";

import FirewallPresetFields from "./FirewallPresetFields.vue";
import { buildScenarioPresetRules } from "../definitions/presets";
const props = defineProps<{
  open: boolean;
  startWithTemplate: boolean;
  disabled: boolean;
  chains: FirewallChainDraft[];
  creating: boolean;
  busy?: boolean;
  modelValue: RuleEditorFormModel;
}>();

const emit = defineEmits<{
  "update:modelValue": [value: RuleEditorFormModel];
  reset: [];
  cancel: [];
  submit: [];
  preset: [id: ScenarioPresetId, params: ScenarioPresetParams];
}>();

const templateMode = ref(false);
const presetId = ref<ScenarioPresetId>("web-services");
const params = ref(createDefaultScenarioParams());
const outcome = computed(() => buildScenarioPresetRules(presetId.value, params.value));
function writable(name: string) {
  return props.chains.some((c) => c.name === name && c.draftEditable);
}
function resetMode() {
  templateMode.value = props.creating && props.startWithTemplate;
  presetId.value = "web-services";
  params.value = createDefaultScenarioParams();
  showRawSyntax.value = false;
}
function reset() {
  emit("reset");
  resetMode();
}
function confirm() {
  if (blocked.value) return;
  if (templateMode.value) emit("preset", presetId.value, params.value);
  else emit("submit");
}
const showAdvanced = ref(false);
const showRawSyntax = ref(false);

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      resetMode();
      showAdvanced.value = Boolean(
        props.modelValue.inInterface ||
        props.modelValue.outInterface ||
        props.modelValue.sourcePorts ||
        props.modelValue.destinationMode !== "any" ||
        props.modelValue.connectionStates.length > 0,
      );
      showRawSyntax.value = false;
    }
  },
);

const errors = computed(() => validateRuleEditorForm(props.modelValue));
const hasErrors = computed(() => Object.keys(errors.value).length > 0);

const blocked = computed(
  () =>
    props.disabled ||
    (templateMode.value
      ? Boolean(outcome.value.validationError) || !writable(outcome.value.targetChain)
      : hasErrors.value || !writable(props.modelValue.chain)),
);
const actionDescription = computed(
  () => TARGET_OPTIONS.find((item) => item.value === props.modelValue.target)?.description,
);
const activeServicePreset = computed(() =>
  SERVICE_PRESET_OPTIONS.find((item) => item.key === props.modelValue.servicePreset),
);

const showPortInputs = computed(
  () =>
    props.modelValue.servicePreset !== "all-traffic" &&
    props.modelValue.servicePreset !== "icmp-ping",
);

const previewSpecInput = computed(() => ({
  chain: props.modelValue.chain,
  target: props.modelValue.target,
  protocol: props.modelValue.protocol,
  source: composeAddressByMode(props.modelValue.sourceMode, props.modelValue.sourceAddress),
  destination: composeAddressByMode(
    props.modelValue.destinationMode,
    props.modelValue.destinationAddress,
  ),
  inInterface: props.modelValue.chain === "OUTPUT" ? null : props.modelValue.inInterface || null,
  outInterface: props.modelValue.chain === "INPUT" ? null : props.modelValue.outInterface || null,
  sourcePorts:
    props.modelValue.protocol === "tcp" || props.modelValue.protocol === "udp"
      ? props.modelValue.sourcePorts || null
      : null,
  destinationPorts:
    props.modelValue.protocol === "tcp" || props.modelValue.protocol === "udp"
      ? props.modelValue.destinationPorts || null
      : null,
  connectionStates: props.modelValue.connectionStates,
  comment: props.modelValue.comment || null,
}));

const liveHumanSummary = computed(() => buildClientHumanSummary(previewSpecInput.value));
const liveRawCommand = computed(() => compilePreviewRawSpec(previewSpecInput.value));

function patch<K extends keyof RuleEditorFormModel>(key: K, value: RuleEditorFormModel[K]): void {
  emit("update:modelValue", {
    ...props.modelValue,
    [key]: value,
  });
}

function handleServicePresetChange(nextKey: ServicePresetKey): void {
  const preset = SERVICE_PRESET_OPTIONS.find((item) => item.key === nextKey);
  if (!preset) return;
  if (nextKey === "custom") {
    emit("update:modelValue", {
      ...props.modelValue,
      servicePreset: "custom",
      protocol:
        props.modelValue.protocol === "tcp" || props.modelValue.protocol === "udp"
          ? props.modelValue.protocol
          : "tcp",
    });
    return;
  }
  emit("update:modelValue", {
    ...props.modelValue,
    allPorts: false,
    servicePreset: nextKey,
    protocol: preset.protocol,
    sourcePorts:
      preset.protocol === "tcp" || preset.protocol === "udp" ? props.modelValue.sourcePorts : "",
    destinationPorts: preset.ports,
  });
}

function handleProtocolChange(protocol: DesktopHostFirewallProtocol): void {
  const clearPorts = protocol !== "tcp" && protocol !== "udp";
  emit("update:modelValue", {
    ...props.modelValue,
    protocol,
    servicePreset:
      protocol === "icmp" ? "icmp-ping" : protocol === "all" ? "all-traffic" : "custom",
    allPorts: false,
    destinationPorts: clearPorts ? "" : props.modelValue.destinationPorts,
    sourcePorts: clearPorts ? "" : props.modelValue.sourcePorts,
  });
}

function handleSourceModeChange(mode: RuleSourceMode): void {
  emit("update:modelValue", {
    ...props.modelValue,
    sourceMode: mode,
    sourceAddress: mode === "any" ? "" : props.modelValue.sourceAddress,
  });
}

function handleDestinationModeChange(mode: RuleSourceMode): void {
  emit("update:modelValue", {
    ...props.modelValue,
    destinationMode: mode,
    destinationAddress: mode === "any" ? "" : props.modelValue.destinationAddress,
  });
}

function toggleConnectionState(stateValue: string, checked: boolean): void {
  const set = new Set(props.modelValue.connectionStates);
  if (checked) set.add(stateValue);
  else set.delete(stateValue);
  patch("connectionStates", Array.from(set));
}
</script>

<template>
  <FormModal
    :open="open"
    class="hf-wide-modal"
    :title="creating ? '新增规则' : '编辑规则'"
    :busy="busy"
    :confirm-disabled="blocked"
    :confirm-text="creating ? '加入草稿' : '更新草稿'"
    :draft-error="templateMode ? outcome.validationError : undefined"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="confirm"
  >
    <div v-if="creating" class="fw-filters fw-mode" role="group" aria-label="新增方式">
      <button
        type="button"
        :aria-pressed="templateMode"
        data-testid="open-preset-wizard"
        @click="templateMode = true"
      >
        <Layers :size="16" />使用模板
      </button>
      <button type="button" :aria-pressed="!templateMode" @click="templateMode = false">
        <Settings2 :size="16" />手动配置
      </button>
    </div>
    <FirewallPresetFields
      v-if="templateMode"
      :preview-outcome="outcome"
      v-model:preset-id="presetId"
      v-model:params="params"
    />
    <div v-else class="hf-rule-form-stack">
      <div class="hf-live-summary-card" role="status">
        <ShieldCheck v-if="modelValue.target === 'ACCEPT'" :size="16" /><Ban
          v-else
          data-kind="block"
          :size="16"
        />
        <div class="hf-live-summary-copy">
          <span>规则预览</span>
          <strong>{{ hasErrors ? "请补全匹配条件后查看规则效果" : liveHumanSummary }}</strong>
        </div>
      </div>

      <div class="hf-form-grid">
        <label class="field">
          <span>方向</span>
          <select
            :value="modelValue.chain"
            aria-label="所属规则链"
            @change="
              patch(
                'chain',
                ($event.target as HTMLSelectElement).value as 'INPUT' | 'DOCKER-USER' | 'OUTPUT',
              )
            "
          >
            <option v-if="writable('INPUT')" value="INPUT">入站规则 (INPUT)</option>

            <option v-if="writable('OUTPUT')" value="OUTPUT">出站规则 (OUTPUT)</option>
          </select>
        </label>

        <div class="field">
          <span>执行动作</span>
          <div
            class="fw-choice"
            role="group"
            aria-label="执行动作"
            data-testid="rule-target-select"
          >
            <button
              type="button"
              data-kind="allow"
              :aria-pressed="modelValue.target === 'ACCEPT'"
              @click="patch('target', 'ACCEPT')"
            >
              <CircleCheck :size="16" />放行
            </button>
            <button
              type="button"
              data-kind="block"
              :aria-pressed="modelValue.target !== 'ACCEPT'"
              @click="patch('target', 'DROP')"
            >
              <Ban :size="16" />禁行
            </button>
          </div>
          <select
            v-if="modelValue.target !== 'ACCEPT'"
            aria-label="禁行方式"
            :value="modelValue.target"
            @change="
              patch(
                'target',
                ($event.target as HTMLSelectElement).value as DesktopHostFirewallTarget,
              )
            "
          >
            <option value="DROP">静默丢弃 (DROP)</option>
            <option value="REJECT">拒绝并通知 (REJECT)</option>
          </select>
          <small>{{ actionDescription }}</small>
        </div>
        <label class="field">
          <span>常用服务预设</span>
          <select
            :value="modelValue.servicePreset"
            aria-label="常用服务预设"
            data-testid="rule-service-preset"
            @change="
              handleServicePresetChange(
                ($event.target as HTMLSelectElement).value as ServicePresetKey,
              )
            "
          >
            <option v-for="preset in SERVICE_PRESET_OPTIONS" :key="preset.key" :value="preset.key">
              {{ preset.label }}
            </option>
          </select>
          <small>{{ activeServicePreset?.hint }}</small>
        </label>

        <label class="field">
          <span>传输协议</span>
          <select
            :value="modelValue.protocol"
            aria-label="传输协议"
            @change="
              handleProtocolChange(
                ($event.target as HTMLSelectElement).value as DesktopHostFirewallProtocol,
              )
            "
          >
            <option v-for="proto in PROTOCOL_OPTIONS" :key="proto.value" :value="proto.value">
              {{ proto.label }}
            </option>
          </select>
        </label>

        <div v-if="showPortInputs" class="field">
          <div class="fw-line">
            目标端口
            <label class="square-switch-row">
              <input
                type="checkbox"
                :checked="modelValue.allPorts"
                @change="
                  emit('update:modelValue', {
                    ...modelValue,
                    servicePreset: 'custom',
                    allPorts: ($event.target as HTMLInputElement).checked,
                    destinationPorts: '',
                  })
                "
              />
              <span>全部端口</span>
            </label>
          </div>
          <input
            :value="modelValue.destinationPorts"
            :disabled="modelValue.allPorts"
            aria-label="目标端口号"
            placeholder="例如 80、80,443 或区间 8000:8010"
            data-testid="rule-destination-ports"
            @input="
              emit('update:modelValue', {
                ...modelValue,
                servicePreset: 'custom',
                destinationPorts: ($event.target as HTMLInputElement).value,
              })
            "
          />
          <small v-if="errors.destinationPorts" class="hf-field-error" role="alert">
            {{ errors.destinationPorts }}
          </small>
        </div>

        <label v-if="creating" class="field">
          <span>匹配顺序</span>
          <select
            :value="modelValue.placement"
            aria-label="插入优先级位置"
            @change="
              patch('placement', ($event.target as HTMLSelectElement).value as RulePlacement)
            "
          >
            <option value="append">追加到当前链末尾（常规放行推荐）</option>
            <option value="prepend">置顶插入第 1 位（紧急封禁 IP 推荐）</option>
          </select>
        </label>

        <label class="field">
          <span>访问来源范围</span>
          <select
            :value="modelValue.sourceMode"
            aria-label="访问来源范围"
            data-testid="rule-source-mode"
            @change="
              handleSourceModeChange(($event.target as HTMLSelectElement).value as RuleSourceMode)
            "
          >
            <option value="any">所有来源（不限客户端 IP / 0.0.0.0/0）</option>
            <option value="specific">仅限指定 IP 或内网/VPN 网段</option>
            <option value="except">排除指定 IP 或网段（其余全部匹配）</option>
          </select>
        </label>

        <label v-if="modelValue.sourceMode !== 'any'" class="field">
          <span>来源 IP 地址或 CIDR 网段</span>
          <input
            :value="modelValue.sourceAddress"
            aria-label="来源 IP 地址或网段"
            placeholder="例如 10.99.0.5 或 10.99.0.0/24"
            data-testid="rule-source-address"
            @input="patch('sourceAddress', ($event.target as HTMLInputElement).value)"
          />
          <small v-if="errors.sourceAddress" class="hf-field-error" role="alert">
            {{ errors.sourceAddress }}
          </small>
          <small v-else>支持单个 IPv4/IPv6 地址或带掩码长度的子网网段</small>
        </label>

        <label class="field span-two">
          <span>规则名称（备注）</span>
          <input
            :value="modelValue.comment"
            aria-label="备注说明"
            maxlength="200"
            placeholder="例如：放行办公 VPN 访问数据库 / 临时封禁异常爬虫 IP"
            data-testid="rule-comment-input"
            @input="patch('comment', ($event.target as HTMLInputElement).value)"
          />
          <small v-if="errors.comment" class="hf-field-error" role="alert">
            {{ errors.comment }}
          </small>
        </label>
      </div>

      <div class="hf-collapse-box">
        <button
          type="button"
          class="hf-collapse-toggle"
          :aria-expanded="showAdvanced"
          @click="showAdvanced = !showAdvanced"
        >
          <ChevronRight :size="16" :class="{ rotated: showAdvanced }" />
          <span>高级设置 · 网卡、连接状态与目标地址</span>
        </button>

        <div v-show="showAdvanced" class="hf-collapse-body hf-form-grid">
          <label v-if="modelValue.chain !== 'OUTPUT'" class="field">
            <span>入站网卡接口 (-i)</span>
            <input
              :value="modelValue.inInterface"
              placeholder="例如 lo、eth0、wg0（留空不限网卡）"
              @input="patch('inInterface', ($event.target as HTMLInputElement).value)"
            />
            <small v-if="errors.inInterface" class="hf-field-error" role="alert">
              {{ errors.inInterface }}
            </small>
          </label>

          <label v-if="modelValue.chain !== 'INPUT'" class="field">
            <span>出站网卡接口 (-o)</span>
            <input
              :value="modelValue.outInterface"
              placeholder="例如 eth0、docker0（留空不限网卡）"
              @input="patch('outInterface', ($event.target as HTMLInputElement).value)"
            />
            <small v-if="errors.outInterface" class="hf-field-error" role="alert">
              {{ errors.outInterface }}
            </small>
          </label>

          <label
            v-if="modelValue.protocol === 'tcp' || modelValue.protocol === 'udp'"
            class="field"
          >
            <span>限制源端口 (--sport，极少需要)</span>
            <input
              :value="modelValue.sourcePorts"
              placeholder="留空不限客户端随机源端口"
              @input="patch('sourcePorts', ($event.target as HTMLInputElement).value)"
            />
            <small v-if="errors.sourcePorts" class="hf-field-error" role="alert">
              {{ errors.sourcePorts }}
            </small>
          </label>

          <label class="field">
            <span>目标地址过滤 (-d)</span>
            <select
              :value="modelValue.destinationMode"
              @change="
                handleDestinationModeChange(
                  ($event.target as HTMLSelectElement).value as RuleSourceMode,
                )
              "
            >
              <option value="any">不限目标地址</option>
              <option value="specific">指定目标 IP 或网段</option>
              <option value="except">排除指定目标 IP 或网段</option>
            </select>
          </label>

          <label v-if="modelValue.destinationMode !== 'any'" class="field">
            <span>目标 IP 或 CIDR 网段</span>
            <input
              :value="modelValue.destinationAddress"
              placeholder="例如 10.99.0.5"
              @input="patch('destinationAddress', ($event.target as HTMLInputElement).value)"
            />
            <small v-if="errors.destinationAddress" class="hf-field-error" role="alert">
              {{ errors.destinationAddress }}
            </small>
          </label>

          <div class="field span-two">
            <span>连接跟踪状态匹配 (conntrack)</span>
            <div class="hf-checkbox-group">
              <label
                v-for="ct in CONNTRACK_STATE_OPTIONS"
                :key="ct.value"
                class="square-switch-row"
              >
                <input
                  type="checkbox"
                  class="square-switch-input"
                  :checked="modelValue.connectionStates.includes(ct.value)"
                  @change="
                    toggleConnectionState(ct.value, ($event.target as HTMLInputElement).checked)
                  "
                />
                <strong>{{ ct.label }}</strong>
              </label>
            </div>
          </div>
        </div>
      </div>

      <div class="hf-collapse-box">
        <button
          type="button"
          class="hf-collapse-toggle"
          :aria-expanded="showRawSyntax"
          data-testid="toggle-raw-iptables"
          @click="showRawSyntax = !showRawSyntax"
        >
          <ChevronRight :size="16" :class="{ rotated: showRawSyntax }" />
          <span>查看 iptables 规则定义</span>
        </button>

        <div v-show="showRawSyntax" class="hf-collapse-body">
          <pre class="hf-code-block hf-mono" data-testid="raw-iptables-preview">{{
            liveRawCommand
          }}</pre>
        </div>
      </div>
    </div>
    <p class="fw-note" role="status">
      {{
        disabled
          ? "状态已变化，请关闭弹窗并刷新规则。"
          : "草稿不会立即生效。请核对规则顺序，预检后再应用。"
      }}
    </p>
  </FormModal>
</template>
