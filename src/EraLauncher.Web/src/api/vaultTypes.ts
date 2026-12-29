export type VaultKind = 'mod' | 'shader' | 'resourcepack' | 'datapack' | 'map' | 'modpack'

export interface VaultItem {
  kind: VaultKind
  fileName: string
  filePath: string
  sizeBytes: number
  addedUtc: string
  displayName: string
  loader?: string | null
  version?: string | null
  mcVersion?: string | null
  sourceUrl?: string | null
  hasChineseLang: boolean
}

export interface VaultSummary {
  totalCount: number
  totalBytes: number
  counts: Record<string, number>
}

export interface VaultDeployRef {
  kind: VaultKind
  fileName: string
}

export interface VaultDeployReport {
  installedCount: number
  skippedCount: number
  installedNames: string[]
  errors: string[]
}
