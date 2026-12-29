import { useAppStore } from '../../stores/appStore'
import { errorMessage } from '../../api/bridge'
import { t } from '../../i18n'

export function useSettings() {
  const store = useAppStore()
  async function save(silent = false) {
    try {
      await store.saveConfig()
      if (!silent) store.showNotice(t('common.settingsSaved'), 'success')
    } catch (e) {
      store.showNotice(errorMessage(e), 'error')
    }
  }
  return { store, save }
}
