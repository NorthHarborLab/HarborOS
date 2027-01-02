<script setup lang="ts">
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import type { ToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { onMounted, ref, watch } from "vue";

const props = defineProps<{ notice?: ToastFeedback }>();
const emit = defineEmits<{ dismiss: [] }>();
const portal = ref<HTMLElement>();
let mounted = false;

onMounted(() => {
  mounted = true;
  sync(props.notice);
});
watch(() => props.notice, sync);

function sync(notice?: ToastFeedback): void {
  if (!mounted || !portal.value) return;
  if (notice && !portal.value.matches(":popover-open")) portal.value.showPopover();
  if (!notice && portal.value.matches(":popover-open")) portal.value.hidePopover();
}
</script>

<template>
  <aside ref="portal" class="notification-toast-portal" popover="manual">
    <FeedbackToast :notice="notice" @dismiss="emit('dismiss')" />
  </aside>
</template>
