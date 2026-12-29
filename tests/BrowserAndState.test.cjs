// Test actual WebView injection and Vue watchers without network, WebView2 or a new DOM dependency.
const test = require('node:test')
const assert = require('node:assert/strict')
const vm = require('node:vm')
const fs = require('node:fs')
const path = require('node:path')
const web = path.resolve(__dirname, '../src/EraLauncher.Web')
const webRequire = require('node:module').createRequire(path.join(web, 'package.json'))
const { ref, computed, watch, reactive, nextTick } = webRequire('vue')
const ts = webRequire('typescript')
const injection = fs.readFileSync(path.join(web, '../EraLauncher.Host/BrowserTranslateScript.cs'), 'utf8').split('"""')[1]

function element(tagName, value, protectedChild = false) {
  const attrs = new Map()
  const el = {
    tagName, nodeType: 1, isConnected: true, node: { nodeValue: value },
    get innerText() { return this.node.nodeValue },
    getAttribute: key => attrs.get(key) ?? null, setAttribute: (key, val) => attrs.set(key, val),
    hasAttribute: key => attrs.has(key), removeAttribute: key => attrs.delete(key),
    contains: n => n === el.node, querySelector: sel => protectedChild && sel.includes('code'),
    getBoundingClientRect: () => ({ width: 180, height: 30, top: 0, bottom: 30 }), closest: () => null
  }
  el.node.parentElement = el
  return el
}

function browser(nodes, extras = {}) {
  let uiScans = 0
  const queries = []
  const handlers = new Map()
  let observers = 0
  const window = {
    addEventListener(type, fn) {
      if (!handlers.has(type)) handlers.set(type, new Set())
      handlers.get(type).add(fn)
    },
    removeEventListener(type, fn) { handlers.get(type)?.delete(fn) },
    chrome: { webview: { postMessage(text) {
      const msg = JSON.parse(text)
      if (msg.type === 'era-web-translate') queries.push(msg)
    } } }
  }
  const document = {
    body: {},
    createElement(tagName) {
      const attrs = new Map()
      return {
        tagName: tagName.toUpperCase(), style: {}, textContent: '',
        setAttribute: (k, v) => attrs.set(k, v), getAttribute: k => attrs.get(k) ?? null,
        hasAttribute: k => attrs.has(k), remove() {}
      }
    },
    querySelectorAll(selector) {
      if (selector === 'div,span,time') uiScans++
      if (selector === 'div,span,time') return nodes.filter(el => el.tagName === 'DIV' || el.tagName === 'SPAN' || el.tagName === 'TIME')
      if (!selector.startsWith('[')) return nodes.filter(el => el.tagName !== 'DIV' && el.tagName !== 'SPAN' && el.tagName !== 'TIME')
      return nodes.filter(el => el.hasAttribute(selector.slice(1, -1)))
    },
    createTreeWalker(el) {
      let n = el.node
      return { nextNode() { const r = n; n = null; return r } }
    }
  }
  class MutationObserver {
    observe() { if (!this.active) observers++; this.active = true }
    disconnect() { if (this.active) observers--; this.active = false }
  }
  const env = vm.createContext({ document, window, NodeFilter: { SHOW_TEXT: 4 }, MutationObserver,
    getComputedStyle: () => ({}), setTimeout, clearTimeout, ...extras })
  vm.runInContext(injection, env)
  vm.runInContext(injection, env)
  return {
    queries, handlers, scans: () => uiScans, observerCount: () => observers,
    start: (stamp, mode = 'replace') => window.__eraSetWebTranslate('zh-CN', mode, stamp),
    stop: () => window.__eraSetWebTranslate('off', 'replace', ''),
    reply: async (request, text) => {
      window.__eraReceiveTranslation(request.session, request.reqId, [text])
      await new Promise(resolve => setImmediate(resolve))
    }
  }
}

