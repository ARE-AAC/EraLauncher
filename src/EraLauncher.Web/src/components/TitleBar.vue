<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { Play, Download, Globe, LayoutGrid, Settings, Minus, Square, X, Palette, Check } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS, type MainTab } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const showThemes = ref(false)
const themeMenuRef = ref<HTMLElement | null>(null)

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

function onDocClick(e: MouseEvent) {
  if (!showThemes.value || !themeMenuRef.value) return
  if (!themeMenuRef.value.contains(e.target as Node)) showThemes.value = false
}

onMounted(() => document.addEventListener('mousedown', onDocClick))
onBeforeUnmount(() => document.removeEventListener('mousedown', onDocClick))
</script>

<template>
  <header
    class="h-[46px] flex items-center justify-between px-4 shrink-0 z-30 border-b select-none"
    style="background: var(--bg-surface); border-color: var(--border-subtle); color: var(--text-primary);"
    @mousedown="startDrag"
    @dblclick="winAction('maximize')"
  >
    <!-- Brand -->
    <div class="flex items-center gap-2 min-w-[172px]">
      <div
        class="w-6 h-6 rounded-md flex items-center justify-center font-bold text-xs tracking-tight shrink-0"
        style="background: var(--accent); color: var(--accent-fg);"
      >
        E
      </div>
      <span class="font-semibold text-[13px] tracking-tight">纪元启动器</span>
      <span class="tag-badge text-[10px] font-mono">M2</span>
    </div>

    <!-- Restrained Native Desktop Navigation -->
    <nav class="flex items-center gap-1 no-drag">
      <button
        v-for="tab in mainTabs"
        :key="tab.id"
        @click="store.nav = tab.id"
        class="h-8 px-3 rounded-md text-xs font-medium flex items-center gap-1.5 transition hover:bg-[var(--bg-hover)]"
        :style="store.nav === tab.id
          ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
          : { color: 'var(--text-secondary)' }"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
      </button>
    </nav>

    <!-- Right Theme Switcher + Native Window Buttons -->
    <div class="flex items-center gap-1 min-w-[172px] justify-end no-drag">
      <div ref="themeMenuRef" class="relative">
        <button
          @click="showThemes = !showThemes"
          class="btn-ghost h-7 px-2.5 text-xs flex items-center gap-1.5"
          title="切换外观主题"
        >
          <Palette class="w-3.5 h-3.5" />
          <span>外观</span>
        </button>

        <div
          v-if="showThemes"
          class="popover-panel absolute right-0 top-9 w-52 p-1.5 z-50"
        >
          <div class="px-2.5 py-1 text-[10.5px] font-semibold" style="color: var(--text-muted);">外观配色</div>
          <button
            v-for="p in THEME_PRESETS"
            :key="p.id"
            @click="store.setThemePreset(p.id); showThemes = false"
            class="w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-md text-xs text-left transition hover:bg-[var(--bg-hover)]"
            :style="store.config.themePreset === p.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)' }
              : { color: 'var(--text-primary)' }"
          >
            <div class="flex items-center gap-2.5 min-w-0">
              <span
                class="w-4 h-4 rounded-full border shrink-0 flex items-center justify-center"
                :style="{ background: p.bg, borderColor: 'var(--border-strong)' }"
              >
                <span class="w-2 h-2 rounded-full" :style="{ background: p.color }" />
              </span>
              <div class="min-w-0">
                <div class="font-medium leading-tight">{{ p.name }}</div>
                <div class="text-[10px] leading-tight mt-0.5" style="color: var(--text-muted);">{{ p.desc }}</div>
              </div>
            </div>
            <Check v-if="store.config.themePreset === p.id" class="w-3.5 h-3.5 shrink-0" />
          </button>
        </div>
      </div>

      <div class="w-px h-4 mx-1" style="background: var(--border-subtle);" />

      <button @click="winAction('minimize')" class="btn-ghost w-8 h-7 flex items-center justify-center" title="最小化">
        <Minus class="w-3.5 h-3.5" />
      </button>
      <button @click="winAction('maximize')" class="btn-ghost w-8 h-7 flex items-center justify-center" title="最大化 / 还原">
        <Square class="w-3 h-3" />
      </button>
      <button
        @click="winAction('close')"
        class="w-8 h-7 rounded-md flex items-center justify-center transition hover:bg-rose-500 hover:text-white"
        style="color: var(--text-secondary);"
        title="关闭"
      >
        <X class="w-3.5 h-3.5" />
      </button>
    </div>
  </header>
</template>
