<script setup lang="ts">
import { ref, onMounted, watch } from 'vue'
import { Search, ExternalLink, Download, Package, Sparkles, Image, Map, Shirt, Box, X } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'

const store = useAppStore()

const channels = [
  { id: 'modpack', label: '整合包', icon: Package },
  { id: 'mod', label: 'Mod 模组', icon: Box },
  { id: 'shader', label: '光影包', icon: Sparkles },
  { id: 'resourcepack', label: '资源包', icon: Image },
  { id: 'world', label: '地图/数据包', icon: Map },
  { id: 'skin', label: '玩家皮肤', icon: Shirt }
] as const

const activeChannel = ref<(typeof channels)[number]['id']>(store.discoverChannel)
const query = ref('')
const mcVersion = ref(store.activeInstance?.mcVersion || '1.21.1')
const sort = ref('downloads')
const loading = ref(false)
const items = ref<any[]>([])
const skins = ref<any[]>([])
const selectedItem = ref<any>(null)
const fullLinks = ref<any[]>([])
const busyInstall = ref(false)

async function runSearch() {
  loading.value = true
  try {
    if (activeChannel.value === 'skin') {
      skins.value = await bridge.call<any[]>('skins.gallery', { query: query.value, page: 1 })
    } else {
      const loader = store.activeInstance?.loaderType && store.activeInstance.loaderType !== 'Vanilla'
        ? store.activeInstance.loaderType.toLowerCase()
        : undefined
      const res = await bridge.call<any>('discover.search', {
        channel: activeChannel.value,
        query: query.value,
        mcVersion: mcVersion.value || undefined,
        loader: activeChannel.value === 'mod' || activeChannel.value === 'modpack' ? loader : undefined,
        sort: sort.value,
        limit: 24
      })
      items.value = res.items || []
    }
  } catch (e: any) {
    store.showNotice(e.message || '加载资源列表失败', 'error')
  } finally {
    loading.value = false
  }
}

async function openDetail(item: any) {
  selectedItem.value = item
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
  try {
    await bridge.call('app.openExternalUrl', { url })
  } catch (e: any) {
    store.showNotice(e.message || '无法打开网页', 'error')
  }
}

async function installModpack(item: any) {
  busyInstall.value = true
  try {
    const res = await bridge.call<any>('discover.installModpack', {
      projectId: item.projectId,
      mcVersion: mcVersion.value || undefined,
      customName: item.title
    })
    await store.reloadInstances()
    await store.setActiveInstance(res.instance.id)
    store.showNotice(`整合包「${item.title}」已安装为独立实例！`, 'success')
    selectedItem.value = null
  } catch (e: any) {
    store.showNotice(e.message || '安装整合包失败', 'error')
  } finally {
    busyInstall.value = false
  }
}

async function applyGallerySkin(skin: any) {
  if (!store.activeAccount) {
    store.showNotice('请先在右上角选择或创建玩家账号', 'error')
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
    store.showNotice(`已穿戴皮肤「${skin.name}」，回到首页即可 3D 预览！`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '应用皮肤失败', 'error')
  }
}

function formatDownloads(n: number) {
  if (n >= 1_000_000) return (n / 1_000_000).toFixed(1) + 'M'
  if (n >= 1_000) return (n / 1_000).toFixed(1) + 'K'
  return String(n)
}

watch(activeChannel, (val) => {
  store.discoverChannel = val
  selectedItem.value = null
  runSearch()
})

watch(() => store.discoverChannel, (val) => {
  if (activeChannel.value !== val) activeChannel.value = val
})

onMounted(() => runSearch())
</script>

