<script setup lang="ts">
import { useSettings } from './useSettings'
import { appApi } from '../../api/app'
import { ref } from 'vue'
import { RefreshCw, Download, FolderOpen, Trash2 } from 'lucide-vue-next'

const emit = defineEmits<{ language: [] }>()
const { store, save } = useSettings()
const busyCache = ref(false)

async function openDataDir() {
  await appApi.openDataDir().catch(() => {})
}

async function clearCache() {
  busyCache.value = true
  try {
    const res = await appApi.clearCache()
    store.showNotice(`缓存清理完成，释放 ${res.freedMb} MB 空间`, 'success')
  } finally {
    busyCache.value = false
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
          <span>启动器自动更新（GitHub Releases）</span>
          <span class="tag-badge font-mono">当前 v{{ store.appInfo.version }}</span>
          <span
            v-if="store.updateInfo?.hasUpdate"
            class="tag-badge font-semibold"
            style="background: var(--bg-active); color: var(--accent);"
          >
            有新版本 v{{ store.updateInfo.latestVersion }}
          </span>
        </div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">
          自动跟随主下载源策略（国内默认镜像加速），强制校验 SHA-256，热更新完整保留 data/ 账号与实例。
        </div>
      </div>
      <div class="flex items-center gap-2">
        <button
          @click="store.checkForUpdates(false)"
          :disabled="store.checkingUpdate"
          class="btn-secondary px-4 py-1.5 text-xs flex items-center gap-1.5"
        >
          <RefreshCw class="w-3.5 h-3.5" :class="store.checkingUpdate ? 'animate-spin' : ''" />
          <span>{{ store.checkingUpdate ? '正在检查...' : '检查更新' }}</span>
        </button>
        <button
          v-if="store.updateInfo?.hasUpdate"
          @click="store.applyAvailableUpdate()"
          :disabled="store.applyingUpdate"
          class="btn-primary px-4 py-1.5 text-xs flex items-center gap-1.5"
        >
          <Download class="w-3.5 h-3.5" />
          <span>{{ store.applyingUpdate ? '正在更新...' : `一键热更新 v${store.updateInfo.latestVersion}` }}</span>
        </button>
      </div>
    </div>

    <div v-if="store.updateInfo?.releaseNotes" class="p-3.5 rounded-2xl border text-xs whitespace-pre-line leading-relaxed" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
      {{ store.updateInfo.releaseNotes }}
    </div>

    <div class="grid grid-cols-12 gap-3 items-center">
      <div class="col-span-7 space-y-1">
        <label class="text-[11px]" style="color: var(--text-muted);">GitHub 更新仓库（owner/repo）</label>
        <input v-model="store.config.updateRepository" placeholder="ARE-AAC/EraLauncher" class="field-control w-full px-3.5 text-xs font-mono" />
      </div>
      <div class="col-span-5 pt-4">
        <label class="flex items-center justify-between px-3.5 h-[38px] rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
          <span class="text-xs font-medium">启动时自动静默检查更新</span>
          <input type="checkbox" v-model="store.config.autoCheckUpdates" class="w-4 h-4 accent-[var(--accent)]" />
        </label>
      </div>
    </div>
  </div>

  <div class="grid grid-cols-2 gap-4">
    <div class="surface-card p-5 space-y-3.5">
      <div class="font-bold text-sm">崩溃诊断与联机行为</div>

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
          <div class="text-xs font-semibold">关闭启动器时自动停止陶瓦联机后台</div>
          <div class="text-[11px]" style="color: var(--text-muted);">避免关闭窗口后残留后台 P2P 进程</div>
        </div>
        <input type="checkbox" v-model="store.config.shutdownTerracottaOnExit" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>

    <div class="surface-card p-5 space-y-3.5">
      <div class="font-bold text-sm">数据目录与缓存维护</div>
      <div class="p-3 rounded-2xl border text-[11px] font-mono break-all" style="background: var(--bg-subtle); border-color: var(--border-subtle); color: var(--text-secondary);">
        {{ store.appInfo.dataRoot }}
      </div>
      <div class="text-xs" style="color: var(--text-muted);">
        当前运行模式：<b>{{ store.appInfo.isPortable ? '绿色便携模式 (portable.flag)' : '标准 UAC 安全模式' }}</b> · 版本 {{ store.appInfo.version }}
      </div>
      <div class="flex gap-2 pt-1">
        <button @click="openDataDir" class="btn-secondary flex-1 py-2 text-xs flex items-center justify-center gap-1.5">
          <FolderOpen class="w-3.5 h-3.5" /> 打开数据目录
        </button>
        <button @click="clearCache" :disabled="busyCache" class="btn-secondary flex-1 py-2 text-xs flex items-center justify-center gap-1.5">
          <Trash2 class="w-3.5 h-3.5" /> {{ busyCache ? '清理中...' : '清理下载缓存' }}
        </button>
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
