<script setup lang="ts">
import { Sun, Moon, Minus, Square, X, ChevronDown, User, Plus } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'

const emit = defineEmits<{ (e: 'open-accounts'): void; (e: 'open-import'): void }>()
const store = useAppStore()

function winAction(action: string) {
  if (bridge.isHostAvailable) bridge.call('app.window', { action }).catch(() => {})
}

function startDrag(e: MouseEvent) {
  if ((e.target as HTMLElement).closest('button, select, input')) return
  winAction('drag')
}
</script>

<template>
  <header
    class="h-12 flex items-center justify-between px-4 border-b border-white/10 shrink-0 z-20"
    style="background: color-mix(in srgb, var(--era-bg) 82%, transparent); backdrop-filter: blur(14px);"
    @mousedown="startDrag"
  >
    <div class="flex items-center gap-3">
      <div class="flex items-center gap-2 pr-2">
        <div
          class="w-6 h-6 rounded-md flex items-center justify-center font-black text-xs shadow"
          style="background: var(--era-accent); color: #0b0d12;"
        >E</div>
        <span class="font-semibold tracking-wide text-sm">纪元启动器</span>
        <span class="text-[10px] px-1.5 py-0.5 rounded bg-white/10 text-[var(--era-muted)]">M1</span>
      </div>

      <div class="relative flex items-center gap-1.5">
        <select
          v-if="store.instances.length > 0"
          :value="store.activeInstance?.id"
          @change="store.setActiveInstance(($event.target as HTMLSelectElement).value)"
          class="appearance-none bg-white/5 hover:bg-white/10 border border-white/10 rounded-lg pl-3 pr-8 py-1 text-xs font-medium outline-none cursor-pointer transition"
        >
          <option
            v-for="inst in store.instances"
            :key="inst.id"
            :value="inst.id"
            class="bg-[#131720] text-white"
          >
            {{ inst.name }} · {{ inst.mcVersion }} ({{ inst.loaderType }})
          </option>
        </select>
        <ChevronDown v-if="store.instances.length > 0" class="w-3.5 h-3.5 -ml-6 pointer-events-none opacity-60" />

        <button
          @click="emit('open-import')"
          class="ml-2 flex items-center gap-1 px-2.5 py-1 rounded-lg text-xs bg-white/5 hover:bg-white/10 border border-white/10 transition"
          title="导入任意格式整合包（PCL2 / Modrinth / CurseForge / HMCL / Prism）"
        >
          <Plus class="w-3.5 h-3.5" />
          <span>导入整合包</span>
        </button>
      </div>
    </div>

    <div class="flex items-center gap-2">
      <button
        @click="emit('open-accounts')"
        class="flex items-center gap-2 px-3 py-1 rounded-full bg-white/5 hover:bg-white/10 border border-white/10 text-xs transition"
      >
        <User class="w-3.5 h-3.5" style="color: var(--era-accent);" />
        <span class="max-w-[110px] truncate">{{ store.activeAccount?.username || '添加账号' }}</span>
        <span class="text-[10px] opacity-60">
          {{ store.activeAccount?.type === 'Microsoft' ? '正版' : store.activeAccount?.type === 'AuthlibInjector' ? '外置' : '离线' }}
        </span>
      </button>

      <button
        @click="store.toggleThemeMode()"
        class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-white/10 transition"
        title="切换深色 / 浅色外观"
      >
        <Sun v-if="store.config.themeMode === 'dark'" class="w-4 h-4 opacity-80" />
        <Moon v-else class="w-4 h-4 opacity-80" />
      </button>

      <div class="w-px h-4 bg-white/10 mx-1"></div>

      <button @click="winAction('minimize')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-white/10 transition">
        <Minus class="w-4 h-4 opacity-75" />
      </button>
      <button @click="winAction('maximize')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-white/10 transition">
        <Square class="w-3.5 h-3.5 opacity-75" />
      </button>
      <button @click="winAction('close')" class="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-red-500/80 hover:text-white transition">
        <X class="w-4 h-4 opacity-80" />
      </button>
    </div>
  </header>
</template>
