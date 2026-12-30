import type { AccountRecord, EraInstance, LauncherConfig, TaskToast } from '../stores/models'
import type { Backup, DlcOverview, FeaturedPackCatalog, PublishReport, UpdatePlan } from './packTypes'
import type { ModLanguage, ModelStatus, TranslationResult } from './translationTypes'
import type { VaultDeployRef, VaultDeployReport, VaultItem, VaultKind, VaultSummary } from './vaultTypes'
export type { VaultDeployRef, VaultDeployReport, VaultItem, VaultKind, VaultSummary }

export interface UpdateInfo {
  hasUpdate: boolean; currentVersion: string; latestVersion: string; releaseNotes?: string
  repository: string; downloadUrl?: string; expectedSha256?: string; sizeBytes: number
}
export interface CrashReport {
  instanceId: string; instanceName: string; summary: string; exitCode?: number; excerpt: string
  suspectedMods: string[]; causes: { title: string; detail: string; suggestion: string; severity: string }[]
}
export interface NewsItem {
  id: string; title: string; category?: string; sourceName: string; publishedUtc: string; summary: string; url: string; imageUrl?: string
}
export interface ServerStatus {
  binaryInstalled: boolean; daemonRunning: boolean; state: string; difficulty?: string; guestJoinUrl?: string
  roomCode?: string; version?: string; exceptionMessage?: string
  profiles: { name: string; machineId: string; vendor: string; kind: string }[]
}
export interface JavaRuntime { executablePath: string; majorVersion: number; architecture: string; version: string }
interface Version { id: string; releaseTimeUtc: string }
export interface VersionManifest {
  latestRelease: string; latestSnapshot: string; releases: Version[]; snapshots: Version[]; oldVersions: Version[]; aprilFools: Version[]
}
export interface SkinItem {
  id: string; name: string; author: string; previewUrl: string; textureUrl: string; sourceUrl: string
  model: string; likes: number; isHd: boolean; tags: string[]
}
export interface PeerSkinSyncStatus {
  supported: boolean; installed: boolean; installedFileName?: string | null; bundledFileName: string
}
export interface ResourceLink { label: string; platform: string; url: string }
export interface ResourceItem {
  projectId: string; title: string; chineseTitle?: string; iconUrl?: string; description: string; dateModified?: string
  slug: string; channel: string; author: string; downloads: number; externalLinks: ResourceLink[]; sourceName: string
  chineseCategories: string[]; versionRange: string; loaders: string[]
}
export interface InstallReport {
  primaryFileName: string; hasChineseLang: boolean; message?: string; installedDependencies: string[]
  skippedExistingDependencies: string[]; targetDirectory: string
}
export interface PackInspection {
  format: string; mcVersion: string; loaderType: string; loaderVersion?: string; recommendedMemoryMb: number
  overrideEntryCount: number; remoteFiles: { relativePath: string; downloadUrls: string[] }[]; warnings: string[]; name: string
}
export interface ExportResult {
  includedOverrideFiles: number; matchedRemoteMods: number; outputSizeBytes: number; outputZipPath: string; strippedPrivateFiles: number
}
interface Publish {
  input: string; output: string; previous?: string; packId: string; name: string; version: string; mcVersion: string
  loaderType: string; loaderVersion: string | null; changelog: string; baseUrl: string; dlcCatalogUrl: string | null
  modrinth: boolean; dlcId: string; tier: number; requiresPackMinVersion: string | null
  conflictsWith: string[]; tags: string[]; instanceId?: string
}
export interface FeaturedMap {
  id: string; name: string; summary: string; author: string; mcVersion: string; category: string; downloadUrl: string
  sha256: string; sizeBytes: number; homepageUrl?: string; coverImageUrl?: string; tags: string[]
}
export interface OnlineMapItem {
  id: number; name: string; summary: string; author: string; iconUrl?: string | null
  categories: string[]; gameVersions: string[]; downloadCount: number; dateModified: string
  websiteUrl: string; directDownloadUrl?: string | null; directFileName?: string | null; directFileSize?: number | null
}
export interface OnlineMapSearchResult {
  totalCount: number; page: number; pageSize: number; items: OnlineMapItem[]
  isFallback?: boolean; sourceNote?: string | null
}
export interface OnlineMapFile {
  fileId: number; displayName: string; fileName: string; fileSize: number
  gameVersions: string[]; releaseDate: string; downloadUrl?: string | null; sha1?: string | null
}
export interface World { name: string; sizeBytes: number; lastModifiedUtc: string }
export type ContentKind = 'mod' | 'shader' | 'resourcepack' | 'world'
export interface InstanceStorageSummary {
  instanceId: string; instanceName: string; isExternalManaged: boolean; gameDir: string
  totalBytes: number; modsBytes: number; savesBytes: number; backupsBytes: number
  worldCount: number; modCount: number; shaderCount: number; resourcePackCount: number
}
export interface InstanceContentItem {
  kind: ContentKind; name: string; sizeBytes: number; enabled: boolean; isDirectory: boolean; lastModifiedUtc: string
}
export interface ModDependencyInfo { modId: string; versionRange: string; mandatory: boolean }
export interface InstalledModDetail {
  fileName: string; filePath: string; sizeBytes: number; enabled: boolean; lastModifiedUtc: string; sha1: string
  loader: string; modId: string; displayName: string; version: string; authors: string; license: string; description: string
  homepageUrl?: string | null; issueUrl?: string | null; iconDataUrl?: string | null
  hasChineseLang: boolean; langKeyCount: number; dependencies: ModDependencyInfo[]
  modrinthUrl?: string | null; mcmodSearchUrl?: string | null
}
export interface UninstallInstanceResult {
  deleted: boolean; removedFromDisk: boolean; freedBytes: number; savesBackupPath?: string | null
}
export interface StorageOverview {
  cacheBytes: number; storeBytes: number; modelBytes: number; instancesBytes: number
  totalBytes: number; hasTranslationModel: boolean; managedInstanceCount: number
}
export interface StorageCleanupResult { target: string; freedBytes: number; removedItems: number }
export type Labels = Record<string, string>
export interface Option { key: string; defaultValue: string; kind: 'toggle' | 'enum' | 'slider'; values: string[]; impact: string }
interface Screen { name: string; columns: number; items: string[] }
interface Pack {
  name: string; warning?: string; options: Option[]; profiles: Record<string, Labels>
  english: Labels; chinese: Labels; screens: Screen[]
}
export interface Inspection {
  pack: Pack; overrides: Labels; revision: string
  effectiveName: string; synced: boolean; hasCopy: boolean; inUse: boolean; languageKeys: number
}

