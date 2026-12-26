<script setup lang="ts">
import { useSettings } from './useSettings'
import { errorMessage } from '../../api/bridge'
import { appApi, dialogApi } from '../../api/app'
import { Check, ImagePlus, RotateCcw } from 'lucide-vue-next'
import { THEME_PRESETS } from '../../stores/appStore'

const { store, save } = useSettings()
async function pickCustomHero() {
  const res = await dialogApi.pickFile({
    title: '选择启动器首页自定义背景图',
    filter: '图片文件|*.png;*.jpg;*.jpeg;*.webp'
  })
  if (!res.path) return
  try {
    const out = await appApi.setCustomHero({ path: res.path })
    store.config.customHeroBackgroundPath = out.savedPath
    store.customHeroDataUrl = out.dataUrl
    store.showNotice('首页自定义背景已更新', 'success')
  } catch (e) {
    store.showNotice(errorMessage(e) || '设置背景失败', 'error')
  }
}

async function resetHero() {
  await appApi.clearCustomHero().catch(() => {})
  store.config.customHeroBackgroundPath = null
  store.customHeroDataUrl = null
  store.showNotice('已恢复默认暮色山谷原画', 'info')
}

</script>

<template>
  <div class="surface-card p-6 space-y-5">
    <div class="flex items-center justify-between gap-4">
      <div>
        <div class="font-bold text-base">氛围主题配色</div>
        <div class="text-xs mt-0.5" style="color: var(--text-muted);">柔雾渐变画布 + 毛玻璃圆润卡片，切换即刻同步系统标题栏深浅色。</div>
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
          <span class="w-9 h-9 rounded-full border shrink-0 flex items-center justify-center shadow-inner" :style="{ background: p.bg, borderColor: 'var(--border-strong)' }">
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
  </div>

  <div class="surface-card p-6 space-y-4">
    <div class="font-bold text-sm">首页背景图与动效微调</div>

    <div class="flex items-center justify-between gap-4 p-4 rounded-2xl border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
      <div class="flex items-center gap-3.5 min-w-0">
        <img :src="store.customHeroDataUrl || '/brand/era-hero-bg.jpg'" class="w-24 h-14 rounded-xl object-cover shrink-0 border" style="border-color: var(--border-subtle);" />
        <div class="min-w-0">
          <div class="text-xs font-semibold">自定义首页主视觉背景</div>
          <div class="text-[11px] truncate mt-0.5" style="color: var(--text-muted);">
            {{ store.config.customHeroBackgroundPath ? '已使用自定义本地壁纸' : '当前：内置暮色方块山谷原画' }}
          </div>
        </div>
      </div>
      <div class="flex gap-2 shrink-0">
        <button @click="pickCustomHero" class="btn-primary px-3.5 py-1.5 text-xs flex items-center gap-1.5"><ImagePlus class="w-3.5 h-3.5" /> 更换壁纸</button>
        <button v-if="store.customHeroDataUrl" @click="resetHero" class="btn-secondary px-3 py-1.5 text-xs flex items-center gap-1"><RotateCcw class="w-3.5 h-3.5" /> 还原默认</button>
      </div>
    </div>

    <div class="space-y-1.5">
      <div class="flex justify-between text-xs">
        <span style="color: var(--text-secondary);">首页背景暗角遮罩浓度（提升白色文字清晰度）</span>
        <span class="font-mono font-bold" style="color: var(--accent);">{{ store.config.heroDimStrength }}%</span>
      </div>
      <input type="range" min="20" max="85" step="5" v-model.number="store.config.heroDimStrength" @change="save(true)" class="w-full accent-[var(--accent)] cursor-pointer" />
    </div>

    <div class="grid grid-cols-2 gap-3 pt-1">
      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">显示星光猫耳向导气泡</div>
          <div class="text-[11px]" style="color: var(--text-muted);">首页顶部互动小贴士与状态陪伴</div>
        </div>
        <input type="checkbox" v-model="store.config.showMascotGuide" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
      </label>

      <label class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <div>
          <div class="text-xs font-semibold">开启柔和弹簧动效与背景呼吸</div>
          <div class="text-[11px]" style="color: var(--text-muted);">低配笔记本可关闭以进一步节省 GPU</div>
        </div>
        <input type="checkbox" v-model="store.config.enableAnimations" @change="save(true)" class="w-4 h-4 accent-[var(--accent)]" />
      </label>
    </div>
  </div>
</template>
