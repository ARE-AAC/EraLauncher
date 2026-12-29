<script setup lang="ts">
import { computed, watch, onActivated, onDeactivated, ref } from 'vue'
import { Map, Package, Sparkles, Image, Database, Shirt, Box, Cpu, Archive } from 'lucide-vue-next'
import { useAppStore, type DownloadChannel } from '../stores/appStore'
import { t } from '../i18n'
import VanillaVersionsChannel from '../components/discover/VanillaVersionsChannel.vue'
import SkinGalleryChannel from '../components/discover/SkinGalleryChannel.vue'
import ResourceSearchChannel from '../components/discover/ResourceSearchChannel.vue'
import MapsChannel from '../components/discover/MapsChannel.vue'
import ResourceVaultPanel from '../components/vault/ResourceVaultPanel.vue'

defineOptions({ name: 'DiscoverView' })

const emit = defineEmits<{ (e: 'open-import'): void }>()
const store = useAppStore()
const scroller = ref<HTMLElement | null>(null)
let savedScrollTop = 0
watch(() => store.activeInstance?.id, () => {
  savedScrollTop = 0
  if (scroller.value) scroller.value.scrollTop = 0
})

onDeactivated(() => {
  if (scroller.value) savedScrollTop = scroller.value.scrollTop
})
onActivated(() => {
  if (scroller.value && savedScrollTop > 0) scroller.value.scrollTop = savedScrollTop
})

const channel = computed({
  get: () => store.downloadChannel,
  set: (v: DownloadChannel) => { store.downloadChannel = v }
})

const channelTabs = computed<{ id: DownloadChannel; label: string; icon: import('vue').Component }[]>(() => [
  { id: 'vanilla', label: t('discover.vanilla'), icon: Cpu },
  { id: 'mod', label: t('discover.mod'), icon: Box },
  { id: 'modpack', label: t('discover.modpack'), icon: Package },
  { id: 'datapack', label: t('discover.datapack'), icon: Database },
  { id: 'resourcepack', label: t('discover.resourcepack'), icon: Image },
  { id: 'shader', label: t('discover.shader'), icon: Sparkles },
  { id: 'map', label: t('discover.map'), icon: Map },
  { id: 'skin', label: t('discover.skin'), icon: Shirt },
  { id: 'vault', label: t('discover.vault'), icon: Archive }
])
</script>

<template>
  <div ref="scroller" class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1480px] mx-auto space-y-4">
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
          {{ t('discover.targetInstance') }}<b style="color: var(--text-primary);">{{ store.activeInstance.name }}</b>
          <span class="ml-1 opacity-75">({{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }})</span>
        </div>
      </div>

      <KeepAlive>
        <VanillaVersionsChannel v-if="channel === 'vanilla'" key="vanilla" />
        <SkinGalleryChannel v-else-if="channel === 'skin'" key="skin" />
        <MapsChannel v-else-if="channel === 'map'" key="map" />
        <ResourceVaultPanel v-else-if="channel === 'vault'" key="vault" />
        <ResourceSearchChannel v-else key="resource" @open-import="emit('open-import')" />
      </KeepAlive>
    </div>
  </div>
</template>