export interface EventMap {
  'task.progress': TaskToast & { job?: string }
  'launch.progress': TaskToast
  'launch.log': { instanceId: string; line: string }
  'launch.crashed': CrashReport
  'auth.deviceCode': { userCode: string; verificationUrl: string; message: string }
  'browser.state': { open: boolean; visible: boolean; url: string; title: string }
  'vault.changed': VaultSummary
  'instances.changed': { instanceId?: string }
}

type Instance = { instanceId: string }
type Named = Instance & { name: string }
type Create = { name: string; mcVersion: string; loaderType: string; loaderVersion?: string; memoryMb?: number }
type FileDialog = { title: string; filter?: string; defaultName?: string }
type PathResult = { path: string | null }
type SkinResult = { model:string; isSuccess: boolean; dataUrl: string | null; errorMessage?: string }
type Login = { isSuccess: true; data: AccountRecord } | { isSuccess: false; errorMessage: string }
type Imported = { instance: EraInstance; warnings: string[] }
type DlcRequest = Instance & { dlcId?: string; worlds?: string[]; world?: string }
type ShaderEdit = Named & { changes?: Labels; revision?: string; profile?: string }
type Rpc<Input, Output> = { input: Input; output: Output }
export interface RpcContractMap {
  'app.info': Rpc<void, { name:string; displayName:string; version:string; isPortable:boolean; dataRoot:string }>
  'app.window': Rpc<{ action:string }, { done:boolean }>
  'app.openExternalUrl': Rpc<{ url:string; external?:boolean }, { opened:string }>
  'app.browser': Rpc<{ action:'open'|'show'|'hide'|'close'|'external'; url?:string }, { done:boolean }>
  'app.openDataDir': Rpc<void, { opened:string }>
  'app.clearCache': Rpc<void, { freedMb:number }>
  'app.storageOverview': Rpc<void, StorageOverview>
  'app.storageCleanup': Rpc<{ target:'cache'|'cas'|'packBackups'|'translationModel' }, StorageCleanupResult>
  'app.getSystemMemory': Rpc<void, {totalMb:number; recommendedMb:number}>
  'app.getCustomHeroUrl': Rpc<void, { dataUrl:string|null }>
  'app.setCustomHero': Rpc<{ path:string }, { savedPath:string; dataUrl:string }>
  'app.clearCustomHero': Rpc<void, { cleared:boolean }>
  'config.get': Rpc<void, LauncherConfig>
  'config.save': Rpc<LauncherConfig, LauncherConfig>
  'update.check': Rpc<{repository:string}, UpdateInfo>
  'update.apply': Rpc<UpdateInfo, {launched:boolean; script:string}>
  'dialog.pickFile': Rpc<FileDialog, PathResult>
  'dialog.pickFolder': Rpc<FileDialog, PathResult>
  'dialog.saveFile': Rpc<FileDialog, PathResult>
  'accounts.list': Rpc<void, AccountRecord[]>
  'accounts.addOffline': Rpc<{ username:string }, AccountRecord>
  'accounts.loginMicrosoft': Rpc<void, Login>
  'accounts.loginAuthlib': Rpc<{ serverUrl:string; email:string; password:string }, Login>
  'accounts.remove': Rpc<{ id:string }, { removed:boolean }>
  'skins.setModel': Rpc<{ accountId:string; model:string }, SkinResult>
  'skins.getDataUrl': Rpc<{ accountId:string }, { dataUrl:string|null }>
  'skins.importLocal': Rpc<{ accountId:string; pngPath:string; model:string }, SkinResult>
  'skins.fetchByName': Rpc<{ accountId:string; username:string }, SkinResult>
  'skins.applyRemote': Rpc<{ accountId:string; textureUrl:string; model:string }, SkinResult>
  'skins.gallery': Rpc<{query:string; page:number; sort:string; filter:string}, {items:SkinItem[]; hasMore:boolean; totalPages?:number|null; totalCount?:number|null}>
  'skins.peerSyncStatus': Rpc<Instance, PeerSkinSyncStatus>
  'skins.installPeerSync': Rpc<Instance, PeerSkinSyncStatus>
  'instances.list': Rpc<void, EraInstance[]>
  'instances.create': Rpc<Create, EraInstance>
  'discover.installVersion': Rpc<Create, EraInstance>
  'instances.update': Rpc<{id:string; memoryMb?:number; jvmArgs?:string; javaPath?:string; name?:string}, EraInstance>
  'instances.adopt': Rpc<{path:string; customName?:string}, EraInstance>
  'instances.delete': Rpc<{id:string; deleteDiskFiles:boolean}, {deleted:boolean}>
  'instances.inspectStorage': Rpc<{id:string}, InstanceStorageSummary>
  'instances.uninstall': Rpc<{id:string; deleteDiskFiles:boolean; backupSavesPath?:string|null}, UninstallInstanceResult>
  'instances.contentList': Rpc<Instance & {kind:ContentKind}, InstanceContentItem[]>
  'instances.inspectMod': Rpc<Instance & {name:string}, InstalledModDetail>
  'instances.contentToggle': Rpc<Instance & {kind:ContentKind; name:string; enabled:boolean}, InstanceContentItem>
  'instances.contentDelete': Rpc<Instance & {kind:ContentKind; name:string}, {deleted:boolean; freedBytes:number}>
  'instances.openFolder': Rpc<{id:string; folder?:'saves'}, {opened:string}>
  'java.scan': Rpc<void, JavaRuntime[]>
  'java.download': Rpc<{majorVersion:number}, JavaRuntime>
  'launch.start': Rpc<Instance & {accountId:string; world?:string; server?:string}, {processId:number; instanceId:string}>
  'launch.stop': Rpc<Instance, {stopped:boolean}>
  'crash.analyze': Rpc<Instance & {exitCode?:number}, CrashReport>
  'crash.exportZip': Rpc<Instance & {exitCode?:number; outputPath:string}, {savedPath:string}>
  'news.feed': Rpc<{category:string; forceRefresh:boolean}, {items:NewsItem[]; sourceWarnings:string[]}>
  'terracotta.status': Rpc<void, ServerStatus>
  'terracotta.install': Rpc<void, ServerStatus>
  'terracotta.idle': Rpc<void, ServerStatus>
  'terracotta.host': Rpc<{playerName:string; roomCode?:string}, ServerStatus>
  'terracotta.join': Rpc<{playerName:string; roomCode?:string}, ServerStatus>
  'terracotta.shutdown': Rpc<void, {stopped:boolean}>
  'discover.versions': Rpc<{forceRefresh:boolean}, VersionManifest>
  'discover.search': Rpc<{channel:string; query:string; mcVersion?:string; loader?:string; category?:string; sort:string; limit:number; offset:number}, {items:ResourceItem[]; totalHits:number}>
  'discover.links': Rpc<{projectId:string; slug:string; title:string; channel:string}, ResourceLink[]>
  'discover.installModpack': Rpc<{projectId:string; mcVersion?:string; customName?:string}, Imported>
  'discover.downloadResource': Rpc<Instance & {projectId:string; channel:string}, InstallReport>
  'modpacks.inspect': Rpc<{path:string}, PackInspection>
  'modpacks.import': Rpc<{path:string; customName?:string}, Imported>
  'modpacks.export': Rpc<Instance & {targetFormat:string; outputZipPath:string; packName:string; packVersion:string; author:string; includeSaves:boolean; includeVanillaRuntimeForPersonalBackup:boolean}, ExportResult>
  'shaders.list': Rpc<Instance, {active:string; packs:string[]}>
  'shaders.setActive': Rpc<Named, {active:string}>
  'shaders.syncChinese': Rpc<Named, Inspection>
  'shaders.restoreOriginal': Rpc<Named, Inspection>
  'shaders.inspect': Rpc<Named, Inspection>
  'shaders.saveConfig': Rpc<ShaderEdit, Inspection>
  'shaders.resetConfig': Rpc<ShaderEdit, Inspection>
  'i18n.status': Rpc<void, ModelStatus>
  'i18n.downloadModel': Rpc<void, ModelStatus>
  'i18n.scanInstanceMods': Rpc<Instance & {targetLang?:string; includeResourcePacks?:boolean}, ModLanguage[]>
  'i18n.syncCommunity': Rpc<Instance, {synced:number}>
  'i18n.translateInstanceMods': Rpc<Instance & {name?:string; targetLang?:string; includeResourcePacks?:boolean}, TranslationResult>
  'i18n.translateShader': Rpc<Instance & {name?:string; targetLang?:string}, TranslationResult>
  'i18n.translateMod': Rpc<Instance & {name?:string; targetLang?:string; includeResourcePacks?:boolean}, TranslationResult>
  'i18n.cancel': Rpc<void, {cancelled:boolean}>
  'packUpdate.cancel': Rpc<void, {cancelled:boolean}>
  'packPublish.buildManifest': Rpc<Publish, PublishReport>
  'packPublish.buildDlc': Rpc<Publish, PublishReport>
  'packUpdate.check': Rpc<Instance & {summaryOnly?:boolean}, UpdatePlan | Pick<UpdatePlan,'version'|'currentVersion'|'hasUpdate'>>
  'packUpdate.apply': Rpc<Instance & {fingerprint:string}, EraInstance>
  'packUpdate.featured': Rpc<{forceRefresh:boolean}, FeaturedPackCatalog>
  'packUpdate.bind': Rpc<Instance & {source:string}, EraInstance>
  'packUpdate.unbind': Rpc<Instance, EraInstance>
  'packUpdate.rollback': Rpc<Instance & {backupId:string}, EraInstance>
  'packUpdate.installFromManifest': Rpc<{source:string}, EraInstance>
  'packUpdate.listBackups': Rpc<Instance, Backup[]>
  'dlc.list': Rpc<DlcRequest, DlcOverview>
  'dlc.syncCatalog': Rpc<DlcRequest, DlcOverview>
  'dlc.bindSave': Rpc<DlcRequest, DlcOverview>
  'dlc.enable': Rpc<DlcRequest, DlcOverview>
  'dlc.disable': Rpc<DlcRequest, DlcOverview>
  'dlc.listVault': Rpc<Instance, string[]>
  'maps.featured': Rpc<{forceRefresh:boolean}, {schemaVersion:number; maps:FeaturedMap[]}>
  'maps.searchOnline': Rpc<{query?:string; categoryKey?:string; categoryId?:number; gameVersion?:string; sort?:string; page?:number; pageSize?:number; forceLive?:boolean}, OnlineMapSearchResult>
  'maps.onlineFiles': Rpc<{mapId:number; gameVersion?:string}, OnlineMapFile[]>
  'maps.listInstalled': Rpc<Instance, World[]>
  'maps.importZip': Rpc<Instance & {path:string; name?:string}, World>
  'maps.installFromUrl': Rpc<Instance & {url:string; name?:string; sha256?:string; sizeBytes?:number}, World>
  'maps.backupWorld': Rpc<Instance & {world:string; outputPath:string}, {path:string; sizeBytes:number}>
  'vault.list': Rpc<{kind?:VaultKind|'all'}, VaultItem[]>
  'vault.summary': Rpc<void, VaultSummary>
  'vault.importLocal': Rpc<{kind?:VaultKind; filePath?:string; displayName?:string; sourceUrl?:string}, VaultItem[]>
  'vault.downloadResource': Rpc<{projectId:string; channel:string; title?:string; mcVersion?:string; loader?:string}, VaultItem>
  'vault.installToInstance': Rpc<Instance & {items:VaultDeployRef[]}, VaultDeployReport>
  'vault.installModpack': Rpc<{fileName:string; customName?:string}, Imported>
  'vault.delete': Rpc<{kind:VaultKind; fileName:string}, {deleted:boolean; freedBytes:number}>
  'vault.openFolder': Rpc<{kind?:VaultKind|'all'}, {opened:string}>
}
