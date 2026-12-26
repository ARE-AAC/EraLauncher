<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Cpu, KeyRound, Save, RefreshCw, Download, Palette, Check, Sparkles } from 'lucide-vue-next'
import { useAppStore, THEME_PRESETS } from '../stores/appStore'
import { bridge } from '../api/bridge'

const store = useAppStore()
const javas = ref<any[]>([])
const scanning = ref(false)
const sec = ref<'appearance' | 'game' | 'auth' | 'roadmap'>('appearance')

async function scanJava() {
  scanning.value = true
  try { javas.value = await bridge.call<any[]>('java.scan') } finally { scanning.value = false }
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
  <div class="h-full overflow-y-auto px-6 pb-6 pt-1">
    <div class="max-w-4xl mx-auto space-y-5">
      <!-- Top Horizontal Pill Tabs (No Cramped Sidebar!) -->
      <div class="flex items-center justify-between gap-4">
        <div
          class="inline-flex items-center gap-1 p-1.5 rounded-full border backdrop-blur-xl shadow-sm"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <button
            v-for="tab in [
              { id: 'appearance', label: '氛围与外观', icon: Palette },
              { id: 'game', label: 'Java 与内存', icon: Cpu },
              { id: 'auth', label: '微软正版认证', icon: KeyRound },
              { id: 'roadmap', label: '后续里程碑', icon: Sparkles }
            ]"
            :key="tab.id"
            @click="sec = tab.id as any"
            class="h-8 px-4 rounded-full text-xs font-medium flex items-center gap-1.5 transition hover:bg-[var(--bg-hover)]"
            :style="sec === tab.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <component :is="tab.icon" class="w-3.5 h-3.5" />
            <span>{{ tab.label }}</span>
          </button>
        </div>
      </div>

      <!-- Appearance -->
      <template v-if="sec === 'appearance'">
        <div class="surface-card p-6 space-y-5">
          <div class="flex items-center justify-between gap-4">
            <div>
              <div class="font-bold text-base">氛围配色方案</div>
              <div class="text-xs mt-0.5" style="color: var(--text-muted);">柔和氛围渐变底色 + 毛玻璃卡片，切换即刻同步 Windows 标题栏。</div>
            </div>
            <img src="/brand/era-icon.png" alt="" class="w-12 h-12 rounded-2xl shadow-md" />
          </div>

          <div class="grid grid-cols-2 gap-3.5">
            <button
              v-for="p in THEME_PRESETS"
              :key="p.id"
              @click="store.setThemePreset(p.id)"
              class="p-4 rounded-2xl border text-left transition flex items-center justify-between gap-3 hover:-translate-y-0.5"
              :style="store.config.themePreset === p.id
                ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
                : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            >
              <div class="flex items-center gap-3">
                <span
                  class="w-9 h-9 rounded-full border shrink-0 flex items-center justify-center shadow-inner"
                  :style="{ background: p.bg, borderColor: 'var(--border-strong)' }"
                >
                  <span class="w-4 h-4 rounded-full" :style="{ background: p.color }" />
                </span>
                <div>
                  <div class="text-xs font-bold">{{ p.name }}</div>
                  <div class="text-[11px] mt-0.5" style="color: var(--text-muted);">{{ p.desc }}</div>
                </div>
              </div>
              <Check v-if="store.config.themePreset === p.id" class="w-4 h-4 shrink-0" style="color: var(--accent);" />
            </button>
          </div>

          <div class="text-xs pt-3 border-t flex items-center justify-between" style="border-color: var(--border-subtle); color: var(--text-muted);">
            <span>数据目录：<span class="font-mono">{{ store.appInfo.dataRoot }}</span></span>
            <span class="tag-badge">{{ store.appInfo.isPortable ? '绿色便携模式' : '标准 UAC 安全模式' }}</span>
          </div>
        </div>
      </template>

      <!-- Game & Java -->
      <template v-else-if="sec === 'game'">
        <div class="surface-card p-6 space-y-5">
          <div class="font-bold text-base">Java 运行时与默认内存</div>
          <div class="flex items-center gap-3">
            <label class="text-xs w-24" style="color: var(--text-muted);">默认最大内存</label>
            <input type="number" step="512" v-model.number="store.config.defaultMemoryMb" class="field-control w-36 px-3.5 text-xs font-mono" />
            <span class="text-xs" style="color: var(--text-muted);">MB（16GB 内存电脑推荐 5120 MB）</span>
          </div>

          <div class="flex items-center justify-between pt-3 border-t" style="border-color: var(--border-subtle);">
            <span class="text-xs font-medium" style="color: var(--text-muted);">已探测到的本机 Java（{{ javas.length }} 个）</span>
            <div class="flex gap-1.5">
              <button @click="downloadJava(21)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 21</button>
              <button @click="downloadJava(17)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 17</button>
              <button @click="downloadJava(8)" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"><Download class="w-3 h-3" /> JRE 8</button>
              <button @click="scanJava" :disabled="scanning" class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1">
                <RefreshCw class="w-3 h-3" :class="scanning ? 'animate-spin' : ''" /> 扫描
              </button>
            </div>
          </div>

          <div class="space-y-1.5 max-h-52 overflow-y-auto">
            <div
              v-for="j in javas"
              :key="j.executablePath"
              class="text-[11px] font-mono px-3.5 py-2 rounded-xl border flex justify-between"
              style="background: var(--bg-subtle); border-color: var(--border-subtle);"
            >
              <span class="truncate">{{ j.executablePath }}</span>
              <span class="shrink-0 ml-2 font-bold" style="color: var(--accent);">Java {{ j.majorVersion }} ({{ j.architecture }})</span>
            </div>
          </div>
          <button @click="save" class="btn-primary px-5 py-2 text-xs inline-flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
        </div>
      </template>

      <!-- Auth -->
      <template v-else-if="sec === 'auth'">
        <div class="surface-card p-6 space-y-4">
          <div class="font-bold text-base">微软正版登录 Azure Client ID（可选配置）</div>
          <p class="text-xs leading-relaxed" style="color: var(--text-muted);">
            微软正版 Minecraft 登录需填入经 Mojang 审批通过的 Microsoft Entra Application Client ID。审批前可随时使用 LittleSkin 等外置皮肤站或离线账号畅玩。
          </p>
          <input v-model="store.config.microsoftClientId" placeholder="填入已获批的 Azure Application (client) ID..." class="field-control w-full px-3.5 text-xs font-mono" />
          <button @click="save" class="btn-primary px-5 py-2 text-xs inline-flex items-center gap-1.5"><Save class="w-3.5 h-3.5" /> 保存设置</button>
        </div>
      </template>

      <!-- Roadmap -->
      <template v-else>
        <div class="grid grid-cols-2 gap-4">
          <div class="surface-card p-5 space-y-2.5">
            <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 3</span>
            <h3 class="font-bold text-sm">光影可视化调参台 &amp; 纯本地离线自动汉化</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-secondary);">
              进游戏前直接中文可视化调节 Iris / Oculus 光影包参数；下载无中文 Mod 或光影时通过 CFPA 词库 + 本地轻量化离线模型自动补全简体中文语言包。
            </p>
          </div>
          <div class="surface-card p-5 space-y-2.5">
            <span class="tag-badge font-mono" style="color: var(--accent); background: var(--bg-active);">Milestone 4</span>
            <h3 class="font-bold text-sm">官方 DLC 分级中心（含存档保险库）与增量更新</h3>
            <p class="text-xs leading-relaxed" style="color: var(--text-secondary);">
              支持多款主题整合包的独立 DLC 开关与热挂载；Tier 3 世界拓展关闭时自动保护绑定存档进入隔离保险库，绝不污染本体。
            </p>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
