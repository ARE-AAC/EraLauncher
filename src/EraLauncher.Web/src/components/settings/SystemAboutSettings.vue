<script setup lang="ts">
import { useSettings } from './useSettings'
import { appApi } from '../../api/app'
import { errorMessage } from '../../api/bridge'
import { bytes } from '../../api/packs'
import type { StorageOverview } from '../../api/contracts'
import { onMounted, ref } from 'vue'
import { RefreshCw, Download, FolderOpen, Trash2, HardDrive } from 'lucide-vue-next'
import { t } from '../../i18n'

const emit = defineEmits<{ language: [] }>()
const { store, save } = useSettings()
const busyTarget = ref('')
const confirmModel = ref(false)
const storage = ref<StorageOverview | null>(null)

async function refreshStorage() {
  try {
    storage.value = await appApi.storageOverview()
  } catch {
    storage.value = null
  }
}

onMounted(() => {
  void refreshStorage()
})

async function openDataDir() {
  await appApi.openDataDir().catch(() => {})
}

async function runCleanup(target: 'cache' | 'cas' | 'packBackups' | 'translationModel', label: string) {
  busyTarget.value = target
  try {
    const res = await appApi.storageCleanup({ target })
    confirmModel.value = false
    store.showNotice(`${label}完成，释放 ${bytes(res.freedBytes)}（清理 ${res.removedItems} 项）`, 'success')
    await refreshStorage()
  } catch (e) {
    store.showNotice(errorMessage(e) || `${label}失败`, 'error')
  } finally {
    busyTarget.value = ''
  }
}

async function removeRss(url: string) {
  store.config.customNewsRssUrls = (store.config.customNewsRssUrls || []).filter((u) => u !== url)
  await save()
}

</script>

