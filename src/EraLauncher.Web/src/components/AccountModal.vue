<script setup lang="ts">
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { X, Trash2, Check, KeyRound, UserPlus, Shield, ExternalLink } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'

const emit = defineEmits<{ (e: 'close'): void }>()
const store = useAppStore()

const mode = ref<'offline' | 'authlib' | 'msa'>('offline')
const offlineName = ref('')
const authServer = ref('https://littleskin.cn/api/yggdrasil')
const authEmail = ref('')
const authPass = ref('')
const busy = ref(false)
const msaHint = ref('')
const devicePrompt = ref<{ userCode: string; verificationUrl: string; message: string } | null>(null)
let offDeviceCode: (() => void) | null = null

onMounted(() => {
  offDeviceCode = bridge.on('auth.deviceCode', (data) => {
    devicePrompt.value = data
  })
})

onBeforeUnmount(() => {
  offDeviceCode?.()
})

async function addOffline() {
  if (!offlineName.value.trim()) return
  busy.value = true
  try {
    const acc = await bridge.call<any>('accounts.addOffline', { username: offlineName.value.trim() })
    await store.reloadAccounts()
    await store.setActiveAccount(acc.id)
    offlineName.value = ''
    store.showNotice(`已添加离线账号「${acc.username}」`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '添加失败', 'error')
  } finally {
    busy.value = false
  }
}

async function loginAuthlib() {
  busy.value = true
  try {
    const res = await bridge.call<any>('accounts.loginAuthlib', {
      serverUrl: authServer.value,
      email: authEmail.value,
      password: authPass.value
    })
    if (!res.isSuccess) {
      store.showNotice(res.errorMessage || '外置登录失败', 'error')
      return
    }
    await store.reloadAccounts()
    await store.setActiveAccount(res.data.id)
    authPass.value = ''
    store.showNotice(`外置登录成功：${res.data.username}`, 'success')
  } catch (e: any) {
    store.showNotice(e.message || '外置登录失败', 'error')
  } finally {
    busy.value = false
  }
}

async function loginMicrosoft() {
  busy.value = true
  msaHint.value = ''
  devicePrompt.value = null
  try {
    const res = await bridge.call<any>('accounts.loginMicrosoft')
    if (!res.isSuccess) {
      msaHint.value = res.errorMessage || '需要配置微软 Client ID'
      store.showNotice(msaHint.value, 'error')
      return
    }
    devicePrompt.value = null
    await store.reloadAccounts()
    await store.setActiveAccount(res.data.id)
    store.showNotice(`微软正版登录成功：${res.data.username}`, 'success')
  } catch (e: any) {
    msaHint.value = e.message || '微软登录失败'
    store.showNotice(msaHint.value, 'error')
  } finally {
    busy.value = false
  }
}

async function openVerifyUrl(url: string) {
  await bridge.call('app.openExternalUrl', { url }).catch(() => {})
}

async function removeAccount(id: string) {
  await bridge.call('accounts.remove', { id })
  await store.reloadAccounts()
}
</script>

