<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import {
  Cpu, Globe, Palette, ShieldCheck, Save, RefreshCw, Download, Check,
  FolderOpen, Trash2, ImagePlus, RotateCcw, Monitor, Zap, Wrench
} from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS } from '../stores/appStore'
import { bridge } from '../api/bridge'
import TranslationSettings from '../components/TranslationSettings.vue'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'

const store = useAppStore()
const sec = ref<'game' | 'download' | 'appearance' | 'system' | 'language'>('game')
const javas = ref<any[]>([])
const scanning = ref(false)
const sysMem = ref<{ totalMb: number; recommendedMb: number }>({ totalMb: 16384, recommendedMb: 6144 })
const busyCache = ref(false)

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

const mirrorOptions = [
  {
    id: 'bmclapi',
    title: '国内高速镜像优先（BMCLAPI · 国内默认）',
    desc: '游戏版本清单、运行库、认证组件与陶瓦核心优先走国内加速镜像，下载飞快且稳定。'
  },
  {
    id: 'balanced',
    title: '智能双源自动回退（镜像 + 官方）',
    desc: '优先国内高速镜像，若遇同步延迟或单节点故障自动无缝切换 Mojang / GitHub 官方源。'
  },
  {
    id: 'official',
    title: '海外官方源直连（Mojang / GitHub）',
    desc: '面向海外玩家或自带全局代理的用户，直接拉取官方原始节点，零同步延迟。'
  }
]

const memoryPercent = computed(() => {
  const max = Math.max(4096, sysMem.value.totalMb)
  return Math.min(100, Math.round((store.config.defaultMemoryMb / max) * 100))
})

async function scanJava() {
  scanning.value = true
  try { javas.value = await bridge.call<any[]>('java.scan') } finally { scanning.value = false }
}

async function loadSysMem() {
  if (!bridge.isHostAvailable) return
  try { sysMem.value = await bridge.call('app.getSystemMemory') } catch {}
}

async function downloadJava(major: number) {
  try {
    const info = await bridge.call<any>('java.download', { majorVersion: major })
    store.showNotice(`Temurin JRE ${info.majorVersion} 下载完成`, 'success')
    await scanJava()
  } catch (e: any) {
    store.showNotice(e.message || '下载 Java 失败', 'error')
  } finally {
    store.taskProgress = null
  }
}

async function pickCustomJava() {
  const res = await bridge.call<{ path: string | null }>('dialog.pickFile', {
    title: '选择 javaw.exe 或 java.exe',
    filter: 'Java 可执行文件|javaw.exe;java.exe|所有文件|*.*'
  })
  if (!res.path) return
  store.config.autoSelectJava = false
  store.config.defaultJavaPath = res.path
  await save()
}

async function pickCustomHero() {
  const res = await bridge.call<{ path: string | null }>('dialog.pickFile', {
    title: '选择启动器首页自定义背景图',
    filter: '图片文件|*.png;*.jpg;*.jpeg;*.webp'
  })
  if (!res.path) return
  try {
    const out = await bridge.call<{ savedPath: string; dataUrl: string }>('app.setCustomHero', { path: res.path })
    store.config.customHeroBackgroundPath = out.savedPath
    store.customHeroDataUrl = out.dataUrl
    store.showNotice('首页自定义背景已更新', 'success')
  } catch (e: any) {
    store.showNotice(e.message || '设置背景失败', 'error')
  }
}

async function resetHero() {
  await bridge.call('app.clearCustomHero').catch(() => {})
  store.config.customHeroBackgroundPath = null
  store.customHeroDataUrl = null
  store.showNotice('已恢复默认暮色山谷原画', 'info')
}

async function openDataDir() {
  await bridge.call('app.openDataDir').catch(() => {})
}

async function clearCache() {
  busyCache.value = true
  try {
    const res = await bridge.call<{ freedMb: number }>('app.clearCache')
    store.showNotice(`缓存清理完成，释放 ${res.freedMb} MB 空间`, 'success')
  } finally {
    busyCache.value = false
  }
}

