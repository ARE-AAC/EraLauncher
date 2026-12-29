import { useAppStore } from '../../stores/appStore'
import { t } from '../../i18n'

export function useSettings() {
  const store = useAppStore()
  async function save(silent = false) {
    await store.saveConfig()
    if (!silent) store.showNotice(t('common.settingsSaved'), 'success')
  }
  return { store, save }
}
