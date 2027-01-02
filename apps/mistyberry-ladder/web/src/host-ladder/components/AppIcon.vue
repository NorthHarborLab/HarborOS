<script setup lang="ts">
import { computed } from "vue";
import { AppWindow } from "lucide-vue-next";
import { Icon } from "@iconify/vue/offline";
import chrome from "@iconify-icons/logos/chrome";
import firefox from "@iconify-icons/logos/firefox";
import telegram from "@iconify-icons/logos/telegram";
import code from "@iconify-icons/logos/visual-studio-code";
import spotify from "@iconify-icons/logos/spotify-icon";
import discord from "@iconify-icons/logos/discord-icon";
import git from "@iconify-icons/logos/git-icon";
import steam from "@iconify-icons/logos/steam";
import python from "@iconify-icons/logos/python";
import node from "@iconify-icons/logos/nodejs-icon";
const props = withDefaults(defineProps<{ name: string; size?: number }>(), { size: 28 });
const icons = { chrome, firefox, telegram, code, spotify, discord, git, steam, python, node };
const icon = computed(
  () =>
    Object.entries(icons).find(
      ([key]) =>
        props.name.toLowerCase().includes(key) &&
        !(key === "code" && props.name.toLowerCase().includes("codex")),
    )?.[1],
);
</script>
<template>
  <Icon
    v-if="icon"
    :icon="icon"
    :class="{ 'steam-logo': icon === steam }"
    :width="size"
    :height="size"
  /><AppWindow v-else class="app-placeholder" :size="size" />
</template>
