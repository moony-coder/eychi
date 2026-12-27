namespace Eychi.Services;

/// <summary>
/// The few JavaScript helpers the browser tool runs inside the page. "Expressions" go to Runtime.evaluate; "functions" go to
/// Runtime.callFunctionOn with the target element as <c>this</c>. Kept in one place so they can be read (and tested in a real browser) together.
/// </summary>
internal static class BrowserJs
{
    /// <summary>
    /// Watches the page and says what it is doing: readyState, URL, an id of the current document, a counter of real DOM changes (N), a counter
    /// of form input/change events (I) and how long the DOM has been quiet (Idle, ms). Installed on first call; same-origin iframes count as the page.
    /// A style/class change counts only as the first on its element within 200 ms, so a menu that opens is a change but an animation loop is not.
    /// </summary>
    public const string Probe = """
        (() => {
          const w = window;
          if (!w.__eyp) {
            const P = w.__eyp = { id: Math.random().toString(36).slice(2), n: 0, i: 0, last: performance.now(), docs: new WeakSet() };
            P.watch = (doc) => {
              if (!doc || P.docs.has(doc)) return;
              P.docs.add(doc);
              const styled = new WeakMap();
              new MutationObserver((records) => {
                const now = performance.now();
                let real = false;
                for (const r of records) {
                  if (r.type === 'attributes') {
                    if (r.oldValue === r.target.getAttribute(r.attributeName)) continue;
                    if (r.attributeName === 'style' || r.attributeName === 'class') {
                      const before = styled.get(r.target) ?? -1e9;
                      styled.set(r.target, now);
                      if (now - before < 200) continue;
                    }
                  }
                  real = true;
                }
                if (real) { P.n++; P.last = now; }
              }).observe(doc, { subtree: true, childList: true, attributes: true, attributeOldValue: true, characterData: true });
              for (const t of ['input', 'change']) doc.addEventListener(t, () => { P.i++; }, true);
            };
            P.watch(document);
          }
          const P = w.__eyp;
          for (const f of document.querySelectorAll('iframe')) { try { P.watch(f.contentDocument); } catch (e) {} }
          return { ready: document.readyState, url: location.href, title: document.title, doc: P.id, n: P.n, i: P.i,
                   idle: performance.now() - P.last, files: !!document.querySelector('input[type=file]') };
        })()
        """;

    /// <summary>All text the page really shows (not display:none, not invisible), lower case, one space between words. Includes shadow DOM and same-origin iframes.</summary>
    public const string VisibleText = """
        (() => {
          const out = [], shown = new Map(), roots = [document];
          let size = 0;
          for (let i = 0; i < roots.length && size < 600000; i++) {
            let walk;
            try { walk = document.createTreeWalker(roots[i], NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT); } catch (e) { continue; }
            for (let n = walk.nextNode(); n && size < 600000; n = walk.nextNode()) {
              if (n.nodeType === Node.ELEMENT_NODE) {
                if (n.shadowRoot) roots.push(n.shadowRoot);
                try { if (n.contentDocument) roots.push(n.contentDocument); } catch (e) {}
                continue;
              }
              let e = n.parentElement;
              if (!e || !n.textContent || !n.textContent.trim()) continue;
              while (e.parentElement && getComputedStyle(e).display === 'contents') e = e.parentElement;
              if (!shown.has(e)) shown.set(e, e.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true }));
              if (shown.get(e)) { out.push(n.textContent); size += n.textContent.length; }
            }
          }
          return out.join(' ').replace(/\s+/g, ' ').toLowerCase();
        })()
        """;

    /// <summary>Readable page text with line breaks (tables come out as rows with tabs). Cut at 2 million characters.</summary>
    public const string PageText = "(() => { const t = document.body ? document.body.innerText : ''; return t.length > 2000000 ? t.slice(0, 2000000) : t; })()";

