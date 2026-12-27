<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Archive, ArrowUpRight, Download, FileArchive, FolderOpen, Map, PlusCircle, RefreshCw, Search } from 'lucide-vue-next'
import { mapsApi } from '../../api/maps'
import { appApi, dialogApi } from '../../api/app'
import { instancesApi } from '../../api/instances'
import { bytes } from '../../api/packs'
import { errorMessage } from '../../api/bridge'
import type { FeaturedMap, World } from '../../api/contracts'
import { useAppStore } from '../../stores/appStore'

const SUBMIT_MAP_URL = 'https://github.com/ARE-AAC/EraLauncher/issues/new?template=submit_map.yml'
const categories = ['全部', '空岛', '生存', '冒险', '跑酷', '解密', '建筑'] as const

const store = useAppStore()
const id = computed(() => store.activeInstance?.id)
const maps = ref<FeaturedMap[]>([])
const worlds = ref<World[]>([])
const query = ref('')
const category = ref<string>('全部')
const url = ref('')
const busy = ref('')
const error = ref('')
const loadingCatalog = ref(false)
const listing = ref(false)

const matches = computed(() => {
  const q = query.value.trim().toLowerCase()
  return maps.value.filter(m => {
    if (category.value !== '全部' && m.category !== category.value) return false
    if (!q) return true
    return [m.name, m.summary, m.category, m.author, m.mcVersion, ...m.tags].join(' ').toLowerCase().includes(q)
  })
})

const sites = computed(() => {
  const term = encodeURIComponent(query.value.trim())
  return [
    ['MinecraftMaps', 'https://www.minecraftmaps.com/search?q=' + term],
    ['PlanetMinecraft', 'https://www.planetminecraft.com/projects/' + (term ? 'tag/' + term + '/' : '')],
    ['CurseForge Worlds', 'https://www.curseforge.com/minecraft/search?class=worlds&search=' + term],
    ['MC百科 地图', 'https://search.mcmod.cn/s?key=' + encodeURIComponent('地图 ') + term]
  ]
})

let revision = 0
async function list() {
  const instanceId = id.value
  const ticket = ++revision
  listing.value = !!instanceId
  if (!instanceId) return
  try {
    const result = await mapsApi.listInstalled({ instanceId })
    if (ticket === revision) worlds.value = result
  } catch (e) {
    if (ticket === revision) error.value = errorMessage(e)
  } finally {
    if (ticket === revision) listing.value = false
  }
}

async function loadCatalog(forceRefresh = false) {
  loadingCatalog.value = true
  error.value = ''
  try {
    maps.value = (await mapsApi.featured({ forceRefresh })).maps
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    loadingCatalog.value = false
  }
}

watch(id, () => {
  worlds.value = []
  error.value = ''
  list()
}, { immediate: true })

onMounted(() => { loadCatalog(false) })

async function run(label: string, action: (instanceId: string) => Promise<void>) {
  const current = id.value
  if (!current || busy.value) return
  busy.value = label
  error.value = ''
  try { await action(current) }
  catch (e) { error.value = errorMessage(e) }
  finally { busy.value = '' }
}

function install(source: 'file' | 'url' | FeaturedMap) {
  const label = source === 'file' ? '正在导入本地地图' : source === 'url' ? '正在下载并导入直链地图' : `正在下载地图：${source.name}`
  return run(label, async instanceId => {
    let world: World
    if (source === 'file') {
      const { path } = await dialogApi.pickFile({ title: '选择世界地图', filter: '地图 ZIP|*.zip' })
      if (!path) return
      world = await mapsApi.importZip({ instanceId, path })
    } else {
      const request = source === 'url' ? { url: url.value.trim() } : {
        url: source.downloadUrl, name: source.name, sha256: source.sha256, sizeBytes: source.sizeBytes
      }
      world = await mapsApi.installFromUrl({ instanceId, ...request })
      if (source === 'url') url.value = ''
    }
    store.showNotice('已导入世界：' + world.name, 'success')
    if (id.value === instanceId) await list()
  })
}

