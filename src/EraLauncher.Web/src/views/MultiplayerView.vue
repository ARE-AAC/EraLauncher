<script lang="ts">
import type { ServerStatus } from '../api/contracts'
let lastKnownStatus: ServerStatus | null = null
</script>

<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { appApi } from '../api/app'
import { launchApi } from '../api/instances'
import { terracottaApi } from '../api/multiplayer'
import { ref, onMounted, onBeforeUnmount, computed } from 'vue'
import { Download, Radio, LogIn, Copy, Check, RefreshCw, Play, Users, RotateCcw, AlertCircle, ExternalLink, Power } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

const store = useAppStore()
const status = ref<ServerStatus>(lastKnownStatus ?? {
  binaryInstalled: false,
  daemonRunning: false,
  state: 'stopped',
  profiles: []
})
const statusChecked = ref(lastKnownStatus !== null)
const roomInput = ref('')
const busy = ref(false)
const copied = ref(false)
let pollTimer: number | null = null

const isInRoom = computed(() =>
  ['host-scanning', 'host-starting', 'host-ok', 'guest-connecting', 'guest-starting', 'guest-ok', 'exception'].includes(status.value.state)
)

const stateLabel = computed(() => {
  if (!statusChecked.value) return t('multiplayer.stateChecking')
  switch (status.value.state) {
    case 'stopped': return status.value.binaryInstalled ? t('multiplayer.stateReady') : t('multiplayer.stateNeedCore')
    case 'waiting': return t('multiplayer.stateWaiting')
    case 'host-scanning': return t('multiplayer.stateScanning')
    case 'host-starting': return t('multiplayer.stateHostStarting')
    case 'host-ok': return t('multiplayer.stateHostOk')
    case 'guest-connecting': return t('multiplayer.stateGuestConnecting')
    case 'guest-starting': return t('multiplayer.stateGuestStarting', { difficulty: status.value.difficulty || '...' })
    case 'guest-ok': return t('multiplayer.stateGuestOk')
    case 'exception': return t('multiplayer.stateException')
    default: return status.value.state
  }
})

async function refreshStatus() {
  if (!bridge.isHostAvailable) {
    statusChecked.value = true
    return
  }
  try {
    const next = await terracottaApi.status()
    status.value = next
    lastKnownStatus = next
  } catch {
  } finally {
    statusChecked.value = true
  }
}

