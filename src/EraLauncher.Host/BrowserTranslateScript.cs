namespace EraLauncher.Host;
internal static class BrowserTranslateScript
{
    internal const string InstallScript = """
        (() => {
          if (window.__eraWebTrInstalled) return;
          window.__eraWebTrInstalled = true;
          const SKIP_TAGS = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','KBD','SAMP','SVG','MATH','CANVAS','TEXTAREA','INPUT','SELECT','OPTION','IFRAME']);
          const NESTED_BLOCK_TAGS = new Set(['H1','H2','H3','H4','H5','H6','P','LI','TD','TH','BLOCKQUOTE','UL','OL','TABLE','PRE','FIGCAPTION','SUMMARY','DT','DD','DIV','SECTION','ARTICLE']);
          const BLOCK_SELECTOR = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,figcaption,summary,dt,dd';
          const INLINE_SELECTOR = 'a,button,label';
          const TARGET_SELECTOR = BLOCK_SELECTOR + ',' + INLINE_SELECTOR;
          const NESTED_BLOCK = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,ul,ol,table,pre,figcaption,summary,dt,dd';
          const LEAF_UI_GUARD = NESTED_BLOCK + ',div,section,article,nav,header,footer,aside,main,form,button,label,code,kbd,samp,input,textarea,select,option';
          const COMPACT_ANCESTOR = 'header,nav,footer,[role="navigation"],[role="menu"],[role="menubar"],[role="tablist"],[role="tab"],[role="menuitem"],button,th,summary,label';
          const COMPACT_CLASS_RE = /\b(nav|navbar|header|menu|dropdown|popover|tab|tabs|tablist|breadcrumb|badge|pill|chip|btn|button|toolbar|topbar|sidebar)\b/i;
          const PROTECTED_CONTENT = 'code,pre,kbd,samp,input,textarea,select,option,script,style,svg,math,[contenteditable],[translate=no],[aria-hidden=true]';
          const INTERACTIVE_OR_CODE = 'a,button,code,kbd,samp,pre,input,textarea,select,option';
          const HARD_FORM_OR_EDIT = 'input,textarea,select,option,form,[contenteditable]';
          const PROSE_WRAPPER_TAGS = new Set(['MAIN','ARTICLE','BLOCKQUOTE','UL','OL','LI','SECTION','TD','DD']);
          const pending = new Map();
          const savedTextNodes = new Map();
          let seq = 0;
          let session = '';
          let activeTarget = 'off';
          let activeMode = 'bilingual';
          let running = false;
          let rerunRequested = false;
          let debounceTimer = null;
          function notifyBusy(isBusy) {
            try { window.chrome.webview.postMessage(JSON.stringify({ type: 'era-web-translate-status', session, busy: isBusy })); } catch {}
          }
          function restoreElementText(el) {
            const saved = savedTextNodes.get(el);
            if (saved) {
              for (const entry of saved) {
                if (el.contains(entry.node) && entry.parent === entry.node.parentElement && entry.node.nodeValue === entry.applied) entry.node.nodeValue = entry.orig;
              }
              savedTextNodes.delete(el);
            }
            if (el.hasAttribute('data-era-tr-title-added')) {
              if (el.getAttribute('title') === el.getAttribute('data-era-tr-orig')) el.removeAttribute('title');
              el.removeAttribute('data-era-tr-title-added');
            }
            el.removeAttribute('data-era-tr-orig');
            el.removeAttribute('data-era-tr-done');
          }
          function clearTranslations() {
            document.querySelectorAll('[data-era-tr-node="1"]').forEach(el => el.remove());
            for (const el of Array.from(savedTextNodes.keys())) restoreElementText(el);
            document.querySelectorAll('[data-era-tr-orig]').forEach(el => restoreElementText(el));
            savedTextNodes.clear();
            document.querySelectorAll('[data-era-tr-done]').forEach(el => el.removeAttribute('data-era-tr-done'));
          }
          function isSkipped(el) {
            let cur = el;
            while (cur && cur.nodeType === 1) {
              if (cur.isContentEditable || cur.translate === false ||
                  SKIP_TAGS.has(cur.tagName.toUpperCase())) return true;
              if (cur.hasAttribute('data-era-tr-node')) return true;
              if (cur.getAttribute('aria-hidden') === 'true') return true;
              cur = cur.parentElement;
            }
            return false;
          }
          function isVisible(el) {
            const rect = el.getBoundingClientRect();
            if (rect.width < 2 || rect.height < 2) return false;
            const cs = getComputedStyle(el);
            if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity || '1') < 0.05) return false;
            let cur = el.parentElement;
            for (let depth = 0; cur && depth < 6; depth++, cur = cur.parentElement) {
              const pcs = getComputedStyle(cur);
              if (pcs.display === 'none' || pcs.visibility === 'hidden' || parseFloat(pcs.opacity || '1') < 0.05) return false;
              if ((pcs.overflow === 'hidden' || pcs.overflowY === 'hidden' || pcs.overflow === 'clip') && cur.getBoundingClientRect().height < 2) {
                return false;
              }
            }
            return true;
          }
          function isConstrainedBox(el) {
            const cs = getComputedStyle(el);
            if (cs.whiteSpace === 'nowrap') return true;
            const clamp = parseInt(cs.webkitLineClamp || cs.lineClamp || '', 10);
            if (Number.isFinite(clamp) && clamp > 0) return true;
            const maxH = parseFloat(cs.maxHeight);
            if (Number.isFinite(maxH) && maxH > 0 && maxH <= 96) return true;
            const h = el.getBoundingClientRect().height;
            if ((cs.overflow === 'hidden' || cs.overflowY === 'hidden' || cs.overflow === 'clip' || cs.overflowY === 'clip') && h > 0 && h <= 52) {
              return true;
            }
            if (h > 0 && h <= 46 && (cs.display === 'flex' || cs.display === 'inline-flex' || cs.display === 'grid' || cs.display === 'inline-block')) {
              return true;
            }
            return false;
          }
          function isProseWrapper(el) {
            if (!el) return false;
            if (PROSE_WRAPPER_TAGS.has(el.tagName)) return true;
            return typeof el.className === 'string' && /\b(markdown|prose|callout|admonition)\b/i.test(el.className);
          }
          function canUseBilingualBlock(el, text) {
            const inMain = !!el.closest('main, article, .markdown-body, [role="main"]');
            const isHeading = /^H[1-3]$/.test(el.tagName);
            if (el.closest(COMPACT_ANCESTOR)) return false;
            if (el.tagName === 'A' && !isHeading) return false;
            if (isConstrainedBox(el)) return false;
            const p = el.parentElement;
            if (p) {
              if (!isProseWrapper(p) && isConstrainedBox(p)) return false;
              if (typeof p.className === 'string' && COMPACT_CLASS_RE.test(p.className) && !isHeading) return false;
              const p2 = p.parentElement;
              if (p2 && typeof p2.className === 'string' && /\b(dropdown|menu|tablist|navbar)\b/i.test(p2.className)) return false;
            }
            if (typeof el.className === 'string' && COMPACT_CLASS_RE.test(el.className) && !isHeading) return false;
            if (text.length < 12 && !(inMain && isHeading)) return false;
            return /^(P|LI|BLOCKQUOTE|FIGCAPTION|DD|TD|H[1-4])$/.test(el.tagName);
          }
          function isArticleBlockTag(tag) {
            return /^(H[1-6]|P|LI|TD|TH|BLOCKQUOTE|FIGCAPTION|SUMMARY|DT|DD)$/.test(tag);
          }
          function findNestedListSplit(el) {
            if (el.tagName !== 'LI' || !el.childNodes || !el.childNodes.length) return null;
            for (const child of el.childNodes) {
              if (child.nodeType !== 1) continue;
              const tag = (child.tagName || '').toUpperCase();
              if (tag === 'UL' || tag === 'OL') return child;
              if (NESTED_BLOCK_TAGS.has(tag)) return null;
            }
            return null;
          }
          function extractText(el, stopNode) {
            if (!stopNode) return (el.innerText || '').trim().replace(/\s+/g, ' ');
            let buf = '';
            for (const child of (el.childNodes || [])) {
              if (child === stopNode) break;
              if (child.nodeType === 3) {
                buf += child.nodeValue || '';
              } else if (child.nodeType === 1) {
                const tag = (child.tagName || '').toUpperCase();
                if (child.hasAttribute && (child.hasAttribute('data-era-tr-node') || child.getAttribute('aria-hidden') === 'true')) continue;
                if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'SVG' || tag === 'NOSCRIPT') continue;
                buf += (child.innerText || child.textContent || '');
              }
            }
            return buf.trim().replace(/\s+/g, ' ');
          }
          function hasBlockingChild(el, isBlock, allowRichBlock, stopNode) {
            if (isBlock) {
              if (el.querySelector(HARD_FORM_OR_EDIT)) return true;
              if (!stopNode && el.querySelector(NESTED_BLOCK)) return true;
              if (!allowRichBlock && !stopNode && el.querySelector(PROTECTED_CONTENT)) return true;
              return false;
            }
            return !!el.querySelector(TARGET_SELECTOR + ',' + PROTECTED_CONTENT);
          }
          function isInlineInsideArticleBlock(el) {
            const parentBlock = el.closest('p,li,td,blockquote,figcaption,dd,h1,h2,h3,h4,h5,h6');
            if (!parentBlock || parentBlock === el) return false;
            if (isSkipped(parentBlock) || parentBlock.closest(COMPACT_ANCESTOR)) return false;
            const split = findNestedListSplit(parentBlock);
            if (!split && parentBlock.querySelector(NESTED_BLOCK + ',' + HARD_FORM_OR_EDIT)) return false;
            return canUseBilingualBlock(parentBlock, extractText(parentBlock, split));
          }
          function isSkippableToken(raw) {
            if (raw.length < 2 || raw.length > 1600) return true;
            if (/^[\d\s.,:/%+\-–—()[\]#@!?*=_|~]+$/.test(raw)) return true;
            if (/^(?:(?:v|mc|minecraft|version|forge|neoforge|fabric|quilt)\s*)?\d[\d.]*([+_-][\w.-]+)*$/i.test(raw)) return true;
            return false;
          }
          function insertBilingualNode(el, translatedText, insertBeforeNode) {
            const existing = el.querySelector(':scope > [data-era-tr-node="1"]');
            if (existing) existing.remove();
            const span = document.createElement('span');
            span.setAttribute('data-era-tr-node', '1');
            span.textContent = translatedText;
            span.style.cssText = 'display:block;box-sizing:border-box;max-width:100%;word-break:break-word;margin-top:4px;padding:4px 8px;border-left:2px solid #818cf8;background:rgba(99,102,241,0.12);border-radius:6px;font-size:0.92em;line-height:1.5;font-weight:400;color:inherit;';
            if (insertBeforeNode && insertBeforeNode.parentNode === el && typeof el.insertBefore === 'function') {
              el.insertBefore(span, insertBeforeNode);
            } else {
              el.appendChild(span);
            }
          }
          function replaceTextInPlace(el, origText, translatedText, allowRichFallback, insertBeforeNode) {
            if (!el.hasAttribute('data-era-tr-orig')) {
              el.setAttribute('data-era-tr-orig', origText);
            }
            if (!el.hasAttribute('title')) {
              el.setAttribute('title', origText);
              el.setAttribute('data-era-tr-title-added', '1');
            }
            const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT, null);
            const textNodes = [];
            let n;
            while ((n = walker.nextNode())) {
              if ((n.nodeValue || '').trim().length > 0 && !isSkipped(n.parentElement)) {
                textNodes.push(n);
              }
            }
            if (textNodes.length === 1) {
              const node = textNodes[0];
              const orig = node.nodeValue;
              const applied = orig.replace(/\S(?:[\s\S]*\S)?/, () => translatedText);
              savedTextNodes.set(el, [{ node, orig, applied, parent: node.parentElement }]);
              node.nodeValue = applied;
              return;
            }
            if (textNodes.length > 1 && !el.querySelector(INTERACTIVE_OR_CODE)) {
              const entries = [];
              for (let idx = 0; idx < textNodes.length; idx++) {
                const node = textNodes[idx];
                const orig = node.nodeValue;
                const applied = idx === 0 ? orig.replace(/\S(?:[\s\S]*\S)?/, () => translatedText) : '';
                entries.push({ node, orig, applied, parent: node.parentElement });
                node.nodeValue = applied;
              }
              savedTextNodes.set(el, entries);
              return;
            }
            restoreElementText(el);
            if (allowRichFallback) {
              insertBilingualNode(el, translatedText, insertBeforeNode);
            }
            el.setAttribute('data-era-tr-done', activeTarget + ':' + activeMode);
          }
          function applyDirectTextNode(el, node, translatedText) {
            const orig = node.nodeValue || '';
            const applied = orig.replace(/\S(?:[\s\S]*\S)?/, () => translatedText);
            const prev = savedTextNodes.get(el) || [];
            prev.push({ node, orig, applied, parent: node.parentElement });
            savedTextNodes.set(el, prev);
            node.nodeValue = applied;
          }
          function priorityScore(el) {
            const rect = el.getBoundingClientRect();
            const vh = window.innerHeight || 800;
            const inViewport = rect.bottom >= -120 && rect.top <= vh + 240;
            const inMain = !!el.closest('main, article, .markdown-body, [role="main"]');
            const isArticleBlock = /^(H[1-6]|P|LI|BLOCKQUOTE|TD|TH|DD|DT)$/.test(el.tagName);
            let score = 0;
            if (inViewport) score += 1000;
            if (inMain) score += 400;
            if (isArticleBlock) score += 200;
            score -= Math.min(300, Math.abs(rect.top) / 20);
            return score;
          }
          // WebView2 tracks only viewport candidates; older hosts cache both queries until a structural edit.
          let index = null;
          const visible = new Set();
          const viewport = typeof IntersectionObserver === 'function' && new IntersectionObserver(entries => {
            for (const e of entries) e.isIntersecting ? visible.add(e.target) : visible.delete(e.target);
            if (entries.some(e => e.isIntersecting)) schedulePass(120);
          }, { rootMargin: '500px' });
          function hasDirectText(el) {
            return Array.from(el.childNodes || []).some(n => n.nodeType === 3 && /[A-Za-z\u3400-\u9fff]{2,}/.test(n.nodeValue || ''));
          }
          function candidates() {
            if (!index) {
              const ui = Array.from(document.querySelectorAll('div,span,time')).filter(hasDirectText);
              index = [document.querySelectorAll(TARGET_SELECTOR), ui];
              if (viewport) {
                for (const group of index) for (const el of group) viewport.observe(el);
                index = []; // Do not retain static NodeLists across SPA updates.
              }
            }
            if (!viewport) return index;
            const groups = [[], []];
            for (const el of visible) if (el.isConnected) groups[el.matches(TARGET_SELECTOR) ? 0 : 1].push(el);
            return groups;
          }
          function collectTargets() {
            const list = [];
            const seen = new Set();
            const stamp = activeTarget + ':' + activeMode;
            const [nodes, uiNodes] = candidates();
            for (const el of nodes) {
              if (el.getAttribute('data-era-tr-done') === stamp) continue;
              if (isSkipped(el) || !isVisible(el) || el.hasAttribute('data-era-tr-orig')) continue;
              const isBlock = isArticleBlockTag(el.tagName);
              const stopNode = isBlock ? findNestedListSplit(el) : null;
              const raw = extractText(el, stopNode);
              if (isSkippableToken(raw)) continue;
              const allowRichBlock = isBlock && (activeMode === 'bilingual' || !!stopNode) && canUseBilingualBlock(el, raw);
              if (hasBlockingChild(el, isBlock, allowRichBlock, stopNode)) continue;
              if (!isBlock && activeMode === 'bilingual' && isInlineInsideArticleBlock(el)) continue;
              if (seen.has(el)) continue;
              seen.add(el);
              list.push({ el, text: raw, isBlock, allowRichBlock, stopNode, directNode: null, score: priorityScore(el) });
            }
            function hasSeenAncestor(el) {
              let cur = el.parentElement;
              while (cur && cur.nodeType === 1) {
                if (seen.has(cur)) return true;
                cur = cur.parentElement;
              }
              return false;
            }
            for (const el of uiNodes) {
              if (seen.has(el) || hasSeenAncestor(el) || el.getAttribute('data-era-tr-done') === stamp) continue;
              if (isSkipped(el) || !isVisible(el) || el.hasAttribute('data-era-tr-orig')) continue;
              if (el.closest(BLOCK_SELECTOR + ',' + INLINE_SELECTOR)) continue;
              if (el.querySelector(LEAF_UI_GUARD)) continue;
              const directTexts = Array.from(el.childNodes || []).filter(n => n.nodeType === 3 && /[A-Za-z\u3400-\u9fff]{2,}/.test(n.nodeValue || ''));
              if (directTexts.length === 0) continue;
              if (el.querySelector('a')) {
                for (const tn of directTexts) {
                  const trimmed = (tn.nodeValue || '').trim().replace(/\s+/g, ' ');
                  if (trimmed.length < 2 || trimmed.length > 120 || isSkippableToken(trimmed)) continue;
                  list.push({ el, text: trimmed, isBlock: false, allowRichBlock: false, stopNode: null, directNode: tn, score: priorityScore(el) - 50 });
                }
                seen.add(el);
                continue;
              }
              const raw = extractText(el, null);
              if (raw.length > 240 || isSkippableToken(raw)) continue;
              seen.add(el);
              list.push({ el, text: raw, isBlock: false, allowRichBlock: false, stopNode: null, directNode: null, score: priorityScore(el) - 50 });
            }
            list.sort((a, b) => b.score - a.score);
            return list.slice(0, 240);
          }
          function requestBatch(texts, targetLang) {
            return new Promise((resolve) => {
              const id = ++seq;
              const timer = setTimeout(() => {
                if (pending.delete(id)) resolve([]);
              }, 30000);
              pending.set(id, items => { clearTimeout(timer); resolve(items); });
              window.chrome.webview.postMessage(JSON.stringify({ type: 'era-web-translate', session, reqId: id, targetLang, texts }));
            });
          }
          window.__eraReceiveTranslation = (stamp, reqId, items) => {
            if (stamp !== session) return;
            const cb = pending.get(reqId);
            if (cb) { pending.delete(reqId); cb(Array.isArray(items) ? items : []); }
          };
          async function runPass() {
            if (activeTarget === 'off') return;
            if (running) { rerunRequested = true; return; }
            const epoch = session;
            running = true;
            notifyBusy(true);
            try {
              do {
                rerunRequested = false;
                const items = collectTargets();
                const stamp = activeTarget + ':' + activeMode;
                for (let i = 0; i < items.length; i += 24) {
                  if (activeTarget === 'off') break;
                  const slice = items.slice(i, i + 24);
                  const translated = await requestBatch(slice.map(x => x.text), activeTarget);
                  if (epoch !== session || translated.length !== slice.length) return;
                  if (activeTarget === 'off') break;
                  for (let j = 0; j < slice.length; j++) {
                    const item = slice[j];
                    const el = item.el;
                    if (!el.isConnected || isSkipped(el)) continue;
                    const tr = (translated[j] || '').trim();
                    if (item.directNode) {
                      if ((item.directNode.parentElement && item.directNode.parentElement !== el) || !el.contains(item.directNode) || (item.directNode.nodeValue || '').trim().replace(/\s+/g, ' ') !== item.text) continue;
                      el.setAttribute('data-era-tr-done', stamp);
                      if (!tr || tr.toLowerCase() === item.text.toLowerCase()) continue;
                      applyDirectTextNode(el, item.directNode, tr);
                      continue;
                    }
                    if ((item.isBlock && findNestedListSplit(el) !== item.stopNode) || hasBlockingChild(el, item.isBlock, item.allowRichBlock, item.stopNode) ||
                        extractText(el, item.stopNode) !== item.text) continue;
                    el.setAttribute('data-era-tr-done', stamp);
                    if (!tr || tr.toLowerCase() === item.text.toLowerCase()) continue;
                    const useBilingual = !!item.stopNode || (activeMode === 'bilingual' && canUseBilingualBlock(el, item.text));
                    if (!useBilingual) {
                      const existing = el.querySelector(':scope > [data-era-tr-node="1"]');
                      if (existing) existing.remove();
                      replaceTextInPlace(el, item.text, tr, item.isBlock && canUseBilingualBlock(el, item.text), item.stopNode);
                    } else {
                      insertBilingualNode(el, tr, item.stopNode);
                    }
                  }
                }
              } while (rerunRequested && activeTarget !== 'off');
            } finally {
              if (epoch === session) { running = false; notifyBusy(false); }
            }
          }
          function schedulePass(delay) {
            if (activeTarget === 'off') return;
            if (debounceTimer) clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => { void runPass(); }, delay);
          }
          const onScroll = () => schedulePass(220);
          const observer = new MutationObserver(mutations => {
            let dirty = false;
            for (const m of mutations) {
              const el = m.type === 'characterData' ? m.target.parentElement : m.target;
              if (!el || isSkipped(el)) continue;
              const owner = el.closest('[data-era-tr-done]');
              if (m.type === 'characterData') {
                if (savedTextNodes.get(owner)?.some(x => x.node === m.target && x.applied === m.target.nodeValue)) continue;
              } else {
                const changes = [...m.addedNodes, ...m.removedNodes].filter(n => !n.hasAttribute?.('data-era-tr-node'));
                if (!changes.length) continue;
                for (const root of changes) {
                  if (root.nodeType !== 1) continue;
                  if (!viewport) { index = null; break; }
                  const selector = TARGET_SELECTOR + ',div,span,time';
                  const visit = el => {
                    if (el.isConnected) { if (el.matches(TARGET_SELECTOR) || hasDirectText(el)) viewport.observe(el); }
                    else { viewport.unobserve(el); visible.delete(el); }
                  };
                  if (root.matches(selector)) visit(root);
                  root.querySelectorAll(selector).forEach(visit);
                }
              }
              if (owner) {
                restoreElementText(owner);
                owner.querySelector(':scope > [data-era-tr-node="1"]')?.remove();
              }
              dirty = true;
            }
            if (dirty) {
              for (const el of savedTextNodes.keys()) if (!el.isConnected) restoreElementText(el);
              schedulePass(320);
            }
          });
          function stop() {
            observer.disconnect();
            if (viewport) viewport.disconnect();
            index = null; visible.clear();
            window.removeEventListener('scroll', onScroll);
            clearTimeout(debounceTimer);
            session = ''; activeTarget = 'off';
            for (const finish of pending.values()) finish([]);
            pending.clear(); running = rerunRequested = false;
            clearTranslations();
          }
          window.addEventListener('pagehide', stop);
          window.__eraSetWebTranslate = (targetLang, mode, stamp) => {
            stop();
            if (!targetLang || targetLang === 'off') return;
            session = stamp; activeTarget = targetLang; activeMode = mode || 'bilingual';
            window.addEventListener('scroll', onScroll, { passive: true });
            if (document.body) observer.observe(document.body, { childList: true, characterData: true, subtree: true });
            void runPass();
          };
        })();
        """;
}
