<script setup lang="ts">
import { Package, ExternalLink, Copy, Check, Power, Languages, ArrowLeft, ShieldCheck } from 'lucide-vue-next'
import { ref } from 'vue'
import { appApi } from '../api/app'
import { bytes } from '../api/packs'
import type { InstalledModDetail } from '../api/contracts'

const props = defineProps<{
  detail: InstalledModDetail | null
  loading: boolean
  busy: boolean
  error: string
}>()

const emit = defineEmits<{
  back: []
  toggle: []
  openLink: []
}>()

const copied = ref(false)

async function copySha1() {
  if (!props.detail?.sha1) return
  try {
    await navigator.clipboard.writeText(props.detail.sha1)
    copied.value = true
    setTimeout(() => { copied.value = false }, 1600)
  } catch {}
}

async function openUrl(url?: string | null) {
  if (!url) return
  await appApi.openExternalUrl({ url }).catch(() => {})
  emit('openLink')
}
</script>

<template>
  <div class="flex-1 overflow-y-auto pr-1 space-y-3.5">
    <div class="flex items-center justify-between gap-2">
      <button class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1" @click="emit('back')">
        <ArrowLeft class="w-3.5 h-3.5" /> 返回模组列表
      </button>
      <button
        v-if="detail"
        class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1"
        :disabled="busy"
        @click="emit('toggle')"
      >
        <Power class="w-3 h-3" />
        <span>{{ detail.enabled ? '禁用此 Mod' : '启用此 Mod' }}</span>
      </button>
    </div>

    <div v-if="loading" class="p-12 text-center" style="color:var(--text-muted)">
      正在解析 Mod JAR 元数据与 Modrinth 信息...
    </div>
    <p v-else-if="error" role="alert" class="p-4 rounded-2xl text-rose-500" style="background:var(--bg-subtle)">
      {{ error }}
    </p>
    <template v-else-if="detail">
      <!-- Header Card -->
      <div class="p-4 rounded-2xl border flex items-start gap-4" style="background:var(--bg-subtle); border-color:var(--border-subtle)">
        <img
          v-if="detail.iconDataUrl"
          :src="detail.iconDataUrl"
          class="w-14 h-14 rounded-2xl object-contain shrink-0 border p-1"
          style="border-color:var(--border-subtle); background:var(--bg-surface)"
          alt="Mod Icon"
        />
        <div
          v-else
          class="w-14 h-14 rounded-2xl flex items-center justify-center shrink-0 border"
          style="border-color:var(--border-subtle); background:var(--bg-surface); color:var(--accent)"
        >
          <Package class="w-7 h-7" />
        </div>

        <div class="min-w-0 flex-1 space-y-1.5">
          <div class="flex items-center gap-2 flex-wrap">
            <h4 class="text-sm font-bold truncate">{{ detail.displayName }}</h4>
            <span v-if="detail.version" class="tag-badge font-mono text-[10px]">v{{ detail.version }}</span>
            <span class="tag-badge text-[10px]" :style="detail.enabled ? { color:'var(--accent)', background:'var(--bg-active)' } : {}">
              {{ detail.enabled ? '已启用' : '已禁用' }}
            </span>
          </div>

          <div class="flex items-center gap-1.5 flex-wrap text-[11px]" style="color:var(--text-muted)">
            <span class="tag-badge text-[10px]">{{ detail.loader }}</span>
            <span v-if="detail.modId" class="tag-badge font-mono text-[10px]">ID: {{ detail.modId }}</span>
            <span class="tag-badge text-[10px] inline-flex items-center gap-1">
              <Languages class="w-3 h-3" />
              {{ detail.hasChineseLang ? `内置简中 (${detail.langKeyCount} 条)` : '未含内置简中' }}
            </span>
            <span>{{ bytes(detail.sizeBytes) }}</span>
          </div>

          <div v-if="detail.authors || detail.license" class="text-[11px] flex items-center gap-3 flex-wrap" style="color:var(--text-secondary)">
            <span v-if="detail.authors">作者：<b>{{ detail.authors }}</b></span>
            <span v-if="detail.license" class="inline-flex items-center gap-1">
              <ShieldCheck class="w-3 h-3 opacity-70" /> 协议：{{ detail.license }}
            </span>
          </div>
        </div>
      </div>

      <!-- Quick Links (opens in built-in auto-translating browser) -->
      <div class="flex items-center gap-2 flex-wrap">
        <button
          v-if="detail.modrinthUrl"
          class="btn-primary px-3.5 py-1.5 text-[11px] flex items-center gap-1.5"
          @click="openUrl(detail.modrinthUrl)"
        >
          <ExternalLink class="w-3.5 h-3.5" /> 在内置浏览器查看 Modrinth 主页
        </button>
        <button
          v-if="detail.homepageUrl"
          class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1.5"
          @click="openUrl(detail.homepageUrl)"
        >
          <ExternalLink class="w-3.5 h-3.5" /> 打开作者主页
        </button>
        <button
          v-if="detail.issueUrl"
          class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1.5"
          @click="openUrl(detail.issueUrl)"
        >
          <ExternalLink class="w-3.5 h-3.5" /> 问题反馈页
        </button>
        <button
          v-if="detail.mcmodSearchUrl"
          class="btn-secondary px-3 py-1.5 text-[11px] flex items-center gap-1.5"
          @click="openUrl(detail.mcmodSearchUrl)"
        >
          <ExternalLink class="w-3.5 h-3.5" /> 搜 MC 百科
        </button>
      </div>

      <!-- Description -->
      <div class="p-4 rounded-2xl border space-y-1.5" style="background:var(--bg-subtle); border-color:var(--border-subtle)">
        <div class="text-[11px] font-semibold" style="color:var(--text-muted)">模组简介（来自 JAR 元数据）</div>
        <div class="text-xs leading-relaxed whitespace-pre-line break-words" style="color:var(--text-secondary)">
          {{ detail.description || '该模组未在 JAR 元数据中填写简介，可点击上方按钮在内置浏览器中查看 Modrinth 或 MC 百科说明。' }}
        </div>
      </div>

      <!-- Dependencies -->
      <div v-if="detail.dependencies.length > 0" class="p-4 rounded-2xl border space-y-2" style="background:var(--bg-subtle); border-color:var(--border-subtle)">
        <div class="text-[11px] font-semibold" style="color:var(--text-muted)">
          声明的依赖关系（{{ detail.dependencies.length }}）
        </div>
        <div class="flex flex-wrap gap-1.5">
          <span
            v-for="dep in detail.dependencies"
            :key="dep.modId"
            class="tag-badge font-mono text-[10px]"
            :style="dep.mandatory ? { color:'var(--accent)', background:'var(--bg-active)' } : {}"
          >
            {{ dep.modId }} {{ dep.versionRange }} {{ dep.mandatory ? '· 必需' : '· 可选' }}
          </span>
        </div>
      </div>

      <!-- File & Checksum -->
      <div class="p-3.5 rounded-2xl border space-y-1.5 text-[11px]" style="background:var(--bg-subtle); border-color:var(--border-subtle); color:var(--text-muted)">
        <div class="font-mono break-all">文件：{{ detail.fileName }}</div>
        <div class="flex items-center justify-between gap-2">
          <span class="font-mono truncate">SHA-1：{{ detail.sha1 }}</span>
          <button class="btn-ghost px-2 py-0.5 text-[10px] flex items-center gap-1 shrink-0" @click="copySha1">
            <Check v-if="copied" class="w-3 h-3 text-emerald-500" />
            <Copy v-else class="w-3 h-3" />
            <span>{{ copied ? '已复制' : '复制' }}</span>
          </button>
        </div>
      </div>
    </template>
  </div>
</template>
