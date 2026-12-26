<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount, computed } from 'vue'
import {
  Globe, Download, Radio, LogIn, Copy, Check, RefreshCw, Play,
  Users, RotateCcw, AlertCircle, ExternalLink, Power
} from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'

const store = useAppStore()
const status = ref<any>({
  binaryInstalled: false,
  daemonRunning: false,
  state: 'stopped',
  profiles: []
})
const roomInput = ref('')
const busy = ref(false)
const copied = ref(false)
let pollTimer: number | null = null

const isInRoom = computed(() =>
  ['host-scanning', 'host-starting', 'host-ok', 'guest-connecting', 'guest-starting', 'guest-ok', 'exception'].includes(status.value.state)
)

const stateLabel = computed(() => {
  switch (status.value.state) {
    case 'stopped': return status.value.binaryInstalled ? '核心就绪（未启动）' : '未安装陶瓦核心'
    case 'waiting': return '待机就绪'
    case 'host-scanning': return '正在扫描本机局域网世界...'
    case 'host-starting': return '正在创建 P2P 房间...'
    case 'host-ok': return '房间已开放 · 等待好友加入'
    case 'guest-connecting': return '正在连接房主节点...'
    case 'guest-starting': return `正在建立 P2P 通道 (${status.value.difficulty || '评估中'})`
    case 'guest-ok': return '已加入房间 · 可直接进入游戏'
    case 'exception': return '联机中断或异常'
    default: return status.value.state
  }
})

async function refreshStatus() {
  if (!bridge.isHostAvailable) return
  try {
    status.value = await bridge.call('terracotta.status')
  } catch {}
}

async function installCore() {
  busy.value = true
  try {
    status.value = await bridge.call('terracotta.install')
    store.showNotice('陶瓦联机核心 v0.4.2 下载安装完成！', 'success')
  } catch (e: any) {
    store.showNotice(e.message || '下载陶瓦核心失败', 'error')
  } finally {
    busy.value = false
    store.taskProgress = null
  }
}

async function createHostRoom() {
  busy.value = true
  try {
    status.value = await bridge.call('terracotta.host', {
      playerName: store.activeAccount?.username || 'EraPlayer'
    })
    store.showNotice('已进入开房扫描模式，请在 Minecraft 存档内点击「对局域网开放」', 'info')
  } catch (e: any) {
    store.showNotice(e.message || '创建房间失败', 'error')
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
    status.value = await bridge.call('terracotta.join', {
      roomCode: code,
      playerName: store.activeAccount?.username || 'EraPlayer'
    })
  } catch (e: any) {
    store.showNotice(e.message || '加入房间失败', 'error')
  } finally {
    busy.value = false
  }
}

async function leaveRoom() {
  busy.value = true
  try {
    status.value = await bridge.call('terracotta.idle')
  } finally {
    busy.value = false
  }
}

async function shutdownCore() {
  await bridge.call('terracotta.shutdown').catch(() => {})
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
    await bridge.call('launch.start', {
      instanceId: store.activeInstance.id,
      accountId: store.activeAccount.id,
      server: status.value.guestJoinUrl
    })
    store.showNotice(`正在启动游戏并直连房间 ${status.value.guestJoinUrl}`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '启动直连失败', 'error')
  }
}

