// Samouczek po instalacji (AppTour.razor): przyciemnia ekran, podświetla miejsce w menu i pokazuje krótki opis.
// Kroki przychodzą z Blazora; cel to selektory CSS — pierwszy widoczny wygrywa, bez celu karta stoi na środku.
window.ptTour = (() => {
    let root, spot, card, steps = [], i = 0, ref = null, onKey, onMove;

    const visible = el => {
        if (!el) return false;
        const r = el.getBoundingClientRect();
        if (r.width === 0 || r.height === 0) return false;
        const cs = getComputedStyle(el);
        return cs.visibility !== 'hidden' && cs.display !== 'none' && r.bottom > 0 && r.right > 0 && r.top < innerHeight && r.left < innerWidth;
    };
    const find = sel => {
        if (!sel) return null;
        for (const el of document.querySelectorAll(sel)) if (visible(el)) return el;
        return null;
    };
    // Najpierw okna, które trzeba zamknąć (akceptacja dokumentów, ankieta, okienka) — samouczek czeka na swoją kolej.
    const blocked = () => !!document.querySelector('.health-gate-backdrop, .modal.show, .ups-pop, .iig-backdrop, .sb-modal-backdrop');
    const reduced = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

    const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

    function render() {
        const s = steps[i];
        const target = find(s.target);
        card.replaceChildren();
        const head = el('div', 'tour-head');
        const ico = el('span', 'tour-ico'); ico.append(el('i', 'bi ' + (s.icon || 'bi-info-circle')));
        ico.firstChild.setAttribute('aria-hidden', 'true');
        head.append(ico, el('span', 'tour-count', `${i + 1} z ${steps.length}`));
        const skip = el('button', 'tour-skip', i === steps.length - 1 ? '' : 'Pomiń');
        skip.type = 'button'; skip.onclick = () => finish();
        if (i < steps.length - 1) head.append(skip);
        const title = el('h2', 'tour-title', s.title); title.id = 'tour-title';
        const text = el('p', 'tour-text', s.text);
        const dots = el('div', 'tour-dots');
        steps.forEach((_, k) => dots.append(el('span', k === i ? 'on' : (k < i ? 'done' : ''))));
        const foot = el('div', 'tour-foot');
        if (i > 0) { const b = el('button', 'btn btn-sm btn-link tour-back', 'Wstecz'); b.type = 'button'; b.onclick = () => go(i - 1); foot.append(b); }
        foot.append(el('span', 'tour-spacer'));
        if (s.actionHref) {
            const a = el('a', 'btn btn-sm btn-outline-primary', s.actionLabel || 'Otwórz'); a.href = s.actionHref;
            a.onclick = () => finish(); foot.append(a);
        }
        const next = el('button', 'btn btn-sm btn-primary tour-next', i === steps.length - 1 ? 'Zaczynam' : 'Dalej');
        next.type = 'button'; next.onclick = () => (i === steps.length - 1 ? finish() : go(i + 1));
        foot.append(next);
        card.append(head, title, text, dots, foot);
        place(target);
        next.focus({ preventScroll: true });
    }

    function place(target) {
        const pad = 6, gap = 14, vw = innerWidth, vh = innerHeight;
        root.classList.toggle('tour-centered', !target);
        if (!target) {
            spot.style.cssText = `left:${vw / 2}px;top:${vh / 2}px;width:0;height:0;`;
            card.style.left = card.style.top = '';
            return;
        }
        const r = target.getBoundingClientRect();
        const round = getComputedStyle(target).borderRadius || '12px';
        spot.style.cssText = `left:${r.left - pad}px;top:${r.top - pad}px;width:${r.width + pad * 2}px;height:${r.height + pad * 2}px;border-radius:${round === '0px' ? '12px' : round};`;
        const cw = Math.min(360, vw - 24), ch = card.offsetHeight || 220;
        let x, y;
        if (r.right + gap + cw < vw && r.left < vw / 2) { x = r.right + gap + pad; y = r.top + r.height / 2 - ch / 2; }      // menu boczne: obok
        else if (r.top > vh / 2) { x = r.left + r.width / 2 - cw / 2; y = r.top - pad - gap - ch; }                       // dolny pasek: nad
        else { x = r.left + r.width / 2 - cw / 2; y = r.bottom + pad + gap; }                                              // reszta: pod
        card.style.left = Math.max(12, Math.min(x, vw - cw - 12)) + 'px';
        card.style.top = Math.max(12, Math.min(y, vh - ch - 12)) + 'px';
    }

    function go(k) { i = Math.max(0, Math.min(k, steps.length - 1)); render(); }

    function finish() {
        removeEventListener('keydown', onKey, true);
        removeEventListener('resize', onMove); removeEventListener('scroll', onMove, true);
        root?.classList.add('tour-out');
        const r = root; setTimeout(() => r?.remove(), reduced() ? 0 : 220);
        root = null;
        ref?.invokeMethodAsync('TourDone').catch(() => { });
    }

    function open() {
        // Kroki z warunkiem „need” wypadają, gdy tego elementu nie ma na stronie (np. planów w abonamencie); reszta bez widocznego celu staje na środku.
        steps = steps.filter(s => !s.need || document.querySelector(s.need));
        root = el('div', 'tour-root'); root.setAttribute('role', 'dialog'); root.setAttribute('aria-modal', 'true'); root.setAttribute('aria-labelledby', 'tour-title');
        spot = el('div', 'tour-spot'); card = el('div', 'tour-card'); card.setAttribute('aria-live', 'polite');
        root.append(spot, card);
        document.body.append(root);
        onKey = e => {
            if (!root) return;
            if (e.key === 'Escape') { e.preventDefault(); finish(); }
            else if (e.key === 'ArrowRight') { e.preventDefault(); i === steps.length - 1 ? finish() : go(i + 1); }
            else if (e.key === 'ArrowLeft') { e.preventDefault(); go(i - 1); }
        };
        let q = false;
        onMove = () => { if (q) return; q = true; requestAnimationFrame(() => { q = false; if (root) place(find(steps[i].target)); }); };
        addEventListener('keydown', onKey, true);
        addEventListener('resize', onMove); addEventListener('scroll', onMove, true);
        go(0);
    }

    function start(list, dotnet) {
        if (root) return;
        steps = (list || []).map(s => ({ title: s.title, text: s.text, target: s.target, icon: s.icon, need: s.need, actionHref: s.actionHref, actionLabel: s.actionLabel }));
        ref = dotnet;
        if (!steps.length) return;
        // Chwila na wejście strony i Hantelka; potem czekamy, aż zniknie każde okno, które ma pierwszeństwo.
        let waited = 0;
        const tick = () => {
            if (root) return;
            if (blocked() && waited < 15 * 60 * 1000) { waited += 800; setTimeout(tick, 800); return; }
            open();
        };
        setTimeout(tick, 2500);
    }

    return { start };
})();
