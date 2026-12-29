<script setup lang="ts">
import { t } from '../../i18n'
import { useSettings } from './useSettings'
import type { JavaRuntime } from '../../api/contracts'
import { errorMessage } from '../../api/bridge'
import { appApi, dialogApi } from '../../api/app'
import { javaApi } from '../../api/instances'
import { ref, onMounted, computed } from 'vue'
import { RefreshCw, Download, Monitor, Zap, Wrench } from 'lucide-vue-next'
import { bridge } from '../../api/bridge'
import EraSelect, { type SelectOptionGroup } from '../EraSelect.vue'

const { store, save } = useSettings()
const javas = ref<JavaRuntime[]>([])
const scanning = ref(false)
const sysMem = ref<{ totalMb: number; recommendedMb: number }>({ totalMb: 16384, recommendedMb: 6144 })
const resolutionPresets = [
  { label: '默认 (854×480)', w: 854, h: 480 },
  { label: '720p (1280×720)', w: 1280, h: 720 },
  { label: '900p (1600×900)', w: 1600, h: 900 },
  { label: '1080p (1920×1080)', w: 1920, h: 1080 }
]

const isolationGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'all', label: '全部版本独立隔离（推荐，存档/Mod 互不干扰）' },
      { value: 'modded', label: '仅整合包与 Mod 版本隔离' },
      { value: 'none', label: '关闭隔离（共用 .minecraft 根目录）' }
    ]
  }
]

const afterLaunchGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'keep', label: '保持启动器窗口开启' },
      { value: 'minimize', label: '启动后自动最小化到任务栏' },
      { value: 'hide', label: '游戏运行时隐藏并在退出后恢复' }
    ]
  }
]

const priorityGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'High', label: '高优先级（帧率优先）' },
      { value: 'AboveNormal', label: '高于正常' },
      { value: 'Normal', label: '正常（默认推荐）' },
      { value: 'BelowNormal', label: '低于正常（后台挂机省资源）' }
    ]
  }
]

const gcGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'g1gc', label: 'G1GC 通用低卡顿（默认推荐，全版本兼容）' },
      { value: 'zgc', label: 'ZGC 分代超低延迟（推荐 Java 21 + 大内存整合包）' },
      { value: 'shenandoah', label: 'ShenandoahGC 并发回收' },
      { value: 'none', label: '不附加额外 GC 参数（完全由自定义 JVM 控制）' }
    ]
  }
]

const javaSelectGroups = computed<SelectOptionGroup[]>(() => [
  {
    options: [
      { value: '', label: '自动按 MC 版本匹配最佳 Java（推荐）' },
      ...javas.value.map((j) => ({
        value: j.executablePath,
        label: `Java ${j.majorVersion} (${j.architecture}) · ${j.executablePath}`
      }))
    ]
  }
])

const memoryPercent = computed(() => {
  const max = Math.max(4096, sysMem.value.totalMb)
  return Math.min(100, Math.round((store.config.defaultMemoryMb / max) * 100))
})

async function scanJava() {
  scanning.value = true
  try { javas.value = await javaApi.scan() } finally { scanning.value = false }
}

async function loadSysMem() {
  if (!bridge.isHostAvailable) return
  try { sysMem.value = await appApi.getSystemMemory() } catch {}
}

async function downloadJava(major: number) {
  try {
    const info = await javaApi.download({ majorVersion: major })
    store.showNotice(`Temurin JRE ${info.majorVersion} 下载完成`, 'success')
    await scanJava()
  } catch (e) {
    store.showNotice(errorMessage(e) || '下载 Java 失败', 'error')
  } finally {
    store.taskProgress = null
  }
}

async function pickCustomJava() {
  const res = await dialogApi.pickFile({
    title: t('dialog.java'),
    filter: t('dialog.javaFiles') + '|javaw.exe;java.exe|' + t('dialog.all') + '|*.*'
  })
  if (!res.path) return
  store.config.autoSelectJava = false
  store.config.defaultJavaPath = res.path
  await save()
}

onMounted(() => {
  scanJava()
  loadSysMem()
})
</script>

