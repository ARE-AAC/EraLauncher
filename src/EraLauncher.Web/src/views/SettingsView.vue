<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Cpu, KeyRound, Save, RefreshCw, Download, Palette, Check } from 'lucide-vue-next'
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
  <div class="h-full flex overflow-hidden">
    <aside
      class="w-[180px] shrink-0 py-3.5 px-2.5 flex flex-col gap-0.5 border-r"
      style="background: var(--bg-surface); border-color: var(--border-subtle);"
    >
      <div class="text-[11px] font-semibold px-2.5 pb-1.5" style="color: var(--text-muted);">设置分类</div>
      <button
        v-for="tab in [
          { id: 'appearance', label: '外观与主题', icon: Palette },
          { id: 'game', label: '游戏与 Java', icon: Cpu },
          { id: 'auth', label: '账号与正版认证', icon: KeyRound }
        ]"
        :key="tab.id"
        @click="sec = tab.id as any"
        class="w-full px-2.5 py-2 rounded-md text-xs font-medium flex items-center gap-2 transition"
        :style="sec === tab.id
          ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
          : { color: 'var(--text-secondary)' }"
      >
        <component :is="tab.icon" class="w-3.5 h-3.5" />
        <span>{{ tab.label }}</span>
      </button>
    </aside>

    <section class="flex-1 overflow-y-auto p-6">
      <div class="max-w-3xl space-y-4">
        <template v-if="sec === 'appearance'">
          <div class="surface-card p-5 space-y-4">
            <div>
              <div class="font-semibold text-sm">外观配色方案</div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">点击即刻生效，自动同步 Windows 标题栏深浅色。</div>
            </div>
            <div class="grid grid-cols-2 gap-3">
              <button
                v-for="p in THEME_PRESETS"
                :key="p.id"
                @click="store.setThemePreset(p.id)"
                class="p-3.5 rounded-lg border text-left transition flex items-center justify-between gap-3"
                :style="store.config.themePreset === p.id
                  ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                  : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
              >
                <div class="flex items-center gap-3">
                  <span
                    class="w-7 h-7 rounded-full border shrink-0 flex items-center justify-center"
                    :style="{ background: p.bg, borderColor: 'var(--border-strong)' }"
                  >
                    <span class="w-3 h-3 rounded-full" :style="{ background: p.color }" />
                  </span>
                  <div>
                    <div class="text-xs font-semibold">{{ p.name }}</div>
                    <div class="text-[11px]" style="color: var(--text-muted);">{{ p.desc }}</div>
                  </div>
                </div>
                <Check v-if="store.config.themePreset === p.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
              </button>
            </div>
            <div class="text-xs pt-2 border-t" style="border-color: var(--border-subtle); color: var(--text-muted);">
              数据目录：<span class="font-mono">{{ store.appInfo.dataRoot }}</span>（{{ store.appInfo.isPortable ? '便携模式' : '标准 UAC 安全模式' }}）
            </div>
          </div>
        </template>

        <template v-else-if="sec === 'game'">
          <div class="surface-card p-5 space-y-4">
            <div class="font-semibold text-sm">Java 运行时与默认内存</div>
            <div class="flex items-center gap-3">
              <label class="text-xs w-24" style="color: var(--text-muted);">默认最大内存</label>
              <input type="number" step="512" v-model.number="store.config.defaultMemoryMb" class="field-control w-32 px-3 text-xs font-mono" />
              <span class="text-xs" style="color: var(--text-muted);">MB（16GB 电脑推荐 5120 MB）</span>
            </div>

            <div class="flex items-center justify-between pt-2 border-t" style="border-color: var(--border-subtle);">
              <span class="text-xs" style="color: var(--text-muted);">已探测到的本机 Java（{{ javas.length }} 个）</span>
              <div class="flex gap-1.5">
                <button @click="downloadJava(21)" class="btn-secondary px-2.5 py-1 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 21</button>
                <button @click="downloadJava(17)" class="btn-secondary px-2.5 py-1 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 17</button>
                <button @click="downloadJava(8)" class="btn-secondary px-2.5 py-1 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 8</button>
                <button @click="scanJava" :disabled="scanning" class="btn-secondary px-2.5 py-1 text-[11px] flex items-center gap-1">
                  <RefreshCw class="w-3 h-3" :class="scanning ? 'animate-spin' : ''" /> 扫描
                </button>
              </div>
            </div>
            <div class="space-y-1.5 max-h-48 overflow-y-auto">
              <div
                v-for="j in javas"
                :key="j.executablePath"
                class="text-[11px] font-mono px-3 py-1.5 rounded-md border flex justify-between"
                style="background: var(--bg-subtle); border-color: var(--border-subtle);"
              >
                <span class="truncate">{{ j.executablePath }}</span>
                <span class="shrink-0 ml-2 font-semibold" style="color: var(--accent);">Java {{ j.majorVersion }} ({{ j.architecture }})</span>
              </div>
            </div>
            <button @click="save" class="btn-primary px-4 py-1.5 text-xs inline-flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
          </div>
        </template>

        <template v-else>
          <div class="surface-card p-5 space-y-3">
            <div class="font-semibold text-sm">微软正版登录 Azure Client ID（可选配置）</div>
            <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
              微软正版 Minecraft 登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID。审批前可随时使用 LittleSkin 等外置皮肤站或离线账号。
            </p>
            <input v-model="store.config.microsoftClientId" placeholder="填入已获批的 Azure Application (client) ID..." class="field-control w-full px-3 text-xs font-mono" />
            <button @click="save" class="btn-primary px-4 py-1.5 text-xs inline-flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
          </div>
        </template>
      </div>
    </section>
  </div>
</template>
