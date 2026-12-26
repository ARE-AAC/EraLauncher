<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { i18nApi } from '../api/localization'
import { computed, ref, watch } from 'vue'
import { Languages } from 'lucide-vue-next'
import { translate, type ModLanguage } from '../api/localization'
import { useAppStore } from '../stores/appStore'

const store = useAppStore()
const id = computed(() => store.activeInstance?.id)
const scan = ref<ModLanguage[] | null>(null)
const summary = ref('')
const busy = ref(false)
watch(id, () => { scan.value = null; summary.value = '' })

async function run(action: 'scan' | 'all' | 'mod', name?: string) {
  const instanceId = id.value
  if (!instanceId) return
  busy.value = true
  try {
    if (action === 'scan') {
      const data = await i18nApi.scanInstanceMods({ instanceId })
      if (id.value === instanceId) scan.value = data.filter(x => x.missing > 0 || x.warning)
    } else {
      const result = await translate(instanceId, action, name)
      if (id.value === instanceId) summary.value = result
    }
  } catch (e) { store.showNotice(errorMessage(e), 'error') }
  finally { busy.value = false }
}
</script>

<template>
  <section v-if="store.activeInstance" class="surface-card p-4 text-xs space-y-3">
    <div class="flex flex-wrap items-center gap-3">
      <Languages class="w-5 h-5" style="color:var(--accent)" />
      <div class="flex-1 min-w-0">
        <h3 class="font-bold truncate">Mod 汉化 · {{ store.activeInstance.name }}</h3>
        <p class="mt-1" style="color:var(--text-muted)">仅补全缺失词条，写入独立资源包 EraAutoChinese.zip</p>
      </div>
      <button class="btn-secondary px-4 py-2" :disabled="busy || !!store.localizationProgress" @click="run('scan')">扫描缺失</button>
      <button class="btn-primary px-4 py-2" :disabled="busy || !!store.localizationProgress" @click="run('all')">扫描并汉化全部 Mod</button>
    </div>
    <p v-if="summary" class="break-words" style="color:var(--text-secondary)">{{ summary }}</p>
    <div v-if="scan" class="max-h-44 overflow-auto space-y-2">
      <p style="color:var(--text-muted)">原始 JAR 缺失或异常：{{ scan.length }} 项（不含外部补丁）</p>
      <div v-for="row in scan" :key="row.fileName + ':' + row.domain" class="flex items-center gap-2">
        <span class="truncate flex-1" :title="row.fileName">{{ row.fileName }} · {{ row.domain }}</span>
        <span v-if="row.warning" class="text-amber-600 truncate">{{ row.warning }}</span>
        <template v-else>
          <span>缺 {{ row.missing }} / {{ row.total }} 条</span>
          <button class="btn-secondary px-3 py-1" :disabled="busy || !!store.localizationProgress" @click="run('mod', row.fileName)">补全此 Mod</button>
        </template>
      </div>
    </div>
  </section>
</template>