async function installCore() {
  busy.value = true
  try {
    const next = await terracottaApi.install()
    status.value = next
    lastKnownStatus = next
    statusChecked.value = true
    store.showNotice('陶瓦联机核心 v0.4.2 下载安装完成（已持久化保存，后续更新无需重复下载）', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '下载陶瓦核心失败', 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}

async function createHostRoom() {
  busy.value = true
  try {
    status.value = await terracottaApi.host({
      playerName: store.activeAccount?.username || 'EraPlayer'
    })
    store.showNotice('已进入开房扫描模式，请在游戏存档内点击「对局域网开放」', 'info')
  } catch (e) {
    store.showNotice(errorMessage(e) || '创建房间失败', 'error')
  } finally {
    busy.value = false
  }
}

async function joinFriendRoom() {
  const code = roomInput.value.trim()
  if (!code) {
    store.showNotice('请先粘贴好友的房间邀请码', 'error')
    return
  }
  busy.value = true
  try {
    status.value = await terracottaApi.join({
      roomCode: code,
      playerName: store.activeAccount?.username || 'EraPlayer'
    })
  } catch (e) {
    store.showNotice(errorMessage(e) || '加入房间失败', 'error')
  } finally {
    busy.value = false
  }
}

async function leaveRoom() {
  busy.value = true
  try { status.value = await terracottaApi.idle() } finally { busy.value = false }
}

async function shutdownCore() {
  await terracottaApi.shutdown().catch(() => {})
  await refreshStatus()
}

async function copyText(txt?: string) {
  if (!txt) return
  try {
    await navigator.clipboard.writeText(txt)
    copied.value = true
    window.setTimeout(() => { copied.value = false }, 1800)
  } catch {}
}

async function launchDirectToRoom() {
  if (!store.activeInstance || !store.activeAccount || !status.value.guestJoinUrl) {
    store.showNotice('请先在「启动」页选择好游戏实例和账号', 'error')
    return
  }
  try {
    await launchApi.start({
      instanceId: store.activeInstance.id,
      accountId: store.activeAccount.id,
      server: status.value.guestJoinUrl
    })
    store.showNotice(`正在启动游戏并直连房间 ${status.value.guestJoinUrl}`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '启动直连失败', 'error')
  }
}

async function openRepo() {
  await appApi.openExternalUrl({ url: 'https://github.com/burningtnt/Terracotta' }).catch(() => {})
}

onMounted(async () => {
  await refreshStatus()
  pollTimer = window.setInterval(() => {
    if (status.value.daemonRunning) refreshStatus()
  }, 800)
})

onBeforeUnmount(() => {
  if (pollTimer !== null) window.clearInterval(pollTimer)
})
</script>

<template>
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-4xl mx-auto space-y-5">
      <!-- Top Mascot + Status Hero Capsule -->
      <div class="surface-card p-5 flex items-center justify-between gap-4">
        <div class="flex items-center gap-4">
          <img
            src="/brand/era-mascot.png"
            alt="联机向导"
            class="w-14 h-14 object-contain animate-mascot-float drop-shadow-md shrink-0"
          />
          <div>
            <div class="flex items-center gap-2">
              <h2 class="font-bold text-base">{{ t('multiplayer.title') }}</h2>
              <span class="tag-badge font-semibold" style="background: var(--bg-active); color: var(--accent);">{{ stateLabel }}</span>
            </div>
            <p class="text-xs mt-1" style="color: var(--text-muted);">
              {{ t('multiplayer.subtitle') }}
            </p>
          </div>
        </div>

        <div class="flex items-center gap-2 shrink-0">
          <button v-if="status.daemonRunning" @click="shutdownCore" class="btn-secondary px-3.5 py-2 text-xs flex items-center gap-1.5">
            <Power class="w-3.5 h-3.5" /> {{ t('multiplayer.stopService') }}
          </button>
          <button @click="refreshStatus" class="btn-secondary px-3.5 py-2 text-xs flex items-center gap-1.5">
            <RefreshCw class="w-3.5 h-3.5" /> {{ t('common.refresh') }}
          </button>
        </div>
      </div>

      <!-- Checking State (prevents flash of "need download" on launch) -->
      <div v-if="!statusChecked" class="surface-card p-10 text-center space-y-3">
        <RefreshCw class="w-6 h-6 mx-auto animate-spin" style="color: var(--accent);" />
        <div class="text-sm font-semibold">{{ t('multiplayer.checking') }}</div>
      </div>

      <!-- Not Installed State -->
      <div v-else-if="!status.binaryInstalled" class="surface-card p-10 text-center space-y-5">
        <div class="w-14 h-14 rounded-full mx-auto flex items-center justify-center" style="background: var(--accent-soft); color: var(--accent);">
          <Download class="w-6 h-6" />
        </div>
        <div class="space-y-1.5 max-w-md mx-auto">
          <div class="font-bold text-base">{{ t('multiplayer.needInstallTitle') }}</div>
          <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
            {{ t('multiplayer.needInstallDesc') }}
          </p>
        </div>
        <button @click="installCore" :disabled="busy" class="btn-primary px-7 py-2.5 text-xs inline-flex items-center gap-2">
          <Download class="w-4 h-4" />
          <span>{{ busy ? t('multiplayer.downloading') : t('multiplayer.installBtn') }}</span>
        </button>
      </div>

      <!-- Active Room Panel -->
      <div v-else-if="isInRoom" class="surface-card p-6 space-y-5">
        <div class="flex items-center justify-between border-b pb-4" style="border-color: var(--border-subtle);">
          <div>
            <div class="text-xs font-medium" style="color: var(--text-muted);">{{ t('multiplayer.currentStatus') }}</div>
            <div class="text-lg font-bold mt-0.5">{{ stateLabel }}</div>
          </div>
          <button @click="leaveRoom" :disabled="busy" class="btn-secondary px-4 py-2 text-xs flex items-center gap-1.5">
            <RotateCcw class="w-3.5 h-3.5" /> {{ t('multiplayer.leaveRoom') }}
          </button>
        </div>

        <div v-if="status.state === 'exception'" class="p-4 rounded-2xl border flex items-start gap-3" style="background: rgba(239,68,68,0.08); border-color: rgba(239,68,68,0.3);">
          <AlertCircle class="w-5 h-5 text-rose-500 shrink-0 mt-0.5" />
          <div class="text-xs space-y-1">
            <div class="font-semibold text-rose-600">{{ t('multiplayer.errorTitle') }}</div>
            <div style="color: var(--text-secondary);">{{ status.exceptionMessage }}</div>
          </div>
        </div>

        <div v-if="status.state === 'host-scanning'" class="p-4 rounded-2xl border text-xs space-y-1.5" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
          <div class="font-semibold">{{ t('multiplayer.hostStepsTitle') }}</div>
          <div style="color: var(--text-secondary);">{{ t('multiplayer.hostStep1') }}</div>
          <div style="color: var(--text-secondary);">{{ t('multiplayer.hostStep2') }}</div>
          <div style="color: var(--text-secondary);">{{ t('multiplayer.hostStep3') }}</div>
        </div>

        <div v-if="status.roomCode" class="p-5 rounded-2xl border flex items-center justify-between gap-4" style="background: var(--bg-subtle); border-color: var(--border-strong);">
          <div>
            <div class="text-[11px]" style="color: var(--text-muted);">{{ t('multiplayer.roomCodeLabel') }}</div>
            <div class="text-2xl font-mono font-bold tracking-wider mt-1 select-text" style="color: var(--accent);">{{ status.roomCode }}</div>
          </div>
          <button @click="copyText(status.roomCode)" class="btn-primary px-5 py-2.5 text-xs flex items-center gap-1.5">
            <Check v-if="copied" class="w-4 h-4" />
            <Copy v-else class="w-4 h-4" />
            <span>{{ copied ? t('common.copied') : t('multiplayer.copyCode') }}</span>
          </button>
        </div>

        <div v-if="status.state === 'guest-ok' && status.guestJoinUrl" class="p-5 rounded-2xl border flex items-center justify-between gap-4" style="background: rgba(16,185,129,0.09); border-color: rgba(16,185,129,0.32);">
          <div>
            <div class="text-[11px] font-semibold text-emerald-600">{{ t('multiplayer.tunnelReady') }}</div>
            <div class="text-lg font-mono font-bold mt-0.5 select-text">{{ status.guestJoinUrl }}</div>
          </div>
          <div class="flex items-center gap-2">
            <button @click="copyText(status.guestJoinUrl)" class="btn-secondary px-4 py-2 text-xs">{{ t('multiplayer.copyAddress') }}</button>
            <button @click="launchDirectToRoom" class="btn-primary px-5 py-2 text-xs flex items-center gap-1.5">
              <Play class="w-3.5 h-3.5 fill-current" /> {{ t('multiplayer.launchDirect') }}
            </button>
          </div>
        </div>

        <div v-if="status.profiles?.length" class="space-y-2.5">
          <div class="text-xs font-semibold flex items-center gap-1.5" style="color: var(--text-muted);">
            <Users class="w-3.5 h-3.5" /> {{ t('multiplayer.members', { count: status.profiles.length }) }}
          </div>
          <div class="grid grid-cols-3 gap-2.5">
            <div v-for="p in status.profiles" :key="p.machineId" class="px-3.5 py-2.5 rounded-2xl border flex items-center justify-between" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <span class="text-xs font-semibold truncate">{{ p.name }}</span>
              <span class="tag-badge">{{ p.kind === 'HOST' ? t('multiplayer.roleHost') : p.kind === 'LOCAL' ? t('multiplayer.roleLocal') : t('multiplayer.roleGuest') }}</span>
            </div>
          </div>
        </div>
      </div>

      <!-- Idle Dual Cards -->
      <div v-else class="grid grid-cols-2 gap-5">
        <div class="surface-card surface-card-lift p-6 flex flex-col justify-between gap-6">
          <div class="space-y-3">
            <div class="w-11 h-11 rounded-2xl flex items-center justify-center" style="background: var(--accent-soft); color: var(--accent);">
              <Radio class="w-5 h-5" />
            </div>
            <h3 class="font-bold text-base">{{ t('multiplayer.hostCardTitle') }}</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
              {{ t('multiplayer.hostCardDesc') }}
            </p>
          </div>
          <button @click="createHostRoom" :disabled="busy" class="btn-primary w-full py-2.5 text-xs">
            {{ busy ? t('multiplayer.startingService') : t('multiplayer.createRoom') }}
          </button>
        </div>

        <div class="surface-card surface-card-lift p-6 flex flex-col justify-between gap-4">
          <div class="space-y-3">
            <div class="w-11 h-11 rounded-2xl flex items-center justify-center bg-emerald-500/14 text-emerald-500">
              <LogIn class="w-5 h-5" />
            </div>
            <h3 class="font-bold text-base">{{ t('multiplayer.guestCardTitle') }}</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
              {{ t('multiplayer.guestCardDesc') }}
            </p>
            <input
              v-model="roomInput"
              @keyup.enter="joinFriendRoom"
              :placeholder="t('multiplayer.roomCodePlaceholder')"
              class="field-control w-full px-3.5 font-mono text-xs mt-1"
            />
          </div>
          <button @click="joinFriendRoom" :disabled="busy || !roomInput.trim()" class="btn-primary w-full py-2.5 text-xs">
            {{ busy ? t('multiplayer.connecting') : t('multiplayer.joinRoom') }}
          </button>
        </div>
      </div>

      <!-- AGPL-3.0 Attribution -->
      <div class="flex items-center justify-between text-[11px] px-2" style="color: var(--text-muted);">
        <span>
          Powered by <b>Terracotta</b> ({{ status.version || 'v0.4.2' }}) &amp; <b>EasyTier</b> · AGPL-3.0 IPC
        </span>
        <button @click="openRepo" class="hover:underline inline-flex items-center gap-1" style="color: var(--accent);">
          {{ t('multiplayer.repoLink') }} <ExternalLink class="w-3 h-3" />
        </button>
      </div>
    </div>
  </div>
</template>
