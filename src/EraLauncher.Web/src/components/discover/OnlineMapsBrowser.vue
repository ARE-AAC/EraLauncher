<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ArrowUpRight, ChevronLeft, ChevronRight, Download, Globe, Layers, RefreshCw, Search, X } from 'lucide-vue-next'
import EraSelect from '../EraSelect.vue'
import { mapsApi } from '../../api/maps'
import { appApi } from '../../api/app'
import { bytes } from '../../api/packs'
import { errorMessage } from '../../api/bridge'
import type { OnlineMapFile, OnlineMapItem, World } from '../../api/contracts'
import { useAppStore } from '../../stores/appStore'

const props = defineProps<{ instanceId?: string; busy: string }>()
const emit = defineEmits<{ (e: 'installed', world: World): void; (e: 'busy', label: string): void }>()

const store = useAppStore()
const query = ref('')
const categoryKey = ref('all')
const gameVersion = ref('')
const sort = ref('downloads')
const liveMode = ref(false)
const page = ref(1)
const pageSize = 12
const totalCount = ref(0)
const items = ref<OnlineMapItem[]>([])
const loading = ref(false)
const sourceNote = ref('')
const error = ref('')

const pickerMap = ref<OnlineMapItem | null>(null)
const pickerFiles = ref<OnlineMapFile[]>([])
const pickerLoading = ref(false)
const pickerError = ref('')

const categories = [
  { key: 'all', label: '全部分类' },
  { key: 'skyblock', label: '空岛单方块' },
  { key: 'survival', label: '生存' },
  { key: 'adventure', label: '冒险地牢' },
  { key: 'creation', label: '建筑城市' },
  { key: 'parkour', label: '跑酷' },
  { key: 'puzzle', label: '解谜密室' },
  { key: 'horror', label: '恐怖' },
  { key: 'modded', label: '模组世界' }
]

const versionGroups = [{
  label: 'Minecraft 版本',
  options: [
    { value: '', label: '全部 MC 版本' },
    { value: '1.21.4', label: '1.21.4' },
    { value: '1.21.1', label: '1.21.1' },
    { value: '1.21', label: '1.21' },
    { value: '1.20.4', label: '1.20.4' },
    { value: '1.20.1', label: '1.20.1' },
    { value: '1.19.2', label: '1.19.2' },
    { value: '1.18.2', label: '1.18.2' },
    { value: '1.16.5', label: '1.16.5' },
    { value: '1.16.1', label: '1.16.1' },
    { value: '1.12.2', label: '1.12.2' }
  ]
}]

const sortGroups = [{
  label: '排序方式',
  options: [
    { value: 'downloads', label: '总下载最多' },
    { value: 'popular', label: '当前最热门' },
    { value: 'updated', label: '最近更新' }
  ]
}]

const totalPages = computed(() => Math.max(1, Math.min(200, Math.ceil(totalCount.value / pageSize))))

function formatCount(n: number): string {
  if (n >= 100_000_000) return (n / 100_000_000).toFixed(2) + ' 亿'
  if (n >= 10_000) return (n / 10_000).toFixed(1) + ' 万'
  return String(n)
}

let searchTicket = 0
async function search(resetPage = false, forceLive?: boolean) {
  if (resetPage) page.value = 1
  if (typeof forceLive === 'boolean') liveMode.value = forceLive
  const ticket = ++searchTicket
  loading.value = true
  items.value = []
  error.value = ''
  try {
    const res = await mapsApi.searchOnline({
      query: query.value.trim() || undefined,
      categoryKey: categoryKey.value,
      gameVersion: gameVersion.value || undefined,
      sort: sort.value,
      page: page.value,
      pageSize,
      forceLive: liveMode.value
    })
    if (ticket !== searchTicket) return
    items.value = res.items
    totalCount.value = res.totalCount
    sourceNote.value = res.sourceNote || ''
  } catch (e) {
    if (ticket === searchTicket) error.value = errorMessage(e)
  } finally {
    if (ticket === searchTicket) loading.value = false
  }
}

function selectCategory(key: string) {
  categoryKey.value = key
  search(true, false)
}

async function openVersions(map: OnlineMapItem) {
  pickerMap.value = map
  pickerFiles.value = []
  pickerError.value = ''
  pickerLoading.value = true
  try {
    pickerFiles.value = await mapsApi.onlineFiles({
      mapId: map.id,
      gameVersion: gameVersion.value || undefined
    })
  } catch (e) {
    pickerError.value = errorMessage(e)
  } finally {
    pickerLoading.value = false
  }
}

