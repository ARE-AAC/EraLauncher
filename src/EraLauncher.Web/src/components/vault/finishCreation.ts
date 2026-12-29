import { errorMessage } from '../../api/bridge'
import type { VaultDeployRef } from '../../api/contracts'
import { vaultApi } from '../../api/vault'
import { t } from '../../i18n'
import type { useAppStore } from '../../stores/appStore'

type Owner = Pick<ReturnType<typeof useAppStore>, 'activeInstance' | 'reloadInstances' | 'setActiveInstance' | 'showNotice'>

// Creation has committed. A failed optional deploy must never look like a failed creation.
export async function finishCreation(inst: { id: string; name: string }, selection: VaultDeployRef[], store: Owner,
  original: string | undefined) {
  const issues: string[] = []
  let count = 0
  try {
    if (selection.length) {
      const report = await vaultApi.installToInstance({ instanceId: inst.id, items: selection })
      count = report.installedCount
      issues.push(...report.errors)
    }
  } catch (e) {
    issues.push(errorMessage(e) || t('audit.installError'))
  }
  try {
    await store.reloadInstances()
    if (store.activeInstance?.id === original) await store.setActiveInstance(inst.id)
  } catch (e) {
    issues.push(errorMessage(e) || t('audit.loadError'))
  }
  const summary = t('audit.created', { name: inst.name, count })
  if (issues.length) store.showNotice(summary + ' · ' + issues[0], 'error')
  else store.showNotice(summary, 'success')
}
