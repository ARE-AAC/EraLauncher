<script setup lang="ts">
import { Home, Layers, Compass, Newspaper, Globe, Sliders, Puzzle, Settings } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'

const store = useAppStore()

const items = [
  { id: 'play', label: '首页', icon: Home },
  { id: 'instances', label: '实例库', icon: Layers },
  { id: 'discover', label: '发现', icon: Compass },
  { id: 'news', label: '资讯', icon: Newspaper },
  { id: 'multiplayer', label: '联机', icon: Globe, badge: 'M2' },
  { id: 'shaders', label: '光影', icon: Sliders, badge: 'M2' },
  { id: 'dlc', label: 'DLC', icon: Puzzle, badge: 'M4' }
] as const
</script>

<template>
  <aside
    class="w-[72px] shrink-0 border-r border-white/10 flex flex-col items-center py-3 justify-between z-10"
    style="background: color-mix(in srgb, var(--era-bg) 88%, transparent);"
  >
    <nav class="flex flex-col gap-1.5 w-full px-2">
      <button
        v-for="item in items"
        :key="item.id"
        @click="store.nav = item.id"
        class="relative group flex flex-col items-center justify-center py-2.5 rounded-xl transition-all"
        :class="store.nav === item.id ? 'bg-white/12 text-white shadow-sm' : 'text-[var(--era-muted)] hover:bg-white/5 hover:text-[var(--era-text)]'"
      >
        <div
          v-if="store.nav === item.id"
          class="absolute left-0 top-2.5 bottom-2.5 w-1 rounded-r-full"
          style="background: var(--era-accent);"
        />
        <component
          :is="item.icon"
          class="w-5 h-5 mb-1 transition-transform group-hover:scale-105"
          :style="store.nav === item.id ? { color: 'var(--era-accent)' } : {}"
        />
        <span class="text-[11px] font-medium">{{ item.label }}</span>
        <span
          v-if="'badge' in item && item.badge"
          class="absolute top-1 right-1 text-[8px] px-1 rounded bg-white/10 opacity-70"
        >{{ item.badge }}</span>
      </button>
    </nav>

    <div class="w-full px-2">
      <button
        @click="store.nav = 'settings'"
        class="w-full flex flex-col items-center justify-center py-2.5 rounded-xl transition"
        :class="store.nav === 'settings' ? 'bg-white/12 text-white' : 'text-[var(--era-muted)] hover:bg-white/5 hover:text-[var(--era-text)]'"
      >
        <Settings class="w-5 h-5 mb-1" :style="store.nav === 'settings' ? { color: 'var(--era-accent)' } : {}" />
        <span class="text-[11px] font-medium">设置</span>
      </button>
    </div>
  </aside>
</template>
