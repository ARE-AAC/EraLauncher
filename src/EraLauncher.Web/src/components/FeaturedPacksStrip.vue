<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { appApi } from '../api/app'
import { packUpdateApi } from '../api/packs'
import { computed, onMounted, ref } from 'vue'
import { Sparkles, Download, RefreshCw, ExternalLink, Play, CheckCircle2, Box, Cpu, ShieldCheck } from 'lucide-vue-next'
import { useAppStore, type EraInstance } from '../stores/appStore'
import { checkPack, fetchFeaturedPacks, type FeaturedPack, type UpdatePlan } from '../api/packs'
import PackPlanModal from './PackPlanModal.vue'

const props = withDefaults(defineProps<{ mode?: 'spotlight' | 'chips' }>(), { mode: 'spotlight' })
const emit = defineEmits<{ (e: 'pick', source: string): void }>()

const store = useAppStore()
const packs = ref<FeaturedPack[]>([])
const loading = ref(false)
const busyId = ref('')
const failedCovers = ref<Record<string, boolean>>({})
const plan = ref<UpdatePlan>()

const locked = computed(() => !!busyId.value || !!store.packProgress)

function findInstalled(pack: FeaturedPack): EraInstance | undefined {
  return store.instances.find((i) => i.packId?.toLowerCase() === pack.id.toLowerCase())
}

async function load(force = false) {
  loading.value = true
  try {
    packs.value = await fetchFeaturedPacks(force)
  } catch {
    packs.value = []
  } finally {
    loading.value = false
  }
}

async function installPack(pack: FeaturedPack) {
  busyId.value = pack.id
  try {
    const inst = await packUpdateApi.installFromManifest({ source: pack.source })
    await store.reloadInstances()
    await store.setActiveInstance(inst.id)
    store.showNotice(`整合包「${pack.name}」已安装并开启增量订阅`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '安装精选整合包失败', 'error')
  } finally {
    busyId.value = ''
  }
}

async function previewUpdate(pack: FeaturedPack) {
  const inst = findInstalled(pack)
  if (!inst) return
  busyId.value = pack.id
  try {
    plan.value = await checkPack(inst.id)
  } catch (e) {
    store.showNotice(errorMessage(e) || '检查整合包更新失败', 'error')
  } finally {
    busyId.value = ''
  }
}

async function launchPack(pack: FeaturedPack) {
  const inst = findInstalled(pack)
  if (!inst) return
  await store.setActiveInstance(inst.id)
  store.nav = 'play'
}

