<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Archive, ArrowUpRight, FileArchive, FolderOpen, Map, RefreshCw, Search } from 'lucide-vue-next'
import { mapsApi } from '../../api/maps'
import { appApi, dialogApi } from '../../api/app'
import { instancesApi } from '../../api/instances'
import { bytes } from '../../api/packs'
import { errorMessage } from '../../api/bridge'
import type { FeaturedMap, World } from '../../api/contracts'
import { useAppStore } from '../../stores/appStore'

const store = useAppStore()
const id = computed(() => store.activeInstance?.id)
const maps = ref<FeaturedMap[]>([])
const worlds = ref<World[]>([])
const query = ref('')
const url = ref('')
const busy = ref('')
const error = ref('')
const listing = ref(false)
const matches = computed(() => maps.value.filter(m =>
  [m.name, m.category, m.author, ...m.tags].join(' ').toLowerCase().includes(query.value.trim().toLowerCase())))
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
watch(id, () => {
  worlds.value = []
  error.value = ''
  list()
}, { immediate: true })

onMounted(async () => {
  try { maps.value = (await mapsApi.featured({ forceRefresh: false })).maps }
  catch (e) { error.value = errorMessage(e) }
})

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
  return run('正在导入世界', async instanceId => {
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
    <div class="flex items-center gap-3">
      <div class="rounded-2xl p-3" style="background:var(--bg-active);color:var(--accent)"><Map class="w-5 h-5" /></div>
      <div class="flex-1">
        <h2 class="font-bold text-base">导入世界地图</h2>
        <p class="text-xs mt-1" style="color:var(--text-muted)">
          {{ id ? 'Java 版 ZIP · 自动识别嵌套目录，同名世界将另存为副本。' : '请在实例库创建或选择目标实例。' }}
        </p>
      </div>
      <button class="btn-primary inline-flex gap-2 items-center text-xs py-2.5 px-4" :disabled="!id || !!busy" @click="install('file')">
        <FileArchive class="w-4 h-4" />导入本地 ZIP
      </button>
    </div>
    <form class="flex gap-2" @submit.prevent="install('url')">
      <input v-model="url" required type="url" placeholder="粘贴 HTTPS 地图 ZIP 直链" class="field-control flex-1 px-4 text-xs" />
      <button class="btn-secondary text-xs px-4" :disabled="!id || !!busy || !url.trim()">下载并导入</button>
    </form>
    <p v-if="busy" class="text-xs" role="status">{{ busy }}…</p>
    <p v-if="error" class="text-xs text-red-500 break-all" role="alert">{{ error }}</p>
  </section>

  <section class="surface-card p-5 space-y-3">
    <div class="flex items-center gap-2">
      <h3 class="font-semibold text-sm">我的世界</h3>
      <span class="tag-badge">{{ worlds.length }} 个存档</span>
      <button class="btn-secondary inline-flex ml-auto items-center gap-2 px-3 py-2 text-xs" :disabled="!id || !!busy" @click="openFolder">
        <FolderOpen class="w-4 h-4" />打开存档目录
      </button>
      <button class="btn-secondary p-2" aria-label="刷新存档" :disabled="!id || listing" @click="list">
        <RefreshCw class="w-4 h-4" :class="{ 'animate-spin': listing }" />
      </button>
    </div>
    <p v-if="!worlds.length" class="text-xs py-4 text-center" style="color:var(--text-muted)">
      {{ listing ? '正在统计存档体积…' : '暂无存档。可从本地导入，或在下方查找地图。' }}
    </p>
    <div v-for="world in worlds" :key="world.name" class="flex items-center gap-4 rounded-2xl px-4 py-3" style="background:var(--bg-subtle)">
      <b class="truncate flex-1 text-sm">{{ world.name }}</b>
      <span class="text-xs tabular-nums" style="color:var(--text-muted)">{{ bytes(world.sizeBytes) }} · {{ new Date(world.lastModifiedUtc).toLocaleString() }}</span>
      <button class="btn-secondary px-3 py-2 text-xs inline-flex gap-2" :disabled="!!busy" @click="backup(world.name)">
        <Archive class="w-4 h-4" />导出备份
      </button>
    </div>
  </section>

  <section class="space-y-3">
    <label class="relative block">
      <Search class="absolute left-4 top-3 w-4 h-4 opacity-50" />
      <input v-model="query" class="field-control w-full pl-10 text-xs" placeholder="搜索精选地图，或带关键词前往地图站" />
    </label>
    <div class="grid grid-cols-2 lg:grid-cols-4 gap-3">
      <button v-for="[title, link] in sites" :key="title" @click="visit(link)" class="surface-card surface-card-lift flex items-center justify-between p-4 text-xs font-semibold">
        {{ title }}<ArrowUpRight class="w-4 h-4" style="color:var(--accent)" />
      </button>
    </div>
  </section>
  <section v-if="maps.length" class="space-y-3">
    <h3 class="font-semibold text-sm">精选地图</h3>
    <p v-if="!matches.length" class="text-xs">没有符合关键词的地图。</p>
    <div class="grid grid-cols-2 gap-3">
      <article v-for="m in matches" :key="m.id" class="surface-card p-4 space-y-2 text-xs">
        <img v-if="m.coverImageUrl" class="w-full h-32 object-cover rounded-xl" loading="lazy" :src="m.coverImageUrl" alt="" />
        <h4 class="font-bold text-sm">{{ m.name }} <span class="tag-badge">{{ m.category }}</span></h4>
        <p>{{ m.author }} · MC {{ m.mcVersion }} · {{ bytes(m.sizeBytes) }}</p>
        <p style="color:var(--text-muted)">{{ m.summary }}</p>
        <div class="flex gap-2">
          <button class="btn-primary px-3 py-2" :disabled="!id || !!busy" @click="install(m)">下载并校验</button>
          <button v-if="m.homepageUrl" class="btn-secondary px-3 py-2" @click="visit(m.homepageUrl)">作者主页</button>
        </div>
      </article>
    </div>
  </section>
</template>
