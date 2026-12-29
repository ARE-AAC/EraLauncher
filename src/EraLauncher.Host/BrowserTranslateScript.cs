namespace EraLauncher.Host;

internal static class BrowserTranslateScript
{
    internal const string InstallScript = """
        (() => {
          if (window.__eraWebTrInstalled) return;
          window.__eraWebTrInstalled = true;

          const SKIP_TAGS = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','KBD','SAMP','SVG','MATH','CANVAS','TEXTAREA','INPUT','SELECT','OPTION','IFRAME']);
          const BLOCK_SELECTOR = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,figcaption,summary,dt,dd';
          const INLINE_SELECTOR = 'a,button,label';
          const TARGET_SELECTOR = BLOCK_SELECTOR + ',' + INLINE_SELECTOR;
          const NESTED_BLOCK = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,ul,ol,table,pre,figcaption,summary,dt,dd';
          const COMPACT_ANCESTOR = 'header,nav,footer,[role="navigation"],[role="menu"],[role="menubar"],[role="tablist"],[role="tab"],[role="menuitem"],button,th,summary,label';
          const COMPACT_CLASS_RE = /\b(nav|navbar|header|menu|dropdown|popover|tab|tabs|tablist|breadcrumb|badge|pill|chip|btn|button|toolbar|topbar|sidebar)\b/i;
          const PROTECTED_CONTENT = 'code,pre,kbd,samp,input,textarea,select,option,script,style,svg,math,[contenteditable],[translate=no],[aria-hidden=true]';
          const HARD_FORM_OR_EDIT = 'input,textarea,select,option,form,[contenteditable]';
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
            try {
              window.chrome.webview.postMessage(JSON.stringify({ type: 'era-web-translate-status', session, busy: isBusy }));
            } catch {}
          }

          function restoreElementText(el) {
            const saved = savedTextNodes.get(el);
            if (saved) {
              for (const entry of saved) {
                if (el.contains(entry.node) && entry.node.nodeValue === entry.applied) entry.node.nodeValue = entry.orig;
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
            if (cs.overflow === 'hidden' || cs.overflowY === 'hidden' || cs.overflow === 'clip' || cs.overflowY === 'clip') return true;
            const maxH = parseFloat(cs.maxHeight);
            if (Number.isFinite(maxH) && maxH > 0 && maxH <= 64) return true;
            const h = el.getBoundingClientRect().height;
            if (h > 0 && h <= 46 && (cs.display === 'flex' || cs.display === 'inline-flex' || cs.display === 'grid' || cs.display === 'inline-block')) {
              return true;
            }
            return false;
          }

          function canUseBilingualBlock(el, text) {
            const inMain = !!el.closest('main, article, .markdown-body, [role="main"]');
            const isHeading = /^H[1-3]$/.test(el.tagName);
            if (el.closest(COMPACT_ANCESTOR)) return false;
            if (el.tagName === 'A' && !isHeading) return false;
            if (isConstrainedBox(el)) return false;
            const p = el.parentElement;
            if (p) {
              if (isConstrainedBox(p)) return false;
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

          function hasBlockingChild(el, isBlock, allowRichBlock) {
            if (isBlock) {
              if (el.querySelector(NESTED_BLOCK + ',' + HARD_FORM_OR_EDIT)) return true;
              if (!allowRichBlock && el.querySelector(PROTECTED_CONTENT)) return true;
              return false;
            }
            return !!el.querySelector(TARGET_SELECTOR + ',' + PROTECTED_CONTENT);
          }

          function isInlineInsideArticleBlock(el) {
            const parentBlock = el.closest('p,li,td,blockquote,figcaption,dd,h1,h2,h3,h4,h5,h6');
            if (!parentBlock || parentBlock === el) return false;
            if (isSkipped(parentBlock) || parentBlock.closest(COMPACT_ANCESTOR)) return false;
            if (parentBlock.querySelector(NESTED_BLOCK + ',' + HARD_FORM_OR_EDIT)) return false;
            return canUseBilingualBlock(parentBlock, (parentBlock.innerText || '').trim().replace(/\s+/g, ' '));
          }

          function replaceTextInPlace(el, origText, translatedText) {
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
            if (textNodes.length !== 1) {
              restoreElementText(el);
              el.setAttribute('data-era-tr-done', activeTarget + ':' + activeMode);
              return;
            }
            const node = textNodes[0];
            const orig = node.nodeValue;
            const applied = orig.replace(/\S(?:[\s\S]*\S)?/, () => translatedText);
            savedTextNodes.set(el, [{node, orig, applied}]);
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

          function collectTargets() {
            const list = [];
            const seen = new Set();
            const stamp = activeTarget + ':' + activeMode;
            const nodes = Array.from(document.querySelectorAll(TARGET_SELECTOR));
            for (const el of nodes) {
              if (el.getAttribute('data-era-tr-done') === stamp) continue;
              if (isSkipped(el) || !isVisible(el)) continue;
              if (el.hasAttribute('data-era-tr-orig')) continue;
              const isBlock = isArticleBlockTag(el.tagName);
              const raw = (el.getAttribute('data-era-tr-orig') || el.innerText || '').trim().replace(/\s+/g, ' ');
              if (raw.length < 2 || raw.length > 1600) continue;
              const allowRichBlock = isBlock && activeMode === 'bilingual' && canUseBilingualBlock(el, raw);
              if (hasBlockingChild(el, isBlock, allowRichBlock)) continue;
              if (!isBlock && activeMode === 'bilingual' && isInlineInsideArticleBlock(el)) continue;
              if (/^[\d\s.,:/%+\-–—()[\]#@!?*=_|~]+$/.test(raw)) continue;
              if (/^(?:(?:v|mc|minecraft|version|forge|neoforge|fabric|quilt)\s*)?\d[\d.]*([+_-][\w.-]+)*$/i.test(raw)) continue;
              if (seen.has(el)) continue;
              seen.add(el);
              list.push({ el, text: raw, isBlock, allowRichBlock, score: priorityScore(el) });
            }
            list.sort((a, b) => b.score - a.score);
            return list.slice(0, 220);
          }

          function requestBatch(texts, targetLang) {
            return new Promise((resolve) => {
              const id = ++seq;
              const timer = setTimeout(() => {
                if (pending.delete(id)) resolve([]);
              }, 30000);
              pending.set(id, items => { clearTimeout(timer); resolve(items); });
              window.chrome.webview.postMessage(JSON.stringify({
                type: 'era-web-translate',
                session, reqId: id,
                targetLang,
                texts
              }));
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
                    if (!el.isConnected || isSkipped(el) || hasBlockingChild(el, item.isBlock, item.allowRichBlock) ||
                        (el.innerText || '').trim().replace(/\s+/g, ' ') !== item.text) continue;
                    const tr = (translated[j] || '').trim();
                    item.el.setAttribute('data-era-tr-done', stamp);
                    if (!tr || tr.toLowerCase() === item.text.toLowerCase()) continue;
                    const useInline = activeMode === 'replace' || !canUseBilingualBlock(item.el, item.text);
                    if (useInline) {
                      const existing = item.el.querySelector(':scope > [data-era-tr-node="1"]');
                      if (existing) existing.remove();
                      replaceTextInPlace(item.el, item.text, tr);
                    } else {
                      const existing = item.el.querySelector(':scope > [data-era-tr-node="1"]');
                      if (existing) existing.remove();
                      const span = document.createElement('span');
                      span.setAttribute('data-era-tr-node', '1');
                      span.textContent = tr;
                      span.style.cssText = 'display:block;box-sizing:border-box;max-width:100%;word-break:break-word;margin-top:4px;padding:4px 8px;border-left:2px solid #818cf8;background:rgba(99,102,241,0.12);border-radius:6px;font-size:0.92em;line-height:1.5;font-weight:400;color:inherit;';
                      item.el.appendChild(span);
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
            for (const el of savedTextNodes.keys()) if (!el.isConnected) savedTextNodes.delete(el);
            if (mutations.some(m => Array.from(m.addedNodes).some(n =>
                n.nodeType === 1 && !n.hasAttribute('data-era-tr-node')))) schedulePass(320);
          });

          function stop() {
            observer.disconnect();
            window.removeEventListener('scroll', onScroll);
            clearTimeout(debounceTimer);
            session = '';
            activeTarget = 'off';
            for (const finish of pending.values()) finish([]);
            pending.clear();
            running = rerunRequested = false;
            clearTranslations();
          }
          window.addEventListener('pagehide', stop);
          window.__eraSetWebTranslate = (targetLang, mode, stamp) => {
            stop();
            if (!targetLang || targetLang === 'off') return;
            session = stamp;
            activeTarget = targetLang;
            activeMode = mode || 'bilingual';
            window.addEventListener('scroll', onScroll, { passive: true });
            if (document.body) observer.observe(document.body, { childList: true, subtree: true });
            void runPass();
          };
        })();
        """;
}
