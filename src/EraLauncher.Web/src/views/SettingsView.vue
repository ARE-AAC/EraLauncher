<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Cpu, KeyRound, Save, RefreshCw, Download } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const javas = ref<any[]>([])
const scanning = ref(false)

async function scanJava() {
  scanning.value = true
  try {
    javas.value = await bridge.call<any[]>('java.scan')
  } finally {
    scanning.value = false
  }
}

async function downloadJava(major: number) {
  try {
    const info = await bridge.call<any>('java.download', { majorVersion: major })
    store.showNotice(`Temurin JRE ${info.majorVersion} 下载完成`, 'success')
    await scanJava()
  } catch (e: any) {
    store.showNotice(e.message || '下载 Java 失败', 'error')
  }
}

async function save() {
  await store.saveConfig()
  store.showNotice('全局设置已保存', 'success')
}

onMounted(() => scanJava())
</script>

<template>
  <div class="h-full overflow-y-auto p-7 max-w-3xl space-y-6">
    <div>
      <h2 class="text-2xl font-bold">全局设置</h2>
      <p class="text-xs text-[var(--era-muted)] mt-1">
        数据根目录：{{ store.appInfo.dataRoot }}（{{ store.appInfo.isPortable ? '绿色便携模式' : '标准 UAC 安全模式' }}）
      </p>
    </div>

    <div class="glass-panel rounded-2xl p-5 space-y-4">
      <div class="text-sm font-semibold flex items-center gap-2">
        <Cpu class="w-4 h-4" style="color: var(--era-accent);" />
        Java 运行时与默认内存
      </div>

      <div class="flex items-center gap-3">
        <label class="text-xs text-[var(--era-muted)] w-28">默认最大内存</label>
        <input type="number" step="512" v-model.number="store.config.defaultMemoryMb" class="w-32 bg-black/30 border border-white/10 rounded-lg px-3 py-1.5 text-sm outline-none" />
        <span class="text-xs text-[var(--era-muted)]">MB（16GB 电脑推荐 5120 MB）</span>
      </div>

      <div class="space-y-2">
        <div class="flex items-center justify-between">
          <span class="text-xs text-[var(--era-muted)]">已扫描到的本机 Java（{{ javas.length }} 个）</span>
          <div class="flex gap-2">
            <button @click="downloadJava(21)" class="px-2.5 py-1 rounded-lg bg-white/8 hover:bg-white/15 text-[11px] flex items-center gap-1">
              <Download class="w-3 h-3" /> 自动下载 JRE 21
            </button>
            <button @click="scanJava" :disabled="scanning" class="px-2.5 py-1 rounded-lg bg-white/8 hover:bg-white/15 text-[11px] flex items-center gap-1">
              <RefreshCw class="w-3 h-3" :class="scanning ? 'animate-spin' : ''" /> 重新扫描
            </button>
          </div>
        </div>
        <div class="space-y-1 max-h-32 overflow-y-auto">
          <div v-for="j in javas" :key="j.executablePath" class="text-[11px] font-mono bg-black/25 px-3 py-1.5 rounded-lg flex justify-between">
            <span class="truncate">{{ j.executablePath }}</span>
            <span class="shrink-0 ml-2" style="color: var(--era-accent);">Java {{ j.majorVersion }} ({{ j.architecture }})</span>
          </div>
        </div>
      </div>
    </div>

    <div class="glass-panel rounded-2xl p-5 space-y-3">
      <div class="text-sm font-semibold flex items-center gap-2">
        <KeyRound class="w-4 h-4" style="color: var(--era-accent);" />
        微软正版登录 Azure Client ID（可选配置注入）
      </div>
      <p class="text-xs text-[var(--era-muted)] leading-relaxed">
        微软正版 Minecraft 登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID。审批通过前可使用 LittleSkin 等外置登录或离线账号正常游玩。
      </p>
      <input
        v-model="store.config.microsoftClientId"
        placeholder="填入已获批的 Azure Application (client) ID..."
        class="w-full bg-black/30 border border-white/10 rounded-lg px-3 py-2 text-xs font-mono outline-none"
      />
    </div>

    <button @click="save" class="px-6 py-2.5 rounded-xl accent-btn text-sm flex items-center gap-2">
      <Save class="w-4 h-4" /> 保存设置
    </button>
  </div>
</template>
