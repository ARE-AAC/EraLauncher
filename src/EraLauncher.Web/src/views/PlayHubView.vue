<script setup lang="ts">
import type { NewsItem } from '../api/contracts'
import { errorMessage } from '../api/bridge'
import { appApi, dialogApi } from '../api/app'
import { instancesApi } from '../api/instances'
import { newsApi } from '../api/multiplayer'
import { packUpdateApi } from '../api/packs'
import PackPlanModal from '../components/PackPlanModal.vue'
import { checkPack, type UpdatePlan } from '../api/packs'
import { onMounted, ref, computed, watch } from 'vue'
import { Play, FolderOpen, Share2, Download, User, ChevronRight, Globe, Newspaper, ExternalLink, Plus, Layers, Terminal, AlertTriangle, PackagePlus, Sparkles, Compass } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'
import { t, type MessageKey } from '../i18n'
import SkinViewer3D from '../components/SkinViewer3D.vue'
import EraSelect, { type SelectOptionGroup } from '../components/EraSelect.vue'

const emit = defineEmits<{ (e: 'open-accounts'): void; (e: 'open-import'): void; (e: 'open-export'): void }>()
const store = useAppStore()
const packPlan = ref<UpdatePlan>()
const updateHint = ref<{currentVersion?:string; version:string; hasUpdate:boolean}>()
const checkingPack = ref(false)
async function previewPack() {
  const id = store.activeInstance?.id
  if (!id) return
  checkingPack.value = true
  try {
    const data = await checkPack(id)
    if (store.activeInstance?.id === id) packPlan.value = data
  } catch (e) { store.showNotice(errorMessage(e), 'error') }
  finally { checkingPack.value = false }
}
watch(() => [store.activeInstance?.id, store.activeInstance?.updateManifestUrl, store.activeInstance?.packVersion], async (_, __, cleanup) => {
  packPlan.value = undefined
  updateHint.value = undefined
  const instance = store.activeInstance
  if (!instance?.updateManifestUrl) return
  let stale = false
  cleanup(() => { stale = true })
  try {
    const result = await packUpdateApi.check({ instanceId:instance.id, summaryOnly:true })
    if (!stale && result.hasUpdate) updateHint.value = result
  } catch { /* Manual checks in the instance panel show network errors. */ }
}, { immediate: true })
const recentNews = ref<NewsItem[]>([])
const failedImages = ref<Record<string, boolean>>({})
const showLogs = ref(false)
const tipIndex = ref(0)

const mascotKeys: MessageKey[] = ['play.mascotTip0', 'play.mascotTip1', 'play.mascotTip2', 'play.mascotTip3']

const currentWhisper = computed(() => {
  if (store.isLaunching) return t('play.mascotLaunching')
  if (!store.activeInstance) return t('play.mascotNoInstance')
  return t(mascotKeys[tipIndex.value % mascotKeys.length])
})

const heroDimAlpha = computed(() => Math.min(0.9, Math.max(0.2, (store.config.heroDimStrength ?? 55) / 100)))

function nextWhisper() {
  tipIndex.value++
}

const instanceSelectGroups = computed<SelectOptionGroup[]>(() => [
  {
    options: store.instances.map((i) => ({
      value: i.id,
      label: `${i.name} · ${i.mcVersion} (${i.loaderType})`
    }))
  }
])

async function openInstanceFolder() {
  if (!store.activeInstance) return
  await instancesApi.openFolder({ id: store.activeInstance.id }).catch(() => {})
}

async function pickFolderToAdopt() {
  try {
    const picked = await dialogApi.pickFolder({
      title: '选择已有的整合包或 .minecraft 根目录（零拷贝直接纳管）'
    })
    if (!picked.path) return
    const inst = await instancesApi.adopt({ path: picked.path })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`已零拷贝纳管「${inst.name}」（${inst.modCount} 个 Mod）`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '未能识别该目录，可尝试「导入」压缩包', 'error')
  }
}

async function openUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

onMounted(async () => {
  if (!bridge.isHostAvailable) return
  try {
    const res = await newsApi.feed({ category: 'all', forceRefresh: false })
    recentNews.value = (res.items || []).slice(0, 4)
  } catch {}
})
</script>