async function openRepo() {
  await bridge.call('app.openExternalUrl', { url: 'https://github.com/burningtnt/Terracotta' }).catch(() => {})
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
  <div class="h-full overflow-y-auto p-6">
    <div class="max-w-4xl mx-auto space-y-5">
      <!-- Top Status Header -->
      <div class="surface-card p-5 flex items-center justify-between gap-4">
        <div class="flex items-center gap-3.5">
          <div class="w-10 h-10 rounded-lg flex items-center justify-center" style="background: var(--accent-soft); color: var(--accent);">
            <Globe class="w-5 h-5" />
          </div>
          <div>
            <div class="flex items-center gap-2">
              <h2 class="font-semibold text-base">陶瓦 P2P 联机（Terracotta）</h2>
              <span class="tag-badge">{{ stateLabel }}</span>
            </div>
            <p class="text-xs mt-0.5" style="color: var(--text-muted);">
              基于 EasyTier 开源点对点组网，免内网穿透、零费用、与最新版 HMCL / PCL-CE 跨启动器互通。
            </p>
          </div>
        </div>

        <div class="flex items-center gap-2">
          <button v-if="status.daemonRunning" @click="shutdownCore" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1.5">
            <Power class="w-3.5 h-3.5" /> 停止后台服务
          </button>
          <button @click="refreshStatus" class="btn-secondary px-2.5 py-1.5 text-xs flex items-center gap-1">
            <RefreshCw class="w-3.5 h-3.5" /> 刷新
          </button>
        </div>
      </div>

      <!-- Not Installed State -->
      <div v-if="!status.binaryInstalled" class="surface-card p-8 text-center space-y-4">
        <div class="w-12 h-12 rounded-xl mx-auto flex items-center justify-center" style="background: var(--bg-subtle); color: var(--accent);">
          <Download class="w-6 h-6" />
        </div>
        <div class="space-y-1 max-w-md mx-auto">
          <div class="font-semibold text-sm">首次使用需下载官方陶瓦联机核心（约 7.8 MB）</div>
          <p class="text-xs" style="color: var(--text-muted);">
            将自动从 GitHub Releases（含国内高速镜像回退）下载未经修改的官方 <code>terracotta-0.4.2-windows-x86_64</code> 独立二进制，下载一次永久离线复用。
          </p>
        </div>
        <button @click="installCore" :disabled="busy" class="btn-primary px-6 py-2.5 text-xs inline-flex items-center gap-2">
          <Download class="w-4 h-4" />
          <span>{{ busy ? '正在下载并解压...' : '一键下载并启用陶瓦联机' }}</span>
        </button>
      </div>

      <!-- Installed: Active Room View -->
      <div v-else-if="isInRoom" class="surface-card p-6 space-y-5">
        <div class="flex items-center justify-between border-b pb-4" style="border-color: var(--border-subtle);">
          <div>
            <div class="text-xs font-medium" style="color: var(--text-muted);">当前会话状态</div>
            <div class="text-lg font-bold mt-0.5">{{ stateLabel }}</div>
          </div>
          <button @click="leaveRoom" :disabled="busy" class="btn-secondary px-3.5 py-1.5 text-xs flex items-center gap-1.5">
            <RotateCcw class="w-3.5 h-3.5" /> 退出并返回
          </button>
        </div>

        <!-- Exception Box -->
        <div v-if="status.state === 'exception'" class="p-4 rounded-lg border flex items-start gap-3" style="background: rgba(239,68,68,0.06); border-color: rgba(239,68,68,0.28);">
          <AlertCircle class="w-5 h-5 text-rose-500 shrink-0 mt-0.5" />
          <div class="text-xs space-y-1">
            <div class="font-semibold text-rose-600">联机连接遇到问题</div>
            <div style="color: var(--text-secondary);">{{ status.exceptionMessage }}</div>
          </div>
        </div>

        <!-- Host Scanning Tip -->
        <div v-if="status.state === 'host-scanning'" class="p-4 rounded-lg border text-xs space-y-1.5" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
          <div class="font-semibold">下一步操作：</div>
          <div style="color: var(--text-secondary);">1. 启动你的 Minecraft 游戏并进入想联机的单人存档；</div>
          <div style="color: var(--text-secondary);">2. 按 ESC → 点击「对局域网开放 (Open to LAN)」→ 确认开放；</div>
          <div style="color: var(--text-secondary);">3. 陶瓦会自动扫描到你开放的端口，并在几秒内自动生成邀请码！</div>
        </div>

        <!-- Host Room Code Display -->
        <div v-if="status.roomCode" class="p-4 rounded-lg border flex items-center justify-between gap-4" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
          <div>
            <div class="text-[11px]" style="color: var(--text-muted);">房间邀请码（发给好友粘贴即可加入）</div>
            <div class="text-xl font-mono font-bold tracking-wider mt-0.5 select-text" style="color: var(--accent);">{{ status.roomCode }}</div>
          </div>
          <button @click="copyText(status.roomCode)" class="btn-primary px-4 py-2 text-xs flex items-center gap-1.5">
            <Check v-if="copied" class="w-3.5 h-3.5" />
            <Copy v-else class="w-3.5 h-3.5" />
            <span>{{ copied ? '已复制' : '复制邀请码' }}</span>
          </button>
        </div>

        <!-- Guest Connected Direct Join -->
        <div v-if="status.state === 'guest-ok' && status.guestJoinUrl" class="p-4 rounded-lg border flex items-center justify-between gap-4" style="background: rgba(16,185,129,0.07); border-color: rgba(16,185,129,0.3);">
          <div>
            <div class="text-[11px] font-semibold text-emerald-600">通道已打通！游戏内多人列表已自动广播，也可直连地址：</div>
            <div class="text-base font-mono font-bold mt-0.5 select-text">{{ status.guestJoinUrl }}</div>
          </div>
          <div class="flex items-center gap-2">
            <button @click="copyText(status.guestJoinUrl)" class="btn-secondary px-3 py-2 text-xs">复制地址</button>
            <button @click="launchDirectToRoom" class="btn-primary px-4 py-2 text-xs flex items-center gap-1.5">
              <Play class="w-3.5 h-3.5 fill-current" /> 一键启动并直连
            </button>
          </div>
        </div>

        <!-- Connected Room Members -->
        <div v-if="status.profiles?.length" class="space-y-2">
          <div class="text-xs font-semibold flex items-center gap-1.5" style="color: var(--text-muted);">
            <Users class="w-3.5 h-3.5" /> 房间在线成员（{{ status.profiles.length }}）
          </div>
          <div class="grid grid-cols-3 gap-2.5">
            <div v-for="p in status.profiles" :key="p.machineId" class="px-3 py-2 rounded-lg border flex items-center justify-between" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
              <span class="text-xs font-semibold truncate">{{ p.name }}</span>
              <span class="tag-badge">{{ p.kind === 'HOST' ? '房主' : p.kind === 'LOCAL' ? '本机' : '好友' }}</span>
            </div>
          </div>
        </div>
      </div>

      <!-- Installed: Idle Dual Action Cards -->
      <div v-else class="grid grid-cols-2 gap-4">
        <div class="surface-card p-5 flex flex-col justify-between gap-5">
          <div class="space-y-2">
            <div class="w-9 h-9 rounded-lg flex items-center justify-center" style="background: var(--accent-soft); color: var(--accent);">
              <Radio class="w-4 h-4" />
            </div>
            <h3 class="font-semibold text-base">我要开房（作为房主）</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
              开启后在游戏存档内点击「对局域网开放」，陶瓦将自动探测端口并生成 P2P 邀请码，好友无需装任何虚拟网卡软件即可加入。
            </p>
          </div>
          <button @click="createHostRoom" :disabled="busy" class="btn-primary w-full py-2.5 text-xs">
            {{ busy ? '正在启动陶瓦服务...' : '创建联机房间' }}
          </button>
        </div>

        <div class="surface-card p-5 flex flex-col justify-between gap-4">
          <div class="space-y-2">
            <div class="w-9 h-9 rounded-lg flex items-center justify-center" style="background: var(--bg-subtle); color: var(--text-primary);">
              <LogIn class="w-4 h-4" />
            </div>
            <h3 class="font-semibold text-base">加入好友房间（作为访客）</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
              粘贴好友发来的陶瓦邀请码（如 <code>U/XXXX-XXXX-XXXX-XXXX</code>），自动打通联机通道并支持一键直连进服。
            </p>
            <input
              v-model="roomInput"
              @keyup.enter="joinFriendRoom"
              placeholder="在此粘贴房间邀请码..."
              class="field-control w-full px-3 font-mono text-xs mt-1"
            />
          </div>
          <button @click="joinFriendRoom" :disabled="busy || !roomInput.trim()" class="btn-primary w-full py-2.5 text-xs">
            {{ busy ? '正在连接房间...' : '加入房间' }}
          </button>
        </div>
      </div>

      <!-- AGPL-3.0 Compliance Attribution Footer -->
      <div class="flex items-center justify-between text-[11px] px-1" style="color: var(--text-muted);">
        <span>
          Powered by <b>Terracotta</b> ({{ status.version || 'v0.4.2' }}) &amp; <b>EasyTier</b> · 遵循 AGPL-3.0 开源集成豁免条款（独立未修改二进制 + 本地 HTTP IPC）
        </span>
        <button @click="openRepo" class="hover:underline inline-flex items-center gap-1" style="color: var(--accent);">
          开源仓库 <ExternalLink class="w-3 h-3" />
        </button>
      </div>
    </div>
  </div>
</template>