async function openHomepage(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

onMounted(() => load(false))
</script>

<template>
  <!-- MODE A: SPOTLIGHT SHOWCASE (Discover -> Modpacks) -->
  <section v-if="props.mode === 'spotlight' && packs.length > 0" class="space-y-3">
    <div class="flex items-center justify-between gap-2 px-1">
      <div class="flex items-center gap-2">
        <Sparkles class="w-4 h-4" style="color: var(--accent);" />
        <h3 class="text-sm font-bold">浮星精选 · 一键订阅整合包</h3>
        <span class="tag-badge">云端同步 · 差量更新</span>
      </div>
      <button
        @click="load(true)"
        :disabled="loading"
        class="btn-ghost px-3 py-1.5 text-[11px] inline-flex items-center gap-1.5"
      >
        <RefreshCw class="w-3.5 h-3.5" :class="loading ? 'animate-spin' : ''" />
        <span>刷新精选</span>
      </button>
    </div>

    <div :class="packs.length === 1 ? 'grid grid-cols-1' : 'grid grid-cols-2 gap-4'">
      <article
        v-for="pack in packs"
        :key="pack.id"
        class="relative rounded-[24px] overflow-hidden border shadow-lg text-white min-h-[208px] flex flex-col justify-between p-6"
        style="border-color: var(--border-strong);"
      >
        <img
          :src="(!failedCovers[pack.id] && pack.coverImageUrl) ? pack.coverImageUrl : '/brand/era-hero-bg.jpg'"
          @error="failedCovers[pack.id] = true"
          alt=""
          class="absolute inset-0 w-full h-full object-cover pointer-events-none select-none"
        />
        <div
          class="absolute inset-0 pointer-events-none"
          style="background: linear-gradient(105deg, rgba(12, 15, 32, 0.90) 0%, rgba(18, 22, 46, 0.78) 54%, rgba(12, 15, 30, 0.56) 100%);"
        />

        <!-- Top Badges -->
        <div class="relative z-10 flex items-center justify-between gap-3 flex-wrap">
          <div class="flex items-center gap-2 flex-wrap">
            <span
              v-if="pack.badge"
              class="px-3 py-1 rounded-full bg-indigo-400/30 border border-indigo-200/40 backdrop-blur-md text-[11px] font-semibold"
            >
              {{ pack.badge }}
            </span>
            <span class="px-2.5 py-1 rounded-full bg-white/12 border border-white/18 backdrop-blur-md text-[11px] text-white/90 inline-flex items-center gap-1">
              <Cpu class="w-3 h-3" /> MC {{ pack.mcVersion }} · {{ pack.loaderType }} {{ pack.loaderVersion || '' }}
            </span>
            <span class="px-2.5 py-1 rounded-full bg-white/12 border border-white/18 backdrop-blur-md text-[11px] text-white/90 inline-flex items-center gap-1">
              <Box class="w-3 h-3" /> {{ pack.modCount }} Mod · 推荐 {{ pack.recommendedMemoryGb }}G+
            </span>
          </div>

          <button
            v-if="pack.homepageUrl"
            @click="openHomepage(pack.homepageUrl)"
            class="h-7 px-3 rounded-full bg-white/12 hover:bg-white/22 border border-white/18 backdrop-blur-md text-[11px] inline-flex items-center gap-1 transition"
          >
            <span>仓库主页</span>
            <ExternalLink class="w-3 h-3" />
          </button>
        </div>

        <!-- Body & CTA -->
        <div class="relative z-10 flex items-end justify-between gap-6 pt-4 flex-wrap">
          <div class="flex-1 min-w-[260px] space-y-2">
            <div class="flex items-baseline gap-2.5 flex-wrap">
              <h4 class="text-2xl font-extrabold tracking-tight drop-shadow-sm">{{ pack.name }}</h4>
              <span class="text-xs font-mono px-2 py-0.5 rounded-full bg-white/15 border border-white/20">v{{ pack.version }}</span>
              <span class="text-xs text-white/70">by {{ pack.author }}</span>
            </div>
            <p class="text-xs font-medium text-indigo-100/95">{{ pack.subtitle }}</p>
            <p class="text-[11.5px] text-white/75 leading-relaxed max-w-2xl line-clamp-2">{{ pack.description }}</p>
            <div v-if="pack.tags?.length" class="flex flex-wrap gap-1.5 pt-1">
              <span
                v-for="tag in pack.tags"
                :key="tag"
                class="px-2.5 py-0.5 rounded-full bg-white/10 border border-white/15 text-[10.5px] text-white/85"
              >
                {{ tag }}
              </span>
            </div>
          </div>

          <div class="flex items-center gap-2 shrink-0">
            <template v-if="findInstalled(pack)">
              <span class="px-3 py-2 rounded-full bg-emerald-500/25 border border-emerald-300/35 text-[11px] font-semibold inline-flex items-center gap-1.5">
                <CheckCircle2 class="w-3.5 h-3.5 text-emerald-300" />
                已订阅 v{{ findInstalled(pack)?.packVersion || pack.version }}
              </span>
              <button
                @click="previewUpdate(pack)"
                :disabled="locked"
                class="h-10 px-4 rounded-full bg-white/15 hover:bg-white/25 border border-white/25 backdrop-blur-md text-xs font-semibold inline-flex items-center gap-1.5 transition disabled:opacity-50"
              >
                <ShieldCheck class="w-3.5 h-3.5" />
                <span>{{ busyId === pack.id ? '检查中...' : '检查更新' }}</span>
              </button>
              <button
                @click="launchPack(pack)"
                class="btn-primary h-10 px-5 text-xs inline-flex items-center gap-1.5"
              >
                <Play class="w-3.5 h-3.5 fill-current" />
                <span>去启动</span>
              </button>
            </template>

            <button
              v-else
              @click="installPack(pack)"
              :disabled="locked"
              class="btn-primary h-10 px-6 text-xs inline-flex items-center gap-2"
            >
              <Download class="w-4 h-4" />
              <span>{{ busyId === pack.id ? '正在安装...' : '一键订阅安装' }}</span>
            </button>
          </div>
        </div>
      </article>
    </div>

    <PackPlanModal v-if="plan" :plan="plan" @close="plan = undefined" @updated="store.reloadInstances()" />
  </section>

  <!-- MODE B: COMPACT QUICK-PICK CHIPS (Instances -> Pack Updates) -->
  <div v-else-if="props.mode === 'chips' && packs.length > 0" class="flex items-center flex-wrap gap-2 pt-1">
    <span class="text-[11px] inline-flex items-center gap-1" style="color: var(--text-muted);">
      <Sparkles class="w-3.5 h-3.5" style="color: var(--accent);" />
      精选订阅源：
    </span>
    <button
      v-for="pack in packs"
      :key="pack.id"
      @click="emit('pick', pack.source)"
      class="px-3 py-1 rounded-full border text-[11px] font-medium transition hover:-translate-y-0.5 hover:border-[var(--accent)]"
      style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-primary);"
    >
      {{ pack.name }} <span class="opacity-65 font-mono">v{{ pack.version }}</span>
    </button>
  </div>
</template>
