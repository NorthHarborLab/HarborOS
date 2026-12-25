<script lang="ts">
import { computed, defineComponent, h } from "vue";
import { chatMarkdown } from "../helpers/chatMarkdown";

export default defineComponent({
  props: { content: { type: String, required: true } },
  emits: { "copy-code": (text: string) => typeof text === "string" },
  setup(props, { emit }) {
    const body = computed(() => chatMarkdown(props.content, (text) => emit("copy-code", text)));
    return () => h("div", { class: "dw-markdown-body" }, body.value);
  },
});
</script>
