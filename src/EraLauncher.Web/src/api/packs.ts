import { bridge } from './bridge'

export interface UpdatePlan {
  instanceId: string
  name: string
  currentVersion?: string
  version: string
  mcVersion: string
  loaderType: string
  loaderVersion?: string
  changelog: string
  hasUpdate: boolean
  toAdd: string[]
  toUpdate: string[]
  toRemove: string[]
  skippedUserModified: string[]
  downloadBytes: number
  savedBytes: number
  fingerprint: string
}
export interface Backup { id: string; version: string; targetVersion: string; createdAt: string }
export interface DlcItem {
  id: string; name: string; summary: string; tier: number; version: string
  sizeBytes: number; tags?: string[]; requiresPackMinVersion?: string; conflictsWith?: string[]
}
export interface DlcEntry { item: DlcItem; enabled: boolean; worlds: string[]; mounts: {path:string; mode:number}[] }
export interface DlcOverview { catalog: DlcItem[]; installed: DlcEntry[]; worlds: string[]; vault: string[] }
export interface PublishReport {
  directory: string; manifest: string; bundle: string; sha256: string; added: string[]; updated: string[]
  removed: string[]; privateSkipped: number; publicHits: number; uploadFiles: number
}
export interface FeaturedPack {
  id: string
  name: string
  subtitle: string
  description: string
  author: string
  version: string
  mcVersion: string
  loaderType: string
  loaderVersion?: string | null
  modCount: number
  recommendedMemoryGb: number
  source: string
  homepageUrl?: string | null
  coverImageUrl?: string | null
  badge?: string | null
  tags?: string[] | null
}
export interface FeaturedPackCatalog {
  schemaVersion: number
  updatedAt: string
  packs: FeaturedPack[]
}
export async function fetchFeaturedPacks(forceRefresh = false): Promise<FeaturedPack[]> {
  if (!bridge.isHostAvailable) return []
  const res = await bridge.call<FeaturedPackCatalog>('packUpdate.featured', { forceRefresh })
  return res?.packs || []
}
export async function checkPack(instanceId: string) {
  const plan = await bridge.call<UpdatePlan>('packUpdate.check', { instanceId })
  return { ...plan, instanceId }
}
export function bytes(value: number) {
  if (value < 1024) return value + ' B'
  const power = Math.min(3, Math.floor(Math.log(value) / Math.log(1024)))
  return (value / 1024 ** power).toFixed(2) + ' ' + ['B','KiB','MiB','GiB'][power]
}
