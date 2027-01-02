<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from "vue";
import type { DesktopEventName } from "@mistyberry/desktop-sdk";
import type { DesktopClient, RecordResult } from "../definitions/types";
const props = defineProps<{ client: DesktopClient; record: RecordResult }>();
const active = ref(false);
const events = ["visibility", "session-ended", "storage-invalidated"] satisfies DesktopEventName[];
let stops: (() => void)[] = [];
function stop() {
  stops.forEach((stop) => stop());
  stops = [];
  active.value = false;
}
function start() {
  stop();
  stops = [
    ...events.map((name) =>
      props.client.on(name, (value) => props.record(`event.${name}`, "event", value)),
    ),
    props.client.theme.subscribe((value) => props.record("theme.subscribe", "event", value)),
    props.client.window.subscribeOpened((value) =>
      props.record("window.subscribeOpened", "event", value),
    ),
  ];
  active.value = true;
}
onMounted(start);
onBeforeUnmount(stop);
</script>
<template>
  <section class="event-strip">
    <div>
      <strong>通用事件监听：{{ active ? "已开启" : "已暂停" }}</strong>
      <p class="muted">
        切换窗口观察 visibility；修改存储观察
        storage-invalidated；切换桌面主题、打开自身传参或结束会话均记录真实事件。
      </p>
    </div>
    <button type="button" class="secondary" @click="active ? stop() : start()">
      {{ active ? "暂停事件监听" : "恢复事件监听" }}
    </button>
  </section>
</template>