function backup(world: string) {
  return run('正在创建备份', async instanceId => {
    const { path } = await dialogApi.saveFile({
      title: '导出世界备份', defaultName: world + '-' + new Date().toISOString().slice(0, 10) + '.zip', filter: '备份 ZIP|*.zip'
    })
    if (!path) return
    const result = await mapsApi.backupWorld({ instanceId, world, outputPath: path })
    store.showNotice('备份已保存：' + result.path, 'success')
  })
}

function openFolder() {
  return run('打开存档目录', async instanceId => {
    await instancesApi.openFolder({ id: instanceId, folder: 'saves' })
  })
}

async function visit(link: string) {
  try { await appApi.openExternalUrl({ url: link }) }
  catch (e) { error.value = errorMessage(e) }
}
</script>

<template>
  <section class="surface-card p-5 space-y-4">
    <div class="flex flex-wrap items-center gap-3">
      <div class="rounded-2xl p-3" style="background:var(--bg-active);color:var(--accent)"><Map class="w-5 h-5" /></div>
      <div class="flex-1 min-w-[220px]">
        <h2 class="font-bold text-base">精选地图下载与本地导入</h2>
        <p class="text-xs mt-1" style="color:var(--text-muted)">
          {{ id ? '支持一键下载校验开源地图、导入本地 ZIP 或粘贴 HTTPS 直链，同名存档自动另存不覆盖。' : '请先在「实例」页面创建或选择一个目标游戏实例。' }}
        </p>
      </div>
      <button class="btn-primary inline-flex gap-2 items-center text-xs py-2.5 px-4" :disabled="!id || !!busy" @click="install('file')">
        <FileArchive class="w-4 h-4" />导入本地 ZIP
      </button>
      <button class="btn-secondary inline-flex gap-1.5 items-center text-xs py-2.5 px-3.5" @click="visit(SUBMIT_MAP_URL)">
        <PlusCircle class="w-4 h-4" />推荐地图
      </button>
    </div>

    <form class="flex gap-2" @submit.prevent="install('url')">
      <input v-model="url" required type="url" placeholder="粘贴 HTTPS 地图 ZIP 直链（支持 GitHub Releases 国内镜像加速）" class="field-control flex-1 px-4 text-xs" />
      <button class="btn-secondary text-xs px-4" :disabled="!id || !!busy || !url.trim()">下载并导入</button>
    </form>

    <p v-if="busy" class="text-xs font-medium" style="color:var(--accent)" role="status">{{ busy }}…</p>
    <p v-if="error" class="text-xs text-red-500 break-all" role="alert">{{ error }}</p>
  </section>

  <section class="surface-card p-5 space-y-4">
    <div class="flex flex-wrap items-center gap-2">
      <h3 class="font-semibold text-sm">精选开源地图</h3>
      <span class="tag-badge">{{ matches.length }} 张可下载</span>
      <div class="flex flex-wrap gap-1 ml-2">
        <button
          v-for="cat in categories"
          :key="cat"
          class="px-2.5 py-1 rounded-full text-xs transition-colors"
          :style="category === cat ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
          @click="category = cat"
        >{{ cat }}</button>
      </div>
      <button class="btn-secondary p-2 ml-auto" aria-label="刷新精选地图" :disabled="loadingCatalog" @click="loadCatalog(true)">
        <RefreshCw class="w-4 h-4" :class="{ 'animate-spin': loadingCatalog }" />
      </button>
    </div>

    <label class="relative block">
      <Search class="absolute left-4 top-3 w-4 h-4 opacity-50" />
      <input v-model="query" class="field-control w-full pl-10 text-xs" placeholder="搜索精选地图（支持名称、作者、版本、标签），或带关键词跳转下方地图站" />
    </label>

    <p v-if="loadingCatalog && !maps.length" class="text-xs py-6 text-center" style="color:var(--text-muted)">正在拉取精选地图目录…</p>
    <p v-else-if="!maps.length" class="text-xs py-6 text-center" style="color:var(--text-muted)">
      暂未获取到精选地图目录，请点击右上角刷新，或使用下方地图站与本地导入功能。
    </p>
    <p v-else-if="!matches.length" class="text-xs py-6 text-center" style="color:var(--text-muted)">没有符合当前筛选条件的精选地图。</p>

    <div v-else class="grid grid-cols-1 md:grid-cols-2 gap-3">
      <article v-for="m in matches" :key="m.id" class="rounded-2xl border p-4 space-y-2.5 text-xs flex flex-col" style="background:var(--bg-subtle);border-color:var(--border-subtle)">
        <img v-if="m.coverImageUrl" class="w-full h-32 object-cover rounded-xl" loading="lazy" :src="m.coverImageUrl" alt="" />
        <div class="flex items-start justify-between gap-2">
          <h4 class="font-bold text-sm leading-snug">{{ m.name }}</h4>
          <span class="tag-badge shrink-0">{{ m.category }}</span>
        </div>
        <p style="color:var(--text-secondary)">{{ m.author }} · MC {{ m.mcVersion }} · {{ bytes(m.sizeBytes) }}</p>
        <p class="leading-relaxed flex-1" style="color:var(--text-muted)">{{ m.summary }}</p>
        <div v-if="m.tags.length" class="flex flex-wrap gap-1">
          <span v-for="tag in m.tags" :key="tag" class="px-2 py-0.5 rounded-full text-[11px]" style="background:var(--bg-surface);color:var(--text-muted)">{{ tag }}</span>
        </div>
        <div class="flex gap-2 pt-1">
          <button class="btn-primary inline-flex items-center gap-1.5 px-3.5 py-2" :disabled="!id || !!busy" @click="install(m)">
            <Download class="w-3.5 h-3.5" />下载并安装
          </button>
          <button v-if="m.homepageUrl" class="btn-secondary inline-flex items-center gap-1 px-3 py-2" @click="visit(m.homepageUrl)">
            作者主页<ArrowUpRight class="w-3.5 h-3.5" />
          </button>
        </div>
      </article>
    </div>

    <div class="grid grid-cols-2 lg:grid-cols-4 gap-3 pt-1">
      <button v-for="[title, link] in sites" :key="title" @click="visit(link)" class="rounded-2xl border flex items-center justify-between px-4 py-3 text-xs font-semibold transition-colors hover:bg-[var(--bg-hover)]" style="background:var(--bg-surface);border-color:var(--border-subtle)">
        {{ title }}<ArrowUpRight class="w-4 h-4" style="color:var(--accent)" />
      </button>
    </div>
  </section>

  <section class="surface-card p-5 space-y-3">
    <div class="flex items-center gap-2">
      <h3 class="font-semibold text-sm">当前实例世界存档</h3>
      <span class="tag-badge">{{ worlds.length }} 个存档</span>
      <button class="btn-secondary inline-flex ml-auto items-center gap-2 px-3 py-2 text-xs" :disabled="!id || !!busy" @click="openFolder">
        <FolderOpen class="w-4 h-4" />打开存档目录
      </button>
      <button class="btn-secondary p-2" aria-label="刷新存档" :disabled="!id || listing" @click="list">
        <RefreshCw class="w-4 h-4" :class="{ 'animate-spin': listing }" />
      </button>
    </div>
    <p v-if="!worlds.length" class="text-xs py-4 text-center" style="color:var(--text-muted)">
      {{ listing ? '正在统计存档体积…' : '暂无存档。可从上方精选地图一键安装，或导入本地 ZIP。' }}
    </p>
    <div v-for="world in worlds" :key="world.name" class="flex items-center gap-4 rounded-2xl px-4 py-3" style="background:var(--bg-subtle)">
      <b class="truncate flex-1 text-sm">{{ world.name }}</b>
      <span class="text-xs tabular-nums" style="color:var(--text-muted)">{{ bytes(world.sizeBytes) }} · {{ new Date(world.lastModifiedUtc).toLocaleString() }}</span>
      <button class="btn-secondary px-3 py-2 text-xs inline-flex gap-2" :disabled="!!busy" @click="backup(world.name)">
        <Archive class="w-4 h-4" />导出备份
      </button>
    </div>
  </section>
</template>
