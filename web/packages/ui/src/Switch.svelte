<script lang="ts">
  interface Props {
    checked: boolean;
    label?: string;
    disabled?: boolean;
    onchange?: (next: boolean) => void;
  }

  let { checked = $bindable(false), label = "", disabled = false, onchange }: Props = $props();

  function handleChange(event: Event) {
    const target = event.currentTarget as HTMLInputElement;
    checked = target.checked;
    onchange?.(checked);
  }
</script>

<label class={["harbor-switch", { disabled }]}>
  <input type="checkbox" {checked} {disabled} onchange={handleChange} />
  {#if label}
    <span class="switch-label">{label}</span>
  {/if}
</label>

<style>
  .harbor-switch {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    cursor: pointer;
    user-select: none;
    white-space: nowrap;
  }

  .harbor-switch.disabled {
    opacity: 0.5;
    cursor: not-allowed;
  }

  .harbor-switch input {
    width: 18px;
    height: 18px;
    margin: 0;
    flex: none;
    border-radius: 3px;
  }

  .switch-label {
    font-size: 13px;
    color: var(--text);
    white-space: nowrap;
  }
</style>
