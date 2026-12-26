<script setup lang="ts">
import { onMounted, ref, computed } from 'vue'
import {
  Play, FolderOpen, Share2, Download, User, ChevronRight, Globe,
  Newspaper, ExternalLink, Plus, Layers, Terminal, AlertTriangle, PackagePlus
} from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'
import SkinViewer3D from '../components/SkinViewer3D.vue'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'

const emit = defineEmits<{ (e: 'open-accounts'): void; (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()
const recentNews = ref<any[]>([])
const showLogs = ref(false)

const instanceSelectGroups = computed<SelectOptionGroup[]>(() => [
  {
    options: store.instances.map((i) => ({
      value: i.id,
      label: `${i.name} (${i.mcVersion} · ${i.loaderType})`
    }))
  }
])

async function openInstanceFolder() {
  if (!store.activeInstance) return
  await bridge.call('instances.openFolder', { id: store.activeInstance.id }).catch(() => {})
}

async function quickAdoptBohemia() {
  try {
    const inst = await bridge.call<any>('instances.adopt', { path: 'D:\\Games\\波西米亚纪年' })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已零拷贝纳管「${inst.name}」（${inst.modCount} 个 Mod）`, 'success')
  } catch {
    emit('open-import')
  }
}

async function openUrl(url: string) {
  await bridge.call('app.openExternalUrl', { url }).catch(() => {})
}

onMounted(async () => {
  if (!bridge.isHostAvailable) return
  try {
    const res = await bridge.call<any>('news.feed', { category: 'all', forceRefresh: false })
    recentNews.value = (res.items || []).slice(0, 4)
  } catch {}
})
</script>

<template>
  <div class="h-full w-full flex overflow-hidden">
    <!-- LEFT CONTROL COLUMN (288px — Clean Native Sidebar) -->
    <aside
      class="w-[288px] shrink-0 p-4 flex flex-col justify-between gap-3 overflow-y-auto border-r"
      style="background: var(--bg-surface); border-color: var(--border-subtle);"
    >
      <div class="space-y-3">
        <!-- Account Selector -->
        <button
          @click="emit('open-accounts')"
          class="w-full rounded-lg border px-3 py-2 flex items-center justify-between text-left transition"
          style="background: var(--bg-subtle); border-color: var(--border-subtle);"
        >
          <div class="flex items-center gap-2.5 min-w-0">
            <div
              class="w-8 h-8 rounded-md flex items-center justify-center shrink-0"
              style="background: var(--accent-soft); color: var(--accent);"
            >
              <User class="w-4 h-4" />
            </div>
            <div class="min-w-0">
              <div class="text-xs font-semibold truncate">{{ store.activeAccount?.username || '点击登录账号' }}</div>
              <div class="text-[11px]" style="color: var(--text-muted);">
                {{ store.activeAccount?.type === 'Microsoft' ? '微软正版' : store.activeAccount?.type === 'AuthlibInjector' ? '外置皮肤站' : '离线模式' }}
              </div>
            </div>
          </div>
          <ChevronRight class="w-4 h-4 opacity-50 shrink-0" />
        </button>

        <!-- 3D Skin Stage -->
        <SkinViewer3D />
      </div>

      <!-- Bottom Instance Selector & Launch CTA -->
      <div class="space-y-2.5 pt-3 border-t" style="border-color: var(--border-subtle);">
        <div class="space-y-1.5">
          <div class="flex items-center justify-between text-[11px] px-0.5" style="color: var(--text-muted);">
            <span>当前游戏实例</span>
            <button @click="store.openMoreTab('instances')" class="hover:underline font-medium" style="color: var(--accent);">管理全部</button>
          </div>

          <EraSelect
            v-if="store.instances.length > 0 && store.activeInstance"
            :model-value="store.activeInstance.id"
            :groups="instanceSelectGroups"
            @update:model-value="store.setActiveInstance($event)"
          />

          <button
            v-else
            @click="emit('open-import')"
            class="field-control w-full px-3 text-xs text-left flex items-center justify-between"
            style="color: var(--text-muted);"
          >
            <span>暂未选择版本，点击导入或下载</span>
            <Plus class="w-3.5 h-3.5" />
          </button>
        </div>

        <div v-if="store.launchProgress" class="px-0.5">
          <div class="flex justify-between text-[11px] font-medium">
            <span class="truncate">{{ store.launchProgress.stage }}</span>
            <span class="font-mono">{{ Math.round(store.launchProgress.percent) }}%</span>
          </div>
          <div class="h-1.5 rounded-full overflow-hidden mt-1" style="background: var(--bg-subtle);">
            <div class="h-full rounded-full transition-all" :style="{ width: `${store.launchProgress.percent}%`, background: 'var(--accent)' }" />
          </div>
        </div>

        <button
          @click="store.launchActiveInstance"
          :disabled="store.isLaunching || !store.activeInstance"
          class="btn-primary w-full h-10 text-[13px] flex items-center justify-center gap-2"
        >
          <Play class="w-4 h-4 fill-current" />
          <span>{{ store.isLaunching ? '正在启动游戏...' : '启动游戏' }}</span>
        </button>

        <div class="grid grid-cols-2 gap-1.5">
          <button @click="emit('open-import')" class="btn-secondary py-1.5 text-[11px] flex items-center justify-center gap-1">
            <PackagePlus class="w-3 h-3" /> 导入整合包
          </button>
          <button @click="emit('open-export')" :disabled="!store.activeInstance" class="btn-secondary py-1.5 text-[11px] flex items-center justify-center gap-1">
            <Share2 class="w-3 h-3" /> 导出 PCL2
          </button>
          <button @click="openInstanceFolder" :disabled="!store.activeInstance" class="btn-secondary py-1.5 text-[11px] flex items-center justify-center gap-1">
            <FolderOpen class="w-3 h-3" /> 游戏目录
          </button>
          <button @click="store.analyzeInstanceCrash()" :disabled="!store.activeInstance" class="btn-secondary py-1.5 text-[11px] flex items-center justify-center gap-1">
            <AlertTriangle class="w-3 h-3" /> 崩溃分析
          </button>
        </div>
      </div>
    </aside>

    <!-- RIGHT WORKSPACE -->
    <section class="flex-1 overflow-y-auto p-6">
      <div class="max-w-5xl mx-auto space-y-4">
        <!-- Restrained Instance Overview Surface Card -->
        <div class="surface-card p-5 space-y-4">
          <div class="flex items-start justify-between gap-6">
            <div class="space-y-1.5 min-w-0">
              <div class="flex items-center gap-2 flex-wrap">
                <span
                  class="px-2 py-0.5 rounded text-[11px] font-semibold"
                  style="background: var(--accent-soft); color: var(--accent);"
                >
                  <template v-if="store.activeInstance">MC {{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }} {{ store.activeInstance.loaderVersion || '' }}</template>
                  <template v-else>就绪 · 尚未添加实例</template>
                </span>
                <span v-if="store.activeInstance?.isExternalManaged" class="tag-badge">零拷贝外部纳管</span>
              </div>

              <h1 class="text-xl font-bold tracking-tight truncate">
                {{ store.activeInstance ? store.activeInstance.name : '欢迎使用纪元启动器' }}
              </h1>

              <p class="text-xs leading-relaxed max-w-2xl" style="color: var(--text-secondary);">
                {{ store.activeInstance?.theme?.tagline || '支持原版、Mod、整合包、光影与 3D 皮肤一站式下载，兼容 PCL2 / Modrinth / CurseForge / HMCL 全格式导入与反向导出。' }}
              </p>
            </div>

            <!-- Compact Stats Grid -->
            <div v-if="store.activeInstance" class="grid grid-cols-4 gap-2 shrink-0">
              <div class="px-3 py-2 rounded-lg border text-center min-w-[68px]" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                <div class="text-base font-bold leading-tight">{{ store.activeInstance.modCount }}</div>
                <div class="text-[10.5px] mt-0.5" style="color: var(--text-muted);">Mod</div>
              </div>
              <div class="px-3 py-2 rounded-lg border text-center min-w-[68px]" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                <div class="text-base font-bold leading-tight">{{ store.activeInstance.shaderCount }}</div>
                <div class="text-[10.5px] mt-0.5" style="color: var(--text-muted);">光影</div>
              </div>
              <div class="px-3 py-2 rounded-lg border text-center min-w-[68px]" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                <div class="text-base font-bold leading-tight">{{ store.activeInstance.resourcePackCount }}</div>
                <div class="text-[10.5px] mt-0.5" style="color: var(--text-muted);">资源包</div>
              </div>
              <div class="px-3 py-2 rounded-lg border text-center min-w-[68px]" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                <div class="text-base font-bold leading-tight">{{ (store.activeInstance.memoryMb / 1024).toFixed(1) }}G</div>
                <div class="text-[10.5px] mt-0.5" style="color: var(--text-muted);">内存</div>
              </div>
            </div>
          </div>

          <div class="flex items-center flex-wrap gap-2 pt-3 border-t" style="border-color: var(--border-subtle);">
            <template v-if="!store.activeInstance">
              <button @click="quickAdoptBohemia" class="btn-primary px-4 py-1.5 text-xs flex items-center gap-1.5">
                <FolderOpen class="w-3.5 h-3.5" /> 一键纳管《波西米亚纪年》
              </button>
              <button @click="store.openDownloadChannel('vanilla')" class="btn-secondary px-3.5 py-1.5 text-xs flex items-center gap-1.5">
                <Download class="w-3.5 h-3.5" /> 下载原版游戏
              </button>
              <button @click="emit('open-import')" class="btn-secondary px-3.5 py-1.5 text-xs">
                导入其他整合包
              </button>
            </template>
            <template v-else>
              <button @click="store.openDownloadChannel('mod')" class="btn-primary px-3.5 py-1.5 text-xs flex items-center gap-1.5">
                <Download class="w-3.5 h-3.5" /> 添加 Mod（自动补前置）
              </button>
              <button @click="store.openDownloadChannel('shader')" class="btn-secondary px-3 py-1.5 text-xs">
                下载光影包
              </button>
              <button @click="emit('open-export')" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1.5">
                <Share2 class="w-3.5 h-3.5" /> 导出整合包
              </button>
              <button @click="store.analyzeInstanceCrash()" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1.5">
                <AlertTriangle class="w-3.5 h-3.5" /> 崩溃诊断 / 导出错误报告
              </button>
              <button @click="showLogs = !showLogs" class="btn-ghost px-2.5 py-1.5 text-xs flex items-center gap-1 ml-auto">
                <Terminal class="w-3.5 h-3.5" /> 控制台 ({{ store.launchLogs.length }})
              </button>
            </template>
          </div>
        </div>

        <!-- Optional Live Console -->
        <div v-if="showLogs" class="surface-card p-3.5 space-y-2">
          <div class="flex items-center justify-between text-xs">
            <span class="font-semibold">实时运行输出</span>
            <button @click="store.analyzeInstanceCrash()" class="text-[11px] hover:underline" style="color: var(--accent);">
              打开 PCL 崩溃日志分析器
            </button>
          </div>
          <div
            class="rounded-md p-2.5 max-h-40 overflow-y-auto font-mono text-[11px] space-y-0.5 border"
            style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);"
          >
            <div v-if="store.launchLogs.length === 0" style="color: var(--text-muted);">尚未产生运行日志。</div>
            <div v-for="(line, i) in store.launchLogs.slice(-60)" :key="i" class="truncate">{{ line }}</div>
          </div>
        </div>

        <!-- 4 Live Utility Shortcuts -->
        <div class="grid grid-cols-4 gap-3">
          <button @click="store.openDownloadChannel('mod')" class="surface-card p-4 text-left transition hover:border-[var(--border-strong)]">
            <div class="w-8 h-8 rounded-md flex items-center justify-center mb-2.5" style="background: var(--accent-soft); color: var(--accent);">
              <Download class="w-4 h-4" />
            </div>
            <div class="font-semibold text-xs">全资源下载中心</div>
            <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">原版 / Mod / 整合包 / 皮肤</div>
          </button>

          <button @click="store.nav = 'multiplayer'" class="surface-card p-4 text-left transition hover:border-[var(--border-strong)]">
            <div class="w-8 h-8 rounded-md flex items-center justify-center mb-2.5 bg-emerald-500/12 text-emerald-600">
              <Globe class="w-4 h-4" />
            </div>
            <div class="font-semibold text-xs">陶瓦 P2P 联机</div>
            <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">一键开房加房 · 跨启动器互通</div>
          </button>

          <button @click="store.openMoreTab('instances')" class="surface-card p-4 text-left transition hover:border-[var(--border-strong)]">
            <div class="w-8 h-8 rounded-md flex items-center justify-center mb-2.5 bg-amber-500/12 text-amber-600">
              <Layers class="w-4 h-4" />
            </div>
            <div class="font-semibold text-xs">实例与导入导出</div>
            <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">支持 PCL2 / MR / CF / HMCL</div>
          </button>

          <button @click="store.analyzeInstanceCrash()" class="surface-card p-4 text-left transition hover:border-[var(--border-strong)]">
            <div class="w-8 h-8 rounded-md flex items-center justify-center mb-2.5 bg-rose-500/12 text-rose-600">
              <AlertTriangle class="w-4 h-4" />
            </div>
            <div class="font-semibold text-xs">崩溃日志诊断</div>
            <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">定位冲突模组 · 导出脱敏报告</div>
          </button>
        </div>

        <!-- Community News Strip -->
        <div class="surface-card p-4 space-y-3">
          <div class="flex items-center justify-between">
            <div class="font-semibold text-xs flex items-center gap-1.5">
              <Newspaper class="w-3.5 h-3.5" style="color: var(--accent);" />
              <span>Minecraft 社区动态</span>
            </div>
            <button @click="store.openMoreTab('news')" class="text-[11px] font-medium hover:underline" style="color: var(--accent);">
              全部资讯
            </button>
          </div>

          <div v-if="recentNews.length === 0" class="text-xs py-3 text-center" style="color: var(--text-muted);">
            正在同步 Mojang 官方新闻与 Modrinth 更新...
          </div>

          <div v-else class="grid grid-cols-2 gap-2.5">
            <div
              v-for="item in recentNews"
              :key="item.id"
              @click="openUrl(item.url)"
              class="flex gap-3 p-2.5 rounded-lg border cursor-pointer transition items-center"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <img v-if="item.imageUrl" :src="item.imageUrl" class="w-14 h-10 rounded object-cover shrink-0 bg-black/15" />
              <div class="min-w-0 flex-1">
                <div class="text-xs font-medium truncate">{{ item.title }}</div>
                <div class="text-[10.5px] flex items-center gap-1.5 mt-0.5" style="color: var(--text-muted);">
                  <span>{{ item.sourceName }}</span>
                  <span>·</span>
                  <span>{{ item.publishedUtc?.slice(0, 10) }}</span>
                </div>
              </div>
              <ExternalLink class="w-3.5 h-3.5 opacity-45 shrink-0" />
            </div>
          </div>
        </div>

        <!-- Quick Instance Switcher -->
        <div v-if="store.instances.length > 0" class="surface-card p-4 space-y-3">
          <div class="flex items-center justify-between">
            <div class="font-semibold text-xs flex items-center gap-1.5">
              <Layers class="w-3.5 h-3.5" style="color: var(--accent);" />
              <span>我的实例（{{ store.instances.length }}）</span>
            </div>
            <div class="flex gap-1.5">
              <button @click="quickAdoptBohemia" class="btn-secondary px-2.5 py-1 text-[11px]">纳管波西米亚</button>
              <button @click="emit('open-import')" class="btn-secondary px-2.5 py-1 text-[11px]">导入整合包</button>
            </div>
          </div>
          <div class="grid grid-cols-3 gap-2.5">
            <div
              v-for="inst in store.instances.slice(0, 6)"
              :key="inst.id"
              @click="store.setActiveInstance(inst.id)"
              class="p-3 rounded-lg border cursor-pointer transition"
              :style="store.activeInstance?.id === inst.id
                ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            >
              <div class="font-semibold text-xs truncate">{{ inst.name }}</div>
              <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ inst.mcVersion }} · {{ inst.loaderType }} · {{ inst.modCount }} Mod</div>
            </div>
          </div>
        </div>
      </div>
    </section>
  </div>
</template>