    /// <summary>The value of whatever has focus now (also inside shadow DOM). Used to see what a typed text ended up as.</summary>
    public const string ActiveValue = """
        (() => {
          let a = document.activeElement;
          while (a && a.shadowRoot && a.shadowRoot.activeElement) a = a.shadowRoot.activeElement;
          return a ? (a.isContentEditable ? a.innerText : (a.value ?? '')) : '';
        })()
        """;

    /// <summary>Text of the button that Enter would press for whatever has focus (its own text, or the form's submit button). Empty when none.</summary>
    public const string EnterTarget = """
        (() => {
          let a = document.activeElement;
          while (a && a.shadowRoot && a.shadowRoot.activeElement) a = a.shadowRoot.activeElement;
          if (!a || a === document.body) return '';
          const label = (b) => (b.innerText || b.value || b.getAttribute('aria-label') || b.title || '').trim();
          if (a.matches && a.matches('button,[role=button],input[type=submit],input[type=button],a[href]')) return label(a);
          if (a.tagName === 'TEXTAREA' || a.isContentEditable) return '';
          const f = a.form || (a.closest && a.closest('form'));
          if (!f) return '';
          const b = f.querySelector('[type=submit],button:not([type])');
          return b ? label(b) : '';
        })()
        """;

    /// <summary>Function on an element: what Enter in this field would submit (the form's submit button text), or ''.</summary>
    public const string SubmitLabel = """
        function () {
          const e = this.nodeType === 1 ? this : this.parentElement;
          if (!e || e.tagName === 'TEXTAREA' || e.isContentEditable) return '';
          const f = e.form || e.closest('form');
          if (!f) return '';
          const b = f.querySelector('[type=submit],button:not([type])');
          return b ? (b.innerText || b.value || b.getAttribute('aria-label') || b.title || '').trim() : '';
        }
        """;

    /// <summary>Function(editableCover): checks the element can be clicked right now and returns its click point in top-level viewport coordinates,
    /// or throws a precise reason (detached, disabled, hidden, outside the viewport). "covered" says another element is on top of that point.</summary>
    public const string Point = """
        function (editableCover) {
          const e = this.nodeType === Node.ELEMENT_NODE ? this : this.parentElement;
          if (!e || !e.isConnected) throw Error('Target detached');
          if (e.matches(':disabled') || e.closest('[inert]')) throw Error('Target disabled');
          if (e.matches('input[type=file]')) throw Error('File input: use web_page_upload with this number; clicking it would open a file chooser');
          if (!e.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })) throw Error('Target hidden');
          const r = e.getBoundingClientRect(), x = r.x + r.width / 2, y = r.y + r.height / 2;
          const win = e.ownerDocument.defaultView;
          if (!r.width || !r.height || x < 0 || y < 0 || x >= win.innerWidth || y >= win.innerHeight) throw Error('Target outside viewport');
          const hit = e.getRootNode().elementFromPoint(x, y);
          const field = (n) => n && (['INPUT', 'TEXTAREA'].includes(n.tagName) || n.isContentEditable);
          const covered = !e.contains(hit)
            && !(hit && hit.contains(e) && getComputedStyle(hit).pointerEvents !== 'none' && hit.tagName === 'LABEL')
            && !(editableCover && field(e) && field(hit));
          // inside same-origin iframes: add each frame's offset to get top-level coordinates
          let px = x, py = y;
          for (let w = win; w && w.frameElement; w = w.parent) {
            const f = w.frameElement, fr = f.getBoundingClientRect(), cs = getComputedStyle(f);
            px += fr.x + f.clientLeft + parseFloat(cs.paddingLeft);
            py += fr.y + f.clientTop + parseFloat(cs.paddingTop);
          }
          return { x: px, y: py, covered };
        }
        """;

    public const string Center = "function () { const e = this.nodeType === 1 ? this : this.parentElement; e.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' }); }";

