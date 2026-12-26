<script setup lang="ts">
import { Play, FolderOpen, Share2, Sliders, Puzzle, Sparkles, Terminal, Plus } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'
import SkinViewer3D from '../components/SkinViewer3D.vue'
import { ref } from 'vue'

const emit = defineEmits<{ (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()
const showLogs = ref(false)

async function openInstanceFolder() {
  if (!store.activeInstance) return
  await bridge.call('instances.openFolder', { id: store.activeInstance.id }).catch(() => {})
}

async function quickAdoptBohemia() {
  try {
    const inst = await bridge.call<any>('instances.adopt', { path: 'D:\\Games\\波西米亚纪年' })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已一键纳管「${inst.name}」（${inst.modCount} 个 Mod）`, 'success')
  } catch (e: any) {
    emit('open-import')
  }
}
</script>

<template>
  <div class="relative h-full w-full overflow-hidden flex flex-col justify-between p-8">
    <!-- Dynamic Immersive Atmospheric Canvas -->
    <div
      class="absolute inset-0 -z-10 transition-all duration-500"
      :style="{
        background: `radial-gradient(1200px 680px at 78% 18%, color-mix(in srgb, ${store.activeAccentColor} 22%, transparent), transparent 65%),
                     radial-gradient(900px 520px at 14% 84%, color-mix(in srgb, ${store.activeAccentColor} 14%, transparent), transparent 68%),
                     var(--era-bg)`
      }"
    />

    <!-- Top Hero Row -->
    <div class="flex items-start justify-between gap-8 z-10">
      <div class="max-w-xl space-y-4 pt-3">
        <template v-if="store.activeInstance">
          <div class="inline-flex items-center gap-2 px-3 py-1 rounded-full glass-panel text-xs">
            <Sparkles class="w-3.5 h-3.5" style="color: var(--era-accent);" />
            <span>MC {{ store.activeInstance.mcVersion }}</span>
            <span class="opacity-40">•</span>
            <span>{{ store.activeInstance.loaderType }} {{ store.activeInstance.loaderVersion || '' }}</span>
            <span v-if="store.activeInstance.isExternalManaged" class="ml-1 px-1.5 py-0.5 rounded bg-emerald-500/20 text-emerald-300 text-[10px]">外部纳管</span>
          </div>

          <h1 class="text-4xl font-extrabold tracking-tight leading-tight">
            {{ store.activeInstance.name }}
          </h1>

          <p class="text-sm text-[var(--era-muted)] leading-relaxed">
            {{ store.activeInstance.theme?.tagline || '使用纪元启动器享受轻量秒开、全格式整合包互转与现代化 3D 皮肤体验。' }}
          </p>

          <div class="grid grid-cols-4 gap-2.5 pt-2">
            <div class="glass-panel rounded-xl px-3.5 py-2.5">
              <div class="text-[11px] text-[var(--era-muted)]">模组</div>
              <div class="text-lg font-bold mt-0.5">{{ store.activeInstance.modCount }}</div>
            </div>
            <div class="glass-panel rounded-xl px-3.5 py-2.5">
              <div class="text-[11px] text-[var(--era-muted)]">光影</div>
              <div class="text-lg font-bold mt-0.5">{{ store.activeInstance.shaderCount }}</div>
            </div>
            <div class="glass-panel rounded-xl px-3.5 py-2.5">
              <div class="text-[11px] text-[var(--era-muted)]">资源包</div>
              <div class="text-lg font-bold mt-0.5">{{ store.activeInstance.resourcePackCount }}</div>
            </div>
            <div class="glass-panel rounded-xl px-3.5 py-2.5">
              <div class="text-[11px] text-[var(--era-muted)]">内存</div>
              <div class="text-lg font-bold mt-0.5">{{ (store.activeInstance.memoryMb / 1024).toFixed(1) }}G</div>
            </div>
          </div>

          <div class="flex flex-wrap gap-2 pt-1">
            <button @click="store.nav = 'discover'" class="px-3.5 py-1.5 rounded-lg glass-panel hover:bg-white/10 text-xs transition">
              探索 Mod / 整合包 / 皮肤
            </button>
            <button @click="store.nav = 'shaders'" class="px-3.5 py-1.5 rounded-lg glass-panel hover:bg-white/10 text-xs flex items-center gap-1.5 transition">
              <Sliders class="w-3.5 h-3.5" /> 光影调参台
            </button>
            <button @click="store.nav = 'dlc'" class="px-3.5 py-1.5 rounded-lg glass-panel hover:bg-white/10 text-xs flex items-center gap-1.5 transition">
              <Puzzle class="w-3.5 h-3.5" /> 官方 DLC 中心
            </button>
          </div>
        </template>

        <template v-else>
          <div class="inline-flex items-center gap-2 px-3 py-1 rounded-full glass-panel text-xs">
            <Sparkles class="w-3.5 h-3.5" style="color: var(--era-accent);" />
            <span>欢迎来到 Era Launcher · 纪元启动器</span>
          </div>
          <h1 class="text-4xl font-extrabold tracking-tight leading-tight">
            轻盈、现代、全生态互通的<br />我的世界启动门户
          </h1>
          <p class="text-sm text-[var(--era-muted)] leading-relaxed">
            支持一键纳管你电脑里已有的整合包目录（零拷贝不占硬盘），也支持无缝导入或反向导出 PCL2 / Modrinth / CurseForge / HMCL / Prism 任意整合包。
          </p>
          <div class="flex gap-3 pt-2">
            <button @click="quickAdoptBohemia" class="px-5 py-2.5 rounded-xl accent-btn text-sm flex items-center gap-2">
              <Sparkles class="w-4 h-4" /> 一键纳管《波西米亚纪年》
            </button>
            <button @click="emit('open-import')" class="px-5 py-2.5 rounded-xl glass-panel hover:bg-white/12 text-sm flex items-center gap-2 transition">
              <Plus class="w-4 h-4" /> 导入整合包 / 选择目录
            </button>
          </div>
        </template>
      </div>

      <!-- Right Interactive 3D Skin Workshop -->
      <SkinViewer3D />
    </div>

    <!-- Optional Live Console Drawer -->
    <div v-if="showLogs && store.launchLogs.length" class="glass-panel rounded-xl p-3 my-3 max-h-36 overflow-y-auto font-mono text-[11px] text-emerald-200/90 space-y-0.5 z-10">
      <div v-for="(line, i) in store.launchLogs.slice(-60)" :key="i" class="truncate">{{ line }}</div>
    </div>

    <!-- Bottom Floating Launch Capsule -->
    <div class="glass-panel rounded-2xl px-5 py-3.5 flex items-center justify-between gap-4 shadow-2xl z-10">
      <div class="flex items-center gap-2.5">
        <button
          @click="openInstanceFolder"
          :disabled="!store.activeInstance"
          class="px-3.5 py-2 rounded-xl bg-white/5 hover:bg-white/12 text-xs font-medium flex items-center gap-1.5 transition disabled:opacity-40"
        >
          <FolderOpen class="w-4 h-4 opacity-80" /> 打开目录
        </button>
        <button
          @click="emit('open-export')"
          :disabled="!store.activeInstance"
          class="px-3.5 py-2 rounded-xl bg-white/5 hover:bg-white/12 text-xs font-medium flex items-center gap-1.5 transition disabled:opacity-40"
        >
          <Share2 class="w-4 h-4 opacity-80" /> 导出整合包 (含 PCL2)
        </button>
        <button
          @click="showLogs = !showLogs"
          class="px-3.5 py-2 rounded-xl bg-white/5 hover:bg-white/12 text-xs font-medium flex items-center gap-1.5 transition"
        >
          <Terminal class="w-4 h-4 opacity-80" /> 运行日志 ({{ store.launchLogs.length }})
        </button>
      </div>

      <div class="flex items-center gap-4">
        <div v-if="store.launchProgress" class="text-right">
          <div class="text-xs font-semibold">{{ store.launchProgress.stage }} ({{ Math.round(store.launchProgress.percent) }}%)</div>
          <div class="text-[11px] text-[var(--era-muted)] truncate max-w-[200px]">{{ store.launchProgress.detail }}</div>
        </div>

        <button
          @click="store.launchActiveInstance"
          :disabled="store.isLaunching || !store.activeInstance"
          class="px-8 py-3 rounded-xl accent-btn text-sm flex items-center gap-2.5 disabled:opacity-45"
        >
          <Play class="w-4 h-4 fill-current" />
          <span>{{ store.isLaunching ? '正在启动...' : '启动游戏' }}</span>
        </button>
      </div>
    </div>
  </div>
</template>
