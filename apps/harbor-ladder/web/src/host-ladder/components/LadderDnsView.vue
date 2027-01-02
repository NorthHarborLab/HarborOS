<script setup lang="ts">
import type { LadderState, LadderDnsPolicy } from "@mistyberry/desktop-sdk";
import { ref, computed, watch } from "vue";
import type { Client, Choice } from "../definitions/types";
import { networkText as net, type DnsPolicy } from "../network";
import { probe } from "../policy";
import DataGrid from "./DataGrid.vue";
import LadderDnsCache from "./LadderDnsCache.vue";
import { dnsText } from "../dnsCache";
const props = defineProps<{
  client: Client;
  state: LadderState;
  api: Client["hostLadder"];
  choices: Choice[];
  manage: boolean;
  network: boolean;
  busy: boolean;
  execute: (f: () => Promise<void>) => Promise<boolean>;
  elevated: <T>(action: () => Promise<T>) => Promise<T>;
}>();
const emit = defineEmits<{ edit: [index: number]; remove: [index: number] }>();
const tabs = ["rules", "cache", "native"] as const;
const tab = ref<(typeof tabs)[number]>("rules");
const host = ref(""),
  description = ref("");
const dns = computed<LadderDnsPolicy>(
  () =>
    props.state.policy.dnsPolicy ?? {
      servers: [props.state.policy.settings.resolver],
      bootstrap: [props.state.policy.settings.resolver],
      rules: [],
    },
);
watch([host, () => props.state.version], () => {
  description.value = "";
});
function test(live: boolean) {
  const req = { version: props.state.version, probe: probe("", host.value) };
  void props.execute(async () => {
    description.value = "";
    if (live) {
      const r = await props.elevated(() => props.api.dnsTest(req));
      description.value =
        r.description + " · " + r.addresses.join(", ") + " · " + r.elapsed + " ms";
    } else description.value = (await props.api.dnsPreview(req)).description;
  });
}
</script>
<template>
  <div class="row dns-nav">
    <div class="tabs">
      <button
        v-for="item in tabs"
        :key="item"
        :class="{ chosen: tab === item }"
        :aria-pressed="tab === item"
        :disabled="busy"
        @click="tab = item"
      >
        {{ dnsText(item) }}
      </button>
    </div>
    <button v-if="manage" class="button push" @click="emit('edit', -1)">配置 DNS</button>
  </div>
  <LadderDnsCache
    v-if="tab !== 'rules'"
    :key="tab"
    :client="client"
    :native="tab === 'native'"
    :manage="manage"
    :network="network"
    :running="state.runtime.running"
    :busy="busy"
    :execute="execute"
    :elevated="elevated"
  />
  <template v-else>
    <div class="dns-summary">
      <div>
        <small>内置解析 · 草稿</small
        ><strong>{{
          state.policy.settings.dns
            ? state.policy.settings.fakeIp
              ? "Fake-IP"
              : "真实 IP"
            : "关闭"
        }}</strong>
      </div>
      <div>
        <small>默认上游</small><strong>{{ dns.servers.join(" · ") }}</strong>
      </div>
      <div>
        <small>{{ net("nodes") }}</small
        ><strong>{{
          (dns as DnsPolicy).options?.nodes.join(" · ") || dns.bootstrap.join(" · ")
        }}</strong>
      </div>
    </div>
    <small v-if="(dns as DnsPolicy).options"
      >{{ net("cache") }} · {{ (dns as DnsPolicy).options?.cache.toUpperCase() }} ·
      {{ net("direct") }} {{ (dns as DnsPolicy).options?.direct.length }} · {{ net("fallback") }}
      {{ (dns as DnsPolicy).options?.fallback.length }} · {{ net("bypass") }}
      {{ (dns as DnsPolicy).options?.bypass.length }}</small
    >
    <div class="row subbar">
      <strong>域名解析规则</strong
      ><button v-if="manage" class="text-action push" @click="emit('edit', dns.rules.length)">
        添加解析规则
      </button>
    </div>
    <DataGrid
      title="匹配目标"
      filter=""
      :items="
        dns.rules.map((r, i) => ({
          id: String(i),
          index: i,
          name:
            r.kind + ' · ' + (state.policy.sets?.find((s) => s.id === r.value)?.name ?? r.value),
          detail: r.servers.join(' · '),
          status: choices.find((c) => c.value === r.outbound)?.label ?? r.outbound,
          actions: manage ? ['编辑', '移除'] : [],
        }))
      "
      @action="
        (name, row) => (name === '编辑' ? emit('edit', row.index) : emit('remove', row.index))
      "
    />
    <div class="dns-check">
      <div class="row">
        <input
          v-model.trim="host"
          :disabled="busy"
          placeholder="输入测试域名"
          aria-label="测试域名"
        /><button class="button" :disabled="busy || !host" @click="test(false)">离线预览</button>
        <button
          v-if="network"
          class="button primary"
          :disabled="busy || !host || !state.runtime.installed || !state.policy.settings.dns"
          @click="test(true)"
        >
          单次查询
        </button>
      </div>
      <strong v-if="description">{{ description }}</strong>
      <small
        >{{
          state.runtime.installed
            ? "单次查询临时使用 127.0.0.1:1053，返回真实 IP 后关闭。代理组测试使用首个有效成员。"
            : "尚未安装内核，当前可使用离线预览。"
        }}不会改变系统 DNS。</small
      >
    </div>
  </template>
</template>

<style scoped>
.dns-nav {
  flex-wrap: wrap;
  padding: 8px 16px;
}
.dns-nav .tabs {
  max-width: 100%;
  overflow: auto;
}
</style>
