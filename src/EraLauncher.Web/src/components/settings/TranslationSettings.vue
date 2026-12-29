<script setup lang="ts">
import { t } from '../../i18n'
import { errorMessage } from '../../api/bridge'
import { dialogApi } from '../../api/app'
import { i18nApi } from '../../api/localization'
import { onMounted, ref } from 'vue'
import { Download, FolderOpen } from 'lucide-vue-next'
import type { ModelStatus } from '../../api/localization'
import { useAppStore } from '../../stores/appStore'
import ModLocalization from '../ModLocalization.vue'
import EraSelect from '../EraSelect.vue'

const store = useAppStore()
const status = ref<ModelStatus>()
const busy = ref(false)
const fields = [
  { key: 'translationModelPath', label: 'dialog.model', mask: '*.gguf' },
  { key: 'translationServerPath', label: 'dialog.engine', mask: 'llama-server.exe' }
] as const

async function refresh(save = false) {
  if (save) await store.saveConfig()
  status.value = await i18nApi.status()
}
async function run(action: 'install' | 'sync' | 'check') {
  busy.value = true
  try {
    await refresh(action !== 'check')
    if (action === 'install') {
      status.value = await i18nApi.downloadModel()
      store.showNotice('模型和引擎已就绪', 'success')
    } else if (action === 'sync') {
      if (!store.activeInstance) return store.showNotice('请先选择一个实例')
      const { synced } = await i18nApi.syncCommunity({ instanceId: store.activeInstance?.id })
      store.showNotice('已缓存 ' + synced + ' 个 Mod 命名空间的社区译文', 'success')
    }
  } catch (e) { store.showNotice(errorMessage(e), 'error') }
  finally { busy.value = false }
}
async function choose(field: typeof fields[number], clear: boolean) {
  try {
    const name = t(field.label)
    const path = clear ? null : (await dialogApi.pickFile({
      title: t('dialog.select', { name }), filter: name + '|' + field.mask
    })).path
    if (!clear && !path) return
    store.config[field.key] = path
    await refresh(true)
  } catch (e) { store.showNotice(errorMessage(e), 'error') }
}
onMounted(() => run('check'))
</script>

<template>
  <section class="surface-card p-5 space-y-4 text-xs">
    <div class="flex items-center gap-3">
      <div class="flex-1">
        <h3 class="font-bold text-sm">本地离线翻译模型</h3>
        <p class="mt-1" style="color:var(--text-muted)">内置词典随时可用。仅安装或同步时联网，游戏文本留在本机。</p>
      </div>
      <EraSelect :model-value="store.config.translationEngine" width-class="w-60"
        :groups="[{ options: [{ value:'hy-mt1.5-1.8b', label:'词库 + 本地 GGUF' }, { value:'dictionary', label:'仅词库与缓存' }] }]"
        @update:model-value="store.config.translationEngine = $event; refresh(true)" />
    </div>
    <div class="flex items-center flex-wrap gap-2">
      <span class="tag-badge">{{ status?.hasModel ? '模型已找到' : '未找到模型' }}</span>
      <span class="tag-badge">{{ status?.hasServer ? '引擎已找到' : '未找到引擎' }}</span>
      <span style="color:var(--accent)">{{ status?.ready ? '已启用离线推理' : '当前使用词库与缓存' }}</span>
      <button class="btn-secondary px-3 py-1.5 ml-auto" :disabled="busy" @click="run('check')">刷新状态</button>
      <button class="btn-primary inline-flex gap-2 items-center px-4 py-2" :disabled="busy || !!store.localizationProgress || (status?.hasModel && status?.hasServer)" @click="run('install')">
        <Download class="w-4 h-4" /> 下载缺少的组件
      </button>
    </div>
    <p style="color:var(--text-secondary)">推荐 HY-MT1.5-1.8B Q4_K_M（约 1.13 GB）与 llama.cpp CPU 版。当前来源：{{ store.config.mirrorSource === 'official' ? '官方直连' : '国内镜像优先' }}。</p>
    <div v-for="field in fields" :key="field.key" class="flex items-center gap-2">
      <span class="w-32">{{ t(field.label) }}</span>
      <input class="field-control px-3 flex-1 min-w-0" readonly :value="store.config[field.key] || (field.key === 'translationModelPath' ? status?.modelPath : status?.serverPath)" />
      <button class="btn-secondary px-3 py-2 inline-flex gap-1" @click="choose(field, false)"><FolderOpen class="w-4 h-4"/>选择</button>
      <button class="btn-ghost px-2 py-2" @click="choose(field, true)">恢复默认</button>
    </div>
  </section>
  <section class="surface-card p-5 flex items-center gap-4 text-xs">
    <div class="flex-1 space-y-1">
      <h3 class="font-bold text-sm">CFPAOrg · Minecraft-Mod-Language-Package</h3>
      <p style="color:var(--text-secondary)">按实例版本同步缺失的社区译文。CC BY-NC-SA 4.0 · 署名、非商业、相同方式共享。</p>
    </div>
    <button class="btn-secondary px-4 py-2" :disabled="busy || !store.activeInstance || !!store.localizationProgress" @click="run('sync')">同步社区词库</button>
  </section>
  <ModLocalization />
</template>