<template>
  <!-- Auto Update Card (GitHub Releases + Domestic Mirror + SHA-256) -->
  <div class="surface-card p-5 space-y-4">
    <div class="flex items-center justify-between gap-4 flex-wrap">
      <div>
        <div class="font-bold text-sm flex items-center gap-2">
          <span>{{ t('settings.updateTitle') }}</span>
          <span class="tag-badge font-mono">{{ t('settings.updateCurrent', { version: store.appInfo.version }) }}</span>
          <span
            v-if="store.updateInfo?.hasUpdate"
            class="tag-badge font-semibold"
            style="background: var(--bg-active); color: var(--accent);"
          >
            {{ t('settings.updateNew', { version: store.updateInfo.latestVersion }) }}
          </span>
        </div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">
          {{ t('settings.updateDesc') }}
        </div>
      </div>
      <div class="flex items-center gap-2">
        <button
          @click="store.checkForUpdates(false)"
          :disabled="store.checkingUpdate"
          class="btn-secondary px-4 py-1.5 text-xs flex items-center gap-1.5"
        >
          <RefreshCw class="w-3.5 h-3.5" :class="store.checkingUpdate ? 'animate-spin' : ''" />
          <span>{{ store.checkingUpdate ? t('settings.updateChecking') : t('settings.updateCheck') }}</span>
        </button>
        <button
          v-if="store.updateInfo?.hasUpdate"
          @click="store.applyAvailableUpdate()"
          :disabled="store.applyingUpdate"
          class="btn-primary px-4 py-1.5 text-xs flex items-center gap-1.5"
        >
          <Download class="w-3.5 h-3.5" />
          <span>{{ store.applyingUpdate ? t('settings.updateApplying') : t('settings.updateApply', { version: store.updateInfo.latestVersion }) }}</span>
        </button>
      </div>
    </div>

    <div v-if="store.updateInfo?.releaseNotes" class="p-3.5 rounded-2xl border text-xs whitespace-pre-line leading-relaxed" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
      {{ store.updateInfo.releaseNotes }}
    </div>

    <div class="grid grid-cols-12 gap-3 items-center">
      <div class="col-span-7 space-y-1">
        <label class="text-[11px]" style="color: var(--text-muted);">{{ t('settings.updateRepo') }}</label>
        <input v-model="store.config.updateRepository" placeholder="ARE-AAC/EraLauncher" class="field-control w-full px-3.5 text-xs font-mono" />
      </div>
      <div class="col-span-5 pt-4">
        <label class="flex items-center justify-between px-3.5 h-[38px] rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
          <span class="text-xs font-medium">{{ t('settings.updateAutoCheck') }}</span>
          <input type="checkbox" v-model="store.config.autoCheckUpdates" class="w-4 h-4 accent-[var(--accent)]" />
        </label>
      </div>
    </div>
  </div>

  <div class="grid grid-cols-2 gap-4">
    <div class="surface-card p-5 space-y-3.5">
      <div class="font-bold text-sm">{{ t('settings.diagTitle') }}</div>

      <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">游戏异常崩溃后自动弹出诊断窗口</div>
          <div class="text-[11px]" style="color: var(--text-muted);">自动分析 crash-report 与 latest.log</div>
        </div>
        <input type="checkbox" v-model="store.config.autoOpenCrashAnalyzer" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">导出错误报告自动脱敏敏感信息</div>
          <div class="text-[11px]" style="color: var(--text-muted);">隐藏 Token、UUID 与邮箱便于发群求助</div>
        </div>
        <input type="checkbox" v-model="store.config.redactCrashReports" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">{{ t('settings.closeToTray') }}</div>
          <div class="text-[11px]" style="color: var(--text-muted);">{{ t('settings.closeToTrayHint') }}</div>
        </div>
        <input type="checkbox" v-model="store.config.closeToTray" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">关闭启动器时自动停止陶瓦联机后台</div>
          <div class="text-[11px]" style="color: var(--text-muted);">避免关闭窗口后残留后台 P2P 进程</div>
        </div>
        <input type="checkbox" v-model="store.config.shutdownTerracottaOnExit" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>

    <div class="surface-card p-5 space-y-3.5">
      <div class="flex items-center justify-between gap-2">
        <div class="font-bold text-sm flex items-center gap-1.5">
          <HardDrive class="w-4 h-4" style="color: var(--accent);" />
          <span>{{ t('settings.storageTitle') }}</span>
        </div>
        <button @click="refreshStorage" class="btn-ghost p-1.5" title="刷新空间统计">
          <RefreshCw class="w-3.5 h-3.5" />
        </button>
      </div>
      <div class="p-3 rounded-2xl border text-[11px] font-mono break-all" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
        {{ store.appInfo.dataRoot }}
      </div>
      <div v-if="storage" class="grid grid-cols-2 gap-2 text-[11px]">
        <div class="p-2.5 rounded-xl" style="background: var(--bg-subtle);">
          <span style="color: var(--text-muted);">下载缓存：</span><b>{{ bytes(storage.cacheBytes) }}</b>
        </div>
        <div class="p-2.5 rounded-xl" style="background: var(--bg-subtle);">
          <span style="color: var(--text-muted);">CAS 对象库：</span><b>{{ bytes(storage.storeBytes) }}</b>
        </div>
        <div class="p-2.5 rounded-xl" style="background: var(--bg-subtle);">
          <span style="color: var(--text-muted);">离线汉化模型：</span><b>{{ bytes(storage.modelBytes) }}</b>
        </div>
        <div class="p-2.5 rounded-xl" style="background: var(--bg-subtle);">
          <span style="color: var(--text-muted);">托管实例（{{ storage.managedInstanceCount }}）：</span><b>{{ bytes(storage.instancesBytes) }}</b>
        </div>
      </div>
      <div class="text-xs" style="color: var(--text-muted);">
        当前运行模式：<b>{{ store.appInfo.isPortable ? '绿色便携模式 (portable.flag)' : '标准 UAC 安全模式' }}</b> · 版本 {{ store.appInfo.version }}
      </div>
      <div class="grid grid-cols-2 gap-2 pt-1">
        <button @click="openDataDir" class="btn-secondary py-2 text-xs flex items-center justify-center gap-1.5">
          <FolderOpen class="w-3.5 h-3.5" /> {{ t('settings.openDataDir') }}
        </button>
        <button @click="runCleanup('cache', t('settings.clearCache'))" :disabled="!!busyTarget" class="btn-secondary py-2 text-xs flex items-center justify-center gap-1.5">
          <Trash2 class="w-3.5 h-3.5" /> {{ busyTarget === 'cache' ? '...' : t('settings.clearCache') }}
        </button>
        <button @click="runCleanup('packBackups', t('settings.clearBackups'))" :disabled="!!busyTarget" class="btn-secondary py-2 text-xs flex items-center justify-center gap-1.5">
          <Trash2 class="w-3.5 h-3.5" /> {{ busyTarget === 'packBackups' ? '...' : t('settings.clearBackups') }}
        </button>
        <button @click="runCleanup('cas', t('settings.clearCas'))" :disabled="!!busyTarget" class="btn-secondary py-2 text-xs flex items-center justify-center gap-1.5">
          <Trash2 class="w-3.5 h-3.5" /> {{ busyTarget === 'cas' ? '...' : t('settings.clearCas') }}
        </button>
      </div>
      <div v-if="storage?.hasTranslationModel" class="flex items-center justify-between gap-2 pt-2 border-t text-xs" style="border-color: var(--border-subtle);">
        <span style="color: var(--text-muted);">卸载本地 GGUF 与 llama.cpp（释放 {{ bytes(storage.modelBytes) }}）</span>
        <div class="flex items-center gap-1.5 shrink-0">
          <template v-if="confirmModel">
            <button @click="runCleanup('translationModel', '卸载离线汉化模型')" :disabled="!!busyTarget" class="px-3 py-1 rounded-full bg-rose-500 text-white text-[11px] font-semibold">
              确认卸载
            </button>
            <button @click="confirmModel = false" class="btn-ghost px-2 py-1 text-[11px]">取消</button>
          </template>
          <button v-else @click="confirmModel = true" class="btn-ghost px-2.5 py-1 text-rose-500 text-[11px]">卸载模型</button>
        </div>
      </div>
    </div>
  </div>

  <div class="surface-card p-5 space-y-3">
    <div class="font-bold text-sm">微软正版登录 Azure Client ID（可选）</div>
    <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
      微软正版登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID；审批前可随时使用 LittleSkin 等外置皮肤站或离线账号。
    </p>
    <input v-model="store.config.microsoftClientId" placeholder="填入已获批的 Azure Application (client) ID..." class="field-control w-full px-3.5 text-xs font-mono" />
  </div>

  <div v-if="store.config.customNewsRssUrls?.length" class="surface-card p-5 space-y-2.5">
    <div class="font-bold text-sm">已订阅的自定义新闻 RSS</div>
    <div v-for="u in store.config.customNewsRssUrls" :key="u" class="flex items-center justify-between px-3.5 py-2 rounded-xl border text-xs font-mono" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
      <span class="truncate">{{ u }}</span>
      <button @click="removeRss(u)" class="btn-ghost p-1 text-rose-500 shrink-0"><Trash2 class="w-3.5 h-3.5" /></button>
    </div>
  </div>

  <div class="grid grid-cols-2 gap-4">
    <div class="surface-card p-5 space-y-1.5">
      <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 3</span>
      <div class="font-bold text-xs pt-1">光影启动前中文调参台 &amp; 纯本地离线自动汉化</div>
      <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);"><button @click="emit('language')" class="btn-secondary px-3 py-1">管理离线模型与社区词库</button></p>
    </div>
    <div class="surface-card p-5 space-y-1.5">
      <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 4 · 实例库</span>
      <div class="font-bold text-xs pt-1">官方 DLC 分级中心（含存档保险库）与增量更新</div>
      <p class="text-[11px] leading-relaxed" style="color: var(--text-muted);">在「实例」中订阅整合包并管理 DLC；停用三级拓展时隔离已绑定的世界。</p>
    </div>
  </div>
</template>
