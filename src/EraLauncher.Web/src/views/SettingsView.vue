<script setup lang="ts">
import { useSettings } from '../components/settings/useSettings'
import { ref } from 'vue'
import { Cpu, Globe, Palette, ShieldCheck, Save, Download } from 'lucide-vue-next'
import GameLaunchSettings from '../components/settings/GameLaunchSettings.vue'
import DownloadMirrorSettings from '../components/settings/DownloadMirrorSettings.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import TranslationSettings from '../components/settings/TranslationSettings.vue'
import SystemAboutSettings from '../components/settings/SystemAboutSettings.vue'
const { save } = useSettings()
const sec = ref<'game' | 'download' | 'appearance' | 'system' | 'language'>('game')

</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-8 pt-1">
    <div class="max-w-5xl mx-auto space-y-5">
      <!-- Top Segmented Capsule Tabs -->
      <div class="flex items-center justify-between gap-4 flex-wrap">
        <div
          class="inline-flex items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <button
            v-for="tab in [
              { id: 'game', label: '游戏与启动', icon: Cpu },
              { id: 'download', label: '下载与镜像源', icon: Globe },
              { id: 'appearance', label: '个性化与界面', icon: Palette },
              { id: 'language', label: '离线汉化', icon: Download },
              { id: 'system', label: '联机、诊断与系统', icon: ShieldCheck }
            ]"
            :key="tab.id"
            @click="sec = tab.id as typeof sec"
            class="h-8 px-4 rounded-full text-xs font-medium flex items-center gap-1.5 transition hover:bg-[var(--bg-hover)]"
            :style="sec === tab.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <component :is="tab.icon" class="w-3.5 h-3.5" />
            <span>{{ tab.label }}</span>
          </button>
        </div>

        <button @click="save(false)" class="btn-primary px-5 py-2 text-xs inline-flex items-center gap-1.5">
          <Save class="w-3.5 h-3.5" /> 保存全部设置
        </button>
      </div>

      <GameLaunchSettings v-if="sec === 'game'" />
      <DownloadMirrorSettings v-else-if="sec === 'download'" />
      <AppearanceSettings v-else-if="sec === 'appearance'" />
      <TranslationSettings v-else-if="sec === 'language'" />
      <SystemAboutSettings v-else @language="sec = 'language'" />
    </div>
  </div>
</template>
