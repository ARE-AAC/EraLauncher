<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { appApi } from '../api/app'
import { accountsApi } from '../api/accounts'
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { X, Trash2, Check, KeyRound, UserPlus, Shield, ExternalLink } from 'lucide-vue-next'
import { bridge } from '../api/bridge'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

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
    const acc = await accountsApi.addOffline({ username: offlineName.value.trim() })
    await store.reloadAccounts()
    await store.setActiveAccount(acc.id)
    offlineName.value = ''
    store.showNotice(`已添加离线账号「${acc.username}」`, 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '添加失败', 'error')
  } finally {
    busy.value = false
  }
}

async function loginAuthlib() {
  busy.value = true
  try {
    const res = await accountsApi.loginAuthlib({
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
  } catch (e) {
    store.showNotice(errorMessage(e) || '外置登录失败', 'error')
  } finally {
    busy.value = false
  }
}

async function loginMicrosoft() {
  busy.value = true
  msaHint.value = ''
  devicePrompt.value = null
  try {
    const res = await accountsApi.loginMicrosoft()
    if (!res.isSuccess) {
      msaHint.value = res.errorMessage || '需要配置微软 Client ID'
      store.showNotice(msaHint.value, 'error')
      return
    }
    devicePrompt.value = null
    await store.reloadAccounts()
    await store.setActiveAccount(res.data.id)
    store.showNotice(`微软正版登录成功：${res.data.username}`, 'success')
  } catch (e) {
    msaHint.value = errorMessage(e) || '微软登录失败'
    store.showNotice(msaHint.value, 'error')
  } finally {
    busy.value = false
  }
}

async function openVerifyUrl(url: string) {
  await appApi.openExternalUrl({ url }).catch(() => {})
}

async function removeAccount(id: string) {
  await accountsApi.remove({ id })
  await store.reloadAccounts()
}
</script>

<template>
  <div class="fixed inset-0 z-50 bg-black/45 backdrop-blur-[2px] flex items-center justify-center p-6" @click="emit('close')">
    <div class="popover-panel w-full max-w-lg overflow-hidden" @click.stop>
      <div class="px-5 py-3.5 border-b flex items-center justify-between" style="border-color: var(--border-subtle);">
        <span class="font-semibold text-xs flex items-center gap-2">
          <Shield class="w-4 h-4" style="color: var(--accent);" />
          {{ t('account.title') }}
        </span>
        <button @click="emit('close')" class="btn-ghost p-1.5">
          <X class="w-4 h-4" />
        </button>
      </div>

      <div class="p-5 space-y-4">
        <div class="space-y-1.5 max-h-40 overflow-y-auto">
          <div
            v-for="acc in store.accounts"
            :key="acc.id"
            @click="store.setActiveAccount(acc.id)"
            class="flex items-center justify-between px-3 py-2 rounded-lg border cursor-pointer transition"
            :style="store.activeAccount?.id === acc.id
              ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
              : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
          >
            <div>
              <div class="text-xs font-semibold">{{ acc.username }}</div>
              <div class="text-[11px]" style="color: var(--text-muted);">{{ acc.type }} · {{ acc.uuid.slice(0, 8) }}</div>
            </div>
            <div class="flex items-center gap-2">
              <Check v-if="store.activeAccount?.id === acc.id" class="w-4 h-4" style="color: var(--accent);" />
              <button @click.stop="removeAccount(acc.id)" class="btn-ghost p-1 text-rose-500">
                <Trash2 class="w-3.5 h-3.5" />
              </button>
            </div>
          </div>
        </div>

        <div class="flex gap-1.5 border-t pt-4" style="border-color: var(--border-subtle);">
          <button
            v-for="m in [
              { id: 'offline', label: t('account.offline') },
              { id: 'authlib', label: t('account.authlib') },
              { id: 'msa', label: t('account.msa') }
            ]"
            :key="m.id"
            @click="mode = m.id as typeof mode"
            class="flex-1 py-1.5 rounded-md text-xs font-medium border transition"
            :style="mode === m.id
              ? { background: 'var(--bg-active)', borderColor: 'var(--accent)', color: 'var(--accent)', fontWeight: 600 }
              : { background: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)', color: 'var(--text-secondary)' }"
          >{{ m.label }}</button>
        </div>

        <div v-if="mode === 'offline'" class="flex gap-2">
          <input v-model="offlineName" @keyup.enter="addOffline" :placeholder="t('account.offlinePlaceholder')" class="field-control flex-1 px-3 text-xs" />
          <button @click="addOffline" :disabled="busy" class="btn-primary px-4 text-xs flex items-center gap-1">
            <UserPlus class="w-3.5 h-3.5" /> {{ t('account.add') }}
          </button>
        </div>

        <div v-else-if="mode === 'authlib'" class="space-y-2">
          <input v-model="authServer" placeholder="Yggdrasil API URL" class="field-control w-full px-3 text-xs" />
          <input v-model="authEmail" placeholder="Email" class="field-control w-full px-3 text-xs" />
          <input v-model="authPass" type="password" placeholder="Password" class="field-control w-full px-3 text-xs" />
          <button @click="loginAuthlib" :disabled="busy" class="btn-primary w-full py-2 text-xs">{{ t('account.loginAuthlib') }}</button>
        </div>

        <div v-else class="space-y-3">
          <div class="text-xs leading-relaxed" style="color: var(--text-muted);">
            点击下方按钮将使用设备码（Device Code）方式唤起微软正版认证。若尚未配置 Mojang 审批通过的 Azure Client ID，请先前往「设置」填入或使用外置/离线登录。
          </div>
          <div v-if="devicePrompt" class="p-3.5 rounded-lg border space-y-2 text-xs" style="background: rgba(16,185,129,0.08); border-color: rgba(16,185,129,0.3);">
            <div class="font-semibold text-emerald-600">请在浏览器中输入下方设备验证码完成微软授权：</div>
            <div class="text-xl font-mono font-bold tracking-widest text-center py-1 select-text" style="color: var(--accent);">
              {{ devicePrompt.userCode }}
            </div>
            <button @click="openVerifyUrl(devicePrompt.verificationUrl)" class="btn-secondary w-full py-1.5 flex items-center justify-center gap-1.5">
              <ExternalLink class="w-3.5 h-3.5" /> 打开微软验证页面
            </button>
          </div>
          <div v-if="msaHint" class="p-3 rounded-lg border text-xs" style="background: rgba(245,158,11,0.08); border-color: rgba(245,158,11,0.3); color: #b45309;">{{ msaHint }}</div>
          <button @click="loginMicrosoft" :disabled="busy" class="btn-primary w-full py-2 text-xs flex items-center justify-center gap-1.5">
            <KeyRound class="w-3.5 h-3.5" /> {{ busy ? t('account.waitingMsa') : t('account.loginMsa') }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