test('WebView injection: outer LI with nested UL translates leading text and inserts before UL', async t => {
  const inserted = []
  const nestedUl = { tagName: 'UL', nodeType: 1, parentNode: null }
  const li = element('LI', 'Flexible Loot Retrieval: Right-click the grave. Quick Restore')
  nestedUl.parentNode = li
  li.childNodes = [
    { nodeType: 1, tagName: 'STRONG', innerText: 'Flexible Loot Retrieval:', hasAttribute: () => false, getAttribute: () => null },
    { nodeType: 3, nodeValue: ' Right-click the grave to open a clean GUI.' },
    nestedUl
  ]
  li.querySelector = sel => sel.includes('ul') ? nestedUl : null
  li.insertBefore = (node, ref) => { inserted.push({ node, ref }) }
  li.appendChild = node => { inserted.push({ node, ref: null }) }
  const ctx = browser([li])
  t.after(ctx.stop)
  ctx.start('nested-1', 'bilingual')
  assert.deepEqual(ctx.queries.map(q => q.texts), [['Flexible Loot Retrieval: Right-click the grave to open a clean GUI.']])
  await ctx.reply(ctx.queries[0], '灵活的战利品获取：右键点击墓碑打开界面。')
  assert.equal(inserted.length, 1)
  assert.equal(inserted[0].ref, nestedUl)
  assert.equal(inserted[0].node.textContent, '灵活的战利品获取：右键点击墓碑打开界面。')
})

test('WebView injection: leaf sidebar div with link translates direct text node without mutating link', async t => {
  const licText = { nodeType: 3, nodeValue: 'Licensed ' }
  const mitLink = { nodeType: 1, tagName: 'A', innerText: 'MIT' }
  const div = element('DIV', 'Licensed MIT')
  div.childNodes = [licText, mitLink]
  div.contains = n => n === licText || n === div.node
  div.querySelector = sel => sel === 'a' ? mitLink : null
  const ctx = browser([div])
  t.after(ctx.stop)
  ctx.start('meta-1', 'bilingual')
  assert.deepEqual(ctx.queries.map(q => q.texts), [['Licensed']])
  await ctx.reply(ctx.queries[0], '开源协议')
  assert.equal(licText.nodeValue, '开源协议 ')
  assert.equal(mitLink.innerText, 'MIT')
  ctx.stop()
  assert.equal(licText.nodeValue, 'Licensed ')
})

test('WebView injection: bilingual mode translates paragraphs with inline code without mutating original text', async t => {
  const appended = []
  const li = element('LI', 'Authenticates players with /register and /login commands.', true)
  li.appendChild = node => { appended.push(node) }
  const ctx = browser([li])
  t.after(ctx.stop)
  ctx.start('bi-1', 'bilingual')
  assert.deepEqual(ctx.queries.map(q => q.texts), [['Authenticates players with /register and /login commands.']])
  await ctx.reply(ctx.queries[0], '使用 /register 和 /login 命令验证玩家。')
  assert.equal(li.innerText, 'Authenticates players with /register and /login commands.')
  assert.equal(appended.length, 1)
  assert.equal(appended[0].textContent, '使用 /register 和 /login 命令验证玩家。')
})

test('WebView injection: delayed batch, protected nodes, repeated install and shutdown', async t => {
  const button = element('BUTTON', '  Read more  ')
  const ctx = browser([button, element('CODE', 'user input'), element('INPUT', 'alias'),
    element('PRE', 'code'), element('TEXTAREA', 'notes'), element('P', 'source', true),
    element('BUTTON', '1,234'), element('BUTTON', 'NeoForge 21.1.268')])
  t.after(ctx.stop)
  ctx.start('old')
  ctx.start('current')
  assert.equal(ctx.handlers.get('pagehide').size, 1)
  assert.equal(ctx.handlers.get('scroll').size, 1)
  assert.equal(ctx.observerCount(), 1)
  assert.deepEqual(ctx.queries.map(q => q.texts), [['Read more'], ['Read more']])
  await ctx.reply(ctx.queries[0], '旧译')
  assert.equal(button.innerText, '  Read more  ')
  await ctx.reply(ctx.queries[1], '继续阅读')
  assert.equal(button.innerText, '  继续阅读  ')
  ctx.stop()
  assert.equal(button.innerText, '  Read more  ')
  assert.equal(ctx.handlers.get('scroll').size, 0)
  assert.equal(ctx.observerCount(), 0)
})

