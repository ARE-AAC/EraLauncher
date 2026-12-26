<script setup lang="ts">
import { ref, onMounted, watch, computed } from 'vue'
import {
  Search, ExternalLink, Download, Package, Sparkles, Image, Database,
  Shirt, Box, Cpu, ChevronDown, ChevronRight, RotateCcw, Heart, FolderInput,
  X, CheckCircle2, Clock, Globe
} from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore, type DownloadChannel } from '../stores/appStore'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'
import EraVersionPicker from '../components/EraVersionPicker.vue'

const emit = defineEmits<{ (e: 'open-import'): void }>()
const store = useAppStore()

const channel = computed({
  get: () => store.downloadChannel,
  set: (v: DownloadChannel) => { store.downloadChannel = v }
})

// PCL-grade Chinese grouped categories mapped to Modrinth category slugs
const categoryGroupsByChannel: Record<string, SelectOptionGroup[]> = {
  mod: [
    { options: [{ value: 'all', label: '全部类型' }] },
    { group: '世界元素', options: [{ value: 'worldgen', label: '世界生成 / 群系 / 维度 / 结构' }] },
    { group: '科技与农业', options: [{ value: 'technology', label: '科技 / 管道 / 自动化 / 能源' }, { value: 'food', label: '食物与烹饪 / 农业' }] },
    {
      group: '玩法与机制',
      options: [
        { value: 'game-mechanics', label: '游戏机制' }, { value: 'transportation', label: '运输' },
        { value: 'storage', label: '仓储' }, { value: 'magic', label: '魔法' },
        { value: 'adventure', label: '冒险' }, { value: 'decoration', label: '装饰' },
        { value: 'mobs', label: '生物' }, { value: 'utility', label: '实用' },
        { value: 'equipment', label: '装备与工具' }, { value: 'optimization', label: '性能优化' },
        { value: 'social', label: '信息与社交' }, { value: 'management', label: '服务器管理' },
        { value: 'library', label: '支持库' }
      ]
    }
  ],
  modpack: [
    {
      options: [
        { value: 'all', label: '全部类型' },
        { value: 'multiplayer', label: '多人' }, { value: 'optimization', label: '性能优化' },
        { value: 'challenging', label: '硬核' }, { value: 'combat', label: '战斗' },
        { value: 'quests', label: '任务' }, { value: 'technology', label: '科技' },
        { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
        { value: 'kitchen-sink', label: '水槽包' }, { value: 'lightweight', label: '轻量整合' },
        { value: 'vanilla-like', label: '原版改良' }
      ]
    }
  ],
  datapack: [
    {
      options: [
        { value: 'all', label: '全部类型' },
        { value: 'game-mechanics', label: '游戏机制' }, { value: 'worldgen', label: '世界生成' },
        { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
        { value: 'decoration', label: '装饰' }, { value: 'mobs', label: '生物' },
        { value: 'utility', label: '实用' }, { value: 'equipment', label: '装备与工具' },
        { value: 'optimization', label: '性能优化' }, { value: 'library', label: '支持库' }
      ]
    }
  ],
  resourcepack: [
    { options: [{ value: 'all', label: '全部类型' }] },
    {
      group: '风格',
      options: [
        { value: 'vanilla-like', label: '原版风' }, { value: 'realistic', label: '写实风' },
        { value: 'simplistic', label: '简洁' }, { value: 'themed', label: '主题化 / 中世纪' },
        { value: 'decoration', label: '装饰' }, { value: 'combat', label: '战斗' },
        { value: 'utility', label: '实用' }, { value: 'tweaks', label: '改良' },
        { value: 'cursed', label: '趣味' }
      ]
    },
    {
      group: '特性',
      options: [
        { value: 'entities', label: '含实体' }, { value: 'audio', label: '含声音' },
        { value: 'fonts', label: '含字体' }, { value: 'models', label: '含模型' },
        { value: 'locale', label: '含语言' }, { value: 'gui', label: '含 UI' },
        { value: 'core-shaders', label: '核心着色器' }, { value: 'modded', label: '兼容 Mod' }
      ]
    },
    {
      group: '分辨率',
      options: [
        { value: '8x-', label: '8x 或更低' }, { value: '16x', label: '16x' },
        { value: '32x', label: '32x' }, { value: '48x', label: '48x' },
        { value: '64x', label: '64x' }, { value: '128x', label: '128x' },
        { value: '256x', label: '256x' }, { value: '512x+', label: '512x 或更高' }
      ]
    }
  ],
  shader: [
    { options: [{ value: 'all', label: '全部类型' }] },
    {
      group: '风格',
      options: [
        { value: 'vanilla-like', label: '原版风' }, { value: 'fantasy', label: '幻想风' },
        { value: 'realistic', label: '写实风' }, { value: 'semi-realistic', label: '半写实风' },
        { value: 'cartoon', label: '卡通风' }
      ]
    },
    {
      group: '特性',
      options: [
        { value: 'colored-lighting', label: '彩色光照' }, { value: 'path-tracing', label: '路径追踪' },
        { value: 'pbr', label: 'PBR' }, { value: 'reflections', label: '反射' }
      ]
    },
    {
      group: '性能负荷',
      options: [
        { value: 'potato', label: '极低' }, { value: 'low', label: '低' },
        { value: 'medium', label: '中' }, { value: 'high', label: '高' }
      ]
    }
  ]
}

const sortGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'downloads', label: '下载量最多' },
      { value: 'relevance', label: '综合最热' },
      { value: 'updated', label: '最近更新' },
      { value: 'newest', label: '最新发布' }
    ]
  }
]

