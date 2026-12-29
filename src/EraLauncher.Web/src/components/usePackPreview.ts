import { ref, watch } from 'vue'
import { useAppStore } from '../stores/appStore'
import { errorMessage } from '../api/bridge'
import { packUpdateApi, checkPack, type UpdatePlan } from '../api/packs'

export function usePackPreview() {
  const store = useAppStore()
  const packPlan = ref<UpdatePlan>()
  const updateHint = ref<{currentVersion?:string; version:string; hasUpdate:boolean}>()
  const checkingPack = ref(false)
  let request = 0
  async function previewPack() {
    const id = store.activeInstance?.id
    if (!id) return
    const generation = ++request
    checkingPack.value = true
    try {
      const data = await checkPack(id)
      if (generation === request && store.activeInstance?.id === id) packPlan.value = data
    } catch (e) { if (generation === request) store.showNotice(errorMessage(e), 'error') }
    finally { if (generation === request) checkingPack.value = false }
  }
  watch(() => [store.activeInstance?.id, store.activeInstance?.updateManifestUrl, store.activeInstance?.packVersion], async (_, __, cleanup) => {
    ++request
    checkingPack.value = false
    packPlan.value = undefined
    updateHint.value = undefined
    const instance = store.activeInstance
    if (!instance?.updateManifestUrl) return
    let stale = false
    cleanup(() => { stale = true })
    try {
      const result = await packUpdateApi.check({ instanceId:instance.id, summaryOnly:true })
      if (!stale && result.hasUpdate) updateHint.value = result
    } catch { /* Manual checks in the instance panel show network errors. */ }
  }, { immediate: true })
  return { packPlan, updateHint, checkingPack, previewPack }
}
