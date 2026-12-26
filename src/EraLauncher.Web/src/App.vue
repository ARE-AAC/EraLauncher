<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { Newspaper, Layers, Sliders, Puzzle } from 'lucide-vue-next'
import { useAppStore } from './stores/appStore'
import TitleBar from './components/TitleBar.vue'
import ModpackModal from './components/ModpackModal.vue'
import AccountModal from './components/AccountModal.vue'
import CrashAnalyzerModal from './components/CrashAnalyzerModal.vue'
import PlayHubView from './views/PlayHubView.vue'
import InstancesView from './views/InstancesView.vue'
import DiscoverView from './views/DiscoverView.vue'
import MultiplayerView from './views/MultiplayerView.vue'
import NewsView from './views/NewsView.vue'
import PlaceholderFeatureView from './views/PlaceholderFeatureView.vue'
import SettingsView from './views/SettingsView.vue'

const store = useAppStore()
const modpackModalMode = ref<'import' | 'export' | null>(null)
const showAccounts = ref(false)

onMounted(() => {
  store.init()
})
</script>

<template>
  <div class="h-screen w-screen flex flex-col overflow-hidden" style="background: var(--bg-app); color: var(--text-primary);">
    <TitleBar />

    <main class="flex-1 overflow-hidden relative">
      <PlayHubView
        v-if="store.nav === 'play'"
        @open-accounts="showAccounts = true"
        @open-import="modpackModalMode = 'import'"
        @open-export="modpackModalMode = 'export'"
      />

      <DiscoverView
        v-else-if="store.nav === 'download'"
        @open-import="modpackModalMode = 'import'"
      />

      <MultiplayerView v-else-if="store.nav === 'multiplayer'" />

      <!-- More & News with Clean Left Secondary Nav -->
      <div v-else-if="store.nav === 'more'" class="h-full flex overflow-hidden">
        <aside
          class="w-[180px] shrink-0 py-3.5 px-2.5 flex flex-col gap-0.5 border-r"
          style="background: var(--bg-surface); border-color: var(--border-subtle);"
        >
          <div class="text-[11px] font-semibold px-2.5 pb-1.5" style="color: var(--text-muted);">资讯与工具</div>
          <button
            v-for="item in [
              { id: 'news', label: 'MC 社区资讯', icon: Newspaper },
              { id: 'instances', label: '实例与整合包库', icon: Layers },
              { id: 'shaders', label: '光影调参台', icon: Sliders, badge: 'M3' },
              { id: 'dlc', label: '官方 DLC 中心', icon: Puzzle, badge: 'M4' }
            ]"
            :key="item.id"
            @click="store.moreSubTab = item.id as any"
            class="w-full px-2.5 py-2 rounded-md text-xs font-medium flex items-center gap-2 transition"
            :style="store.moreSubTab === item.id
              ? { background: 'var(--bg-active)', color: 'var(--accent)', fontWeight: 600 }
              : { color: 'var(--text-secondary)' }"
          >
            <component :is="item.icon" class="w-3.5 h-3.5 shrink-0" />
            <span class="truncate">{{ item.label }}</span>
            <span v-if="item.badge" class="ml-auto text-[10px] font-mono opacity-60">{{ item.badge }}</span>
          </button>
        </aside>

        <div class="flex-1 overflow-hidden">
          <NewsView v-if="store.moreSubTab === 'news'" />
          <InstancesView
            v-else-if="store.moreSubTab === 'instances'"
            @open-import="modpackModalMode = 'import'"
            @open-export="modpackModalMode = 'export'"
          />
          <PlaceholderFeatureView
            v-else-if="store.moreSubTab === 'shaders'"
            title="光影启动前可视化调参工作台"
            milestone="Milestone 3"
            description="进游戏前直接解析 Iris / Oculus 光影包内的 shaders.properties 与 GLSL 宏选项，支持中文自动翻译与预设一键切换，双向读写 <shader>.zip.txt。"
            :highlights="[
              '完整解析画质预设、分类子菜单、开关、离散枚举与数值滑块',
              '下载光影自动通过 CFPA 与本地模型补全中文说明',
              '带预估显存与帧率开销提示，一键还原默认'
            ]"
          />
          <PlaceholderFeatureView
            v-else
            title="官方 DLC 分级拓展中心（含存档保险库）"
            milestone="Milestone 4"
            description="面向多款主题整合包的免费开源 DLC 体系：所有拓展文件物理隔离在 dlc_store/ 中通过硬链接挂载，不污染本体更新与本体存档。"
            :highlights="[
              'Tier 1 无损热插拔（剧情/任务/音乐/材质）：随时开关',
              'Tier 2 兼容拓展：切换前自动在 backups/ 留存快照',
              'Tier 3 重型世界拓展：关闭时自动将绑定存档移入 dlc_vault_saves/ 保险库，防止误点损坏存档'
            ]"
          />
        </div>
      </div>

      <SettingsView v-else-if="store.nav === 'settings'" />

      <!-- Global Task Progress Pill -->
      <div
        v-if="store.taskProgress"
        class="fixed bottom-4 right-5 z-40 popover-panel px-4 py-2.5 w-80"
      >
        <div class="flex justify-between text-xs font-medium">
          <span class="truncate">{{ store.taskProgress.stage }}</span>
          <span class="font-mono ml-2">{{ Math.round(store.taskProgress.percent) }}%</span>
        </div>
        <div class="h-1.5 rounded-full mt-2 overflow-hidden" style="background: var(--bg-subtle);">
          <div class="h-full rounded-full transition-all" :style="{ width: `${store.taskProgress.percent}%`, background: 'var(--accent)' }" />
        </div>
        <div v-if="store.taskProgress.detail" class="text-[11px] mt-1 truncate" style="color: var(--text-muted);">{{ store.taskProgress.detail }}</div>
      </div>

      <!-- Global Toast -->
      <div
        v-if="store.notice"
        class="fixed top-14 left-1/2 -translate-x-1/2 z-50 px-4 py-2 rounded-lg text-xs font-medium border shadow-lg"
        :style="store.notice.type === 'error'
          ? { background: '#fef2f2', borderColor: '#fca5a5', color: '#991b1b' }
          : store.notice.type === 'success'
            ? { background: '#ecfdf5', borderColor: '#6ee7b7', color: '#065f46' }
            : { background: 'var(--bg-surface)', borderColor: 'var(--border-strong)', color: 'var(--text-primary)' }"
      >
        {{ store.notice.text }}
      </div>
    </main>

    <ModpackModal v-if="modpackModalMode" :mode="modpackModalMode" @close="modpackModalMode = null" />
    <AccountModal v-if="showAccounts" @close="showAccounts = false" />
    <CrashAnalyzerModal
      v-if="store.activeCrashReport"
      :report="store.activeCrashReport"
      @close="store.activeCrashReport = null"
    />
  </div>
</template>