    /// <summary>Function: what the element is, for choosing how to type into it. Throws when detached / disabled / hidden.</summary>
    public const string Kind = """
        function () {
          const e = this.nodeType === 1 ? this : this.parentElement;
          if (!e || !e.isConnected) throw Error('Target detached');
          if (e.matches(':disabled') || e.closest('[inert]')) throw Error('Target disabled');
          if (!e.checkVisibility({ checkVisibilityCSS: true })) throw Error('Target hidden');
          return { tag: e.tagName, type: (e.type || '').toLowerCase(), ac: (e.getAttribute('autocomplete') || '').toLowerCase() };
        }
        """;

    /// <summary>Like <see cref="Kind"/> but a hidden element is fine: styled uploaders hide the real file input.</summary>
    public const string KindAny = """
        function () {
          const e = this.nodeType === 1 ? this : this.parentElement;
          if (!e || !e.isConnected) throw Error('Target detached');
          if (e.matches(':disabled') || e.closest('[inert]')) throw Error('Target disabled');
          return { tag: e.tagName, type: (e.type || '').toLowerCase(), ac: '' };
        }
        """;

    /// <summary>Function(want): picks an option of a native select by label, value or unique label start. Lists the options when nothing fits.</summary>
    public const string Select = """
        function (want) {
          const n = s => String(s).replace(/\s+/g, ' ').trim().toLowerCase(), opts = [...this.options].filter(o => !o.disabled);
          const pre = opts.filter(o => n(o.label).startsWith(n(want)));
          const o = opts.find(o => n(o.label) === n(want) || n(o.value) === n(want)) ?? (pre.length === 1 ? pre[0] : undefined);
          if (!o) throw Error((pre.length > 1 ? 'several options start with ' : 'no option ') + JSON.stringify(want) + '. Options: ' + (pre.length > 1 ? pre : opts).slice(0, 40).map(o => o.label).join(' | '));
          this.value = o.value;
          this.dispatchEvent(new Event('input', { bubbles: true })); this.dispatchEvent(new Event('change', { bubbles: true }));
          return o.label;
        }
        """;

    /// <summary>Function(value): sets a native date/time input (ISO format) the way a framework sees it as typed.</summary>
    public const string Date = """
        function (v) {
          const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set, old = this.value;
          set.call(this, v);
          if (this.value !== v) { set.call(this, old); throw Error('Not a valid value for this date/time field; use ISO format (2026-12-31, 14:30, 2026-12-31T14:30)'); }
          this.dispatchEvent(new Event('input', { bubbles: true })); this.dispatchEvent(new Event('change', { bubbles: true }));
        }
        """;

    /// <summary>Function: true when focus moved to a different text field (autocomplete widgets open their own input on click).</summary>
    public const string FocusMoved = """
        function () {
          const e = this.nodeType === 1 ? this : this.parentElement;
          let a = document.activeElement;
          while (a && a.shadowRoot && a.shadowRoot.activeElement) a = a.shadowRoot.activeElement;
          return !!a && a !== e && !e.contains(a) && (['INPUT', 'TEXTAREA'].includes(a.tagName) || a.isContentEditable);
        }
        """;

    public const string Value = "function () { const e = this.nodeType === 1 ? this : this.parentElement; return e.isContentEditable ? e.innerText : (e.value ?? ''); }";

    /// <summary>Function: teach mode. Outlines the element and resolves "clicked" when the person clicks it, or "timeout" after 60 s.</summary>
    public const string Guide = """
        function () {
          return new Promise(ok => {
            const x = this.nodeType === 1 ? this : this.parentElement, o = x.style.outline;
            x.scrollIntoView({ block: 'center' });
            x.style.outline = '5px solid #ff6b6b';
            const end = v => { x.style.outline = o; ok(v); };
            x.addEventListener('click', () => end('clicked'), { once: true });
            setTimeout(() => end('timeout'), 60000);
          });
        }
        """;
}