test('WebView injection: never overwrite a page edit before or after a reply', async t => {
  const el = element('P', 'Welcome')
  const ctx = browser([el])
  t.after(ctx.stop)
  ctx.start('one')
  el.node.nodeValue = 'Page change'
  await ctx.reply(ctx.queries[0], '旧文本')
  assert.equal(el.innerText, 'Page change')
  ctx.start('two')
  await ctx.reply(ctx.queries[1], '当前页')
  assert.equal(el.innerText, '当前页')
  el.node.nodeValue = 'Updated by site'
  el.setAttribute('title', 'New title')
  ctx.stop()
  assert.equal(el.innerText, 'Updated by site')
  assert.equal(el.getAttribute('title'), 'New title')
})

// Keep Vue's real reactive scheduling and production methods. Stub the host RPC and lifecycle only.
function script(relative, bindings, expose) {
  let code = fs.readFileSync(path.join(web, 'src', relative), 'utf8')
  if (relative.endsWith('.vue')) code = code.split('<script setup lang="ts">')[1].split('</script>')[0]
  const js = ts.transpileModule(code, {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS }
  }).outputText
  const context = vm.createContext({ exports: {}, require: () => ({ ref, computed, watch, ...bindings }),
    defineEmits: () => () => {}, ...bindings })
  vm.runInContext(js, context)
  return vm.runInContext('({' + expose + '})', context)
}

test('KeepAlive: delayed 1.21.1 NeoForge search cannot replace 1.20.1 Fabric results or trigger install', async () => {
  const store = reactive({ downloadChannel: 'mod', activeInstance: { id: 'a', mcVersion: '1.21.1', loaderType: 'NeoForge' } })
  const jobs = []
  const downloads = []
  let activate, deactivate
  const page = script('components/discover/ResourceSearchChannel.vue', {
    useAppStore: () => store, onActivated: fn => { activate = fn }, onDeactivated: fn => { deactivate = fn },
    onBeforeUnmount: () => {}, discoverApi: { search: args => new Promise(resolve => jobs.push({ args, resolve })) }
  }, 'items,detail,download')
  page.detail.value = { close() {}, downloadToActiveInstance: item => downloads.push(item.id) }
  activate()
  assert.equal(jobs[0].args.loader, 'neoforge')
  deactivate()
  store.activeInstance = { id: 'b', mcVersion: '1.20.1', loaderType: 'Fabric' }
  assert.equal(jobs.length, 1)
  activate()
  assert.equal(jobs[1].args.mcVersion, '1.20.1')
  assert.equal(jobs[1].args.loader, 'fabric')
  const old = { id: 'old' }
  jobs[1].resolve({ items: [{ id: 'new' }] })
  await nextTick()
  jobs[0].resolve({ items: [old] })
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(page.items.value[0].id, 'new')
  page.download(old)
  page.download(page.items.value[0])
  assert.deepEqual(downloads, ['new'])
})

test('Account change: only the latest skin refresh may write the preview', async () => {
  const requests = []
  const { useInstanceState } = script('stores/instanceStore.ts', {
    bridge: { isHostAvailable: true },
    skinsApi: { getDataUrl: () => new Promise(resolve => requests.push(resolve)) }
  }, 'useInstanceState')
  const cfg = ref({ activeAccountId: 'a' })
  const state = useInstanceState(cfg, async () => {}, () => {})
  state.accounts.value = [{ id: 'a' }, { id: 'b' }]
  const old = state.refreshSkin()
  cfg.value.activeAccountId = 'b'
  const current = state.refreshSkin()
  requests[1]({ dataUrl: 'new' })
  await current
  requests[0]({ dataUrl: 'stale' })
  await old
  assert.equal(state.activeSkinDataUrl.value, 'new')
})