async function installUrl(url: string, name: string, sizeBytes?: number | null) {
  if (!props.instanceId || props.busy) return
  emit('busy', `正在下载并安装地图：${name}`)
  error.value = ''
  try {
    const world = await mapsApi.installFromUrl({
      instanceId: props.instanceId,
      url,
      name,
      sizeBytes: sizeBytes ?? undefined
    })
    pickerMap.value = null
    store.showNotice('已导入世界：' + world.name, 'success')
    emit('installed', world)
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    emit('busy', '')
  }
}

async function visit(link: string) {
  try { await appApi.openExternalUrl({ url: link }) }
  catch (e) { error.value = errorMessage(e) }
}

onMounted(() => { search(true, false) })
</script>

<template>
  <section class="surface-card p-5 space-y-4">
    <div class="flex flex-wrap items-center gap-2">
      <h3 class="font-semibold text-sm">在线地图库</h3>
      <span class="tag-badge">{{ totalCount ? `${totalCount.toLocaleString()} 张` : '实时检索' }}</span>
      <div class="flex flex-wrap gap-1 ml-1">
        <button
          v-for="cat in categories"
          :key="cat.key"
          class="px-2.5 py-1 rounded-full text-xs transition-colors"
          :style="categoryKey === cat.key ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
          @click="selectCategory(cat.key)"
        >{{ cat.label }}</button>
      </div>
    </div>

    <form class="grid grid-cols-1 md:grid-cols-12 gap-2.5 items-center" @submit.prevent="search(true, true)">
      <label class="relative md:col-span-5 block">
        <Search class="absolute left-3.5 top-3 w-4 h-4 opacity-50" />
        <input v-model="query" class="field-control w-full pl-10 text-xs" placeholder="支持中文或英文搜索（如 空岛 / 恐怖 / 城堡 / 密室 / OneBlock）" />
      </label>
      <div class="md:col-span-2">
        <EraSelect v-model="gameVersion" :groups="versionGroups" width-class="w-full" @update:modelValue="search(true, true)" />
      </div>
      <div class="md:col-span-2">
        <EraSelect v-model="sort" :groups="sortGroups" width-class="w-full" @update:modelValue="search(true)" />
      </div>
      <div class="md:col-span-3 flex gap-1.5">
        <button type="submit" class="btn-primary flex-1 py-2.5 text-xs inline-flex items-center justify-center gap-1" :disabled="loading">
          <Globe class="w-3.5 h-3.5" />联网搜全网
        </button>
        <button type="button" class="btn-secondary p-2.5" aria-label="刷新地图列表" :disabled="loading" @click="search(false)">
          <RefreshCw class="w-4 h-4" :class="{ 'animate-spin': loading }" />
        </button>
      </div>
    </form>

    <p v-if="sourceNote" class="text-[11px]" style="color:var(--text-muted)">{{ sourceNote }}</p>
    <p v-if="error" class="text-xs text-red-500 break-all" role="alert">{{ error }}</p>

    <div v-if="loading" class="grid grid-cols-1 md:grid-cols-2 gap-3">
      <div v-for="n in 6" :key="n" class="rounded-2xl border p-4 h-28 animate-pulse" style="background:var(--bg-subtle);border-color:var(--border-subtle)" />
    </div>
    <p v-else-if="!items.length" class="py-8 text-center text-xs" style="color:var(--text-muted)">
      当前筛选条件下暂无匹配地图，可点击「联网搜全网」检索 6,800+ 在线地图，或更换版本筛选。
    </p>

    <div v-else class="grid grid-cols-1 md:grid-cols-2 gap-3">
      <article v-for="m in items" :key="m.id" class="rounded-2xl border p-4 flex gap-3.5 text-xs" style="background:var(--bg-subtle);border-color:var(--border-subtle)">
        <img v-if="m.iconUrl" :src="m.iconUrl" loading="lazy" alt="" class="w-16 h-16 rounded-xl object-cover shrink-0 border" style="border-color:var(--border-subtle)" />
        <div class="min-w-0 flex-1 flex flex-col gap-1.5">
          <div class="flex items-start justify-between gap-2">
            <h4 class="font-bold text-sm leading-snug truncate">{{ m.name }}</h4>
            <span v-if="m.categories[0]" class="tag-badge shrink-0">{{ m.categories[0] }}</span>
          </div>
          <p class="truncate" style="color:var(--text-secondary)">
            {{ m.author }} · {{ formatCount(m.downloadCount) }} 下载
            <span v-if="m.gameVersions.length"> · MC {{ m.gameVersions.slice(0, 2).join(' / ') }}</span>
            <span v-if="m.directFileSize"> · {{ bytes(m.directFileSize) }}</span>
          </p>
          <p class="line-clamp-2 leading-relaxed flex-1" style="color:var(--text-muted)">{{ m.summary || '暂无简介' }}</p>
          <div class="flex flex-wrap gap-1.5 pt-1">
            <button
              v-if="m.directDownloadUrl"
              class="btn-primary inline-flex items-center gap-1.5 px-3 py-1.5"
              :disabled="!instanceId || !!busy"
              @click="installUrl(m.directDownloadUrl, m.name, m.directFileSize)"
            >
              <Download class="w-3.5 h-3.5" />一键安装
            </button>
            <button v-else class="btn-secondary inline-flex items-center gap-1 px-3 py-1.5" @click="visit(m.websiteUrl)">
              前往官网下载<ArrowUpRight class="w-3.5 h-3.5" />
            </button>
            <button class="btn-secondary inline-flex items-center gap-1 px-3 py-1.5" :disabled="!!busy" @click="openVersions(m)">
              <Layers class="w-3.5 h-3.5" />选版本
            </button>
            <button class="btn-secondary inline-flex items-center gap-1 px-2.5 py-1.5" @click="visit(m.websiteUrl)">
              主页<ArrowUpRight class="w-3.5 h-3.5" />
            </button>
          </div>
        </div>
      </article>
    </div>

    <div v-if="!loading && totalCount > pageSize" class="flex items-center justify-between pt-2 border-t text-xs" style="border-color:var(--border-subtle)">
      <span style="color:var(--text-muted)">第 {{ page }} / {{ totalPages }} 页 · 共 {{ totalCount.toLocaleString() }} 张地图</span>
      <div class="flex gap-2">
        <button class="btn-secondary inline-flex items-center gap-1 px-3 py-1.5" :disabled="page <= 1 || loading" @click="page--; search(false)">
          <ChevronLeft class="w-3.5 h-3.5" />上一页
        </button>
        <button class="btn-secondary inline-flex items-center gap-1 px-3 py-1.5" :disabled="page >= totalPages || loading" @click="page++; search(false)">
          下一页<ChevronRight class="w-3.5 h-3.5" />
        </button>
      </div>
    </div>
  </section>

  <!-- Version Picker Modal -->
  <div v-if="pickerMap" class="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/55 backdrop-blur-sm" @click.self="pickerMap = null">
    <div class="surface-card w-full max-w-xl max-h-[78vh] flex flex-col overflow-hidden">
      <div class="px-5 py-4 border-b flex items-center justify-between gap-3" style="border-color:var(--border-subtle)">
        <div class="min-w-0">
          <h3 class="font-bold text-sm truncate">选择地图版本：{{ pickerMap.name }}</h3>
          <p class="text-[11px] mt-0.5" style="color:var(--text-muted)">
            {{ instanceId ? '选择对应 Minecraft 版本的 ZIP 文件直接导入当前实例。' : '请先在「实例」页面选择目标游戏实例。' }}
          </p>
        </div>
        <button class="btn-secondary p-1.5" aria-label="关闭" @click="pickerMap = null"><X class="w-4 h-4" /></button>
      </div>
      <div class="p-4 overflow-y-auto space-y-2 text-xs">
        <p v-if="pickerLoading" class="py-8 text-center" style="color:var(--text-muted)">正在加载历史版本列表…</p>
        <p v-else-if="pickerError" class="text-red-500 break-all">{{ pickerError }}</p>
        <p v-else-if="!pickerFiles.length" class="py-8 text-center" style="color:var(--text-muted)">暂无匹配版本的地图文件。</p>
        <div v-for="f in pickerFiles" :key="f.fileId" class="rounded-xl p-3 flex items-center gap-3" style="background:var(--bg-subtle)">
          <div class="min-w-0 flex-1">
            <div class="font-semibold truncate">{{ f.displayName }}</div>
            <div class="text-[11px] mt-0.5" style="color:var(--text-muted)">
              MC {{ f.gameVersions.slice(0, 4).join(', ') || '通用' }} · {{ bytes(f.fileSize) }}
            </div>
          </div>
          <button v-if="f.downloadUrl" class="btn-primary px-3 py-1.5 shrink-0" :disabled="!instanceId || !!busy" @click="installUrl(f.downloadUrl, pickerMap.name, f.fileSize)">
            安装此版
          </button>
          <button v-else class="btn-secondary px-3 py-1.5 shrink-0" @click="visit(pickerMap.websiteUrl)">官网下载</button>
        </div>
      </div>
    </div>
  </div>
</template>
