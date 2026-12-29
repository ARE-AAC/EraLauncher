<script setup lang="ts">
import { t } from '../i18n'
import { onMounted, ref } from 'vue'
import { X, Trash2, ShieldAlert, Archive, HardDrive, FolderMinus } from 'lucide-vue-next'
import { errorMessage } from '../api/bridge'
import { dialogApi } from '../api/app'
import { instancesApi } from '../api/instances'
import { bytes } from '../api/packs'
import type { InstanceStorageSummary } from '../api/contracts'
import type { EraInstance } from '../stores/models'
import { useAppStore } from '../stores/appStore'

const props = defineProps<{ instance: EraInstance }>()
const emit = defineEmits<{ close: []; uninstalled: [] }>()
const store = useAppStore()

const loading = ref(true)
const busy = ref(false)
const error = ref('')
const summary = ref<InstanceStorageSummary | null>(null)
const mode = ref<'index' | 'disk'>(props.instance.isExternalManaged ? 'index' : 'index')
const backupSaves = ref(true)

onMounted(async () => {
  try {
    summary.value = await instancesApi.inspectStorage({ id: props.instance.id })
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    loading.value = false
  }
})

async function confirmUninstall() {
  busy.value = true
  error.value = ''
  try {
    const deleteDisk = mode.value === 'disk' && !props.instance.isExternalManaged
    let backupPath: string | null = null

    if (deleteDisk && backupSaves.value && (summary.value?.worldCount ?? 0) > 0) {
      const safeName = props.instance.name.replace(/[\\/:*?"<>|]/g, '_')
      const pick = await dialogApi.saveFile({
        title: t('dialog.saves'),
        defaultName: `${safeName}-saves-backup.zip`,
        filter: t('dialog.savesZip') + '|*.zip'
      })
      if (!pick.path) {
        busy.value = false
        return
      }
      backupPath = pick.path
    }

    const res = await instancesApi.uninstall({
      id: props.instance.id,
      deleteDiskFiles: deleteDisk,
      backupSavesPath: backupPath
    })
    await store.reloadInstances()

    if (res.removedFromDisk) {
      const savedNote = res.savesBackupPath ? '（存档已备份）' : ''
      store.showNotice(`已彻底卸载「${props.instance.name}」，释放 ${bytes(res.freedBytes)}${savedNote}`, 'success')
    } else {
      store.showNotice(
        props.instance.isExternalManaged ? '已取消纳管（保留磁盘原目录）' : `已将「${props.instance.name}」移出列表`,
        'info'
      )
    }
    emit('uninstalled')
    emit('close')
  } catch (e) {
    error.value = errorMessage(e) || '卸载失败'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <Teleport to="body">
    <div class="fixed inset-0 z-[92] bg-black/40 backdrop-blur-sm flex items-center justify-center p-6" @click.self="!busy && emit('close')">
      <section role="dialog" aria-modal="true" aria-label="卸载或移除整合包实例" class="popover-panel w-[560px] max-h-[86vh] overflow-auto p-6 space-y-4 text-xs" style="color:var(--text-primary)">
        <div class="flex items-center gap-3">
          <div class="w-10 h-10 rounded-2xl flex items-center justify-center shrink-0 bg-rose-500/12 text-rose-500">
            <Trash2 class="w-5 h-5" />
          </div>
          <div class="flex-1 min-w-0">
            <h3 class="text-base font-bold truncate">移除或卸载「{{ instance.name }}」</h3>
            <p class="mt-0.5 truncate font-mono text-[11px]" style="color:var(--text-muted)" :title="instance.gameDir">{{ instance.gameDir }}</p>
          </div>
          <button class="btn-ghost p-2" :disabled="busy" aria-label="关闭" @click="emit('close')"><X class="w-4 h-4" /></button>
        </div>

        <div v-if="loading" class="rounded-2xl p-4 text-center" style="background:var(--bg-subtle); color:var(--text-muted)">
          正在统计实例磁盘占用与存档信息...
        </div>

        <div v-else-if="summary" class="grid grid-cols-4 gap-2.5">
          <div class="rounded-2xl p-3" style="background:var(--bg-subtle)">
            <div class="text-[11px]" style="color:var(--text-muted)">总占用</div>
            <div class="font-bold text-sm mt-0.5">{{ bytes(summary.totalBytes) }}</div>
          </div>
          <div class="rounded-2xl p-3" style="background:var(--bg-subtle)">
            <div class="text-[11px]" style="color:var(--text-muted)">Mod 模组</div>
            <div class="font-bold text-sm mt-0.5">{{ summary.modCount }} 项 · {{ bytes(summary.modsBytes) }}</div>
          </div>
          <div class="rounded-2xl p-3" style="background:var(--bg-subtle)">
            <div class="text-[11px]" style="color:var(--text-muted)">世界存档</div>
            <div class="font-bold text-sm mt-0.5">{{ summary.worldCount }} 个 · {{ bytes(summary.savesBytes) }}</div>
          </div>
          <div class="rounded-2xl p-3" style="background:var(--bg-subtle)">
            <div class="text-[11px]" style="color:var(--text-muted)">光影 / 资源</div>
            <div class="font-bold text-sm mt-0.5">{{ summary.shaderCount }} / {{ summary.resourcePackCount }}</div>
          </div>
        </div>

        <div class="space-y-2.5">
          <button
            type="button"
            class="w-full text-left p-4 rounded-2xl border transition flex items-start gap-3"
            :style="mode === 'index'
              ? { borderColor: 'var(--accent)', background: 'var(--bg-active)' }
              : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            @click="mode = 'index'"
          >
            <FolderMinus class="w-4 h-4 mt-0.5 shrink-0" style="color:var(--accent)" />
            <div class="space-y-0.5">
              <div class="font-semibold text-xs">{{ instance.isExternalManaged ? '取消纳管（保留原目录）' : '仅从启动器列表移出' }}</div>
              <div class="text-[11px]" style="color:var(--text-muted)">不删除硬盘里的任何 Mod、配置或存档文件，日后随时可重新导入或纳管。</div>
            </div>
          </button>

          <button
            type="button"
            :disabled="instance.isExternalManaged"
            class="w-full text-left p-4 rounded-2xl border transition flex items-start gap-3 disabled:opacity-50 disabled:cursor-not-allowed"
            :style="mode === 'disk'
              ? { borderColor: '#f43f5e', background: 'rgba(244,63,94,0.08)' }
              : { borderColor: 'var(--border-subtle)', background: 'var(--bg-subtle)' }"
            @click="!instance.isExternalManaged && (mode = 'disk')"
          >
            <HardDrive class="w-4 h-4 mt-0.5 shrink-0 text-rose-500" />
            <div class="space-y-0.5">
              <div class="font-semibold text-xs text-rose-500">彻底卸载整合包并删除磁盘文件</div>
              <div v-if="instance.isExternalManaged" class="text-[11px]" style="color:var(--text-muted)">
                该实例属于外部纳管目录，受安全防误删保护，不支持由启动器直接删盘（请在资源管理器手动管理）。
              </div>
              <div v-else class="text-[11px]" style="color:var(--text-muted)">
                永久删除此托管实例目录及其全部 Mod、配置、光影与资源包，立即释放约 {{ bytes(summary?.totalBytes ?? 0) }} 磁盘空间。
              </div>
            </div>
          </button>
        </div>

        <label
          v-if="mode === 'disk' && !instance.isExternalManaged && (summary?.worldCount ?? 0) > 0"
          class="flex items-center justify-between p-3.5 rounded-2xl border cursor-pointer"
          style="background:var(--bg-subtle); border-color:var(--border-subtle)"
        >
          <div class="flex items-center gap-2.5">
            <Archive class="w-4 h-4 shrink-0" style="color:var(--accent)" />
            <div>
              <div class="font-semibold text-xs">卸载前先导出全部 {{ summary?.worldCount }} 个世界存档为 ZIP</div>
              <div class="text-[11px]" style="color:var(--text-muted)">自动跳过锁文件与链接，备份成功后才执行删除</div>
            </div>
          </div>
          <input type="checkbox" v-model="backupSaves" class="w-4 h-4 accent-[var(--accent)]" />
        </label>

        <div v-if="mode === 'disk' && !instance.isExternalManaged" class="flex items-center gap-2 px-3.5 py-2.5 rounded-xl bg-rose-500/10 text-rose-500 text-[11px]">
          <ShieldAlert class="w-4 h-4 shrink-0" />
          <span>彻底卸载不可撤销，请确保游戏已关闭且重要存档已备份。</span>
        </div>

        <p v-if="error" role="alert" class="text-rose-500">{{ error }}</p>

        <div class="flex items-center justify-end gap-2 pt-1">
          <button class="btn-secondary px-4 py-2" :disabled="busy" @click="emit('close')">取消</button>
          <button
            class="px-5 py-2 rounded-full font-semibold transition flex items-center gap-1.5 text-white disabled:opacity-50"
            :class="mode === 'disk' ? 'bg-rose-500 hover:bg-rose-600' : 'btn-primary'"
            :disabled="busy || loading"
            @click="confirmUninstall"
          >
            <Trash2 class="w-3.5 h-3.5" />
            <span>{{ busy ? '正在处理...' : mode === 'disk' ? '确认彻底卸载' : '确认移出列表' }}</span>
          </button>
        </div>
      </section>
    </div>
  </Teleport>
</template>
