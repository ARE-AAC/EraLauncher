import { instancesApi } from '../api/instances'
import { accountsApi, skinsApi } from '../api/accounts'
import { discoverApi } from '../api/discover'
import { computed, ref, type Ref } from 'vue'
import { bridge } from '../api/bridge'
import type { AccountRecord, EraInstance, LauncherConfig } from './models'

export function useInstanceState(config: Ref<LauncherConfig>, saveConfig: () => Promise<void>, applyVisualTheme: () => void) {
  const instances = ref<EraInstance[]>([])
  const accounts = ref<AccountRecord[]>([])
  const officialReleaseVersions = ref<string[]>([])
  const activeSkinDataUrl = ref<string | null>(null)
  const activeInstance = computed(() => {
    if (instances.value.length === 0) return null
    return instances.value.find((i) => i.id === config.value.activeInstanceId) ?? instances.value[0]
  })

  const activeAccount = computed(() => {
    if (accounts.value.length === 0) return null
    return accounts.value.find((a) => a.id === config.value.activeAccountId) ?? accounts.value[0]
  })

  let skinTicket = 0
  let accountTicket = 0
  async function refreshSkin() {
    const ticket = ++skinTicket
    const acc = activeAccount.value
    if (!acc || !bridge.isHostAvailable) {
      activeSkinDataUrl.value = null
      return
    }
    try {
      const res = await skinsApi.getDataUrl({ accountId: acc.id })
      if (ticket === skinTicket && activeAccount.value?.id === acc.id) activeSkinDataUrl.value = res.dataUrl
    } catch {
      if (ticket === skinTicket && activeAccount.value?.id === acc.id) activeSkinDataUrl.value = acc.skinUrl ?? null
    }
  }

  async function loadOfficialVersions() {
    if (!bridge.isHostAvailable) return
    try {
      const manifest = await discoverApi.versions({ forceRefresh: false })
      if (Array.isArray(manifest?.releases)) {
        officialReleaseVersions.value = manifest.releases.map((r) => String(r.id))
      }
    } catch {}
  }

  async function reloadInstances() {
    if (!bridge.isHostAvailable) return
    instances.value = await instancesApi.list()
    applyVisualTheme()
  }

  async function reloadAccounts() {
    if (!bridge.isHostAvailable) return
    const ticket = ++accountTicket
    const rows = await accountsApi.list()
    if (ticket !== accountTicket) return
    accounts.value = rows
    await refreshSkin()
  }

  async function setActiveInstance(id: string) {
    config.value.activeInstanceId = id
    await saveConfig()
  }

  async function setActiveAccount(id: string) {
    ++skinTicket
    activeSkinDataUrl.value = null
    config.value.activeAccountId = id
    await saveConfig()
    await refreshSkin()
  }

  return {
    instances, accounts, activeInstance, activeAccount, activeSkinDataUrl, refreshSkin, officialReleaseVersions,
    loadOfficialVersions, reloadInstances, reloadAccounts, setActiveInstance, setActiveAccount
  }
}