test('WebView: scroll does not rescan the sidebar and a moved direct node is never overwritten', async t => {
  const host = element('DIV', 'Published today')
  const direct = { nodeType: 3, nodeValue: 'Published today', parentElement: host }
  host.childNodes = [direct]
  host.contains = n => n === direct
  host.querySelector = sel => sel === 'a' ? {} : null
  const ctx = browser([host])
  t.after(ctx.stop)
  ctx.start('old')
  direct.parentElement = element('SPAN', '')
  await ctx.reply(ctx.queries[0], '旧文本')
  assert.equal(direct.nodeValue, 'Published today')
  for (let i = 0; i < 50; i++) for (const scroll of ctx.handlers.get('scroll')) scroll()
  await new Promise(resolve => setTimeout(resolve, 300))
  assert.equal(ctx.scans(), 1)
})

test('WebView: a replaced nested list cannot receive a reply for its predecessor', async t => {
  const li = element('LI', 'Published today with sources')
  const title = { nodeType: 3, nodeValue: li.innerText }
  li.childNodes = [title, { nodeType: 1, tagName: 'UL', parentNode: li }]
  let inserted = 0
  li.appendChild = li.insertBefore = () => inserted++
  const ctx = browser([li])
  t.after(ctx.stop)
  ctx.start('first')
  li.childNodes[1] = { nodeType: 1, tagName: 'OL', parentNode: li }
  await ctx.reply(ctx.queries[0], '延迟旧回复')
  assert.equal(inserted, 0)
  assert.equal(li.innerText, 'Published today with sources')
})

test('Vault: a partial deployment never conceals creation or resets a later instance switch', async () => {
  const notices = []
  let reloads = 0
  const store = { activeInstance: { id: 'original' },
    reloadInstances: async () => { reloads++ },
    setActiveInstance: async id => { store.activeInstance = { id } },
    showNotice: (message, kind) => notices.push({ message, kind }) }
  let resolve
  const { finishCreation } = script('components/vault/finishCreation.ts', {
    vaultApi: { installToInstance: () => new Promise(done => { resolve = done }) },
    t: (key, args) => key + ':' + args.name + ':' + args.count
  }, 'finishCreation')
  const task = finishCreation({ id: 'new', name: 'Pack' }, [{ kind: 'map', fileName: 'a.zip' }], store, store.activeInstance.id)
  store.activeInstance = { id: 'other' }
  resolve({ installedCount: 1, errors: ['conflict'] })
  await task
  assert.equal(store.activeInstance.id, 'other')
  assert.equal(reloads, 1)
  assert.deepEqual(notices, [{ message: 'audit.created:Pack:1 · conflict', kind: 'error' }])
})

test('Vault picker: late mod list cannot replace a newer map list', async () => {
  const props = reactive({ fixedKind: 'mod', modelValue: [] })
  const jobs = []
  const picker = script('components/vault/VaultPickerSection.vue', {
    defineProps: () => props, defineExpose() {}, onMounted: fn => fn(),
    vaultApi: { list: () => new Promise(done => jobs.push(done)) }
  }, 'items,loading')
  props.fixedKind = 'map'
  await nextTick()
  jobs[1]([{ kind: 'map' }])
  await nextTick()
  jobs[0]([{ kind: 'mod' }])
  await new Promise(done => setImmediate(done))
  assert.equal(picker.items.value[0].kind, 'map')
  assert.equal(picker.loading.value, false)
})

