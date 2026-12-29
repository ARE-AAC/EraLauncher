namespace EraLauncher.Host;

internal static class BrowserTranslateScript
{
    internal const string InstallScript = """
        (() => {
          if (window.__eraWebTrInstalled) return;
          window.__eraWebTrInstalled = true;

          const SKIP_TAGS = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','KBD','SAMP','SVG','MATH','CANVAS','TEXTAREA','INPUT','SELECT','OPTION','IFRAME']);
          const CONTENT_SELECTOR = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,figcaption,summary,dt,dd';
          const UI_SELECTOR = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,figcaption,summary,dt,dd,label,button';
          const pending = new Map();
          let seq = 0;
          let activeTarget = 'off';
          let activeMode = 'bilingual';
          let running = false;
          let rerunRequested = false;
          let debounceTimer = null;

          function notifyBusy(isBusy) {
            try {
              window.chrome.webview.postMessage(JSON.stringify({ type: 'era-web-translate-status', busy: isBusy }));
            } catch {}
          }

          function clearTranslations() {
            document.querySelectorAll('[data-era-tr-node="1"]').forEach(el => el.remove());
            document.querySelectorAll('[data-era-tr-orig]').forEach(el => {
              el.textContent = el.getAttribute('data-era-tr-orig') || '';
              el.removeAttribute('data-era-tr-orig');
              el.removeAttribute('data-era-tr-done');
            });
            document.querySelectorAll('[data-era-tr-done]').forEach(el => el.removeAttribute('data-era-tr-done'));
          }

          function isSkipped(el) {
            let cur = el;
            while (cur && cur.nodeType === 1) {
              if (SKIP_TAGS.has(cur.tagName)) return true;
              if (cur.hasAttribute('data-era-tr-node')) return true;
              if (cur.getAttribute('aria-hidden') === 'true') return true;
              cur = cur.parentElement;
            }
            return false;
          }

          function isVisible(el) {
            const rect = el.getBoundingClientRect();
            return rect.width > 0 && rect.height > 0;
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
            const selector = document.querySelector('main, article, .markdown-body') ? CONTENT_SELECTOR : UI_SELECTOR;
            const nodes = Array.from(document.querySelectorAll(selector));
            for (const el of nodes) {
              if (el.getAttribute('data-era-tr-done') === stamp) continue;
              if (isSkipped(el) || !isVisible(el)) continue;
              if (el.querySelector('p,h1,h2,h3,h4,h5,h6,li,td,th')) continue;
              const raw = (el.getAttribute('data-era-tr-orig') || el.innerText || '').trim().replace(/\s+/g, ' ');
              if (raw.length < 3 || raw.length > 900) continue;
              if (/^[\d\s.,:/%+\-–—()[\]#@!?*=_|~]+$/.test(raw)) continue;
              if (seen.has(el)) continue;
              seen.add(el);
              list.push({ el, text: raw, score: priorityScore(el) });
            }
            list.sort((a, b) => b.score - a.score);
            return list.slice(0, 120);
          }

          function requestBatch(texts, targetLang) {
            return new Promise((resolve) => {
              const id = ++seq;
              pending.set(id, resolve);
              window.chrome.webview.postMessage(JSON.stringify({
                type: 'era-web-translate',
                reqId: id,
                targetLang,
                texts
              }));
              setTimeout(() => {
                if (pending.has(id)) { pending.delete(id); resolve([]); }
              }, 90000);
            });
          }

          window.__eraReceiveTranslation = (reqId, items) => {
            const cb = pending.get(reqId);
            if (cb) { pending.delete(reqId); cb(Array.isArray(items) ? items : []); }
          };

          async function runPass() {
            if (activeTarget === 'off') return;
            if (running) { rerunRequested = true; return; }
            running = true;
            notifyBusy(true);
            try {
              do {
                rerunRequested = false;
                const items = collectTargets();
                const stamp = activeTarget + ':' + activeMode;
                for (let i = 0; i < items.length; i += 10) {
                  if (activeTarget === 'off') break;
                  const slice = items.slice(i, i + 10);
                  const translated = await requestBatch(slice.map(x => x.text), activeTarget);
                  if (activeTarget === 'off') break;
                  for (let j = 0; j < slice.length; j++) {
                    const item = slice[j];
                    const tr = (translated[j] || '').trim();
                    item.el.setAttribute('data-era-tr-done', stamp);
                    if (!tr || tr.toLowerCase() === item.text.toLowerCase()) continue;
                    if (activeMode === 'replace') {
                      if (!item.el.hasAttribute('data-era-tr-orig')) {
                        item.el.setAttribute('data-era-tr-orig', item.text);
                      }
                      item.el.textContent = tr;
                    } else {
                      const existing = item.el.querySelector(':scope > [data-era-tr-node="1"]');
                      if (existing) existing.remove();
                      const span = document.createElement('span');
                      span.setAttribute('data-era-tr-node', '1');
                      span.textContent = tr;
                      span.style.cssText = 'display:block;margin-top:4px;padding:4px 8px;border-left:2px solid #818cf8;background:rgba(99,102,241,0.12);border-radius:6px;font-size:0.93em;line-height:1.5;font-weight:400;color:inherit;';
                      item.el.appendChild(span);
                    }
                  }
                }
              } while (rerunRequested && activeTarget !== 'off');
            } finally {
              running = false;
              notifyBusy(false);
            }
          }

          function schedulePass(delay) {
            if (activeTarget === 'off') return;
            if (debounceTimer) clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => { void runPass(); }, delay);
          }

          window.addEventListener('scroll', () => schedulePass(350), { passive: true });
          const observer = new MutationObserver((mutations) => {
            if (activeTarget === 'off') return;
            const hasExternalAdd = mutations.some(m =>
              Array.from(m.addedNodes).some(n => n.nodeType === 1 && !n.hasAttribute('data-era-tr-node')));
            if (hasExternalAdd) schedulePass(600);
          });
          if (document.body) observer.observe(document.body, { childList: true, subtree: true });

          window.__eraSetWebTranslate = (targetLang, mode) => {
            const changed = targetLang !== activeTarget || mode !== activeMode;
            activeTarget = targetLang || 'off';
            activeMode = mode || 'bilingual';
            if (changed) clearTranslations();
            if (activeTarget !== 'off') void runPass();
            else notifyBusy(false);
          };
        })();
        """;
}
