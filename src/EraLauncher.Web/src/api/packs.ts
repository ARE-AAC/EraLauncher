import type { FeaturedPack } from './packTypes'
import { bridge, endpoint } from './bridge'

export const packUpdateApi = {
  cancel: endpoint('packUpdate.cancel'),
  check: endpoint('packUpdate.check'),
  apply: endpoint('packUpdate.apply'),
  featured: endpoint('packUpdate.featured'),
  bind: endpoint('packUpdate.bind'),
  unbind: endpoint('packUpdate.unbind'),
  rollback: endpoint('packUpdate.rollback'),
  installFromManifest: endpoint('packUpdate.installFromManifest'),
  listBackups: endpoint('packUpdate.listBackups'),
}

export const packPublishApi = {
  buildManifest: endpoint('packPublish.buildManifest'),
  buildDlc: endpoint('packPublish.buildDlc'),
}

export const dlcApi = {
  list: endpoint('dlc.list'),
  syncCatalog: endpoint('dlc.syncCatalog'),
  bindSave: endpoint('dlc.bindSave'),
  enable: endpoint('dlc.enable'),
  disable: endpoint('dlc.disable'),
  listVault: endpoint('dlc.listVault'),
}

export type * from './packTypes'

export async function fetchFeaturedPacks(forceRefresh = false): Promise<FeaturedPack[]> {
  if (!bridge.isHostAvailable) return []
  const res = await packUpdateApi.featured({ forceRefresh })
  return res?.packs || []
}
export async function checkPack(instanceId: string) {
  const plan = await packUpdateApi.check({ instanceId })
  if (!('fingerprint' in plan)) throw new Error('未收到完整差量计划')
  return { ...plan, instanceId }
}
export function bytes(value: number) {
  if (value < 1024) return value + ' B'
  const power = Math.min(3, Math.floor(Math.log(value) / Math.log(1024)))
  return (value / 1024 ** power).toFixed(2) + ' ' + ['B','KiB','MiB','GiB'][power]
}