<template>
  <div class="h-full w-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-[1480px] min-h-full mx-auto flex flex-col gap-5">
      <!-- ==================== FULL-BLEED SCENIC HERO STAGE ==================== -->
      <section class="relative rounded-[28px] overflow-hidden shadow-2xl border border-white/15 min-h-[416px] xl:min-h-[476px] flex-1 flex flex-col justify-between p-6 xl:p-7 text-white">
        <!-- Animated Scenic Twilight Backdrop (Supports Custom User Hero Image!) -->
        <img
          :src="store.customHeroDataUrl || '/brand/era-hero-bg.jpg'"
          alt=""
          class="absolute inset-0 w-full h-full object-cover pointer-events-none select-none"
          :class="store.config.enableAnimations ? 'animate-hero-breathe' : ''"
        />
        <!-- Directional Velvety Vignette -->
        <div
          class="absolute inset-0 pointer-events-none"
          :style="{
            background: `linear-gradient(108deg, rgba(12, 15, 32, ${Math.min(0.92, heroDimAlpha + 0.28)}) 0%, rgba(22, 24, 52, ${heroDimAlpha * 0.85}) 50%, rgba(12, 15, 30, ${Math.min(0.85, heroDimAlpha + 0.08)}) 100%)`
          }"
        />
        <div
          class="absolute inset-x-0 bottom-0 h-44 pointer-events-none"
          style="background: linear-gradient(180deg, transparent 0%, rgba(10, 12, 26, 0.78) 100%);"
        />

        <!-- TOP FLOATING BAR INSIDE HERO -->
        <div class="relative z-10 flex items-center justify-between gap-4">
          <div class="flex items-center gap-3 min-w-0">
            <!-- Account Capsule -->
            <button
              @click="emit('open-accounts')"
              class="h-10 pl-1.5 pr-3.5 rounded-full bg-white/14 hover:bg-white/22 backdrop-blur-xl border border-white/20 flex items-center gap-2.5 transition"
            >
              <div class="w-7 h-7 rounded-full bg-indigo-400/35 border border-white/30 flex items-center justify-center shrink-0">
                <User class="w-3.5 h-3.5 text-white" />
              </div>
              <div class="text-left leading-tight">
                <div class="text-xs font-semibold">{{ store.activeAccount?.username || t('play.clickLogin') }}</div>
                <div class="text-[10px] text-white/70">
                  {{ store.activeAccount?.type === 'Microsoft' ? t('play.accountMicrosoft') : store.activeAccount?.type === 'AuthlibInjector' ? t('play.accountAuthlib') : t('play.accountOffline') }}
                </div>
              </div>
              <ChevronRight class="w-3.5 h-3.5 text-white/60" />
            </button>

            <button v-if="updateHint" :disabled="checkingPack" @click="previewPack"
              class="rounded-full bg-indigo-400/25 border border-indigo-100/40 backdrop-blur-xl shadow-[0_0_22px_#a5b4fc55] px-4 py-2 text-xs font-semibold truncate hover:bg-indigo-400/40">
              {{ checkingPack ? t('play.calculatingDelta') : t('play.packUpdateAvailable', { current: updateHint.currentVersion || '', next: updateHint.version }) }}
            </button>
            <PackPlanModal v-if="packPlan" :plan="packPlan" @close="packPlan = undefined" @updated="updateHint = undefined" />
            <!-- Interactive Original Mascot Companion Bubble -->
            <button
              v-if="store.config.showMascotGuide && !updateHint"
              @click="nextWhisper"
              class="hidden md:flex items-center gap-2 pl-1.5 pr-4 py-1 rounded-full bg-white/12 hover:bg-white/20 backdrop-blur-xl border border-white/18 transition group"
              :title="t('play.mascotHint')"
            >
              <img
                src="/brand/era-mascot.png"
                alt=""
                class="w-9 h-9 -my-1.5 object-contain drop-shadow-md shrink-0"
                :class="store.config.enableAnimations ? 'animate-mascot-float' : ''"
              />
              <span class="text-xs text-white/90 truncate max-w-[300px]">{{ currentWhisper }}</span>
            </button>
          </div>

          <!-- Compact Hero Action Pills -->
          <div class="flex items-center gap-1.5 shrink-0">
            <button @click="emit('open-import')" class="h-8 px-3 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-[11px] font-medium flex items-center gap-1.5 transition">
              <PackagePlus class="w-3.5 h-3.5" /> {{ t('common.import') }}
            </button>
            <button @click="emit('open-export')" :disabled="!store.activeInstance" class="h-8 px-3 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-[11px] font-medium flex items-center gap-1.5 transition disabled:opacity-40">
              <Share2 class="w-3.5 h-3.5" /> {{ t('common.export') }}
            </button>
            <button @click="openInstanceFolder" :disabled="!store.activeInstance" class="h-8 px-3 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-[11px] font-medium flex items-center gap-1.5 transition disabled:opacity-40">
              <FolderOpen class="w-3.5 h-3.5" /> {{ t('common.folder') }}
            </button>
            <button @click="store.analyzeInstanceCrash()" :disabled="!store.activeInstance" class="h-8 px-3 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-[11px] font-medium flex items-center gap-1.5 transition disabled:opacity-40">
              <AlertTriangle class="w-3.5 h-3.5 text-amber-300" /> {{ t('play.crashDiag') }}
            </button>
            <button @click="showLogs = !showLogs" class="h-8 px-3 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-[11px] font-medium flex items-center gap-1.5 transition">
              <Terminal class="w-3.5 h-3.5" /> {{ store.launchLogs.length }}
            </button>
          </div>
        </div>

        <!-- MAIN HERO BODY -->
        <div class="relative z-10 flex items-end justify-between gap-8 pt-6">
          <div class="flex-1 min-w-0 space-y-4">
            <div class="space-y-2.5">
              <div class="flex items-center gap-2 flex-wrap">
                <span class="px-3 py-1 rounded-full bg-indigo-400/28 border border-indigo-200/35 backdrop-blur-md text-[11px] font-semibold">
                  <template v-if="store.activeInstance">MC {{ store.activeInstance.mcVersion }} · {{ store.activeInstance.loaderType }} {{ store.activeInstance.loaderVersion || '' }}</template>
                  <template v-else>{{ t('play.badgeDefault') }}</template>
                </span>
                <span v-if="store.activeInstance" class="px-2.5 py-1 rounded-full bg-white/12 border border-white/15 backdrop-blur-md text-[11px] text-white/85">
                  {{ t('play.instanceStats', { mods: store.activeInstance.modCount, shaders: store.activeInstance.shaderCount, memory: (store.activeInstance.memoryMb / 1024).toFixed(1) }) }}
                </span>
              </div>

              <h1 class="text-[32px] font-extrabold tracking-tight leading-tight drop-shadow-sm truncate">
                {{ store.activeInstance ? store.activeInstance.name : t('play.heroTitleDefault') }}
              </h1>

              <p class="text-xs text-white/80 max-w-xl leading-relaxed">
                {{ store.activeInstance?.theme?.tagline || t('play.heroTaglineDefault') }}
              </p>
            </div>

            <!-- Launch Progress Shimmer -->
            <div v-if="store.launchProgress" class="max-w-lg bg-slate-950/55 backdrop-blur-md border border-white/15 rounded-2xl px-4 py-2.5">
              <div class="flex justify-between text-[11px] font-semibold">
                <span class="truncate">{{ store.launchProgress.stage }}</span>
                <span class="font-mono text-indigo-300">{{ Math.round(store.launchProgress.percent) }}%</span>
              </div>
              <div class="h-1.5 rounded-full overflow-hidden mt-1.5 bg-white/15">
                <div class="h-full rounded-full transition-all duration-300 bg-gradient-to-r from-indigo-400 via-violet-400 to-amber-300" :style="{ width: `${store.launchProgress.percent}%` }" />
              </div>
            </div>

            <!-- Integrated Floating Launch Dock -->
            <div class="flex items-center flex-wrap gap-3 pt-1">
              <template v-if="store.instances.length > 0 && store.activeInstance">
                <div class="w-[270px]">
                  <EraSelect
                    :model-value="store.activeInstance.id"
                    :groups="instanceSelectGroups"
                    pill
                    dark-glass
                    @update:model-value="store.setActiveInstance($event)"
                  />
                </div>

                <button
                  @click="store.launchActiveInstance"
                  :disabled="store.isLaunching"
                  class="btn-primary h-11 px-8 text-sm flex items-center gap-2"
                >
                  <Play class="w-4 h-4 fill-current" />
                  <span>{{ store.isLaunching ? t('play.launching') : t('play.launchGame') }}</span>
                </button>

                <button
                  @click="store.openDownloadChannel('mod')"
                  class="h-11 px-4 rounded-full bg-white/14 hover:bg-white/24 backdrop-blur-md border border-white/20 text-xs font-semibold flex items-center gap-1.5 transition"
                >
                  <Download class="w-3.5 h-3.5" /> {{ t('play.addMod') }}
                </button>
              </template>

              <template v-else>
                <button @click="emit('open-import')" class="btn-primary h-11 px-6 text-xs flex items-center gap-2">
                  <Plus class="w-4 h-4" /> {{ t('play.importOrAdopt') }}
                </button>
                <button @click="store.openDownloadChannel('vanilla')" class="h-11 px-5 rounded-full bg-white/15 hover:bg-white/25 backdrop-blur-md border border-white/20 text-xs font-semibold flex items-center gap-1.5 transition">
                  <Download class="w-4 h-4" /> {{ t('play.downloadVanilla') }}
                </button>
                <button @click="store.openDownloadChannel('modpack')" class="h-11 px-5 rounded-full bg-white/12 hover:bg-white/22 backdrop-blur-md border border-white/18 text-xs font-medium flex items-center gap-1.5 transition">
                  <Compass class="w-4 h-4" /> {{ t('play.browseModpacks') }}
                </button>
              </template>
            </div>
          </div>

          <!-- Right Floating 3D Skin Pedestal -->
          <div class="w-[228px] shrink-0">
            <SkinViewer3D hero-glass />
          </div>
        </div>
      </section>

      <!-- Optional Live Console -->
      <div v-if="showLogs" class="surface-card p-4 space-y-2.5">
        <div class="flex items-center justify-between text-xs">
          <span class="font-semibold">{{ t('play.liveLogs') }}</span>
          <button @click="store.analyzeInstanceCrash()" class="text-xs font-medium hover:underline" style="color: var(--accent);">
            {{ t('play.openCrashExport') }}
          </button>
        </div>
        <div
          class="rounded-2xl p-3 max-h-40 overflow-y-auto font-mono text-[11px] space-y-0.5 border"
          style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);"
        >
          <div v-if="store.launchLogs.length === 0" style="color: var(--text-muted);">{{ t('play.noLogsYet') }}</div>
          <div v-for="(line, i) in store.launchLogs.slice(-60)" :key="i" class="truncate">{{ line }}</div>
        </div>
      </div>

      <!-- ==================== BREATHABLE ASYMMETRIC BENTO ROW ==================== -->
      <div class="grid grid-cols-12 gap-5">
        <!-- Left (7 cols): Community News Magazine Feed -->
        <div class="col-span-7 surface-card p-5 space-y-3.5">
          <div class="flex items-center justify-between">
            <div class="font-semibold text-sm flex items-center gap-2">
              <Newspaper class="w-4 h-4" style="color: var(--accent);" />
              <span>{{ t('play.communityNews') }}</span>
            </div>
            <button @click="store.nav = 'news'" class="text-xs font-medium hover:underline" style="color: var(--accent);">
              {{ t('play.moreNews') }}
            </button>
          </div>

          <div v-if="recentNews.length === 0" class="text-xs py-8 text-center" style="color: var(--text-muted);">
            {{ t('play.loadingNews') }}
          </div>

          <div v-else class="grid grid-cols-2 gap-3">
            <div
              v-for="item in recentNews"
              :key="item.id"
              @click="openUrl(item.url)"
              class="flex gap-3 p-2.5 rounded-2xl border cursor-pointer transition-all duration-200 hover:-translate-y-0.5 hover:border-[var(--border-strong)] items-center"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <img
                v-if="item.imageUrl && !failedImages[item.id]"
                :src="item.imageUrl"
                @error="failedImages[item.id] = true"
                class="w-12 h-12 rounded-xl object-cover shrink-0 border"
                style="border-color: var(--border-subtle); background: var(--bg-surface-solid);"
              />
              <div
                v-else
                class="w-12 h-12 rounded-xl shrink-0 flex items-center justify-center border"
                style="background: var(--accent-soft); border-color: var(--border-subtle); color: var(--accent);"
              >
                <Newspaper class="w-4 h-4" />
              </div>
              <div class="min-w-0 flex-1">
                <div class="text-xs font-semibold line-clamp-2 leading-snug">{{ item.title }}</div>
                <div class="text-[10.5px] flex items-center gap-1.5 mt-1" style="color: var(--text-muted);">
                  <span class="truncate">{{ item.sourceName }}</span>
                  <span>·</span>
                  <span class="shrink-0">{{ item.publishedUtc?.slice(5, 10) }}</span>
                </div>
              </div>
              <ExternalLink class="w-3.5 h-3.5 opacity-45 shrink-0" />
            </div>
          </div>
        </div>

        <!-- Right (5 cols): My Instances & Express Portals -->
        <div class="col-span-5 surface-card p-5 flex flex-col justify-between gap-4">
          <div class="space-y-3">
            <div class="flex items-center justify-between">
              <div class="font-semibold text-sm flex items-center gap-2">
                <Layers class="w-4 h-4" style="color: var(--accent);" />
                <span>{{ t('play.myInstances') }}</span>
              </div>
              <button @click="store.nav = 'instances'" class="text-xs font-medium hover:underline" style="color: var(--accent);">
                {{ t('play.allCount', { count: store.instances.length }) }}
              </button>
            </div>

            <div v-if="store.instances.length > 0" class="space-y-2">
              <button
                v-for="inst in store.instances.slice(0, 3)"
                :key="inst.id"
                @click="store.setActiveInstance(inst.id)"
                class="w-full px-3.5 py-2.5 rounded-2xl border text-left flex items-center justify-between transition"
                :style="store.activeInstance?.id === inst.id
                  ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                  : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
              >
                <div class="min-w-0">
                  <div class="font-semibold text-xs truncate">{{ inst.name }}</div>
                  <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ inst.mcVersion }} · {{ inst.loaderType }} · {{ inst.modCount }} Mod</div>
                </div>
                <span v-if="store.activeInstance?.id === inst.id" class="w-2 h-2 rounded-full shrink-0" style="background: var(--accent);" />
              </button>
            </div>

            <button
              v-else
              @click="pickFolderToAdopt"
              class="w-full p-4 rounded-2xl border border-dashed text-left transition hover:border-[var(--accent)] flex items-center justify-between gap-3"
              style="background: var(--bg-subtle); border-color: var(--border-strong);"
            >
              <div>
                <div class="text-xs font-semibold">{{ t('play.adoptLocalTitle') }}</div>
                <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ t('play.adoptLocalDesc') }}</div>
              </div>
              <FolderOpen class="w-4 h-4 shrink-0" style="color: var(--accent);" />
            </button>
          </div>

          <!-- Two Fluid Express Action Capsules -->
          <div class="grid grid-cols-2 gap-2.5 pt-1">
            <button
              @click="store.nav = 'multiplayer'"
              class="p-3 rounded-2xl border text-left flex items-center gap-2.5 transition hover:-translate-y-0.5 hover:border-[var(--border-strong)]"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <div class="w-8 h-8 rounded-full bg-emerald-500/15 text-emerald-500 flex items-center justify-center shrink-0">
                <Globe class="w-4 h-4" />
              </div>
              <div class="min-w-0">
                <div class="text-xs font-semibold truncate">{{ t('play.terracottaTitle') }}</div>
                <div class="text-[10.5px] truncate" style="color: var(--text-muted);">{{ t('play.terracottaDesc') }}</div>
              </div>
            </button>

            <button
              @click="store.openDownloadChannel('skin')"
              class="p-3 rounded-2xl border text-left flex items-center gap-2.5 transition hover:-translate-y-0.5 hover:border-[var(--border-strong)]"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <div class="w-8 h-8 rounded-full flex items-center justify-center shrink-0" style="background: var(--accent-soft); color: var(--accent);">
                <Sparkles class="w-4 h-4" />
              </div>
              <div class="min-w-0">
                <div class="text-xs font-semibold truncate">{{ t('play.skinLibraryTitle') }}</div>
                <div class="text-[10.5px] truncate" style="color: var(--text-muted);">{{ t('play.skinLibraryDesc') }}</div>
              </div>
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
