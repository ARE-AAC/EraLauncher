<script setup lang="ts">
import { errorMessage } from '../api/bridge'
import { i18nApi, translate, type ModLanguage } from '../api/localization'
import { computed, ref, watch } from 'vue'
import { Languages } from 'lucide-vue-next'
import { useAppStore } from '../stores/appStore'
import { t } from '../i18n'

const store = useAppStore()
const id = computed(() => store.activeInstance?.id)
const targetLang = ref<'zh_cn' | 'zh_tw' | 'en_us'>('zh_cn')
const includeResourcePacks = ref(true)
const scan = ref<ModLanguage[] | null>(null)
const summary = ref('')
const busy = ref(false)

const targetOptions = computed(() => [
  { id: 'zh_cn' as const, label: t('i18n.targetZhCn'), pack: 'EraAutoChinese.zip' },
  { id: 'zh_tw' as const, label: t('i18n.targetZhTw'), pack: 'EraAutoTraditional.zip' },
  { id: 'en_us' as const, label: t('i18n.targetEnUs'), pack: 'EraAutoEnglish.zip' }
])
const activePackName = computed(() => targetOptions.value.find(o => o.id === targetLang.value)?.pack ?? 'EraAutoChinese.zip')

watch([id, targetLang, includeResourcePacks], () => { scan.value = null; summary.value = '' })

async function run(action: 'scan' | 'all' | 'mod', name?: string) {
  const instanceId = id.value
  if (!instanceId) return
  busy.value = true
  try {
    if (action === 'scan') {
      const data = await i18nApi.scanInstanceMods({
        instanceId,
        targetLang: targetLang.value,
        includeResourcePacks: includeResourcePacks.value
      })
      if (id.value === instanceId) scan.value = data.filter(x => x.missing > 0 || x.warning)
    } else {
      const result = await translate(instanceId, action, name, targetLang.value, includeResourcePacks.value)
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
        <h3 class="font-bold truncate">{{ t('i18n.panelTitle') }} · {{ store.activeInstance.name }}</h3>
        <p class="mt-1" style="color:var(--text-muted)">{{ t('i18n.panelDesc', { pack: activePackName }) }}</p>
      </div>
      <div class="inline-flex items-center gap-1 p-1 rounded-full border" style="background: var(--bg-subtle); border-color: var(--border-subtle);">
        <button
          v-for="opt in targetOptions"
          :key="opt.id"
          type="button"
          class="px-2.5 py-1 rounded-full text-[11px] font-medium transition"
          :style="targetLang === opt.id ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 } : { color: 'var(--text-secondary)' }"
          :disabled="busy || !!store.localizationProgress"
          @click="targetLang = opt.id"
        >{{ opt.label }}</button>
      </div>
      <label class="inline-flex items-center gap-1.5 text-[11px] cursor-pointer select-none" style="color: var(--text-secondary);">
        <input type="checkbox" v-model="includeResourcePacks" class="accent-[var(--accent)]" />
        <span>{{ t('i18n.includeResourcePacks') }}</span>
      </label>
      <button class="btn-secondary px-3.5 py-2" :disabled="busy || !!store.localizationProgress" @click="run('scan')">{{ t('i18n.scanMissing') }}</button>
      <button class="btn-primary px-3.5 py-2" :disabled="busy || !!store.localizationProgress" @click="run('all')">{{ t('i18n.translateAll') }}</button>
    </div>
    <p v-if="summary" class="break-words" style="color:var(--text-secondary)">{{ summary }}</p>
    <div v-if="scan" class="max-h-48 overflow-auto space-y-2">
      <p style="color:var(--text-muted)">{{ t('i18n.scanSummary', { count: scan.length }) }}</p>
      <div v-for="row in scan" :key="(row.kind || 'mod') + ':' + row.fileName + ':' + row.domain" class="flex items-center gap-2">
        <span class="tag-badge shrink-0">{{ row.kind === 'resourcepack' ? t('i18n.badgeResourcePack') : 'Mod' }}</span>
        <span class="truncate flex-1" :title="row.fileName">{{ row.fileName }} · {{ row.domain }}</span>
        <span v-if="row.warning" class="text-amber-600 truncate">{{ row.warning }}</span>
        <template v-else>
          <span>{{ t('i18n.missingCount', { missing: row.missing, total: row.total }) }}</span>
          <button class="btn-secondary px-3 py-1" :disabled="busy || !!store.localizationProgress" @click="run('mod', row.fileName)">{{ t('i18n.translateOne') }}</button>
        </template>
      </div>
    </div>
  </section>
</template>