<template>
  <div class="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-6">
    <div class="glass-panel rounded-2xl w-full max-w-lg overflow-hidden shadow-2xl">
      <div class="px-5 py-4 border-b border-white/10 flex items-center justify-between">
        <span class="font-semibold text-sm flex items-center gap-2">
          <Shield class="w-4 h-4" style="color: var(--era-accent);" />
          账号管理（Windows DPAPI 加密存储）
        </span>
        <button @click="emit('close')" class="w-7 h-7 rounded-lg hover:bg-white/10 flex items-center justify-center">
          <X class="w-4 h-4" />
        </button>
      </div>

      <div class="p-5 space-y-4">
        <div class="space-y-1.5 max-h-40 overflow-y-auto">
          <div
            v-for="acc in store.accounts"
            :key="acc.id"
            @click="store.setActiveAccount(acc.id)"
            class="flex items-center justify-between px-3 py-2 rounded-xl border cursor-pointer transition"
            :class="store.activeAccount?.id === acc.id ? 'border-[var(--era-accent)] bg-white/10' : 'border-white/10 bg-white/5 hover:bg-white/8'"
          >
            <div>
              <div class="text-sm font-medium">{{ acc.username }}</div>
              <div class="text-[11px] text-[var(--era-muted)]">{{ acc.type }} · {{ acc.uuid.slice(0, 8) }}</div>
            </div>
            <div class="flex items-center gap-2">
              <Check v-if="store.activeAccount?.id === acc.id" class="w-4 h-4" style="color: var(--era-accent);" />
              <button @click.stop="removeAccount(acc.id)" class="p-1.5 rounded-lg hover:bg-red-500/20 text-red-400">
                <Trash2 class="w-3.5 h-3.5" />
              </button>
            </div>
          </div>
        </div>

        <div class="flex gap-1.5 border-t border-white/10 pt-4">
          <button @click="mode = 'offline'" class="flex-1 py-1.5 rounded-lg text-xs font-medium" :class="mode === 'offline' ? 'bg-white/15' : 'bg-white/5'">离线账号</button>
          <button @click="mode = 'authlib'" class="flex-1 py-1.5 rounded-lg text-xs font-medium" :class="mode === 'authlib' ? 'bg-white/15' : 'bg-white/5'">外置登录 (LittleSkin)</button>
          <button @click="mode = 'msa'" class="flex-1 py-1.5 rounded-lg text-xs font-medium" :class="mode === 'msa' ? 'bg-white/15' : 'bg-white/5'">微软正版</button>
        </div>

        <div v-if="mode === 'offline'" class="flex gap-2">
          <input v-model="offlineName" @keyup.enter="addOffline" placeholder="输入离线角色名..." class="flex-1 bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-sm outline-none" />
          <button @click="addOffline" :disabled="busy" class="px-4 rounded-lg accent-btn text-xs flex items-center gap-1">
            <UserPlus class="w-3.5 h-3.5" /> 添加
          </button>
        </div>

        <div v-else-if="mode === 'authlib'" class="space-y-2">
          <input v-model="authServer" placeholder="Yggdrasil API 地址" class="w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-xs outline-none" />
          <input v-model="authEmail" placeholder="账号邮箱" class="w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-xs outline-none" />
          <input v-model="authPass" type="password" placeholder="密码" class="w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-xs outline-none" />
          <button @click="loginAuthlib" :disabled="busy" class="w-full py-2 rounded-lg accent-btn text-xs">登录外置皮肤站</button>
        </div>

        <div v-else class="space-y-3">
          <div class="text-xs text-[var(--era-muted)] leading-relaxed">
            点击下方按钮将使用设备码（Device Code）方式唤起微软正版认证。若你尚未申请 Mojang 审批通过的 Azure Client ID，请先前往「设置」填入 Client ID 或使用外置/离线登录。
          </div>
          <div v-if="devicePrompt" class="p-3.5 rounded-xl bg-emerald-500/15 border border-emerald-500/35 space-y-2 text-xs">
            <div class="text-emerald-200 font-semibold">请在浏览器中输入下方设备验证码完成微软授权：</div>
            <div class="text-2xl font-mono font-extrabold tracking-widest text-center py-1 select-text" style="color: var(--era-accent);">
              {{ devicePrompt.userCode }}
            </div>
            <button @click="openVerifyUrl(devicePrompt.verificationUrl)" class="w-full py-1.5 rounded-lg bg-white/12 hover:bg-white/20 flex items-center justify-center gap-1.5">
              <ExternalLink class="w-3.5 h-3.5" /> 打开微软验证页面
            </button>
          </div>
          <div v-if="msaHint" class="p-3 rounded-lg bg-amber-500/15 border border-amber-500/30 text-amber-200 text-xs">{{ msaHint }}</div>
          <button @click="loginMicrosoft" :disabled="busy" class="w-full py-2.5 rounded-lg accent-btn text-xs flex items-center justify-center gap-1.5">
            <KeyRound class="w-3.5 h-3.5" /> {{ busy ? '等待微软授权中...' : '开始微软正版设备码登录' }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
