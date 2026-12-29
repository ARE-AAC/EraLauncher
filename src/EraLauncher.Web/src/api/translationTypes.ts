export interface ModelStatus {
  modelPath: string
  serverPath: string
  hasModel: boolean
  hasServer: boolean
  ready: boolean
}
export interface ModLanguage {
  fileName: string
  domain: string
  total: number
  missing: number
  warning?: string
  kind?: string
}
export type TranslationResult = {
  counts: { total: number; tier1: number; tier2: number; cached: number; missing: number }
  output?: string
  warnings: string[]
}