async function removeRss(url: string) {
  store.config.customNewsRssUrls = (store.config.customNewsRssUrls || []).filter((u) => u !== url)
  await save()
}

async function save(silent = false) {
  await store.saveConfig()
  if (!silent) store.showNotice('设置已保存并立即生效', 'success')
}

onMounted(() => {
  scanJava()
  loadSysMem()
})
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
            @click="sec = tab.id as any"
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

      <!-- ==================== TAB 1: GAME & LAUNCH (PCL-GRADE) ==================== -->
      <template v-if="sec === 'game'">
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

      <!-- ==================== TAB 2: DOWNLOAD & MIRRORS (DOMESTIC DEFAULT!) ==================== -->
      <template v-else-if="sec === 'download'">
        <div class="surface-card p-6 space-y-4">
          <div class="flex items-center justify-between">
            <div>
              <div class="font-bold text-base">下载镜像源（默认国内高速镜像）</div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">国内玩家开箱即享 BMCLAPI 高速镜像，海外玩家可一键切换 Mojang / GitHub 官方直连。</div>
            </div>
            <span class="tag-badge font-semibold" style="background: var(--bg-active); color: var(--accent);">
              当前：{{ store.config.mirrorSource === 'official' ? '海外官方源' : store.config.mirrorSource === 'balanced' ? '智能双源' : '国内 BMCLAPI 镜像' }}
            </span>
          </div>

          <div class="grid grid-cols-3 gap-3">
            <button
              v-for="m in mirrorOptions"
              :key="m.id"
              @click="store.config.mirrorSource = m.id; save(false)"
              class="p-4 rounded-2xl border text-left transition flex flex-col justify-between gap-2 hover:-translate-y-0.5"
              :style="store.config.mirrorSource === m.id
                ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            >
              <div class="flex items-center justify-between gap-2">
                <span class="text-xs font-bold">{{ m.title }}</span>
                <Check v-if="store.config.mirrorSource === m.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
              </div>
              <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);">{{ m.desc }}</p>
            </button>
          </div>
        </div>

        <div class="surface-card p-6 space-y-5">
          <div class="font-bold text-sm">下载线程、前置补全与网络代理</div>

          <div class="grid grid-cols-2 gap-6">
            <div class="space-y-2">
              <div class="flex justify-between text-xs">
                <span style="color: var(--text-secondary);">最大并发下载线程数</span>
                <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.downloadConcurrency }} 线程</span>
              </div>
              <input type="range" min="4" max="64" step="4" v-model.number="store.config.downloadConcurrency" class="w-full accent-[var(--accent)] cursor-pointer" />
              <div class="text-[11px]" style="color: var(--text-muted);">带宽高可调至 32~64；校园网或弱网建议 8~16 避免丢包。</div>
            </div>

            <div class="space-y-2">
              <div class="flex justify-between text-xs">
                <span style="color: var(--text-secondary);">单文件请求超时时间</span>
                <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.downloadTimeoutSec }} 秒</span>
              </div>
              <input type="range" min="10" max="120" step="5" v-model.number="store.config.downloadTimeoutSec" class="w-full accent-[var(--accent)] cursor-pointer" />
            </div>
          </div>

          <div class="grid grid-cols-2 gap-3">
            <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">下载 Mod 自动递归补齐必需前置</div>
                <div class="text-[11px]" style="color: var(--text-muted);">自动解析 Modrinth required 依赖树</div>
              </div>
              <input type="checkbox" v-model="store.config.autoInstallModDependencies" class="w-4 h-4 accent-[var(--accent)]" />
            </label>

            <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">跳过实例中已安装的前置 Mod</div>
                <div class="text-[11px]" style="color: var(--text-muted);">按文件哈希与 slug 去重，绝不重复下载</div>
              </div>
              <input type="checkbox" v-model="store.config.skipExistingDependencies" class="w-4 h-4 accent-[var(--accent)]" />
            </label>
          </div>

          <div class="space-y-1.5">
            <label class="text-xs font-medium" style="color: var(--text-muted);">自定义网络代理（可选，留空自动跟随系统代理）</label>
            <input v-model="store.config.proxyUrl" placeholder="例如：http://127.0.0.1:7890 或 socks5://127.0.0.1:7891" class="field-control w-full px-3.5 text-xs font-mono" />
          </div>

          <div class="space-y-1.5">
            <label class="text-xs font-medium" style="color: var(--text-muted);">精选整合包云端目录地址（留空可隐藏「纪元精选」推荐专区）</label>
            <input v-model="store.config.featuredPacksUrl" placeholder="https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json" class="field-control w-full px-3.5 text-xs font-mono" />
          </div>
        </div>
      </template>

      <!-- ==================== TAB 3: PERSONALIZATION ==================== -->
      <template v-else-if="sec === 'appearance'">
        <div class="surface-card p-6 space-y-5">
          <div class="flex items-center justify-between gap-4">
            <div>
              <div class="font-bold text-base">氛围主题配色</div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">柔雾渐变画布 + 毛玻璃圆润卡片，切换即刻同步系统标题栏深浅色。</div>
            </div>
            <img src="/brand/era-icon.png" alt="" class="w-12 h-12 rounded-2xl shadow-md" />
          </div>

          <div class="grid grid-cols-2 gap-3.5">
            <button
              v-for="p in THEME_PRESETS"
              :key="p.id"
              @click="store.setThemePreset(p.id)"
              class="p-4 rounded-2xl border text-left transition flex items-center justify-between gap-3 hover:-translate-y-0.5"
              :style="store.config.themePreset === p.id
                ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            >
              <div class="flex items-center gap-3">
                <span class="w-9 h-9 rounded-full border shrink-0 flex items-center justify-center shadow-inner" :style="{ background: p.bg, borderColor: 'var(--border-strong)' }">
                  <span class="w-4 h-4 rounded-full" :style="{ background: p.color }" />
                </span>
                <div>
                  <div class="text-xs font-bold">{{ p.name }}</div>
                  <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ p.desc }}</div>
                </div>
              </div>
              <Check v-if="store.config.themePreset === p.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
            </button>
          </div>
        </div>

        <div class="surface-card p-6 space-y-4">
          <div class="font-bold text-sm">首页背景图与动效微调</div>

          <div class="flex items-center justify-between gap-4 p-4 rounded-2xl border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
            <div class="flex items-center gap-3.5 min-w-0">
              <img :src="store.customHeroDataUrl || '/brand/era-hero-bg.jpg'" class="w-24 h-14 rounded-xl object-cover shrink-0 border" style="border-color: var(--border-subtle);" />
              <div class="min-w-0">
                <div class="text-xs font-semibold">自定义首页主视觉背景</div>
                <div class="text-[11px] truncate mt-0.5" style="color: var(--text-muted);">
                  {{ store.config.customHeroBackgroundPath ? '已使用自定义本地壁纸' : '当前：内置暮色方块山谷原画' }}
                </div>
              </div>
            </div>
            <div class="flex gap-2 shrink-0">
              <button @click="pickCustomHero" class="btn-primary px-3.5 py-1.5 text-xs flex items-center gap-1.5"><ImagePlus class="w-3.5 h-3.5" /> 更换壁纸</button>
              <button v-if="store.customHeroDataUrl" @click="resetHero" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1"><RotateCcw class="w-3.5 h-3.5" /> 还原默认</button>
            </div>
          </div>

          <div class="space-y-1.5">
            <div class="flex justify-between text-xs">
              <span style="color: var(--text-secondary);">首页背景暗角遮罩浓度（提升白色文字清晰度）</span>
              <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.heroDimStrength }}%</span>
            </div>
            <input type="range" min="20" max="85" step="5" v-model.number="store.config.heroDimStrength" @change="save(true)" class="w-full accent-[var(--accent)] cursor-pointer" />
          </div>

          <div class="grid grid-cols-2 gap-3 pt-1">
            <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">显示星光猫耳向导气泡</div>
                <div class="text-[11px]" style="color: var(--text-muted);">首页顶部互动小贴士与状态陪伴</div>
              </div>
              <input type="checkbox" v-model="store.config.showMascotGuide" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
            </label>

            <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">开启柔和弹簧动效与背景呼吸</div>
                <div class="text-[11px]" style="color: var(--text-muted);">低配笔记本可关闭以进一步节省 GPU</div>
              </div>
              <input type="checkbox" v-model="store.config.enableAnimations" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
            </label>
          </div>
        </div>
      </template>

      <!-- ==================== TAB 4: MULTIPLAYER, CRASH, UPDATES & SYSTEM ==================== -->
      <TranslationSettings v-else-if="sec === 'language'" />
      <template v-else>
        <!-- Auto Update Card (GitHub Releases + Domestic Mirror + SHA-256) -->
        <div class="surface-card p-5 space-y-4">
          <div class="flex items-center justify-between gap-4 flex-wrap">
            <div>
              <div class="font-bold text-sm flex items-center gap-2">
                <span>启动器自动更新（GitHub Releases）</span>
                <span class="tag-badge font-mono">当前 v{{ store.appInfo.version }}</span>
                <span
                  v-if="store.updateInfo?.hasUpdate"
                  class="tag-badge font-semibold"
                  style="background: var(--bg-active); color: var(--accent);"
                >
                  有新版本 v{{ store.updateInfo.latestVersion }}
                </span>
              </div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">
                自动跟随主下载源策略（国内默认镜像加速），强制校验 SHA-256，热更新完整保留 data/ 账号与实例。
              </div>
            </div>
            <div class="flex items-center gap-2">
              <button
                @click="store.checkForUpdates(false)"
                :disabled="store.checkingUpdate"
                class="btn-secondary px-4 py-1.5 text-xs flex items-center gap-1.5"
              >
                <RefreshCw class="w-3.5 h-3.5" :class="store.checkingUpdate ? 'animate-spin' : ''" />
                <span>{{ store.checkingUpdate ? '正在检查...' : '检查更新' }}</span>
              </button>
              <button
                v-if="store.updateInfo?.hasUpdate"
                @click="store.applyAvailableUpdate()"
                :disabled="store.applyingUpdate"
                class="btn-primary px-4 py-1.5 text-xs flex items-center gap-1.5"
              >
                <Download class="w-3.5 h-3.5" />
                <span>{{ store.applyingUpdate ? '正在更新...' : `一键热更新 v${store.updateInfo.latestVersion}` }}</span>
              </button>
            </div>
          </div>

          <div v-if="store.updateInfo?.releaseNotes" class="p-3.5 rounded-2xl border text-xs whitespace-pre-line leading-relaxed" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
            {{ store.updateInfo.releaseNotes }}
          </div>

          <div class="grid grid-cols-12 gap-3 items-center">
            <div class="col-span-7 space-y-1">
              <label class="text-[11px]" style="color: var(--text-muted);">GitHub 更新仓库（owner/repo）</label>
              <input v-model="store.config.updateRepository" placeholder="ARE-AAC/EraLauncher" class="field-control w-full px-3.5 text-xs font-mono" />
            </div>
            <div class="col-span-5 pt-4">
              <label class="flex items-center justify-between px-3.5 h-[38px] rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                <span class="text-xs font-medium">启动时自动静默检查更新</span>
                <input type="checkbox" v-model="store.config.autoCheckUpdates" class="w-4 h-4 accent-[var(--accent)]" />
              </label>
            </div>
          </div>
        </div>

        <div class="grid grid-cols-2 gap-4">
          <div class="surface-card p-5 space-y-3.5">
            <div class="font-bold text-sm">崩溃诊断与联机行为</div>

            <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">游戏异常崩溃后自动弹出诊断窗口</div>
                <div class="text-[11px]" style="color: var(--text-muted);">自动分析 crash-report 与 latest.log</div>
              </div>
              <input type="checkbox" v-model="store.config.autoOpenCrashAnalyzer" class="w-4 h-4 accent-[var(--accent)]" />
            </label>

            <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">导出错误报告自动脱敏敏感信息</div>
                <div class="text-[11px]" style="color: var(--text-muted);">隐藏 Token、UUID 与邮箱便于发群求助</div>
              </div>
              <input type="checkbox" v-model="store.config.redactCrashReports" class="w-4 h-4 accent-[var(--accent)]" />
            </label>

            <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <div>
                <div class="text-xs font-semibold">关闭启动器时自动停止陶瓦联机后台</div>
                <div class="text-[11px]" style="color: var(--text-muted);">避免关闭窗口后残留后台 P2P 进程</div>
              </div>
              <input type="checkbox" v-model="store.config.shutdownTerracottaOnExit" class="w-4 h-4 accent-[var(--accent)]" />
            </label>
          </div>

          <div class="surface-card p-5 space-y-3.5">
            <div class="font-bold text-sm">数据目录与缓存维护</div>
            <div class="p-3 rounded-2xl border text-[11px] font-mono break-all" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
              {{ store.appInfo.dataRoot }}
            </div>
            <div class="text-xs" style="color: var(--text-muted);">
              当前运行模式：<b>{{ store.appInfo.isPortable ? '绿色便携模式 (portable.flag)' : '标准 UAC 安全模式' }}</b> · 版本 {{ store.appInfo.version }}
            </div>
            <div class="flex gap-2 pt-1">
              <button @click="openDataDir" class="btn-secondary flex-1 py-2 text-xs flex items-center justify-center gap-1.5">
                <FolderOpen class="w-3.5 h-3.5" /> 打开数据目录
              </button>
              <button @click="clearCache" :disabled="busyCache" class="btn-secondary flex-1 py-2 text-xs flex items-center justify-center gap-1.5">
                <Trash2 class="w-3.5 h-3.5" /> {{ busyCache ? '清理中...' : '清理下载缓存' }}
              </button>
            </div>
          </div>
        </div>

        <div class="surface-card p-5 space-y-3">
          <div class="font-bold text-sm">微软正版登录 Azure Client ID（可选）</div>
          <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
            微软正版登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID；审批前可随时使用 LittleSkin 等外置皮肤站或离线账号。
          </p>
          <input v-model="store.config.microsoftClientId" placeholder="填入已获批的 Azure Application (client) ID..." class="field-control w-full px-3.5 text-xs font-mono" />
        </div>

        <div v-if="store.config.customNewsRssUrls?.length" class="surface-card p-5 space-y-2.5">
          <div class="font-bold text-sm">已订阅的自定义新闻 RSS</div>
          <div v-for="u in store.config.customNewsRssUrls" :key="u" class="flex items-center justify-between px-3.5 py-2 rounded-xl border text-xs font-mono" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
            <span class="truncate">{{ u }}</span>
            <button @click="removeRss(u)" class="btn-ghost p-1 text-rose-500 shrink-0"><Trash2 class="w-3.5 h-3.5" /></button>
          </div>
        </div>

        <div class="grid grid-cols-2 gap-4">
          <div class="surface-card p-5 space-y-1.5">
            <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 3</span>
            <div class="font-bold text-xs pt-1">光影启动前中文调参台 &amp; 纯本地离线自动汉化</div>
            <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);"><button @click="sec = 'language'" class="btn-secondary px-3 py-1">管理离线模型与社区词库</button></p>
          </div>
          <div class="surface-card p-5 space-y-1.5">
            <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 4 · 实例库</span>
            <div class="font-bold text-xs pt-1">官方 DLC 分级中心（含存档保险库）与增量更新</div>
            <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);">在「实例」中订阅整合包并管理 DLC；停用三级拓展时隔离已绑定的世界。</p>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
