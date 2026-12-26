import { useAppStore } from '../../stores/appStore'

export function useSettings() {
  const store = useAppStore()
  async function save(silent = false) {
    await store.saveConfig()
    if (!silent) store.showNotice('设置已保存并立即生效', 'success')
  }
  return { store, save }
}
