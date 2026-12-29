export type MainTab = 'play' | 'shaders' | 'download' | 'multiplayer' | 'instances' | 'news' | 'browser' | 'settings'
export type DownloadChannel = 'vanilla' | 'mod' | 'modpack' | 'datapack' | 'resourcepack' | 'shader' | 'skin' | 'map' | 'vault'
export type ThemePresetId = 'starlight' | 'midnight' | 'bohemia' | 'meadow'

export interface EraThemeConfig {
  backgroundImage?: string
  accentColor?: string
  surfaceTint?: string
  logoImage?: string
  tagline?: string
}

export interface EraInstance {
  id: string
  name: string
  mcVersion: string
  loaderType: 'Vanilla' | 'NeoForge' | 'Forge' | 'Fabric' | 'Quilt'
  loaderVersion?: string
  minecraftRootDir: string
  gameDir: string
  versionId?: string
  isExternalManaged: boolean
  memoryMb: number
  jvmArgs?: string
  javaPath?: string
  theme?: EraThemeConfig
  modCount: number
  shaderCount: number
  resourcePackCount: number
  dlcCount: number
  updateManifestUrl?: string | null
  packId?: string | null
  packVersion?: string | null
  dlcCatalogUrl?: string | null
}

export interface AccountRecord {
  id: string
  type: 'Microsoft' | 'AuthlibInjector' | 'Offline'
  username: string
  uuid: string
  authlibServerUrl?: string
  skinPath?: string
  skinUrl?: string
  skinModel: 'classic' | 'slim'
}

export interface LauncherConfig {
  uiLanguage?: 'zh-CN' | 'zh-TW' | 'en-US' | string
  themeMode: 'dark' | 'light'
  themePreset: ThemePresetId
  customHeroBackgroundPath?: string | null
  heroDimStrength: number
  showMascotGuide: boolean
  enableAnimations: boolean
  mirrorSource: 'bmclapi' | 'balanced' | 'official' | string
  downloadConcurrency: number
  downloadTimeoutSec: number
  autoInstallModDependencies: boolean
  skipExistingDependencies: boolean
  proxyUrl?: string | null
  customDataDir?: string | null
  autoSelectJava: boolean
  defaultJavaPath?: string | null
  memoryAllocationMode: 'auto' | 'manual' | string
  defaultMemoryMb: number
  minMemoryMb: number
  gameWindowWidth: number
  gameWindowHeight: number
  startFullscreen: boolean
  customWindowTitle?: string | null
  versionIsolationMode: 'all' | 'modded' | 'none' | string
  launcherActionAfterLaunch: 'keep' | 'minimize' | 'hide' | string
  gameProcessPriority: 'High' | 'AboveNormal' | 'Normal' | 'BelowNormal' | string
  gcPreset: 'g1gc' | 'zgc' | 'shenandoah' | 'none' | string
  globalJvmArgs?: string | null
  skipAssetVerification: boolean
  autoOpenCrashAnalyzer: boolean
  redactCrashReports: boolean
  shutdownTerracottaOnExit: boolean
  closeToTray: boolean
  autoCheckUpdates: boolean
  updateRepository: string
  featuredMapsUrl?: string | null
  featuredPacksUrl?: string | null
  microsoftClientId?: string | null
  autoTranslateShaders: boolean
  translationEngine: string
  translationModelPath?: string | null
  translationServerPath?: string | null
  activeInstanceId?: string | null
  activeAccountId?: string | null
  customNewsRssUrls: string[]
}

export interface TaskToast {
  stage: string
  percent: number
  detail?: string
}