<template>
  <div class="grid grid-cols-12 gap-4">
    <!-- Memory Allocation Card -->
    <div class="col-span-7 surface-card p-5 space-y-4">
      <div class="flex items-center justify-between">
        <div class="font-bold text-sm flex items-center gap-2">
          <Zap class="w-4 h-4" style="color: var(--accent);" /> 游戏内存分配
        </div>
        <span class="tag-badge font-mono">本机物理内存 {{ (sysMem.totalMb / 1024).toFixed(1) }} GB</span>
      </div>

      <div class="grid grid-cols-2 gap-2.5">
        <button
          @click="store.config.memoryAllocationMode = 'auto'; save(true)"
          class="p-3 rounded-2xl border text-left transition"
          :style="store.config.memoryAllocationMode === 'auto'
            ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
            : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
        >
          <div class="text-xs font-semibold">自动智能分配（推荐）</div>
          <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">
            按本机空余内存动态匹配（约 {{ (sysMem.recommendedMb / 1024).toFixed(1) }} GB）
          </div>
        </button>
        <button
          @click="store.config.memoryAllocationMode = 'manual'; save(true)"
          class="p-3 rounded-2xl border text-left transition"
          :style="store.config.memoryAllocationMode === 'manual'
            ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
            : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
        >
          <div class="text-xs font-semibold">手动指定上限</div>
          <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">精细设定最大与初始堆内存</div>
        </button>
      </div>

      <div class="space-y-2 pt-1">
        <div class="flex items-center justify-between text-xs">
          <span style="color: var(--text-secondary);">最大堆内存 (-Xmx)</span>
          <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.defaultMemoryMb }} MB ({{ (store.config.defaultMemoryMb / 1024).toFixed(1) }} GB)</span>
        </div>
        <input
          type="range"
          min="1024"
          :max="Math.min(32768, Math.max(8192, sysMem.totalMb))"
          step="512"
          v-model.number="store.config.defaultMemoryMb"
          class="w-full accent-[var(--accent)] cursor-pointer"
        />
        <div class="h-2 rounded-full overflow-hidden" style="background: var(--bg-subtle);">
          <div class="h-full rounded-full transition-all" :style="{ width: `${memoryPercent}%`, background: 'linear-gradient(90deg, var(--accent), var(--accent-2))' }" />
        </div>
        <div class="flex items-center justify-between text-[11px]" style="color: var(--text-muted);">
          <span>初始堆内存 (-Xms)</span>
          <input type="number" step="256" min="256" :max="store.config.defaultMemoryMb" v-model.number="store.config.minMemoryMb" class="field-control w-28 !h-7 px-2.5 text-xs font-mono" />
        </div>
      </div>
    </div>

    <!-- Window & Resolution Card -->
    <div class="col-span-5 surface-card p-5 space-y-4">
      <div class="font-bold text-sm flex items-center gap-2">
        <Monitor class="w-4 h-4" style="color: var(--accent);" /> 游戏窗口与分辨率
      </div>

      <div class="flex flex-wrap gap-1.5">
        <button
          v-for="r in resolutionPresets"
          :key="r.label"
          @click="store.config.gameWindowWidth = r.w; store.config.gameWindowHeight = r.h"
          class="px-2.5 py-1 rounded-full text-[11px] border transition"
          :style="store.config.gameWindowWidth === r.w && store.config.gameWindowHeight === r.h
            ? { borderColor: 'var(--accent)', background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
            : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)', color: 'var(--text-secondary)' }"
        >{{ r.label }}</button>
      </div>

      <div class="grid grid-cols-2 gap-2.5">
        <div class="space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">窗口宽度 (px)</label>
          <input type="number" v-model.number="store.config.gameWindowWidth" class="field-control w-full px-3 text-xs font-mono" />
        </div>
        <div class="space-y-1">
          <label class="text-[11px]" style="color: var(--text-muted);">窗口高度 (px)</label>
          <input type="number" v-model.number="store.config.gameWindowHeight" class="field-control w-full px-3 text-xs font-mono" />
        </div>
      </div>

      <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">启动游戏时自动全屏</div>
          <div class="text-[11px]" style="color: var(--text-muted);">传入 --fullscreen 启动参数</div>
        </div>
        <input type="checkbox" v-model="store.config.startFullscreen" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>
  </div>

  <!-- Java Runtime Card -->
  <div class="surface-card p-5 space-y-4">
    <div class="flex items-center justify-between flex-wrap gap-2">
      <div>
        <div class="font-bold text-sm">Java 运行时管理</div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">已探测到 {{ javas.length }} 个本机 Java，支持按 MC 版本自动匹配或一键安装 Temurin JRE</div>
      </div>
      <div class="flex gap-1.5 flex-wrap">
        <button @click="downloadJava(21)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> 下载 JRE 21</button>
        <button @click="downloadJava(17)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> 下载 JRE 17</button>
        <button @click="downloadJava(8)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> 下载 JRE 8</button>
        <button @click="pickCustomJava" class="btn-secondary px-3 py-1.5 text-[11px]">手动浏览...</button>
        <button @click="scanJava" :disabled="scanning" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1">
          <RefreshCw class="w-3 h-3" :class="scanning ? 'animate-spin' : ''" /> 重新扫描
        </button>
      </div>
    </div>

    <EraSelect
      :model-value="store.config.autoSelectJava ? '' : (store.config.defaultJavaPath || '')"
      :groups="javaSelectGroups"
      @update:model-value="v => { store.config.autoSelectJava = !v; store.config.defaultJavaPath = v || null }"
    />
  </div>

  <!-- Isolation, Behavior, Process Priority & Advanced JVM -->
  <div class="surface-card p-5 space-y-4">
    <div class="font-bold text-sm flex items-center gap-2">
      <Wrench class="w-4 h-4" style="color: var(--accent);" /> 隔离、进程行为与高级 JVM 参数
    </div>

    <div class="grid grid-cols-3 gap-3.5">
      <div class="space-y-1.5">
        <label class="text-[11px] font-medium" style="color: var(--text-muted);">版本隔离模式</label>
        <EraSelect :model-value="store.config.versionIsolationMode" :groups="isolationGroups" @update:model-value="store.config.versionIsolationMode = $event" />
      </div>
      <div class="space-y-1.5">
        <label class="text-[11px] font-medium" style="color: var(--text-muted);">游戏启动后启动器行为</label>
        <EraSelect :model-value="store.config.launcherActionAfterLaunch" :groups="afterLaunchGroups" @update:model-value="store.config.launcherActionAfterLaunch = $event" />
      </div>
      <div class="space-y-1.5">
        <label class="text-[11px] font-medium" style="color: var(--text-muted);">游戏进程 CPU 优先级</label>
        <EraSelect :model-value="store.config.gameProcessPriority" :groups="priorityGroups" @update:model-value="store.config.gameProcessPriority = $event" />
      </div>
    </div>

    <div class="grid grid-cols-12 gap-3.5 items-end pt-1">
      <div class="col-span-5 space-y-1.5">
        <label class="text-[11px] font-medium" style="color: var(--text-muted);">垃圾回收器 (GC) 预设</label>
        <EraSelect :model-value="store.config.gcPreset" :groups="gcGroups" @update:model-value="store.config.gcPreset = $event" />
      </div>
      <div class="col-span-7 space-y-1.5">
        <label class="text-[11px] font-medium" style="color: var(--text-muted);">全局附加 JVM 参数（可选）</label>
        <input
          v-model="store.config.globalJvmArgs"
          placeholder="例如：-Dfml.ignoreInvalidMinecraftCertificates=true -Dfile.encoding=UTF-8"
          class="field-control w-full px-3.5 text-xs font-mono"
        />
      </div>
    </div>

    <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
      <div>
        <div class="text-xs font-semibold">跳过启动前完整资产哈希校验</div>
        <div class="text-[11px]" style="color: var(--text-muted);">适合已完整下载的整合包加速秒开（若贴图/音效缺失请关闭此项）</div>
      </div>
      <input type="checkbox" v-model="store.config.skipAssetVerification" class="w-4 h-4 accent-[var(--accent)]" />
    </label>
  </div>
</template>
