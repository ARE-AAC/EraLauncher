<script setup lang="ts">
import { useSettings } from './useSettings'
import { computed } from 'vue'
import { Check } from 'lucide-vue-next'
import { t } from '../../i18n'

const { store, save } = useSettings()
const mirrorOptions = computed(() => [
  { id: 'bmclapi', title: t('settings.mirrorBmcl'), desc: t('settings.mirrorBmclDesc') },
  { id: 'balanced', title: t('settings.mirrorBalanced'), desc: t('settings.mirrorBalancedDesc') },
  { id: 'official', title: t('settings.mirrorOfficial'), desc: t('settings.mirrorOfficialDesc') }
])
const activeMirrorLabel = computed(() =>
  mirrorOptions.value.find((m) => m.id === store.config.mirrorSource)?.title ?? t('settings.mirrorBmcl')
)

</script>

<template>
  <div class="surface-card p-6 space-y-4">
    <div class="flex items-center justify-between">
      <div>
        <div class="font-bold text-base">{{ t('settings.mirrorTitle') }}</div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">{{ t('settings.mirrorDesc') }}</div>
      </div>
      <span class="tag-badge font-semibold" style="background: var(--bg-active); color: var(--accent);">
        {{ t('settings.mirrorCurrent', { label: activeMirrorLabel }) }}
      </span>
    </div>

    <div class="grid grid-cols-3 gap-3">
      <button
        v-for="m in mirrorOptions"
        :key="m.id"
        @click="store.config.mirrorSource = m.id; save(false)"
        class="p-4 rounded-2xl border text-left transition flex flex-col justify-between gap-2 hover:-translate-y-0.5"
        :style="store.config.mirrorSource === m.id
          ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
          : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
      >
        <div class="flex items-center justify-between gap-2">
          <span class="text-xs font-bold">{{ m.title }}</span>
          <Check v-if="store.config.mirrorSource === m.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
        </div>
        <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);">{{ m.desc }}</p>
      </button>
    </div>
  </div>

  <div class="surface-card p-6 space-y-5">
    <div class="font-bold text-sm">下载线程、前置补全与网络代理</div>

    <div class="grid grid-cols-2 gap-6">
      <div class="space-y-2">
        <div class="flex justify-between text-xs">
          <span style="color: var(--text-secondary);">最大并发下载线程数</span>
          <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.downloadConcurrency }} 线程</span>
        </div>
        <input type="range" min="4" max="64" step="4" v-model.number="store.config.downloadConcurrency" class="w-full accent-[var(--accent)] cursor-pointer" />
        <div class="text-[11px]" style="color: var(--text-muted);">带宽高可调至 32~64；校园网或弱网建议 8~16 避免丢包。</div>
      </div>

      <div class="space-y-2">
        <div class="flex justify-between text-xs">
          <span style="color: var(--text-secondary);">单文件请求超时时间</span>
          <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.downloadTimeoutSec }} 秒</span>
        </div>
        <input type="range" min="10" max="120" step="5" v-model.number="store.config.downloadTimeoutSec" class="w-full accent-[var(--accent)] cursor-pointer" />
      </div>
    </div>

    <div class="grid grid-cols-2 gap-3">
      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">下载 Mod 自动递归补齐必需前置</div>
          <div class="text-[11px]" style="color: var(--text-muted);">自动解析 Modrinth required 依赖树</div>
        </div>
        <input type="checkbox" v-model="store.config.autoInstallModDependencies" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">跳过实例中已安装的前置 Mod</div>
          <div class="text-[11px]" style="color: var(--text-muted);">按文件哈希与 slug 去重，绝不重复下载</div>
        </div>
        <input type="checkbox" v-model="store.config.skipExistingDependencies" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>

    <div class="space-y-1.5">
      <label class="text-xs font-medium" style="color: var(--text-muted);">自定义网络代理（可选，留空自动跟随系统代理）</label>
      <input v-model="store.config.proxyUrl" placeholder="例如：http://127.0.0.1:7890 或 socks5://127.0.0.1:7891" class="field-control w-full px-3.5 text-xs font-mono" />
    </div>

    <div class="space-y-1.5">
      <label class="text-xs font-medium" style="color: var(--text-muted);">精选整合包云端目录地址（留空可隐藏「浮星精选」推荐专区）</label>
      <input v-model="store.config.featuredPacksUrl" placeholder="https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json" class="field-control w-full px-3.5 text-xs font-mono" />
    </div>
    <label class="block space-y-1.5">
      <span class="text-xs font-medium" style="color: var(--text-muted)">精选地图目录地址（留空关闭推荐，本地导入仍可用）</span>
      <input v-model="store.config.featuredMapsUrl" placeholder="https://…/featured-maps.json" class="field-control w-full px-3.5 text-xs font-mono" />
    </label>
  </div>
</template>
