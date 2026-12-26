<script setup lang="ts">
import { Play, Download, Globe, LayoutGrid, Settings, Minus, Square, X, Palette } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS, type MainTab } from '../stores/appStore'
import { bridge } from '../api/bridge'
import { ref } from 'vue'

const store = useAppStore()
const showThemes = ref(false)

const mainTabs: { id: MainTab; label: string; icon: any }[] = [
  { id: 'play', label: '启动', icon: Play },
  { id: 'download', label: '下载', icon: Download },
  { id: 'multiplayer', label: '联机', icon: Globe },
  { id: 'more', label: '资讯与更多', icon: LayoutGrid },
  { id: 'settings', label: '设置', icon: Settings }
]

function winAction(action: string) {
  if (bridge.isHostAvailable) bridge.call('app.window', { action }).catch(() => {})
}

function startDrag(e: MouseEvent) {
  if ((e.target as HTMLElement).closest('button, select, input, .no-drag')) return
  winAction('drag')
}
</script>

<template>
  <header
    class="h-14 flex items-center justify-between px-5 shrink-0 z-30 shadow-md relative"
    style="background: linear-gradient(90deg, var(--era-header-from), var(--era-header-to)); color: var(--era-header-text);"
    @mousedown="startDrag"
    @dblclick="winAction('maximize')"
  >
    <!-- Brand -->
    <div class="flex items-center gap-2.5 min-w-[180px]">
      <div class="w-8 h-8 rounded-xl bg-white/20 backdrop-blur flex items-center justify-center font-black text-base shadow-inner">
        E
      </div>
      <div>
        <div class="font-bold text-sm tracking-wide leading-tight">Era 纪元</div>
        <div class="text-[10px] opacity-75 leading-tight">Modern MC Launcher</div>
      </div>
    </div>

    <!-- Centered Classic Intuitive Main Navigation (PCL-inspired ergonomics + modern pills) -->
    <nav class="flex items-center gap-1.5 bg-black/15 p-1 rounded-full backdrop-blur-sm">
      <button
        v-for="tab in mainTabs"
        :key="tab.id"
        @click="store.nav = tab.id"
        class="px-4 py-1.5 rounded-full text-xs font-semibold flex items-center gap-1.5 transition-all"
        :class="store.nav === tab.id
          ? 'bg-white text-slate-900 shadow-sm'
          : 'text-white/85 hover:bg-white/12 hover:text-white'"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
      </button>
    </nav>

    <!-- Right Theme Palette + Window Controls -->
    <div class="flex items-center gap-1.5 min-w-[180px] justify-end relative">
      <div class="relative no-drag">
        <button
          @click="showThemes = !showThemes"
          class="px-2.5 py-1.5 rounded-lg bg-white/15 hover:bg-white/25 text-xs flex items-center gap-1.5 transition"
          title="切换启动器主题皮肤"
        >
          <Palette class="w-3.5 h-3.5" />
          <span>主题</span>
        </button>

        <div
          v-if="showThemes"
          class="absolute right-0 top-10 w-44 rounded-2xl p-2 shadow-2xl z-50 border"
          style="background: var(--era-surface-strong); border-color: var(--era-border); color: var(--era-text);"
        >
          <div class="text-[11px] font-semibold px-2 py-1 opacity-65">切换主题配色</div>
          <button
            v-for="p in THEME_PRESETS"
            :key="p.id"
            @click="store.setThemePreset(p.id); showThemes = false"
            class="w-full flex items-center gap-2.5 px-2.5 py-1.5 rounded-xl text-xs transition hover:bg-black/10"
            :class="store.config.themePreset === p.id ? 'font-bold' : ''"
          >
            <span class="w-3.5 h-3.5 rounded-full shadow-sm shrink-0" :style="{ background: p.color }" />
            <span>{{ p.name }}</span>
          </button>
        </div>
      </div>

      <div class="w-px h-4 bg-white/25 mx-1" />

      <button @click="winAction('minimize')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-white/18 transition">
        <Minus class="w-4 h-4" />
      </button>
      <button @click="winAction('maximize')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-white/18 transition">
        <Square class="w-3.5 h-3.5" />
      </button>
      <button @click="winAction('close')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-red-500 transition">
        <X class="w-4 h-4" />
      </button>
    </div>
  </header>
</template>
