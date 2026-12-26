<script setup lang="ts">
import { computed } from 'vue'
import { Map, Package, Sparkles, Image, Database, Shirt, Box, Cpu } from 'lucide-vue-next'
import { useAppStore, type DownloadChannel } from '../stores/appStore'
import VanillaVersionsChannel from '../components/discover/VanillaVersionsChannel.vue'
import SkinGalleryChannel from '../components/discover/SkinGalleryChannel.vue'
import ResourceSearchChannel from '../components/discover/ResourceSearchChannel.vue'
import MapsChannel from '../components/discover/MapsChannel.vue'
const emit = defineEmits<{ (e: 'open-import'): void }>()
const store = useAppStore()

const channel = computed({
  get: () => store.downloadChannel,
  set: (v: DownloadChannel) => { store.downloadChannel = v }
})

const channelTabs: { id: DownloadChannel; label: string; icon: import("vue").Component }[] = [
  { id: 'vanilla', label: '原版游戏', icon: Cpu },
  { id: 'mod', label: 'Mod 模组', icon: Box },
  { id: 'modpack', label: '整合包', icon: Package },
  { id: 'datapack', label: '数据包', icon: Database },
  { id: 'resourcepack', label: '资源包', icon: Image },
  { id: 'shader', label: '光影包', icon: Sparkles },
  { id: 'map', label: '地图', icon: Map },
  { id: 'skin', label: '玩家皮肤', icon: Shirt }
]

</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1220px] mx-auto space-y-4">
      <!-- TOP HORIZONTAL FLOATING CHANNEL RIBBON (Zero Cramped Left Sidebar!) -->
      <div class="flex items-center justify-between gap-4 flex-wrap">
        <div
          class="inline-flex flex-wrap items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <button
            v-for="tab in channelTabs"
            :key="tab.id"
            @click="channel = tab.id"
            class="h-8 px-3.5 rounded-full text-xs font-medium flex items-center gap-1.5 transition-all duration-200 hover:bg-[var(--bg-hover)]"
            :style="channel === tab.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <component :is="tab.icon" class="w-3.5 h-3.5" />
            <span>{{ tab.label }}</span>
          </button>
        </div>

        <div v-if="store.activeInstance" class="tag-badge py-1.5 px-3.5 text-xs">
          目标实例：<b style="color: var(--text-primary);">{{ store.activeInstance.name }}</b>
          <span class="ml-1 opacity-75">({{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }})</span>
        </div>
      </div>

      <VanillaVersionsChannel v-if="channel === 'vanilla'" />
      <SkinGalleryChannel v-else-if="channel === 'skin'" />
      <MapsChannel v-else-if="channel === 'map'" />
      <ResourceSearchChannel v-else @open-import="emit('open-import')" />
    </div>
  </div>
</template>
