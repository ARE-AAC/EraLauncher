<script setup lang="ts">
import { appApi } from '../api/app'
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { Play, SlidersHorizontal, Compass, Globe, Layers, Newspaper, Settings, Minus, Square, X, Palette, Check, ArrowUpCircle } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS, type MainTab } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const showThemes = ref(false)
const themeMenuRef = ref<HTMLElement | null>(null)

const mainTabs: { id: MainTab; label: string; icon: import("vue").Component }[] = [
  { id: 'play', label: '启动', icon: Play },
  { id: 'download', label: '资源', icon: Compass },
  { id: 'shaders', label: '光影', icon: SlidersHorizontal },
  { id: 'multiplayer', label: '联机', icon: Globe },
  { id: 'instances', label: '实例', icon: Layers },
  { id: 'news', label: '资讯', icon: Newspaper },
  { id: 'settings', label: '设置', icon: Settings }
]

function winAction(action: string) {
  if (bridge.isHostAvailable) appApi.window({ action }).catch(() => {})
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
    class="h-[60px] flex items-center justify-between px-5 shrink-0 z-30 select-none"
    @mousedown="startDrag"
    @dblclick="winAction('maximize')"
  >
    <!-- Brand Mark with Custom Original Starlight Cat Squircle Icon -->
    <button
      @click="store.nav = 'play'"
      class="flex items-center gap-2.5 min-w-[184px] text-left group no-drag"
    >
      <img
        src="/brand/era-icon.png"
        alt="浮星启动器"
        class="w-9 h-9 rounded-[11px] shadow-md transition-transform duration-300 group-hover:scale-105 group-hover:-rotate-3 shrink-0"
      />
      <div>
        <div class="font-bold text-[14px] tracking-tight leading-tight flex items-center gap-1.5">
          <span>浮星启动器</span>
        </div>
        <div class="text-[10.5px] leading-tight mt-0.5" style="color: var(--text-muted);">StarEra Launcher</div>
      </div>
    </button>

    <!-- Floating Frosted Glass Capsule Navigation (Single-Layer, Zero Hidden Drawers) -->
    <nav
      class="flex items-center gap-1 p-1 rounded-full border no-drag backdrop-blur-xl shadow-sm"
      style="background: var(--bg-surface); border-color: var(--border-subtle);"
    >
      <button
        v-for="tab in mainTabs"
        :key="tab.id"
        @click="store.nav = tab.id"
        class="h-8 px-3 xl:px-4 whitespace-nowrap rounded-full text-xs font-medium flex items-center gap-1.5 transition-all duration-200 hover:bg-[var(--bg-hover)]"
        :style="store.nav === tab.id
          ? { background: 'linear-gradient(135deg, var(--accent), var(--accent-2))', color: 'var(--accent-fg)', fontWeight: 600, boxShadow: '0 6px 16px -6px var(--accent)' }
          : { color: 'var(--text-secondary)' }"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
      </button>
    </nav>

    <!-- Right Update Pill + Theme Switcher + Soft Circular Window Controls -->
    <div class="flex items-center gap-1.5 min-w-[184px] justify-end no-drag">
      <button
        v-if="store.updateInfo?.hasUpdate"
        @click="store.nav = 'settings'"
        class="h-8 px-3 rounded-full text-[11px] font-semibold flex items-center gap-1.5 transition animate-pulse"
        style="background: var(--bg-active); color: var(--accent); border: 1px solid var(--border-strong);"
        title="发现新版本，点击前往更新"
      >
        <ArrowUpCircle class="w-3.5 h-3.5" />
        <span>v{{ store.updateInfo.latestVersion }}</span>
      </button>

      <div ref="themeMenuRef" class="relative">
        <button
          @click="showThemes = !showThemes"
          class="h-8 px-3 rounded-full border text-xs font-medium flex items-center gap-1.5 transition hover:border-[var(--border-strong)]"
          style="background: var(--bg-surface); border-color: var(--border-subtle); color: var(--text-secondary);"
          title="切换外观主题"
        >
          <Palette class="w-3.5 h-3.5" style="color: var(--accent);" />
          <span>主题</span>
        </button>

        <div
          v-if="showThemes"
          class="popover-panel absolute right-0 top-10 w-56 p-2 z-50"
        >
          <div class="px-2.5 py-1 text-[11px] font-semibold" style="color: var(--text-muted);">切换氛围配色</div>
          <button
            v-for="p in THEME_PRESETS"
            :key="p.id"
            @click="store.setThemePreset(p.id); showThemes = false"
            class="w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-xl text-xs text-left transition hover:bg-[var(--bg-hover)]"
            :style="store.config.themePreset === p.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)' }
              : { color: 'var(--text-primary)' }"
          >
            <div class="flex items-center gap-2.5 min-w-0">
              <span
                class="w-5 h-5 rounded-full border shrink-0 flex items-center justify-center shadow-inner"
                :style="{ background: p.bg, borderColor: 'var(--border-strong)' }"
              >
                <span class="w-2.5 h-2.5 rounded-full" :style="{ background: p.color }" />
              </span>
              <div class="min-w-0">
                <div class="font-semibold leading-tight">{{ p.name }}</div>
                <div class="text-[10px] leading-tight mt-0.5" style="color: var(--text-muted);">{{ p.desc }}</div>
              </div>
            </div>
            <Check v-if="store.config.themePreset === p.id" class="w-3.5 h-3.5 shrink-0" />
          </button>
        </div>
      </div>

      <button @click="winAction('minimize')" class="btn-ghost w-8 h-8 flex items-center justify-center" title="最小化">
        <Minus class="w-3.5 h-3.5" />
      </button>
      <button @click="winAction('maximize')" class="btn-ghost w-8 h-8 flex items-center justify-center" title="最大化 / 还原">
        <Square class="w-3 h-3" />
      </button>
      <button
        @click="winAction('close')"
        class="w-8 h-8 rounded-full flex items-center justify-center transition hover:bg-rose-500 hover:text-white"
        style="color: var(--text-secondary);"
        title="关闭"
      >
        <X class="w-3.5 h-3.5" />
      </button>
    </div>
  </header>
</template>
