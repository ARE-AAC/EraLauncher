<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Cpu, KeyRound, Save, RefreshCw, Download, Palette } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const javas = ref<any[]>([])
const scanning = ref(false)
const sec = ref<'appearance' | 'game' | 'auth'>('appearance')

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
  } finally {
    store.taskProgress = null
  }
}

async function save() {
  await store.saveConfig()
  store.showNotice('全局设置已保存', 'success')
}

onMounted(() => scanJava())
</script>

<template>
  <div class="h-full flex overflow-hidden era-canvas">
    <aside class="w-[184px] shrink-0 era-sidebar py-4 px-2.5 flex flex-col gap-1">
      <div class="text-[11px] font-semibold text-[var(--era-muted)] px-3 pb-1">设置分类</div>
      <button
        @click="sec = 'appearance'"
        class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
        :style="sec === 'appearance' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
      ><Palette class="w-4 h-4" /> 个性化与主题</button>
      <button
        @click="sec = 'game'"
        class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
        :style="sec === 'game' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
      ><Cpu class="w-4 h-4" /> 游戏与 Java</button>
      <button
        @click="sec = 'auth'"
        class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
        :style="sec === 'auth' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
      ><KeyRound class="w-4 h-4" /> 账号与认证</button>
    </aside>

    <section class="flex-1 overflow-y-auto p-7 max-w-3xl space-y-5">
      <template v-if="sec === 'appearance'">
        <div class="era-card rounded-2xl p-5 space-y-4">
          <div class="font-bold text-sm">启动器主题皮肤预设（立即生效）</div>
          <div class="grid grid-cols-3 gap-3">
            <button
              v-for="p in THEME_PRESETS"
              :key="p.id"
              @click="store.setThemePreset(p.id)"
              class="p-3.5 rounded-xl border text-left transition flex items-center gap-3"
              :style="store.config.themePreset === p.id
                ? { borderColor: 'var(--era-accent)', background: 'var(--era-accent-soft)' }
                : { borderColor: 'var(--era-border)' }"
            >
              <span class="w-7 h-7 rounded-full shrink-0 shadow" :style="{ background: p.color }" />
              <div>
                <div class="text-xs font-bold">{{ p.name }}</div>
                <div class="text-[10px] text-[var(--era-muted)]">{{ p.isDark ? '深色沉浸' : '清透亮色' }}</div>
              </div>
            </button>
          </div>
          <div class="text-xs text-[var(--era-muted)] pt-2">
            数据目录：{{ store.appInfo.dataRoot }}（{{ store.appInfo.isPortable ? '绿色便携模式' : '标准 UAC 安全模式' }}）
          </div>
        </div>
      </template>

      <template v-else-if="sec === 'game'">
        <div class="era-card rounded-2xl p-5 space-y-4">
          <div class="font-bold text-sm">Java 运行时与默认内存</div>
          <div class="flex items-center gap-3">
            <label class="text-xs text-[var(--era-muted)] w-24">默认最大内存</label>
            <input type="number" step="512" v-model.number="store.config.defaultMemoryMb" class="w-32 era-input rounded-xl px-3 py-1.5 text-sm" />
            <span class="text-xs text-[var(--era-muted)]">MB（16GB 电脑推荐 5120 MB）</span>
          </div>

          <div class="flex items-center justify-between pt-2">
            <span class="text-xs text-[var(--era-muted)]">已探测到的本机 Java（{{ javas.length }} 个）</span>
            <div class="flex gap-1.5">
              <button @click="downloadJava(21)" class="px-2.5 py-1 rounded-lg era-chip text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 21</button>
              <button @click="downloadJava(17)" class="px-2.5 py-1 rounded-lg era-chip text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 17</button>
              <button @click="downloadJava(8)" class="px-2.5 py-1 rounded-lg era-chip text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 8</button>
              <button @click="scanJava" :disabled="scanning" class="px-2.5 py-1 rounded-lg era-chip text-[11px] flex items-center gap-1">
                <RefreshCw class="w-3 h-3" :class="scanning ? 'animate-spin' : ''" /> 扫描
              </button>
            </div>
          </div>
          <div class="space-y-1.5 max-h-44 overflow-y-auto">
            <div v-for="j in javas" :key="j.executablePath" class="text-[11px] font-mono era-chip px-3 py-1.5 rounded-lg flex justify-between">
              <span class="truncate">{{ j.executablePath }}</span>
              <span class="shrink-0 ml-2 font-bold" style="color: var(--era-accent);">Java {{ j.majorVersion }} ({{ j.architecture }})</span>
            </div>
          </div>
          <button @click="save" class="px-5 py-2 rounded-xl accent-btn text-xs flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
        </div>
      </template>

      <template v-else>
        <div class="era-card rounded-2xl p-5 space-y-3">
          <div class="font-bold text-sm">微软正版登录 Azure Client ID（可选配置注入）</div>
          <p class="text-xs text-[var(--era-muted)] leading-relaxed">
            微软正版 Minecraft 登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID。审批前可随时使用 LittleSkin 等外置皮肤站或离线账号畅玩。
          </p>
          <input v-model="store.config.microsoftClientId" placeholder="填入已获批的 Azure Application (client) ID..." class="w-full era-input rounded-xl px-3 py-2 text-xs font-mono" />
          <button @click="save" class="px-5 py-2 rounded-xl accent-btn text-xs flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
        </div>
      </template>
    </section>
  </div>
</template>