test('WebView: viewport observer schedules visible nodes and disconnects on shutdown', async t => {
  let show
  const observed = new Set()
  class IntersectionObserver {
    constructor(cb) { show = cb }
    observe(node) { observed.add(node) }
    disconnect() { observed.clear() }
  }
  const nodes = Array.from({ length: 1000 }, (_, id) => element('P', 'Test paragraph ' + id))
  nodes[17].matches = () => true
  const ctx = browser(nodes, { IntersectionObserver })
  t.after(ctx.stop)
  ctx.start('long')
  assert.equal(observed.size, 1000)
  show([{ target: nodes[17], isIntersecting: true }])
  await new Promise(resolve => setTimeout(resolve, 210))
  assert.deepEqual(ctx.queries.map(q => q.texts), [['Test paragraph 17']])
  await ctx.reply(ctx.queries[0], '第十七段')
  ctx.stop()
  assert.equal(observed.size, 0)
  assert.equal(nodes[17].innerText, 'Test paragraph 17')
})

test('Native picker: changing language updates both the title and filter without changing the mask', async () => {
  let locale = 'en-US'
  const seen = []
  const page = script('components/settings/TranslationSettings.vue', {
    useAppStore: () => ({}), onMounted: () => {},
    t(key, params) {
      const dict = webRequire('./src/i18n/locales/' + locale + '.json')
      return dict[key].replace('{name}', params?.name ?? '')
    },
    dialogApi: { pickFile: async args => { seen.push([args.title, args.filter]); return { path: null } } }
  }, 'choose,fields')
  await page.choose(page.fields[0], false)
  locale = 'zh-TW'
  await page.choose(page.fields[1], false)
  locale = 'zh-CN'
  await page.choose(page.fields[0], false)
  assert.deepEqual(seen, [
    ['Choose GGUF model', 'GGUF model|*.gguf'],
    ['選擇 llama.cpp 引擎', 'llama.cpp 引擎|llama-server.exe'],
    ['选择 GGUF 模型', 'GGUF 模型|*.gguf']
  ])
})

test('WebView: viewport observer skips empty layout div wrappers and observes only direct-text leaf divs', async t => {
  const observed = new Set()
  class IntersectionObserver {
    observe(node) { observed.add(node) }
    disconnect() { observed.clear() }
  }
  const emptyDivs = Array.from({ length: 50 }, () => {
    const d = element('DIV', '')
    d.childNodes = [{ nodeType: 1, tagName: 'SPAN' }]
    return d
  })
  const leafDiv = element('DIV', 'Published 8 months ago')
  leafDiv.childNodes = [{ nodeType: 3, nodeValue: 'Published 8 months ago', parentElement: leafDiv }]
  const para = element('P', 'Real content paragraph.')
  const ctx = browser([...emptyDivs, leafDiv, para], { IntersectionObserver })
  t.after(ctx.stop)
  ctx.start('leaf-only')
  assert.equal(observed.size, 2)
  assert.equal(observed.has(leafDiv), true)
  assert.equal(observed.has(para), true)
})

test('Vault saveToVault: respects explicit search loader/version instead of forcing active instance loader', async () => {
  const calls = []
  const store = reactive({
    activeInstance: { id: 'neo', mcVersion: '1.21.1', loaderType: 'NeoForge' },
    taskProgress: null,
    showNotice() {}
  })
  const props = reactive({ mcVersion: '1.20.1', loader: 'fabric' })
  const modal = script('components/discover/ResourceDetailModal.vue', {
    useAppStore: () => store,
    defineProps: () => props,
    defineExpose() {},
    vaultApi: { downloadResource: async args => { calls.push(args); return { displayName: 'Sodium', fileName: 'sodium.jar' } } },
    t: key => key
  }, 'saveToVault')
  await modal.saveToVault({ projectId: 'sodium', channel: 'mod', title: 'Sodium' })
  props.mcVersion = ''
  props.loader = 'all'
  await modal.saveToVault({ projectId: 'iris', channel: 'mod', title: 'Iris' })
  assert.deepEqual(calls.map(c => ({ mcVersion: c.mcVersion, loader: c.loader })), [
    { mcVersion: '1.20.1', loader: 'fabric' },
    { mcVersion: undefined, loader: undefined }
  ])
})
