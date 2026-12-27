import { test } from "node:test";
import assert from "node:assert/strict";
import { inspectMessages, addedMessages } from "./check-ui-messages.mjs";

test("tracks visible text and prompts, preserving translations and comments", () => {
  const messages = inspectMessages(
    "App.vue",
    `
    <script setup lang="ts">
      // alert("仅注释")
      notify("已保存");
      const dictionary = { "zh-CN": "文件" };
    </script>
    <template><button title="确认">执行</button>{{ t("title") }}</template>
  `,
  );
  assert.deepEqual(messages.map((x) => x.kind).sort(), ["notify", "text", "title"]);
  assert.equal(addedMessages(messages, [...messages, messages[0]]).length, 1);
  assert.equal(
    addedMessages(
      messages,
      messages.map((x) => ({ ...x, line: x.line + 5 })),
    ).length,
    0,
  );
});
