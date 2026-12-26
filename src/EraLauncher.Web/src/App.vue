<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { Newspaper, Layers, Sliders, Puzzle } from 'lucide-vue-next'
import { useAppStore } from './stores/appStore'
import TitleBar from './components/TitleBar.vue'
import ModpackModal from './components/ModpackModal.vue'
import AccountModal from './components/AccountModal.vue'
import PlayHubView from './views/PlayHubView.vue'
import InstancesView from './views/InstancesView.vue'
import DiscoverView from './views/DiscoverView.vue'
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
  <div class="h-screen w-screen flex flex-col overflow-hidden bg-[var(--era-bg)] text-[var(--era-text)]">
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

      <PlaceholderFeatureView
        v-else-if="store.nav === 'multiplayer'"
        title="陶瓦 P2P 一键联机（开房 / 加入房间）"
        milestone="Milestone 2"
        description="基于开源 Terracotta（EasyTier P2P 底层）通过本地 HTTP API 集成，免内网穿透、免中继服务器，且与最新版 HMCL / PCL2-CE 跨启动器互通。"
        :highlights="[
          '房主一键开房：自动监听局域网开放端口，生成邀请码一键复制',
          '访客一键入房：粘贴邀请码自动映射本地端口，直连 --quickPlayMultiplayer 秒进世界',
          '严格遵循 AGPL-3.0 豁免条款：独立未修改二进制 + 开源协议显眼署名'
        ]"
      />

      <!-- More & News with Clean Left Secondary Nav -->
      <div v-else-if="store.nav === 'more'" class="h-full flex overflow-hidden era-canvas">
        <aside class="w-[184px] shrink-0 era-sidebar py-4 px-2.5 flex flex-col gap-1">
          <div class="text-[11px] font-semibold text-[var(--era-muted)] px-3 pb-1">资讯与工具</div>
          <button
            @click="store.moreSubTab = 'news'"
            class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
            :style="store.moreSubTab === 'news' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
          ><Newspaper class="w-4 h-4" /> MC 社区资讯</button>
          <button
            @click="store.moreSubTab = 'instances'"
            class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
            :style="store.moreSubTab === 'instances' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
          ><Layers class="w-4 h-4" /> 实例与整合包库</button>
          <button
            @click="store.moreSubTab = 'shaders'"
            class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
            :style="store.moreSubTab === 'shaders' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
          ><Sliders class="w-4 h-4" /> 光影调参台 <span class="ml-auto text-[9px] opacity-60">M2</span></button>
          <button
            @click="store.moreSubTab = 'dlc'"
            class="w-full px-3 py-2.5 rounded-xl text-xs font-semibold flex items-center gap-2.5 transition"
            :style="store.moreSubTab === 'dlc' ? { background: 'var(--era-accent-soft)', color: 'var(--era-accent)' } : {}"
          ><Puzzle class="w-4 h-4" /> 官方 DLC 中心 <span class="ml-auto text-[9px] opacity-60">M4</span></button>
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
            milestone="Milestone 2 & 3"
            description="进游戏前即可直接解析 Iris / Oculus 光影包内的 shaders.properties 与 GLSL 宏选项，支持中文自动翻译与预设一键切换，双向读写 <shader>.zip.txt。"
            :highlights="[
              '完整解析画质预设、分类子菜单、开关、离散枚举与数值滑块',
              '下载光影自动通过 CFPA + 本地 HY-MT1.5-1.8B / OPUS-MT 补全中文说明',
              '带预估显存与帧率开销提示，一键还原默认'
            ]"
          />
          <PlaceholderFeatureView
            v-else
            title="官方 DLC 分级拓展中心（含存档保险库防崩保护）"
            milestone="Milestone 4"
            description="面向创作者多款主题整合包的免费开源 DLC 体系：所有拓展文件物理隔离在 dlc_store/ 中通过硬链接挂载，绝不污染本体更新与本体存档。"
            :highlights="[
              'Tier 1 无损热插拔（剧情/任务/音乐/材质）：随时秒开秒关',
              'Tier 2 兼容拓展：切换前自动在 backups/ 留存快照',
              'Tier 3 重型世界拓展：关闭时自动将绑定存档移入 dlc_vault_saves/ 保险库，从物理层面杜绝进游戏手滑点崩存档'
            ]"
          />
        </div>
      </div>

      <SettingsView v-else-if="store.nav === 'settings'" />

      <!-- Global Task Progress Pill -->
      <div
        v-if="store.taskProgress"
        class="fixed bottom-5 right-6 z-40 glass-panel rounded-xl px-4 py-2.5 w-80 shadow-xl"
      >
        <div class="flex justify-between text-xs font-semibold">
          <span>{{ store.taskProgress.stage }}</span>
          <span>{{ Math.round(store.taskProgress.percent) }}%</span>
        </div>
        <div class="h-1.5 rounded-full mt-2 overflow-hidden" style="background: var(--era-chip-bg);">
          <div class="h-full rounded-full transition-all" :style="{ width: `${store.taskProgress.percent}%`, background: 'var(--era-accent)' }" />
        </div>
        <div v-if="store.taskProgress.detail" class="text-[10px] text-[var(--era-muted)] mt-1 truncate">{{ store.taskProgress.detail }}</div>
      </div>

      <!-- Global Toast -->
      <div
        v-if="store.notice"
        class="fixed top-16 left-1/2 -translate-x-1/2 z-50 px-4 py-2 rounded-xl text-xs font-semibold shadow-2xl border backdrop-blur-md"
        :style="store.notice.type === 'error'
          ? { background: '#fef2f2', borderColor: '#fca5a5', color: '#991b1b' }
          : store.notice.type === 'success'
            ? { background: '#ecfdf5', borderColor: '#6ee7b7', color: '#065f46' }
            : { background: 'var(--era-surface-strong)', borderColor: 'var(--era-border)', color: 'var(--era-text)' }"
      >
        {{ store.notice.text }}
      </div>
    </main>

    <ModpackModal v-if="modpackModalMode" :mode="modpackModalMode" @close="modpackModalMode = null" />
    <AccountModal v-if="showAccounts" @close="showAccounts = false" />
  </div>
</template>
