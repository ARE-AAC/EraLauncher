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

function browser(nodes) {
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
    getComputedStyle: () => ({}), setTimeout, clearTimeout })
  vm.runInContext(injection, env)
  vm.runInContext(injection, env)
  return {
    queries, handlers, observerCount: () => observers,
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