<template>
  <div class="h-full flex flex-col overflow-hidden">
    <!-- Top Search & 6-Channel Pill Bar -->
    <div class="px-7 pt-5 pb-4 border-b border-white/10 space-y-3.5 shrink-0">
      <div class="flex items-center justify-between gap-4">
        <div class="flex items-center gap-1.5 bg-white/5 p-1 rounded-xl border border-white/10">
          <button
            v-for="ch in channels"
            :key="ch.id"
            @click="activeChannel = ch.id"
            class="px-3.5 py-1.5 rounded-lg text-xs font-medium flex items-center gap-1.5 transition"
            :class="activeChannel === ch.id ? 'bg-white/15 text-white shadow' : 'text-[var(--era-muted)] hover:text-white'"
          >
            <component :is="ch.icon" class="w-3.5 h-3.5" :style="activeChannel === ch.id ? { color: 'var(--era-accent)' } : {}" />
            <span>{{ ch.label }}</span>
          </button>
        </div>

        <div class="flex items-center gap-2 flex-1 max-w-md">
          <div class="relative flex-1">
            <Search class="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 opacity-50" />
            <input
              v-model="query"
              @keyup.enter="runSearch"
              :placeholder="activeChannel === 'skin' ? '搜索皮肤关键词（如 骑士 / 少女）...' : '搜索资源名称（支持直达 MC百科 / Modrinth / CurseForge）...'"
              class="w-full bg-black/25 border border-white/10 rounded-xl pl-9 pr-3 py-2 text-xs outline-none focus:border-[var(--era-accent)]"
            />
          </div>
          <input
            v-if="activeChannel !== 'skin'"
            v-model="mcVersion"
            @keyup.enter="runSearch"
            placeholder="版本"
            class="w-20 bg-black/25 border border-white/10 rounded-xl px-2.5 py-2 text-xs text-center outline-none"
          />
          <button @click="runSearch" class="px-4 py-2 rounded-xl accent-btn text-xs">搜索</button>
        </div>
      </div>
    </div>

    <!-- Content Grid -->
    <div class="flex-1 overflow-y-auto p-7">
      <div v-if="loading" class="text-center py-20 text-sm text-[var(--era-muted)]">正在聚合生态资源...</div>

      <!-- Skins Waterfall -->
      <div v-else-if="activeChannel === 'skin'" class="grid grid-cols-4 gap-4">
        <div
          v-for="s in skins"
          :key="s.id"
          class="glass-panel rounded-2xl p-4 flex flex-col justify-between gap-3 hover:border-[var(--era-accent)] transition"
        >
          <div>
            <div class="h-28 rounded-xl bg-black/30 flex items-center justify-center overflow-hidden mb-3">
              <img :src="s.textureUrl" :alt="s.name" class="h-20 object-contain" style="image-rendering: pixelated;" />
            </div>
            <div class="font-semibold text-sm truncate">{{ s.name }}</div>
            <div class="text-[11px] text-[var(--era-muted)] mt-0.5">{{ s.author }} · {{ s.model === 'slim' ? 'Alex 细臂' : 'Steve 粗臂' }}</div>
          </div>

          <div class="flex items-center gap-1.5">
            <button @click="applyGallerySkin(s)" class="flex-1 py-1.5 rounded-lg accent-btn text-xs">穿戴试穿</button>
            <button
              @click="openUrl(s.sourceUrl)"
              class="px-2.5 py-1.5 rounded-lg bg-white/8 hover:bg-white/15 text-[11px] flex items-center gap-1"
              :title="`前往 ${s.sourceName}`"
            >
              <ExternalLink class="w-3 h-3" /> {{ s.sourceName }}
            </button>
          </div>
        </div>
      </div>

      <!-- Visual 16:9 Gallery for Modpacks / Shaders / ResourcePacks / Worlds -->
      <div
        v-else-if="activeChannel === 'modpack' || activeChannel === 'shader' || activeChannel === 'resourcepack' || activeChannel === 'world'"
        class="grid grid-cols-3 gap-4"
      >
        <div
          v-for="item in items"
          :key="item.projectId"
          @click="openDetail(item)"
          class="glass-panel rounded-2xl overflow-hidden cursor-pointer hover:-translate-y-0.5 hover:border-white/25 transition flex flex-col"
        >
          <div class="h-36 bg-black/35 relative overflow-hidden">
            <img v-if="item.coverUrl || item.iconUrl" :src="item.coverUrl || item.iconUrl" class="w-full h-full object-cover" />
            <div class="absolute inset-0 bg-gradient-to-t from-black/80 via-transparent to-transparent" />
            <div class="absolute bottom-2.5 left-3 right-3 flex items-center justify-between">
              <span class="font-bold text-sm text-white truncate">{{ item.title }}</span>
              <span class="text-[10px] px-2 py-0.5 rounded-full bg-black/60 text-white/90 shrink-0">⬇ {{ formatDownloads(item.downloads) }}</span>
            </div>
          </div>
          <div class="p-3.5 flex-1 flex flex-col justify-between gap-3">
            <p class="text-xs text-[var(--era-muted)] line-clamp-2 leading-relaxed">{{ item.description }}</p>
            <div class="flex flex-wrap gap-1.5" @click.stop>
              <button
                v-for="link in item.externalLinks"
                :key="link.platform"
                @click="openUrl(link.url)"
                class="px-2 py-0.5 rounded-md bg-white/8 hover:bg-white/16 text-[10px] flex items-center gap-1 transition"
              >
                <span>{{ link.label }}</span>
                <ExternalLink class="w-2.5 h-2.5 opacity-70" />
              </button>
            </div>
          </div>
        </div>
      </div>

      <!-- Compact Modern Cards for Mods -->
      <div v-else class="grid grid-cols-2 gap-3.5">
        <div
          v-for="item in items"
          :key="item.projectId"
          @click="openDetail(item)"
          class="glass-panel rounded-2xl p-4 flex gap-3.5 cursor-pointer hover:border-white/25 transition"
        >
          <img v-if="item.iconUrl" :src="item.iconUrl" class="w-14 h-14 rounded-xl object-cover bg-black/30 shrink-0" />
          <div class="flex-1 min-w-0 flex flex-col justify-between gap-2">
            <div>
              <div class="flex items-center justify-between gap-2">
                <span class="font-bold text-sm truncate">{{ item.title }}</span>
                <span class="text-[11px] text-[var(--era-muted)] shrink-0">⬇ {{ formatDownloads(item.downloads) }}</span>
              </div>
              <p class="text-xs text-[var(--era-muted)] line-clamp-2 mt-0.5">{{ item.description }}</p>
            </div>
            <div class="flex items-center justify-between gap-2" @click.stop>
              <div class="flex flex-wrap gap-1.5">
                <button
                  v-for="link in item.externalLinks"
                  :key="link.platform"
                  @click="openUrl(link.url)"
                  class="px-2 py-0.5 rounded-md bg-white/8 hover:bg-white/16 text-[10px] flex items-center gap-1 transition"
                >
                  <span>{{ link.label }}</span>
                  <ExternalLink class="w-2.5 h-2.5 opacity-70" />
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Detail Drawer with All-Site External Links (PCL-style + Modern) -->
    <div v-if="selectedItem" class="fixed inset-0 z-50 bg-black/60 backdrop-blur-sm flex justify-end" @click="selectedItem = null">
      <div class="w-[460px] h-full glass-panel p-6 overflow-y-auto space-y-5 shadow-2xl" @click.stop>
        <div class="flex items-start justify-between gap-3">
          <div class="flex items-center gap-3">
            <img v-if="selectedItem.iconUrl" :src="selectedItem.iconUrl" class="w-14 h-14 rounded-xl object-cover" />
            <div>
              <h3 class="font-bold text-lg">{{ selectedItem.title }}</h3>
              <div class="text-xs text-[var(--era-muted)]">作者：{{ selectedItem.author }} · ⬇ {{ formatDownloads(selectedItem.downloads) }}</div>
            </div>
          </div>
          <button @click="selectedItem = null" class="p-1.5 rounded-lg hover:bg-white/10"><X class="w-4 h-4" /></button>
        </div>

        <p class="text-sm text-[var(--era-muted)] leading-relaxed">{{ selectedItem.description }}</p>

        <div class="space-y-2">
          <div class="text-xs font-semibold text-[var(--era-muted)]">直达外部权威网站（MC百科 / 官网 / 源码）</div>
          <div class="flex flex-wrap gap-2">
            <button
              v-for="link in fullLinks"
              :key="link.url"
              @click="openUrl(link.url)"
              class="px-3 py-1.5 rounded-xl bg-white/10 hover:bg-white/18 text-xs font-medium flex items-center gap-1.5 transition"
            >
              <span>{{ link.label }}</span>
              <ExternalLink class="w-3.5 h-3.5 opacity-75" />
            </button>
          </div>
        </div>

        <div class="pt-3 border-t border-white/10">
          <button
            v-if="selectedItem.channel === 'modpack'"
            @click="installModpack(selectedItem)"
            :disabled="busyInstall"
            class="w-full py-3 rounded-xl accent-btn text-sm flex items-center justify-center gap-2"
          >
            <Download class="w-4 h-4" />
            <span>{{ busyInstall ? '正在下载并安装整合包...' : '一键安装为独立实例' }}</span>
          </button>
          <div v-else class="text-xs text-[var(--era-muted)] p-3 rounded-xl bg-white/5 leading-relaxed">
            Milestone 2 将在此处接入【智能前置依赖树去重 + 无中文询问本地 AI 翻译 + 光影下载自动跳调参台】全闭环；目前你可以先通过上方胶囊一键直达 MC百科 / Modrinth / CurseForge 查看与下载。
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
