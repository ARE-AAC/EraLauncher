<script setup lang="ts">
import { onMounted, ref } from 'vue'
import {
  Play, FolderOpen, Share2, Download, Sparkles, User, ChevronRight,
  Globe, Sliders, Puzzle, Newspaper, ExternalLink, Plus, Layers, Terminal
} from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'
import SkinViewer3D from '../components/SkinViewer3D.vue'

const emit = defineEmits<{ (e: 'open-accounts'): void; (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()
const recentNews = ref<any[]>([])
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
  <div class="h-full w-full flex overflow-hidden era-canvas">
    <!-- LEFT CONTROL PANEL (296px — Familiar PCL-style intuitive control tower) -->
    <aside class="w-[300px] shrink-0 era-sidebar p-4 flex flex-col justify-between gap-3 overflow-y-auto">
      <div class="space-y-3">
        <!-- Account Selector Card -->
        <button
          @click="emit('open-accounts')"
          class="w-full era-card rounded-2xl px-3.5 py-2.5 flex items-center justify-between hover:border-[var(--era-accent)] transition text-left"
        >
          <div class="flex items-center gap-2.5 min-w-0">
            <div class="w-9 h-9 rounded-xl flex items-center justify-center shrink-0" style="background: var(--era-accent-soft); color: var(--era-accent);">
              <User class="w-4 h-4" />
            </div>
            <div class="min-w-0">
              <div class="text-sm font-bold truncate">{{ store.activeAccount?.username || '点击登录账号' }}</div>
              <div class="text-[11px] text-[var(--era-muted)]">
                {{ store.activeAccount?.type === 'Microsoft' ? '微软正版账号' : store.activeAccount?.type === 'AuthlibInjector' ? '外置皮肤站账号' : '离线游玩模式' }}
              </div>
            </div>
          </div>
          <ChevronRight class="w-4 h-4 opacity-50 shrink-0" />
        </button>

        <!-- Interactive 3D Skin Stage -->
        <SkinViewer3D />
      </div>

      <!-- Bottom Version Selector + Big Launch CTA -->
      <div class="space-y-2.5 pt-2 border-t" style="border-color: var(--era-border);">
        <div class="space-y-1.5">
          <div class="flex items-center justify-between text-[11px] text-[var(--era-muted)] px-0.5">
            <span>当前游戏实例</span>
            <button @click="store.openMoreTab('instances')" class="hover:underline" style="color: var(--era-accent);">管理全部</button>
          </div>
          <select
            v-if="store.instances.length > 0"
            :value="store.activeInstance?.id"
            @change="store.setActiveInstance(($event.target as HTMLSelectElement).value)"
            class="w-full era-input rounded-xl px-3 py-2 text-xs font-semibold cursor-pointer"
          >
            <option v-for="inst in store.instances" :key="inst.id" :value="inst.id" style="background: var(--era-surface-solid); color: var(--era-text);">
              {{ inst.name }} ({{ inst.mcVersion }} · {{ inst.loaderType }})
            </option>
          </select>
          <button
            v-else
            @click="emit('open-import')"
            class="w-full era-input rounded-xl px-3 py-2 text-xs text-[var(--era-muted)] text-left flex items-center justify-between"
          >
            <span>暂未选择版本，点击导入或下载</span>
            <Plus class="w-3.5 h-3.5" />
          </button>
        </div>

        <div v-if="store.launchProgress" class="px-1">
          <div class="flex justify-between text-[11px] font-semibold">
            <span>{{ store.launchProgress.stage }}</span>
            <span>{{ Math.round(store.launchProgress.percent) }}%</span>
          </div>
          <div class="h-1.5 rounded-full overflow-hidden mt-1" style="background: var(--era-chip-bg);">
            <div class="h-full rounded-full transition-all" :style="{ width: `${store.launchProgress.percent}%`, background: 'var(--era-accent)' }" />
          </div>
        </div>

        <button
          @click="store.launchActiveInstance"
          :disabled="store.isLaunching || !store.activeInstance"
          class="w-full py-3.5 rounded-2xl accent-btn text-sm flex items-center justify-center gap-2 shadow-lg disabled:opacity-45"
        >
          <Play class="w-4 h-4 fill-current" />
          <span>{{ store.isLaunching ? '正在启动游戏...' : '启动游戏' }}</span>
        </button>

        <div class="grid grid-cols-3 gap-1.5">
          <button @click="emit('open-import')" class="py-1.5 rounded-lg era-chip hover:opacity-80 text-[11px] font-medium">导入整合包</button>
          <button @click="emit('open-export')" :disabled="!store.activeInstance" class="py-1.5 rounded-lg era-chip hover:opacity-80 text-[11px] font-medium disabled:opacity-40">导出 PCL</button>
          <button @click="openInstanceFolder" :disabled="!store.activeInstance" class="py-1.5 rounded-lg era-chip hover:opacity-80 text-[11px] font-medium disabled:opacity-40">游戏目录</button>
        </div>
      </div>
    </aside>

    <!-- RIGHT RICH CONTENT DASHBOARD -->
    <section class="flex-1 overflow-y-auto p-6 space-y-5">
      <!-- Hero Instance Banner Card -->
      <div
        class="rounded-3xl p-6 relative overflow-hidden border shadow-sm"
        style="background: linear-gradient(125deg, var(--era-header-from), var(--era-header-to)); color: var(--era-header-text); border-color: var(--era-border);"
      >
        <div class="relative z-10 flex items-center justify-between gap-6">
          <div class="space-y-2.5 max-w-xl">
            <div class="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-white/15 backdrop-blur text-[11px] font-semibold">
              <Sparkles class="w-3.5 h-3.5" />
              <span v-if="store.activeInstance">MC {{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }} {{ store.activeInstance.loaderVersion || '' }}</span>
              <span v-else>纪元启动器 · 现代轻量全生态互通</span>
            </div>

            <h1 class="text-2xl font-extrabold tracking-tight">
              {{ store.activeInstance ? store.activeInstance.name : '开始你的方块世界之旅' }}
            </h1>

            <p class="text-xs opacity-85 leading-relaxed">
              {{ store.activeInstance?.theme?.tagline || '支持一键下载原版/Mod/光影/资源包/整合包/3D 皮肤，支持 PCL2/Modrinth/HMCL 全格式无损导入与反向导出。' }}
            </p>

            <div class="flex flex-wrap gap-2 pt-1.5">
              <template v-if="!store.activeInstance">
                <button @click="quickAdoptBohemia" class="px-4 py-2 rounded-xl bg-white text-slate-900 font-bold text-xs flex items-center gap-1.5 shadow hover:brightness-95 transition">
                  <Sparkles class="w-3.5 h-3.5" /> 一键纳管《波西米亚纪年》
                </button>
                <button @click="store.openDownloadChannel('vanilla')" class="px-4 py-2 rounded-xl bg-white/18 hover:bg-white/25 text-xs font-semibold flex items-center gap-1.5 transition">
                  <Download class="w-3.5 h-3.5" /> 下载原版游戏
                </button>
              </template>
              <template v-else>
                <button @click="store.openDownloadChannel('mod')" class="px-3.5 py-1.5 rounded-xl bg-white text-slate-900 font-bold text-xs flex items-center gap-1.5 shadow hover:brightness-95 transition">
                  <Download class="w-3.5 h-3.5" /> 添加 Mod（自动补前置）
                </button>
                <button @click="store.openDownloadChannel('shader')" class="px-3.5 py-1.5 rounded-xl bg-white/18 hover:bg-white/25 text-xs font-semibold transition">
                  下载光影包
                </button>
                <button @click="emit('open-export')" class="px-3.5 py-1.5 rounded-xl bg-white/18 hover:bg-white/25 text-xs font-semibold flex items-center gap-1 transition">
                  <Share2 class="w-3.5 h-3.5" /> 导出 PCL2 包
                </button>
                <button @click="showLogs = !showLogs" class="px-3 py-1.5 rounded-xl bg-black/20 hover:bg-black/30 text-xs flex items-center gap-1 transition">
                  <Terminal class="w-3.5 h-3.5" /> 日志 ({{ store.launchLogs.length }})
                </button>
              </template>
            </div>
          </div>

          <div v-if="store.activeInstance" class="grid grid-cols-2 gap-2.5 shrink-0 min-w-[200px]">
            <div class="rounded-2xl bg-white/15 backdrop-blur px-4 py-2.5">
              <div class="text-[11px] opacity-80">已装 Mod</div>
              <div class="text-xl font-extrabold">{{ store.activeInstance.modCount }}</div>
            </div>
            <div class="rounded-2xl bg-white/15 backdrop-blur px-4 py-2.5">
              <div class="text-[11px] opacity-80">光影包</div>
              <div class="text-xl font-extrabold">{{ store.activeInstance.shaderCount }}</div>
            </div>
            <div class="rounded-2xl bg-white/15 backdrop-blur px-4 py-2.5">
              <div class="text-[11px] opacity-80">资源包</div>
              <div class="text-xl font-extrabold">{{ store.activeInstance.resourcePackCount }}</div>
            </div>
            <div class="rounded-2xl bg-white/15 backdrop-blur px-4 py-2.5">
              <div class="text-[11px] opacity-80">分配内存</div>
              <div class="text-xl font-extrabold">{{ (store.activeInstance.memoryMb / 1024).toFixed(1) }}G</div>
            </div>
          </div>
        </div>
      </div>

      <!-- Optional Live Console -->
      <div v-if="showLogs && store.launchLogs.length" class="era-card rounded-2xl p-3.5 max-h-40 overflow-y-auto font-mono text-[11px] space-y-0.5">
        <div v-for="(line, i) in store.launchLogs.slice(-60)" :key="i" class="truncate opacity-85">{{ line }}</div>
      </div>

      <!-- Quick Action Feature Grid (4 Vibrant Cards) -->
      <div class="grid grid-cols-4 gap-3.5">
        <button @click="store.openDownloadChannel('modpack')" class="era-card rounded-2xl p-4 text-left hover:-translate-y-0.5 hover:border-[var(--era-accent)] transition">
          <div class="w-9 h-9 rounded-xl flex items-center justify-center mb-2.5" style="background: var(--era-accent-soft); color: var(--era-accent);">
            <Download class="w-4 h-4" />
          </div>
          <div class="font-bold text-sm">资源下载中心</div>
          <div class="text-[11px] text-[var(--era-muted)] mt-0.5">原版 / Mod / 整合包 / 光影 / 皮肤</div>
        </button>

        <button @click="store.nav = 'multiplayer'" class="era-card rounded-2xl p-4 text-left hover:-translate-y-0.5 hover:border-[var(--era-accent)] transition">
          <div class="w-9 h-9 rounded-xl flex items-center justify-center mb-2.5 bg-emerald-500/15 text-emerald-500">
            <Globe class="w-4 h-4" />
          </div>
          <div class="font-bold text-sm">陶瓦 P2P 联机</div>
          <div class="text-[11px] text-[var(--era-muted)] mt-0.5">免穿透开房加房 · 跨启动器互通</div>
        </button>

        <button @click="store.openMoreTab('shaders')" class="era-card rounded-2xl p-4 text-left hover:-translate-y-0.5 hover:border-[var(--era-accent)] transition">
          <div class="w-9 h-9 rounded-xl flex items-center justify-center mb-2.5 bg-amber-500/15 text-amber-500">
            <Sliders class="w-4 h-4" />
          </div>
          <div class="font-bold text-sm">光影调参工作台</div>
          <div class="text-[11px] text-[var(--era-muted)] mt-0.5">进游戏前中文可视化调画质参数</div>
        </button>

        <button @click="store.openMoreTab('dlc')" class="era-card rounded-2xl p-4 text-left hover:-translate-y-0.5 hover:border-[var(--era-accent)] transition">
          <div class="w-9 h-9 rounded-xl flex items-center justify-center mb-2.5 bg-purple-500/15 text-purple-500">
            <Puzzle class="w-4 h-4" />
          </div>
          <div class="font-bold text-sm">官方 DLC 拓展</div>
          <div class="text-[11px] text-[var(--era-muted)] mt-0.5">独立开关 · Tier 3 存档保险库护航</div>
        </button>
      </div>

      <!-- Live Minecraft Community Highlights -->
      <div class="era-card rounded-2xl p-5 space-y-3.5">
        <div class="flex items-center justify-between">
          <div class="font-bold text-sm flex items-center gap-2">
            <Newspaper class="w-4 h-4" style="color: var(--era-accent);" />
            <span>Minecraft 社区最新动态</span>
          </div>
          <button @click="store.openMoreTab('news')" class="text-xs font-medium hover:underline" style="color: var(--era-accent);">
            查看全部资讯 →
          </button>
        </div>

        <div v-if="recentNews.length === 0" class="text-xs text-[var(--era-muted)] py-4 text-center">
          正在拉取 Mojang 官方新闻与 Modrinth 热门更新...
        </div>

        <div v-else class="grid grid-cols-2 gap-3">
          <div
            v-for="item in recentNews"
            :key="item.id"
            @click="openUrl(item.url)"
            class="flex gap-3 p-2.5 rounded-xl era-chip hover:opacity-90 cursor-pointer transition items-center"
          >
            <img v-if="item.imageUrl" :src="item.imageUrl" class="w-16 h-12 rounded-lg object-cover shrink-0 bg-black/20" />
            <div class="min-w-0 flex-1">
              <div class="text-xs font-semibold truncate">{{ item.title }}</div>
              <div class="text-[11px] text-[var(--era-muted)] flex items-center gap-2 mt-0.5">
                <span>{{ item.sourceName }}</span>
                <span>·</span>
                <span>{{ item.publishedUtc?.slice(0, 10) }}</span>
              </div>
            </div>
            <ExternalLink class="w-3.5 h-3.5 opacity-50 shrink-0" />
          </div>
        </div>
      </div>

      <!-- Quick Instance Strip -->
      <div v-if="store.instances.length > 0" class="era-card rounded-2xl p-5 space-y-3">
        <div class="flex items-center justify-between">
          <div class="font-bold text-sm flex items-center gap-2">
            <Layers class="w-4 h-4" style="color: var(--era-accent);" />
            <span>我的游戏实例（{{ store.instances.length }}）</span>
          </div>
          <div class="flex gap-2">
            <button @click="quickAdoptBohemia" class="text-xs px-2.5 py-1 rounded-lg era-chip hover:opacity-80">纳管波西米亚</button>
            <button @click="emit('open-import')" class="text-xs px-2.5 py-1 rounded-lg era-chip hover:opacity-80">导入其他包</button>
          </div>
        </div>
        <div class="grid grid-cols-3 gap-2.5">
          <div
            v-for="inst in store.instances.slice(0, 6)"
            :key="inst.id"
            @click="store.setActiveInstance(inst.id)"
            class="p-3 rounded-xl border cursor-pointer transition"
            :style="store.activeInstance?.id === inst.id
              ? { borderColor: 'var(--era-accent)', background: 'var(--era-accent-soft)' }
              : { borderColor: 'var(--era-border)', background: 'var(--era-chip-bg)' }"
          >
            <div class="font-bold text-xs truncate">{{ inst.name }}</div>
            <div class="text-[11px] text-[var(--era-muted)] mt-0.5">{{ inst.mcVersion }} · {{ inst.loaderType }} · {{ inst.modCount }} Mod</div>
          </div>
        </div>
      </div>
    </section>
  </div>
</template>
