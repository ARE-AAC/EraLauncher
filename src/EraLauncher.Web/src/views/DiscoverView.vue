<script setup lang="ts">
import { ref, onMounted, watch, computed } from 'vue'
import {
  Search, ExternalLink, Download, Package, Sparkles, Image, Database,
  Shirt, Box, Cpu, ChevronDown, ChevronRight, RotateCcw, Heart, FolderInput, X, CheckCircle2
} from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore, type DownloadChannel } from '../stores/appStore'

const emit = defineEmits<{ (e: 'open-import'): void }>()
const store = useAppStore()

// Left sidebar menu mirroring PCL2's beloved intuitive hierarchy + Skins
const channel = computed({
  get: () => store.downloadChannel,
  set: (v: DownloadChannel) => { store.downloadChannel = v }
})

const versionPresets = ['26.4', '26.2', '26.1', '1.21.11', '1.21.8', '1.21.4', '1.21.1', '1.20.1', '1.19.2', '1.18.2', '1.16.5', '1.12.2', '1.7.10']

// PCL-grade Chinese grouped categories mapped to Modrinth category slugs
const categoryGroupsByChannel: Record<string, { group?: string; options: { value: string; label: string }[] }[]> = {
  mod: [
    { group: '世界元素', options: [{ value: 'worldgen', label: '世界生成 / 生物群系 / 维度 / 天然结构' }] },
    { group: '科技与农业', options: [{ value: 'technology', label: '科技 / 管道 / 自动化 / 能源 / 红石' }, { value: 'food', label: '食物与烹饪 / 农业' }] },
    { group: '玩法与机制', options: [
      { value: 'game-mechanics', label: '游戏机制' }, { value: 'transportation', label: '运输' },
      { value: 'storage', label: '仓储' }, { value: 'magic', label: '魔法' },
      { value: 'adventure', label: '冒险' }, { value: 'decoration', label: '装饰' },
      { value: 'mobs', label: '生物' }, { value: 'utility', label: '实用' },
      { value: 'equipment', label: '装备与工具' }, { value: 'optimization', label: '性能优化' },
      { value: 'social', label: '信息与社交' }, { value: 'management', label: '服务器管理' },
      { value: 'library', label: '支持库' }
    ]}
  ],
  modpack: [
    { options: [
      { value: 'multiplayer', label: '多人' }, { value: 'optimization', label: '性能优化' },
      { value: 'challenging', label: '硬核' }, { value: 'combat', label: '战斗' },
      { value: 'quests', label: '任务' }, { value: 'technology', label: '科技' },
      { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
      { value: 'kitchen-sink', label: '水槽包' }, { value: 'lightweight', label: '轻量整合' },
      { value: 'vanilla-like', label: '原版改良' }
    ]}
  ],
  datapack: [
    { options: [
      { value: 'game-mechanics', label: '游戏机制' }, { value: 'worldgen', label: '世界生成' },
      { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
      { value: 'decoration', label: '装饰' }, { value: 'mobs', label: '生物' },
      { value: 'utility', label: '实用' }, { value: 'equipment', label: '装备与工具' },
      { value: 'optimization', label: '性能优化' }, { value: 'library', label: '支持库' }
    ]}
  ],
  resourcepack: [
    { group: '风格', options: [
      { value: 'vanilla-like', label: '原版风' }, { value: 'realistic', label: '写实风' },
      { value: 'simplistic', label: '简洁' }, { value: 'themed', label: '主题化 / 中世纪' },
      { value: 'decoration', label: '装饰' }, { value: 'combat', label: '战斗' },
      { value: 'utility', label: '实用' }, { value: 'tweaks', label: '改良' },
      { value: 'cursed', label: '鬼畜' }
    ]},
    { group: '特性', options: [
      { value: 'entities', label: '含实体' }, { value: 'audio', label: '含声音' },
      { value: 'fonts', label: '含字体' }, { value: 'models', label: '含模型' },
      { value: 'locale', label: '含语言' }, { value: 'gui', label: '含 UI' },
      { value: 'core-shaders', label: '核心着色器' }, { value: 'modded', label: '兼容 Mod' }
    ]},
    { group: '分辨率', options: [
      { value: '8x-', label: '8x 或更低' }, { value: '16x', label: '16x' },
      { value: '32x', label: '32x' }, { value: '48x', label: '48x' },
      { value: '64x', label: '64x' }, { value: '128x', label: '128x' },
      { value: '256x', label: '256x' }, { value: '512x+', label: '512x 或更高' }
    ]}
  ],
  shader: [
    { group: '风格', options: [
      { value: 'vanilla-like', label: '原版风' }, { value: 'fantasy', label: '幻想风' },
      { value: 'realistic', label: '写实风' }, { value: 'semi-realistic', label: '半写实风' },
      { value: 'cartoon', label: '卡通风' }
    ]},
    { group: '特性', options: [
      { value: 'colored-lighting', label: '彩色光照' }, { value: 'path-tracing', label: '路径追踪' },
      { value: 'pbr', label: 'PBR' }, { value: 'reflections', label: '反射' }
    ]},
    { group: '性能负荷', options: [
      { value: 'potato', label: '极低' }, { value: 'low', label: '低' },
      { value: 'medium', label: '中' }, { value: 'high', label: '高' }
    ]},
    { group: '加载器', options: [
      { value: 'iris', label: 'Iris' }, { value: 'optifine', label: 'OptiFine' }
    ]}
  ]
}

// Filters
const query = ref('')
const mcVersion = ref('')
const loader = ref('all')
const category = ref('all')
const sort = ref('downloads')
const page = ref(1)
const pageSize = 20
const totalHits = ref(0)

// Vanilla Manifest state
const manifest = ref<any>(null)
const openGroups = ref<Record<string, boolean>>({ releases: true, snapshots: false, olds: false, april: false })
const installVerModal = ref<string | null>(null)
const installVerName = ref('')
const installVerLoader = ref<'Vanilla' | 'NeoForge' | 'Fabric' | 'Forge'>('NeoForge')
const installingVer = ref(false)

// Skin Gallery state
const skinSort = ref<'likes' | 'time'>('likes')
const skinFilter = ref<'skin' | 'cape'>('skin')
const skinPage = ref(1)
const skinHasMore = ref(false)
const skins = ref<any[]>([])

// General Resource list & Detail
const loading = ref(false)
const items = ref<any[]>([])
const selectedItem = ref<any>(null)
const fullLinks = ref<any[]>([])
const busyAction = ref(false)
const lastInstallReport = ref<any>(null)

async function loadVanillaManifest() {
  loading.value = true
  try {
    manifest.value = await bridge.call('discover.versions', { forceRefresh: false })
  } catch (e: any) {
    store.showNotice(e.message || '加载官方版本列表失败', 'error')
  } finally {
    loading.value = false
  }
}

async function runSearch(resetPage = true) {
  if (channel.value === 'vanilla') {
    await loadVanillaManifest()
    return
  }

  if (resetPage) {
    page.value = 1
    skinPage.value = 1
  }

  loading.value = true
  try {
    if (channel.value === 'skin') {
      const res = await bridge.call<any>('skins.gallery', {
        query: query.value,
        page: skinPage.value,
        sort: skinSort.value,
        filter: skinFilter.value
      })
      skins.value = res.items || []
      skinHasMore.value = Boolean(res.hasMore)
    } else {
      const res = await bridge.call<any>('discover.search', {
        channel: channel.value,
        query: query.value,
        mcVersion: mcVersion.value.trim() || undefined,
        loader: loader.value !== 'all' ? loader.value : undefined,
        category: category.value !== 'all' ? category.value : undefined,
        sort: sort.value,
        limit: pageSize,
        offset: (page.value - 1) * pageSize
      })
      items.value = res.items || []
      totalHits.value = res.totalHits || 0
    }
  } catch (e: any) {
    store.showNotice(e.message || '加载资源失败', 'error')
  } finally {
    loading.value = false
  }
}

function resetFilters() {
  query.value = ''
  mcVersion.value = ''
  loader.value = 'all'
  category.value = 'all'
  sort.value = 'downloads'
  skinSort.value = 'likes'
  skinFilter.value = 'skin'
  runSearch(true)
}

async function openDetail(item: any) {
  selectedItem.value = item
  lastInstallReport.value = null
  fullLinks.value = item.externalLinks || []
  try {
    fullLinks.value = await bridge.call<any[]>('discover.links', {
      projectId: item.projectId,
      slug: item.slug,
      title: item.title,
      channel: item.channel
    })
  } catch {}
}

async function openUrl(url: string) {
  await bridge.call('app.openExternalUrl', { url }).catch(() => {})
}

async function downloadToActiveInstance(item: any) {
  if (item.channel === 'modpack') {
    busyAction.value = true
    try {
      const res = await bridge.call<any>('discover.installModpack', {
        projectId: item.projectId,
        mcVersion: mcVersion.value.trim() || undefined,
        customName: item.chineseTitle || item.title
      })
      await store.reloadInstances()
      await store.setActiveInstance(res.instance.id)
      store.showNotice(`整合包「${item.chineseTitle || item.title}」已安装为新实例！`, 'success')
      selectedItem.value = null
    } catch (e: any) {
      store.showNotice(e.message || '安装整合包失败', 'error')
    } finally {
      busyAction.value = false
      store.taskProgress = null
    }
    return
  }

  if (!store.activeInstance) {
    store.showNotice('请先在首页创建或纳管一个目标实例再下载资源！', 'error')
    return
  }

  busyAction.value = true
  lastInstallReport.value = null
  try {
    const res = await bridge.call<any>('discover.downloadResource', {
      instanceId: store.activeInstance.id,
      projectId: item.projectId,
      channel: item.channel
    })
    lastInstallReport.value = res
    await store.reloadInstances()
    store.showNotice(res.message || '下载完成！', 'success')
  } catch (e: any) {
    store.showNotice(e.message || '下载资源失败', 'error')
  } finally {
    busyAction.value = false
    store.taskProgress = null
  }
}

async function installVanillaVersion() {
  if (!installVerModal.value) return
  installingVer.value = true
  try {
    const inst = await bridge.call<any>('discover.installVersion', {
      mcVersion: installVerModal.value,
      name: installVerName.value.trim() || `Minecraft ${installVerModal.value}`,
      loaderType: installVerLoader.value
    })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已安装「${inst.name}」并设为当前实例！`, 'success')
    installVerModal.value = null
  } catch (e: any) {
    store.showNotice(e.message || '安装版本失败', 'error')
  } finally {
    installingVer.value = false
    store.taskProgress = null
  }
}

async function applyGallerySkin(skin: any) {
  if (!store.activeAccount) {
    store.showNotice('请先选择玩家账号', 'error')
    return
  }
  try {
    const res = await bridge.call<any>('skins.applyRemote', {
      accountId: store.activeAccount.id,
      textureUrl: skin.textureUrl,
      model: skin.model
    })
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '应用皮肤失败', 'error')
      return
    }
    store.activeSkinDataUrl = res.dataUrl
    await store.reloadAccounts()
    store.showNotice(`已穿戴皮肤「${skin.name}」，返回「启动」页可 3D 旋转查看！`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '应用皮肤失败', 'error')
  }
}

function formatZhDownloads(n: number) {
  if (n >= 100_000_000) return (n / 100_000_000).toFixed(2) + ' 亿'
  if (n >= 10_000) return Math.round(n / 10_000) + ' 万'
  return String(n)
}

function formatRelativeTime(iso?: string) {
  if (!iso) return ''
  const diffMs = Date.now() - new Date(iso).getTime()
  const hours = Math.max(1, Math.floor(diffMs / 3600000))
  if (hours < 24) return `${hours} 小时前`
  const days = Math.floor(hours / 24)
  if (days < 30) return `${days} 天前`
  const months = Math.floor(days / 30)
  if (months < 12) return `${months} 个月前`
  return `${Math.floor(months / 12)} 年前`
}

watch(channel, () => {
  category.value = 'all'
  loader.value = 'all'
  selectedItem.value = null
  runSearch(true)
})

onMounted(() => runSearch(true))
</script>

<template>
  <div class="h-full flex overflow-hidden era-canvas">
    <!-- LEFT SUB-NAVIGATION (Exact PCL ergonomics: Vanilla + Community Resources + Skins) -->
    <aside class="w-[184px] shrink-0 era-sidebar py-4 px-2.5 flex flex-col gap-1 overflow-y-auto">
      <div class="text-[11px] font-semibold text-[var(--era-muted)] px-3 pb-1">游戏本体</div>
      <button
        @click="channel = 'vanilla'"
        class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
        :style="channel === 'vanilla' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
      >
        <Cpu class="w-4 h-4" /> 原版游戏
      </button>

      <div class="text-[11px] font-semibold text-[var(--era-muted)] px-3 pt-4 pb-1">社区资源</div>
      <button
        v-for="tab in [
          { id: 'mod', label: 'Mod', icon: Box },
          { id: 'modpack', label: '整合包', icon: Package },
          { id: 'datapack', label: '数据包', icon: Database },
          { id: 'resourcepack', label: '资源包', icon: Image },
          { id: 'shader', label: '光影包', icon: Sparkles },
          { id: 'skin', label: '玩家皮肤', icon: Shirt }
        ]"
        :key="tab.id"
        @click="channel = tab.id as DownloadChannel"
        class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition hover:bg-black/5"
        :style="channel === tab.id ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
      >
        <component :is="tab.icon" class="w-4 h-4" />
        <span>{{ tab.label }}</span>
      </button>
    </aside>

    <!-- RIGHT WORKSPACE -->
    <section class="flex-1 overflow-y-auto p-6 space-y-4">
      <!-- ==================== CHANNEL 1: VANILLA GAME VERSIONS ==================== -->
      <template v-if="channel === 'vanilla'">
        <div v-if="loading && !manifest" class="text-center py-20 text-sm text-[var(--era-muted)]">正在同步 Mojang 官方版本清单...</div>
        <template v-else-if="manifest">
          <div class="era-card rounded-2xl p-5 space-y-3">
            <div class="text-xs font-bold text-[var(--era-muted)]">最新版本</div>
            <div
              @click="installVerModal = manifest.latestRelease; installVerName = `Minecraft ${manifest.latestRelease}`"
              class="flex items-center justify-between p-3.5 rounded-xl era-chip hover:opacity-90 cursor-pointer transition"
            >
              <div class="flex items-center gap-3.5">
                <div class="w-10 h-10 rounded-xl flex items-center justify-center font-black text-white shadow" style="background: linear-gradient(135deg,#22c55e,#15803d);">MC</div>
                <div>
                  <div class="font-bold text-base">{{ manifest.latestRelease }}</div>
                  <div class="text-xs text-[var(--era-muted)]">最新正式版 · 点击安装（可选同时装 NeoForge / Fabric / Forge）</div>
                </div>
              </div>
              <span class="px-3.5 py-1.5 rounded-xl accent-btn text-xs">下载安装</span>
            </div>
          </div>

          <div
            v-for="grp in [
              { key: 'releases', title: '正式版', list: manifest.releases },
              { key: 'snapshots', title: '预览版 (Snapshot)', list: manifest.snapshots },
              { key: 'olds', title: '远古版 (Beta / Alpha)', list: manifest.oldVersions },
              { key: 'april', title: '愚人节版', list: manifest.aprilFools }
            ]"
            :key="grp.key"
            class="era-card rounded-2xl overflow-hidden"
          >
            <button
              @click="openGroups[grp.key] = !openGroups[grp.key]"
              class="w-full px-5 py-3.5 flex items-center justify-between text-sm font-bold hover:bg-black/5 transition"
            >
              <span>{{ grp.title }} <span class="text-xs font-normal text-[var(--era-muted)] ml-1">({{ grp.list?.length || 0 }})</span></span>
              <ChevronDown v-if="openGroups[grp.key]" class="w-4 h-4 opacity-60" />
              <ChevronRight v-else class="w-4 h-4 opacity-60" />
            </button>
            <div v-if="openGroups[grp.key]" class="px-4 pb-4 grid grid-cols-3 gap-2 max-h-80 overflow-y-auto">
              <button
                v-for="v in (grp.list || []).slice(0, 90)"
                :key="v.id"
                @click="installVerModal = v.id; installVerName = `Minecraft ${v.id}`"
                class="flex items-center justify-between px-3 py-2 rounded-xl era-chip hover:border-[var(--era-accent)] border border-transparent text-left transition"
              >
                <div>
                  <div class="text-xs font-bold">{{ v.id }}</div>
                  <div class="text-[10px] text-[var(--era-muted)]">{{ v.releaseTimeUtc?.slice(0, 10) }}</div>
                </div>
                <Download class="w-3.5 h-3.5 opacity-60" />
              </button>
            </div>
          </div>
        </template>
      </template>

      <!-- ==================== CHANNEL 2: LIVE 3D SKIN LIBRARY (LittleSkin) ==================== -->
      <template v-else-if="channel === 'skin'">
        <div class="era-card rounded-2xl p-4 space-y-3">
          <div class="text-sm font-bold">搜索玩家皮肤（实时对接 LittleSkin 海量中文社区皮肤库）</div>
          <div class="grid grid-cols-4 gap-3">
            <div class="col-span-2 relative">
              <Search class="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 opacity-45" />
              <input
                v-model="query"
                @keyup.enter="runSearch(true)"
                placeholder="输入中文或英文关键词（如 骑士 / 少女 / 中世纪 / 初音）..."
                class="w-full era-input rounded-xl pl-9 pr-3 py-2 text-xs"
              />
            </div>
            <select v-model="skinSort" @change="runSearch(true)" class="era-input rounded-xl px-3 py-2 text-xs">
              <option value="likes">按热度 / 点赞最多</option>
              <option value="time">按最新上传</option>
            </select>
            <select v-model="skinFilter" @change="runSearch(true)" class="era-input rounded-xl px-3 py-2 text-xs">
              <option value="skin">角色皮肤</option>
              <option value="cape">披风材质</option>
            </select>
          </div>
          <div class="flex gap-2">
            <button @click="runSearch(true)" class="px-5 py-1.5 rounded-xl accent-btn text-xs">搜索皮肤</button>
            <button @click="resetFilters" class="px-4 py-1.5 rounded-xl era-chip text-xs flex items-center gap-1"><RotateCcw class="w-3 h-3" /> 重置</button>
          </div>
        </div>

        <div v-if="loading" class="text-center py-20 text-sm text-[var(--era-muted)]">正在加载海量 3D 玩家皮肤...</div>
        <div v-else-if="skins.length === 0" class="text-center py-20 text-sm text-[var(--era-muted)]">没有找到匹配的皮肤，换个关键词试试吧</div>
        <div v-else class="grid grid-cols-4 gap-4">
          <div
            v-for="s in skins"
            :key="s.id"
            class="era-card rounded-2xl p-3.5 flex flex-col justify-between gap-2.5 hover:-translate-y-0.5 hover:border-[var(--era-accent)] transition"
          >
            <div>
              <div class="h-44 rounded-xl era-chip flex items-center justify-center overflow-hidden mb-2.5 relative">
                <img :src="s.previewUrl || s.textureUrl" :alt="s.name" loading="lazy" class="h-40 object-contain" />
                <span class="absolute top-2 right-2 px-1.5 py-0.5 rounded-md bg-black/55 text-white text-[10px] flex items-center gap-0.5">
                  <Heart class="w-2.5 h-2.5 fill-rose-400 text-rose-400" /> {{ formatZhDownloads(s.likes || 0) }}
                </span>
              </div>
              <div class="font-bold text-xs truncate" :title="s.name">{{ s.name }}</div>
              <div class="text-[11px] text-[var(--era-muted)] mt-0.5 flex items-center justify-between">
                <span class="truncate">{{ s.author }}</span>
                <span class="shrink-0 ml-1 px-1.5 py-0.5 rounded era-chip text-[10px]">{{ s.model === 'slim' ? '细臂' : '粗臂' }}</span>
              </div>
            </div>

            <div class="flex gap-1.5">
              <button @click="applyGallerySkin(s)" class="flex-1 py-1.5 rounded-lg accent-btn text-xs">穿戴试穿</button>
              <button @click="openUrl(s.sourceUrl)" class="px-2 py-1.5 rounded-lg era-chip text-[10px] flex items-center gap-0.5" title="前往皮肤站原页">
                <ExternalLink class="w-3 h-3" /> 原站
              </button>
            </div>
          </div>
        </div>

        <div v-if="skins.length > 0" class="flex items-center justify-center gap-3 pt-2">
          <button
            @click="if (skinPage > 1) { skinPage--; runSearch(false) }"
            :disabled="skinPage <= 1"
            class="px-4 py-1.5 rounded-xl era-card text-xs font-medium disabled:opacity-40"
          >上一页</button>
          <span class="text-xs text-[var(--era-muted)]">第 {{ skinPage }} 页</span>
          <button
            @click="skinPage++; runSearch(false)"
            :disabled="!skinHasMore"
            class="px-4 py-1.5 rounded-xl era-card text-xs font-medium disabled:opacity-40"
          >下一页</button>
        </div>
      </template>

      <!-- ==================== CHANNEL 3: PCL-GRADE COMMUNITY RESOURCES ==================== -->
      <template v-else>
        <!-- Multi-Dimensional PCL-style Search Filter Box -->
        <div class="era-card rounded-2xl p-4 space-y-3">
          <div class="flex items-center justify-between">
            <span class="text-sm font-bold">
              搜索{{ channel === 'mod' ? ' Mod' : channel === 'modpack' ? '整合包' : channel === 'datapack' ? '数据包' : channel === 'resourcepack' ? '资源包' : '光影包' }}
            </span>
            <span v-if="store.activeInstance" class="text-[11px] text-[var(--era-muted)]">
              当前目标实例：<b>{{ store.activeInstance.name }}</b>（{{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }}）
            </span>
          </div>

          <div class="grid grid-cols-4 gap-3">
            <div class="col-span-2 flex items-center gap-2">
              <label class="text-xs text-[var(--era-muted)] shrink-0 w-9">名称</label>
              <input
                v-model="query"
                @keyup.enter="runSearch(true)"
                placeholder="支持中文或英文搜索（如 钠 / 机械动力 / 农夫乐事）..."
                class="flex-1 era-input rounded-xl px-3 py-1.5 text-xs"
              />
            </div>

            <div class="flex items-center gap-2">
              <label class="text-xs text-[var(--era-muted)] shrink-0 w-9">排序</label>
              <select v-model="sort" @change="runSearch(true)" class="flex-1 era-input rounded-xl px-2.5 py-1.5 text-xs">
                <option value="downloads">下载量最多</option>
                <option value="relevance">综合最热</option>
                <option value="updated">最近更新</option>
                <option value="newest">最新发布</option>
              </select>
            </div>

            <div class="flex items-center gap-2">
              <label class="text-xs text-[var(--era-muted)] shrink-0 w-9">类型</label>
              <select v-model="category" @change="runSearch(true)" class="flex-1 era-input rounded-xl px-2.5 py-1.5 text-xs">
                <option value="all">全部类型</option>
                <template v-for="(grp, gi) in (categoryGroupsByChannel[channel] || [])" :key="gi">
                  <optgroup v-if="grp.group" :label="grp.group">
                    <option v-for="opt in grp.options" :key="opt.value" :value="opt.value">{{ opt.label }}</option>
                  </optgroup>
                  <template v-else>
                    <option v-for="opt in grp.options" :key="opt.value" :value="opt.value">{{ opt.label }}</option>
                  </template>
                </template>
              </select>
            </div>

            <div class="col-span-2 flex items-center gap-2">
              <label class="text-xs text-[var(--era-muted)] shrink-0 w-9">版本</label>
              <input
                v-model="mcVersion"
                list="era-mc-versions"
                @keyup.enter="runSearch(true)"
                placeholder="全部（下拉选择或自行输入，如 1.21.1）"
                class="flex-1 era-input rounded-xl px-3 py-1.5 text-xs"
              />
              <datalist id="era-mc-versions">
                <option v-for="v in versionPresets" :key="v" :value="v" />
              </datalist>
            </div>

            <div v-if="channel === 'mod' || channel === 'modpack' || channel === 'shader'" class="col-span-2 flex items-center gap-2">
              <label class="text-xs text-[var(--era-muted)] shrink-0 w-11">加载器</label>
              <select v-model="loader" @change="runSearch(true)" class="flex-1 era-input rounded-xl px-2.5 py-1.5 text-xs">
                <option value="all">全部加载器</option>
                <template v-if="channel === 'shader'">
                  <option value="iris">Iris</option>
                  <option value="optifine">OptiFine</option>
                </template>
                <template v-else>
                  <option value="neoforge">NeoForge</option>
                  <option value="fabric">Fabric</option>
                  <option value="forge">Forge</option>
                  <option value="quilt">Quilt</option>
                </template>
              </select>
            </div>
          </div>

          <div class="flex items-center gap-2.5 pt-0.5">
            <button @click="runSearch(true)" class="px-6 py-1.5 rounded-xl accent-btn text-xs">搜索</button>
            <button @click="resetFilters" class="px-4 py-1.5 rounded-xl era-chip hover:opacity-80 text-xs flex items-center gap-1">
              <RotateCcw class="w-3 h-3" /> 重置条件
            </button>
            <button
              v-if="channel === 'modpack'"
              @click="emit('open-import')"
              class="px-4 py-1.5 rounded-xl era-chip hover:opacity-80 text-xs flex items-center gap-1.5"
            >
              <FolderInput class="w-3.5 h-3.5" /> 安装已有整合包 (PCL/MR/CF)
            </button>
            <button
              v-if="store.activeInstance && !mcVersion"
              @click="mcVersion = store.activeInstance.mcVersion; runSearch(true)"
              class="ml-auto text-xs font-medium hover:underline"
              style="color: var(--era-accent);"
            >
              一键匹配当前实例 ({{ store.activeInstance.mcVersion }})
            </button>
          </div>
        </div>

        <!-- Rich PCL-Style High-Density Resource List -->
        <div v-if="loading" class="text-center py-20 text-sm text-[var(--era-muted)]">正在检索 Modrinth 社区资源...</div>
        <div v-else class="era-card rounded-2xl divide-y" style="border-color: var(--era-border);">
          <div
            v-for="item in items"
            :key="item.projectId"
            @click="openDetail(item)"
            class="p-4 flex items-center gap-4 hover:bg-black/5 cursor-pointer transition first:rounded-t-2xl last:rounded-b-2xl"
          >
            <img
              v-if="item.iconUrl"
              :src="item.iconUrl"
              class="w-12 h-12 rounded-xl object-cover shrink-0 bg-black/10 shadow-sm"
            />
            <div v-else class="w-12 h-12 rounded-xl era-chip flex items-center justify-center shrink-0 font-bold text-xs">MC</div>

            <div class="flex-1 min-w-0 space-y-1">
              <div class="flex items-center gap-2 flex-wrap">
                <span class="font-bold text-sm">
                  <template v-if="item.chineseTitle">{{ item.chineseTitle }} <span class="font-normal text-xs text-[var(--era-muted)]">| {{ item.title }}</span></template>
                  <template v-else>{{ item.title }}</template>
                </span>
                <span
                  v-for="tag in (item.chineseCategories || []).slice(0, 4)"
                  :key="tag"
                  class="text-[10px] px-1.5 py-0.5 rounded era-chip text-[var(--era-muted)]"
                >{{ tag }}</span>
              </div>

              <p class="text-xs text-[var(--era-muted)] truncate">{{ item.description }}</p>

              <div class="flex items-center gap-3 text-[11px] text-[var(--era-muted)] flex-wrap pt-0.5">
                <span v-if="item.loaders?.length" class="font-medium">{{ item.loaders.join(' / ') }} · {{ item.versionRange }}</span>
                <span v-else>{{ item.versionRange }}</span>
                <span>⬇ {{ formatZhDownloads(item.downloads) }}</span>
                <span v-if="item.dateModified">↑ {{ formatRelativeTime(item.dateModified) }}</span>
                <span>🌐 {{ item.sourceName }}</span>

                <div class="flex items-center gap-1 ml-1" @click.stop>
                  <button
                    v-for="link in item.externalLinks"
                    :key="link.platform"
                    @click="openUrl(link.url)"
                    class="px-1.5 py-0.5 rounded era-chip hover:opacity-80 text-[10px] flex items-center gap-0.5"
                  >
                    {{ link.label }} <ExternalLink class="w-2.5 h-2.5 opacity-60" />
                  </button>
                </div>
              </div>
            </div>

            <button
              @click.stop="downloadToActiveInstance(item)"
              :disabled="busyAction"
              class="px-3.5 py-2 rounded-xl accent-btn text-xs shrink-0 flex items-center gap-1"
            >
              <Download class="w-3.5 h-3.5" />
              <span>{{ channel === 'modpack' ? '安装' : '下载' }}</span>
            </button>
          </div>
        </div>

        <!-- Pagination -->
        <div v-if="totalHits > pageSize" class="flex items-center justify-center gap-3 pt-1">
          <button
            @click="if (page > 1) { page--; runSearch(false) }"
            :disabled="page <= 1"
            class="px-4 py-1.5 rounded-xl era-card text-xs font-medium disabled:opacity-40"
          >上一页</button>
          <span class="text-xs text-[var(--era-muted)]">第 {{ page }} 页 / 共 {{ Math.ceil(totalHits / pageSize) }} 页</span>
          <button
            @click="page++; runSearch(false)"
            :disabled="page * pageSize >= totalHits"
            class="px-4 py-1.5 rounded-xl era-card text-xs font-medium disabled:opacity-40"
          >下一页</button>
        </div>
      </template>
    </section>

    <!-- Vanilla Version Install Modal -->
    <div v-if="installVerModal" class="fixed inset-0 z-50 bg-black/55 backdrop-blur-sm flex items-center justify-center p-6" @click="installVerModal = null">
      <div class="glass-panel rounded-2xl w-full max-w-md p-6 space-y-4" @click.stop>
        <div class="flex items-center justify-between">
          <h3 class="font-bold text-base">安装 Minecraft {{ installVerModal }}</h3>
          <button @click="installVerModal = null" class="p-1 rounded-lg hover:bg-black/10"><X class="w-4 h-4" /></button>
        </div>

        <div class="space-y-1">
          <label class="text-xs text-[var(--era-muted)]">实例名称</label>
          <input v-model="installVerName" class="w-full era-input rounded-xl px-3 py-2 text-sm" />
        </div>

        <div class="space-y-1.5">
          <label class="text-xs text-[var(--era-muted)]">同时安装 Mod 加载器</label>
          <div class="grid grid-cols-2 gap-2">
            <button
              v-for="ld in (['Vanilla', 'NeoForge', 'Fabric', 'Forge'] as const)"
              :key="ld"
              @click="installVerLoader = ld"
              class="py-2 rounded-xl border text-xs font-semibold transition"
              :style="installVerLoader === ld
                ? { borderColor: 'var(--era-accent)', background: 'var(--era-accent-soft)', color: 'var(--era-accent)' }
                : { borderColor: 'var(--era-border)' }"
            >{{ ld === 'Vanilla' ? '纯净原版' : ld }}</button>
          </div>
        </div>

        <button @click="installVanillaVersion" :disabled="installingVer" class="w-full py-2.5 rounded-xl accent-btn text-sm">
          {{ installingVer ? '正在下载并安装...' : '开始下载安装' }}
        </button>
      </div>
    </div>

    <!-- Resource Detail Drawer -->
    <div v-if="selectedItem" class="fixed inset-0 z-50 bg-black/55 backdrop-blur-sm flex justify-end" @click="selectedItem = null">
      <div class="w-[460px] h-full glass-panel p-6 overflow-y-auto space-y-5" @click.stop>
        <div class="flex items-start justify-between gap-3">
          <div class="flex items-center gap-3">
            <img v-if="selectedItem.iconUrl" :src="selectedItem.iconUrl" class="w-14 h-14 rounded-xl object-cover" />
            <div>
              <h3 class="font-bold text-lg">{{ selectedItem.chineseTitle || selectedItem.title }}</h3>
              <div class="text-xs text-[var(--era-muted)]">{{ selectedItem.title }} · 作者 {{ selectedItem.author }}</div>
            </div>
          </div>
          <button @click="selectedItem = null" class="p-1.5 rounded-lg hover:bg-black/10"><X class="w-4 h-4" /></button>
        </div>

        <p class="text-sm text-[var(--era-muted)] leading-relaxed">{{ selectedItem.description }}</p>

        <div class="space-y-2">
          <div class="text-xs font-semibold text-[var(--era-muted)]">全站外链直达（MC百科 / 官网 / 源码 / Wiki）</div>
          <div class="flex flex-wrap gap-2">
            <button
              v-for="link in fullLinks"
              :key="link.url"
              @click="openUrl(link.url)"
              class="px-3 py-1.5 rounded-xl era-chip hover:opacity-80 text-xs font-medium flex items-center gap-1.5 transition"
            >
              <span>{{ link.label }}</span>
              <ExternalLink class="w-3.5 h-3.5 opacity-70" />
            </button>
          </div>
        </div>

        <div v-if="lastInstallReport" class="p-3.5 rounded-xl bg-emerald-500/15 border border-emerald-500/35 text-xs space-y-1.5">
          <div class="font-bold text-emerald-600 dark:text-emerald-300 flex items-center gap-1.5">
            <CheckCircle2 class="w-4 h-4" /> {{ lastInstallReport.message }}
          </div>
          <div v-if="lastInstallReport.installedDependencies?.length" class="opacity-85">
            自动补齐前置：{{ lastInstallReport.installedDependencies.join('、') }}
          </div>
          <div v-if="lastInstallReport.skippedExistingDependencies?.length" class="opacity-75">
            已自动跳过已有前置：{{ lastInstallReport.skippedExistingDependencies.join('、') }}
          </div>
          <div v-if="lastInstallReport.hasChineseLang === false" class="pt-1 text-amber-600 font-semibold">
            检测到该资源暂不含简体中文语言文件（M3 接入本地离线 HY-MT1.5-1.8B 后将在此弹出“一键本地汉化”按钮）。
          </div>
        </div>

        <button
          @click="downloadToActiveInstance(selectedItem)"
          :disabled="busyAction"
          class="w-full py-3 rounded-xl accent-btn text-sm flex items-center justify-center gap-2"
        >
          <Download class="w-4 h-4" />
          <span>{{ busyAction ? '正在解析前置并下载...' : (selectedItem.channel === 'modpack' ? '一键安装为独立实例' : `下载到当前实例（自动补全缺失前置）`) }}</span>
        </button>
      </div>
    </div>
  </div>
</template>
