namespace EraLauncher.Host;

internal static class BrowserTranslateScript
{
    internal const string InstallScript = """
        (() => {
          if (window.__eraWebTrInstalled) return;
          window.__eraWebTrInstalled = true;

          const SKIP_TAGS = new Set(['SCRIPT','STYLE','NOSCRIPT','CODE','PRE','KBD','SAMP','SVG','MATH','CANVAS','TEXTAREA','INPUT','SELECT','OPTION','IFRAME']);
          const BLOCK_SELECTOR = 'h1,h2,h3,h4,h5,h6,p,li,td,th,blockquote,figcaption,summary,dt,dd,label,button,a';
          const pending = new Map();
          let seq = 0;
          let activeTarget = 'off';
          let activeMode = 'bilingual';
          let busy = false;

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
              cur = cur.parentElement;
            }
            return false;
          }

          function collectTargets() {
            const list = [];
            const seen = new Set();
            const nodes = document.querySelectorAll(BLOCK_SELECTOR);
            for (const el of nodes) {
              if (list.length >= 160) break;
              if (el.getAttribute('data-era-tr-done') === activeTarget + ':' + activeMode) continue;
              if (isSkipped(el)) continue;
              if (el.querySelector('p,h1,h2,h3,h4,h5,h6,li,td,th,div > p')) continue;
              const raw = (el.getAttribute('data-era-tr-orig') || el.innerText || '').trim();
              if (raw.length < 3 || raw.length > 800) continue;
              if (/^[\d\s.,:/%+\-–—()[\]#@!?*=_|~]+$/.test(raw)) continue;
              if (seen.has(el)) continue;
              seen.add(el);
              list.push({ el, text: raw });
            }
            return list;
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
              }, 25000);
            });
          }

          window.__eraReceiveTranslation = (reqId, items) => {
            const cb = pending.get(reqId);
            if (cb) { pending.delete(reqId); cb(Array.isArray(items) ? items : []); }
          };

          async function runPass() {
            if (activeTarget === 'off' || busy) return;
            busy = true;
            try {
              const items = collectTargets();
              const stamp = activeTarget + ':' + activeMode;
              for (let i = 0; i < items.length; i += 16) {
                if (activeTarget === 'off') break;
                const slice = items.slice(i, i + 16);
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
                    span.textContent = ' ' + tr;
                    span.style.cssText = 'display:block;margin-top:3px;padding:3px 7px;border-left:2px solid #6366f1;background:rgba(99,102,241,0.08);border-radius:4px;font-size:0.92em;line-height:1.45;font-weight:400;';
                    item.el.appendChild(span);
                  }
                }
              }
            } finally {
              busy = false;
            }
          }

          window.__eraSetWebTranslate = (targetLang, mode) => {
            const changed = targetLang !== activeTarget || mode !== activeMode;
            activeTarget = targetLang || 'off';
            activeMode = mode || 'bilingual';
            if (changed) clearTranslations();
            if (activeTarget !== 'off') void runPass();
          };
        })();
        """;
}