const loaderGroups = computed<SelectOptionGroup[]>(() => {
  if (channel.value === 'shader') {
    return [{
      options: [
        { value: 'all', label: '全部加载器' },
        { value: 'iris', label: 'Iris' },
        { value: 'optifine', label: 'OptiFine' }
      ]
    }]
  }
  return [{
    options: [
      { value: 'all', label: '全部加载器' },
      { value: 'neoforge', label: 'NeoForge' },
      { value: 'fabric', label: 'Fabric' },
      { value: 'forge', label: 'Forge' },
      { value: 'quilt', label: 'Quilt' }
    ]
  }]
})

const skinSortGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'likes', label: '按热度 / 点赞最多' },
      { value: 'time', label: '按最新上传' }
    ]
  }
]

const skinFilterGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'skin', label: '角色皮肤' },
      { value: 'cape', label: '披风材质' }
    ]
  }
]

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

const channelTitle = computed(() => {
  switch (channel.value) {
    case 'mod': return '搜索 Mod'
    case 'modpack': return '搜索整合包'
    case 'datapack': return '搜索数据包'
    case 'resourcepack': return '搜索资源包'
    case 'shader': return '搜索光影包'
    default: return '资源搜索'
  }
})

async function loadVanillaManifest() {
  loading.value = true
  try {
    manifest.value = await bridge.call('discover.versions', { forceRefresh: false })
    if (Array.isArray(manifest.value?.releases)) {
      store.officialReleaseVersions = manifest.value.releases.map((r: any) => String(r.id))
    }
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
      store.showNotice(`整合包「${item.chineseTitle || item.title}」已安装为新实例`, 'success')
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
    store.showNotice('请先在首页创建或纳管一个目标实例再下载资源', 'error')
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
    store.showNotice(res.message || '下载完成', 'success')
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
    store.showNotice(`已安装「${inst.name}」并设为当前实例`, 'success')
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
    store.showNotice(`已穿戴皮肤「${skin.name}」，返回「启动」页可 3D 旋转查看`, 'success')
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
  <div class="h-full flex overflow-hidden">
    <!-- LEFT SUB-NAVIGATION -->
    <aside
      class="w-[176px] shrink-0 py-3.5 px-2.5 flex flex-col gap-0.5 overflow-y-auto border-r"
      style="background: var(--bg-surface); border-color: var(--border-subtle);"
    >
      <div class="text-[11px] font-semibold px-2.5 pb-1" style="color: var(--text-muted);">游戏本体</div>
      <button
        @click="channel = 'vanilla'"
        class="w-full px-2.5 py-2 rounded-md text-xs font-medium flex items-center gap-2 transition"
        :style="channel === 'vanilla'
          ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
          : { color: 'var(--text-secondary)' }"
      >
        <Cpu class="w-3.5 h-3.5" /> 原版游戏
      </button>

      <div class="text-[11px] font-semibold px-2.5 pt-4 pb-1" style="color: var(--text-muted);">社区资源</div>
      <button
        v-for="tab in [
          { id: 'mod', label: 'Mod 模组', icon: Box },
          { id: 'modpack', label: '整合包', icon: Package },
          { id: 'datapack', label: '数据包', icon: Database },
          { id: 'resourcepack', label: '资源包', icon: Image },
          { id: 'shader', label: '光影包', icon: Sparkles },
          { id: 'skin', label: '玩家皮肤', icon: Shirt }
        ]"
        :key="tab.id"
        @click="channel = tab.id as DownloadChannel"
        class="w-full px-2.5 py-2 rounded-md text-xs font-medium flex items-center gap-2 transition"
        :style="channel === tab.id
          ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
          : { color: 'var(--text-secondary)' }"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
      </button>
    </aside>

    <!-- RIGHT WORKSPACE -->
    <section class="flex-1 overflow-y-auto p-6">
      <div class="max-w-5xl mx-auto space-y-4">
        <!-- ==================== CHANNEL 1: VANILLA GAME VERSIONS ==================== -->
        <template v-if="channel === 'vanilla'">
          <div v-if="loading && !manifest" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在同步 Mojang 官方版本清单...</div>
          <template v-else-if="manifest">
            <div class="surface-card p-4 space-y-2.5">
              <div class="text-[11px] font-semibold" style="color: var(--text-muted);">最新正式版</div>
              <div
                @click="installVerModal = manifest.latestRelease; installVerName = `Minecraft ${manifest.latestRelease}`"
                class="flex items-center justify-between p-3 rounded-lg border cursor-pointer transition"
                style="background: var(--bg-subtle); border-color: var(--border-subtle);"
              >
                <div class="flex items-center gap-3">
                  <div class="w-9 h-9 rounded-md flex items-center justify-center font-bold text-xs text-white bg-emerald-600">MC</div>
                  <div>
                    <div class="font-semibold text-sm">{{ manifest.latestRelease }}</div>
                    <div class="text-[11px]" style="color: var(--text-muted);">官方最新稳定版 · 支持同时安装 NeoForge / Fabric / Forge</div>
                  </div>
                </div>
                <span class="btn-primary px-3.5 py-1.5 text-xs">下载安装</span>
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
              class="surface-card overflow-hidden"
            >
              <button
                @click="openGroups[grp.key] = !openGroups[grp.key]"
                class="w-full px-4 py-3 flex items-center justify-between text-xs font-semibold transition"
              >
                <span>{{ grp.title }} <span class="font-normal ml-1" style="color: var(--text-muted);">({{ grp.list?.length || 0 }})</span></span>
                <ChevronDown v-if="openGroups[grp.key]" class="w-4 h-4 opacity-55" />
                <ChevronRight v-else class="w-4 h-4 opacity-55" />
              </button>
              <div v-if="openGroups[grp.key]" class="px-4 pb-4 grid grid-cols-4 gap-2 max-h-80 overflow-y-auto border-t pt-3" style="border-color: var(--border-subtle);">
                <button
                  v-for="v in (grp.list || []).slice(0, 140)"
                  :key="v.id"
                  @click="installVerModal = v.id; installVerName = `Minecraft ${v.id}`"
                  class="flex items-center justify-between px-3 py-2 rounded-md border text-left transition hover:border-[var(--accent)]"
                  style="background: var(--bg-subtle); border-color: var(--border-subtle);"
                >
                  <div class="min-w-0">
                    <div class="text-xs font-semibold truncate">{{ v.id }}</div>
                    <div class="text-[10px]" style="color: var(--text-muted);">{{ v.releaseTimeUtc?.slice(0, 10) }}</div>
                  </div>
                  <Download class="w-3.5 h-3.5 opacity-50 shrink-0" />
                </button>
              </div>
            </div>
          </template>
        </template>

        <!-- ==================== CHANNEL 2: LIVE 3D SKIN LIBRARY (LittleSkin) ==================== -->
        <template v-else-if="channel === 'skin'">
          <div class="surface-card p-4 space-y-3">
            <div class="flex items-center justify-between">
              <span class="text-xs font-semibold">玩家皮肤库（LittleSkin 实时社区资源）</span>
              <span class="text-[11px]" style="color: var(--text-muted);">支持关键词检索、按热度/时间筛选与分页</span>
            </div>
            <div class="grid grid-cols-12 gap-2.5 items-center">
              <div class="col-span-6 relative">
                <Search class="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2 opacity-45" />
                <input
                  v-model="query"
                  @keyup.enter="runSearch(true)"
                  placeholder="输入中文或英文关键词（如 骑士 / 少女 / 中世纪）..."
                  class="field-control w-full pl-8 pr-3 text-xs"
                />
              </div>
              <div class="col-span-3">
                <EraSelect
                  :model-value="skinSort"
                  :groups="skinSortGroups"
                  @update:model-value="skinSort = $event as any; runSearch(true)"
                />
              </div>
              <div class="col-span-3">
                <EraSelect
                  :model-value="skinFilter"
                  :groups="skinFilterGroups"
                  @update:model-value="skinFilter = $event as any; runSearch(true)"
                />
              </div>
            </div>
            <div class="flex gap-2">
              <button @click="runSearch(true)" class="btn-primary px-4 py-1.5 text-xs">搜索皮肤</button>
              <button @click="resetFilters" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1"><RotateCcw class="w-3 h-3" /> 重置</button>
            </div>
          </div>

          <div v-if="loading" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在加载 LittleSkin 社区皮肤...</div>
          <div v-else-if="skins.length === 0" class="text-center py-20 text-xs" style="color: var(--text-muted);">没有找到匹配的皮肤，换个关键词试试</div>
          <div v-else class="grid grid-cols-4 gap-3.5">
            <div
              v-for="s in skins"
              :key="s.id"
              class="surface-card p-3 flex flex-col justify-between gap-2.5 transition hover:border-[var(--border-strong)]"
            >
              <div>
                <div class="h-40 rounded-md flex items-center justify-center overflow-hidden mb-2 relative border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
                  <img :src="s.previewUrl || s.textureUrl" :alt="s.name" loading="lazy" class="h-36 object-contain" />
                  <span class="absolute top-1.5 right-1.5 px-1.5 py-0.5 rounded bg-black/60 text-white text-[10px] flex items-center gap-0.5">
                    <Heart class="w-2.5 h-2.5 fill-rose-400 text-rose-400" /> {{ formatZhDownloads(s.likes || 0) }}
                  </span>
                </div>
                <div class="font-semibold text-xs truncate" :title="s.name">{{ s.name }}</div>
                <div class="text-[11px] mt-0.5 flex items-center justify-between" style="color: var(--text-muted);">
                  <span class="truncate">{{ s.author }}</span>
                  <span class="tag-badge shrink-0 ml-1">{{ s.model === 'slim' ? '细臂' : '粗臂' }}</span>
                </div>
              </div>

              <div class="flex gap-1.5">
                <button @click="applyGallerySkin(s)" class="btn-primary flex-1 py-1.5 text-xs">穿戴</button>
                <button @click="openUrl(s.sourceUrl)" class="btn-secondary px-2 py-1.5 text-[11px] flex items-center gap-0.5" title="前往皮肤站原页">
                  <ExternalLink class="w-3 h-3" />
                </button>
              </div>
            </div>
          </div>

          <div v-if="skins.length > 0" class="flex items-center justify-center gap-3 pt-1">
            <button
              @click="if (skinPage > 1) { skinPage--; runSearch(false) }"
              :disabled="skinPage <= 1"
              class="btn-secondary px-3.5 py-1.5 text-xs"
            >上一页</button>
            <span class="text-xs font-mono" style="color: var(--text-muted);">第 {{ skinPage }} 页</span>
            <button
              @click="skinPage++; runSearch(false)"
              :disabled="!skinHasMore"
              class="btn-secondary px-3.5 py-1.5 text-xs"
            >下一页</button>
          </div>
        </template>

        <!-- ==================== CHANNEL 3: COMMUNITY RESOURCES ==================== -->
        <template v-else>
          <!-- Clean 12-Column Filter Surface Card (Zero Overflow, Zero Native Select) -->
          <div class="surface-card p-4 space-y-3">
            <div class="flex items-center justify-between">
              <span class="text-xs font-semibold">{{ channelTitle }}</span>
              <span v-if="store.activeInstance" class="text-[11px]" style="color: var(--text-muted);">
                当前目标实例：<b style="color: var(--text-primary);">{{ store.activeInstance.name }}</b>（{{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }}）
              </span>
            </div>

            <div class="grid grid-cols-12 gap-2.5 items-center">
              <!-- Row 1: Name + Sort + Category -->
              <div class="col-span-6 relative">
                <Search class="w-3.5 h-3.5 absolute left-3 top-1/2 -translate-y-1/2 opacity-45" />
                <input
                  v-model="query"
                  @keyup.enter="runSearch(true)"
                  placeholder="支持中文或英文搜索（如 钠 / 机械动力 / 农夫乐事）..."
                  class="field-control w-full pl-8 pr-3 text-xs"
                />
              </div>

              <div class="col-span-3">
                <EraSelect
                  :model-value="sort"
                  :groups="sortGroups"
                  @update:model-value="sort = $event; runSearch(true)"
                />
              </div>

              <div class="col-span-3">
                <EraSelect
                  :model-value="category"
                  :groups="categoryGroupsByChannel[channel] || [{ options: [{ value: 'all', label: '全部类型' }] }]"
                  @update:model-value="category = $event; runSearch(true)"
                />
              </div>

              <!-- Row 2: Full Official Versions Picker + Loader + Action Buttons -->
              <div :class="(channel === 'mod' || channel === 'modpack' || channel === 'shader') ? 'col-span-6' : 'col-span-9'">
                <EraVersionPicker
                  v-model="mcVersion"
                  :versions="store.officialReleaseVersions"
                  @commit="runSearch(true)"
                />
              </div>

              <div v-if="channel === 'mod' || channel === 'modpack' || channel === 'shader'" class="col-span-3">
                <EraSelect
                  :model-value="loader"
                  :groups="loaderGroups"
                  @update:model-value="loader = $event; runSearch(true)"
                />
              </div>

              <div class="col-span-3 flex items-center gap-1.5">
                <button @click="runSearch(true)" class="btn-primary flex-1 h-[34px] text-xs">搜索</button>
                <button @click="resetFilters" class="btn-secondary h-[34px] px-2.5 text-xs flex items-center justify-center" title="重置条件">
                  <RotateCcw class="w-3.5 h-3.5" />
                </button>
              </div>
            </div>

            <div class="flex items-center justify-between pt-0.5 text-[11px]">
              <div class="flex items-center gap-2">
                <button
                  v-if="channel === 'modpack'"
                  @click="emit('open-import')"
                  class="btn-secondary px-3 py-1 text-[11px] flex items-center gap-1.5"
                >
                  <FolderInput class="w-3.5 h-3.5" /> 导入已有整合包 (PCL2 / MR / CF)
                </button>
              </div>

              <button
                v-if="store.activeInstance && mcVersion !== store.activeInstance.mcVersion"
                @click="mcVersion = store.activeInstance.mcVersion; runSearch(true)"
                class="font-medium hover:underline"
                style="color: var(--accent);"
              >
                匹配当前实例版本 ({{ store.activeInstance.mcVersion }})
              </button>
            </div>
          </div>

          <!-- High-Density Resource List -->
          <div v-if="loading" class="text-center py-20 text-xs" style="color: var(--text-muted);">正在检索 Modrinth 社区资源...</div>
          <div v-else class="surface-card divide-y" style="border-color: var(--border-subtle);">
            <div
              v-for="item in items"
              :key="item.projectId"
              @click="openDetail(item)"
              class="px-4 py-3.5 flex items-center gap-3.5 cursor-pointer transition hover:bg-[var(--bg-subtle)] first:rounded-t-[10px] last:rounded-b-[10px]"
              style="border-color: var(--border-subtle);"
            >
              <img
                v-if="item.iconUrl"
                :src="item.iconUrl"
                class="w-11 h-11 rounded-lg object-cover shrink-0 border"
                style="border-color: var(--border-subtle); background: var(--bg-subtle);"
              />
              <div v-else class="w-11 h-11 rounded-lg flex items-center justify-center shrink-0 font-bold text-xs border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">MC</div>

              <div class="flex-1 min-w-0 space-y-1">
                <div class="flex items-center gap-1.5 flex-wrap">
                  <span class="font-semibold text-[13.5px]">
                    <template v-if="item.chineseTitle">{{ item.chineseTitle }} <span class="font-normal text-xs" style="color: var(--text-muted);">| {{ item.title }}</span></template>
                    <template v-else>{{ item.title }}</template>
                  </span>
                  <span
                    v-for="tag in (item.chineseCategories || []).slice(0, 4)"
                    :key="tag"
                    class="tag-badge"
                  >{{ tag }}</span>
                </div>

                <p class="text-xs truncate" style="color: var(--text-secondary);">{{ item.description }}</p>

                <div class="flex items-center gap-3 text-[11px] flex-wrap pt-0.5" style="color: var(--text-muted);">
                  <span v-if="item.loaders?.length" class="font-medium">{{ item.loaders.join(' / ') }} · {{ item.versionRange }}</span>
                  <span v-else>{{ item.versionRange }}</span>
                  <span class="inline-flex items-center gap-1">
                    <Download class="w-3 h-3 opacity-70" /> {{ formatZhDownloads(item.downloads) }}
                  </span>
                  <span v-if="item.dateModified" class="inline-flex items-center gap-1">
                    <Clock class="w-3 h-3 opacity-70" /> {{ formatRelativeTime(item.dateModified) }}
                  </span>
                  <span class="inline-flex items-center gap-1">
                    <Globe class="w-3 h-3 opacity-70" /> {{ item.sourceName }}
                  </span>

                  <div class="flex items-center gap-1 ml-1" @click.stop>
                    <button
                      v-for="link in item.externalLinks"
                      :key="link.platform"
                      @click="openUrl(link.url)"
                      class="tag-badge hover:border-[var(--border-strong)] inline-flex items-center gap-0.5 transition"
                    >
                      <span>{{ link.label }}</span>
                      <ExternalLink class="w-2.5 h-2.5 opacity-60" />
                    </button>
                  </div>
                </div>
              </div>

              <button
                @click.stop="downloadToActiveInstance(item)"
                :disabled="busyAction"
                class="btn-primary px-3.5 py-1.5 text-xs shrink-0 flex items-center gap-1.5"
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
              class="btn-secondary px-3.5 py-1.5 text-xs"
            >上一页</button>
            <span class="text-xs font-mono" style="color: var(--text-muted);">第 {{ page }} 页 / 共 {{ Math.ceil(totalHits / pageSize) }} 页</span>
            <button
              @click="page++; runSearch(false)"
              :disabled="page * pageSize >= totalHits"
              class="btn-secondary px-3.5 py-1.5 text-xs"
            >下一页</button>
          </div>
        </template>
      </div>
    </section>

    <!-- Vanilla Version Install Modal -->
    <div v-if="installVerModal" class="fixed inset-0 z-50 bg-black/45 backdrop-blur-[2px] flex items-center justify-center p-6" @click="installVerModal = null">
      <div class="popover-panel w-full max-w-md p-5 space-y-4" @click.stop>
        <div class="flex items-center justify-between">
          <h3 class="font-semibold text-sm">安装 Minecraft {{ installVerModal }}</h3>
          <button @click="installVerModal = null" class="btn-ghost p-1"><X class="w-4 h-4" /></button>
        </div>

        <div class="space-y-1">
          <label class="text-xs" style="color: var(--text-muted);">实例名称</label>
          <input v-model="installVerName" class="field-control w-full px-3 text-xs" />
        </div>

        <div class="space-y-1.5">
          <label class="text-xs" style="color: var(--text-muted);">同时安装 Mod 加载器</label>
          <div class="grid grid-cols-2 gap-2">
            <button
              v-for="ld in (['Vanilla', 'NeoForge', 'Fabric', 'Forge'] as const)"
              :key="ld"
              @click="installVerLoader = ld"
              class="py-2 rounded-md border text-xs font-medium transition"
              :style="installVerLoader === ld
                ? { borderColor: 'var(--accent)', background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
                : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)', color: 'var(--text-primary)' }"
            >{{ ld === 'Vanilla' ? '纯净原版' : ld }}</button>
          </div>
        </div>

        <button @click="installVanillaVersion" :disabled="installingVer" class="btn-primary w-full py-2 text-xs">
          {{ installingVer ? '正在下载并安装...' : '开始下载安装' }}
        </button>
      </div>
    </div>

    <!-- Resource Detail Drawer -->
    <div v-if="selectedItem" class="fixed inset-0 z-50 bg-black/40 backdrop-blur-[2px] flex justify-end" @click="selectedItem = null">
      <div class="w-[440px] h-full border-l p-5 overflow-y-auto space-y-4" style="background: var(--bg-surface); border-color: var(--border-subtle);" @click.stop>
        <div class="flex items-start justify-between gap-3">
          <div class="flex items-center gap-3 min-w-0">
            <img v-if="selectedItem.iconUrl" :src="selectedItem.iconUrl" class="w-12 h-12 rounded-lg object-cover shrink-0 border" style="border-color: var(--border-subtle);" />
            <div class="min-w-0">
              <h3 class="font-semibold text-base truncate">{{ selectedItem.chineseTitle || selectedItem.title }}</h3>
              <div class="text-xs truncate" style="color: var(--text-muted);">{{ selectedItem.title }} · 作者 {{ selectedItem.author }}</div>
            </div>
          </div>
          <button @click="selectedItem = null" class="btn-ghost p-1"><X class="w-4 h-4" /></button>
        </div>

        <p class="text-xs leading-relaxed" style="color: var(--text-secondary);">{{ selectedItem.description }}</p>

        <div class="space-y-2">
          <div class="text-[11px] font-semibold" style="color: var(--text-muted);">全站外链直达（MC百科 / 官网 / 源码 / Wiki）</div>
          <div class="flex flex-wrap gap-1.5">
            <button
              v-for="link in fullLinks"
              :key="link.url"
              @click="openUrl(link.url)"
              class="btn-secondary px-2.5 py-1 text-xs inline-flex items-center gap-1"
            >
              <span>{{ link.label }}</span>
              <ExternalLink class="w-3 h-3 opacity-60" />
            </button>
          </div>
        </div>

        <div v-if="lastInstallReport" class="p-3.5 rounded-lg border text-xs space-y-1.5" style="background: rgba(16,185,129,0.08); border-color: rgba(16,185,129,0.3);">
          <div class="font-semibold text-emerald-600 flex items-center gap-1.5">
            <CheckCircle2 class="w-4 h-4" /> {{ lastInstallReport.message }}
          </div>
          <div v-if="lastInstallReport.installedDependencies?.length" style="color: var(--text-secondary);">
            自动补齐前置：{{ lastInstallReport.installedDependencies.join('、') }}
          </div>
          <div v-if="lastInstallReport.skippedExistingDependencies?.length" style="color: var(--text-muted);">
            已跳过已有前置：{{ lastInstallReport.skippedExistingDependencies.join('、') }}
          </div>
          <div v-if="lastInstallReport.hasChineseLang === false" class="pt-1 text-amber-600 font-medium">
            检测到该资源暂不含简体中文语言文件（后续 M3 将接入本地离线模型一键汉化）。
          </div>
        </div>

        <button
          @click="downloadToActiveInstance(selectedItem)"
          :disabled="busyAction"
          class="btn-primary w-full py-2.5 text-xs flex items-center justify-center gap-1.5"
        >
          <Download class="w-4 h-4" />
          <span>{{ busyAction ? '正在解析前置并下载...' : (selectedItem.channel === 'modpack' ? '一键安装为独立实例' : '下载到当前实例（自动补全缺失前置）') }}</span>
        </button>
      </div>
    </div>
  </div>
</template>
