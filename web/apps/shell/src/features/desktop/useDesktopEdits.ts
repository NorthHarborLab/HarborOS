import { computed, ref } from "vue";
import { cloneLayout, type DesktopLayout } from "./layout";
interface Snapshot {
  layout: DesktopLayout;
  pins: string[];
}
export function useDesktopEdits(options: { read(): Snapshot; write(value: Snapshot): void }) {
  const past = ref<Snapshot[]>([]),
    future = ref<Snapshot[]>([]);
  function snapshot(): Snapshot {
    const value = options.read();
    return { layout: cloneLayout(value.layout), pins: [...value.pins] };
  }
  function record() {
    past.value.push(snapshot());
    if (past.value.length > 30) past.value.shift();
    future.value = [];
  }
  function undo() {
    const value = past.value.pop();
    if (!value) return;
    future.value.push(snapshot());
    options.write(value);
  }
  function redo() {
    const value = future.value.pop();
    if (!value) return;
    past.value.push(snapshot());
    options.write(value);
  }
  function clear() {
    past.value = [];
    future.value = [];
  }
  return {
    record,
    undo,
    redo,
    clear,
    canUndo: computed(() => past.value.length > 0),
    canRedo: computed(() => future.value.length > 0),
  };
}
