// Panel: wyszukiwarka ustawień (jak w Androidzie) i zwijane grupy menu.
// Indeks: <script id="pps-data"> z PanelNav.SearchJson() (AdminLayout). Szuka po tytule, ścieżce i słowach kluczowych,
// bez względu na polskie znaki; każde słowo zapytania musi pasować do początku któregoś słowa (albo być jego fragmentem od 3 liter).
(function () {
    'use strict';
    var RECENT_KEY = 'pt-search-recent', FOLD_KEY = 'pt-nav-folded';
    var data = null, results = [], active = 0;

    // Każdy znak osobno (ta sama długość tekstu — indeksy trafień pasują do oryginału, więc da się je podświetlić).
    function norm(s) {
        var out = '';
        for (var i = 0; i < s.length; i++) {
            var c = s[i].toLowerCase();
            if (c === 'ł') c = 'l';
            else c = c.normalize('NFD').replace(/[̀-ͯ]/g, '') || c;
            out += c.length === 1 ? c : c[0];
        }
        return out;
    }

    function load() {
        if (data) return data;
        var el = document.getElementById('pps-data');
        try { data = el ? JSON.parse(el.textContent) : []; } catch (e) { data = []; }
        data.forEach(function (d) { d.nt = norm(d.t); d.np = norm(d.p); d.nk = norm(d.k || ''); });
        return data;
    }

    function wordStarts(hay, token) {
        var i = hay.indexOf(token);
        while (i >= 0) {
            if (i === 0 || /[\s›\-—(„"/.,]/.test(hay[i - 1])) return i;
            i = hay.indexOf(token, i + 1);
        }
        return -1;
    }

    function score(d, tokens) {
        var total = 0, marks = [];
        for (var j = 0; j < tokens.length; j++) {
            var t = tokens[j], s = 0, at;
            if ((at = wordStarts(d.nt, t)) >= 0) { s = at === 0 ? 100 : 70; marks.push([at, t.length]); }
            else if (t.length >= 3 && (at = d.nt.indexOf(t)) >= 0) { s = 45; marks.push([at, t.length]); }
            else if (wordStarts(d.nk, t) >= 0) s = 35;
            else if (wordStarts(d.np, t) >= 0) s = 25;
            else if (t.length >= 3 && (d.nk.indexOf(t) >= 0 || d.np.indexOf(t) >= 0)) s = 15;
            else return null;
            total += s;
        }
        return { s: total - d.t.length * 0.15, marks: marks };
    }

    function esc(s) { return s.replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }

    function highlight(text, marks) {
        if (!marks.length) return esc(text);
        var flags = new Array(text.length).fill(false);
        marks.forEach(function (m) { for (var i = m[0]; i < m[0] + m[1] && i < text.length; i++) flags[i] = true; });
        var out = '', open = false;
        for (var i = 0; i < text.length; i++) {
            if (flags[i] && !open) { out += '<mark>'; open = true; }
            if (!flags[i] && open) { out += '</mark>'; open = false; }
            out += esc(text[i]);
        }
        return out + (open ? '</mark>' : '');
    }

    function recent() { try { return JSON.parse(localStorage.getItem(RECENT_KEY) || '[]'); } catch (e) { return []; } }
    function remember(d) {
        try {
            var list = recent().filter(function (r) { return r.h !== d.h || r.t !== d.t; });
            list.unshift({ t: d.t, p: d.p, h: d.h, i: d.i });
            localStorage.setItem(RECENT_KEY, JSON.stringify(list.slice(0, 6)));
        } catch (e) { }
    }

    function render(q) {
        var list = document.getElementById('pps-list');
        if (!list) return;
        var items = load(), html = '';
        var tokens = norm(q.trim()).split(/\s+/).filter(Boolean);
        if (!tokens.length) {
            var rec = recent();
            var popular = items.filter(function (d) { return ['/panel/homepage#zapisy', '/panel/social?t=marka', '/panel/email', '/panel/asystent?tab=ai', '/panel/plans', '/panel/backups'].indexOf(d.h) >= 0; });
            results = rec.concat(popular.filter(function (p) { return !rec.some(function (r) { return r.h === p.h && r.t === p.t; }); })).slice(0, 9)
                .map(function (d) { return { d: d, marks: [] }; });
            if (rec.length) html += '<div class="pps-group">Ostatnio otwierane</div>';
            results.forEach(function (r, i) {
                if (i === rec.length && rec.length) html += '<div class="pps-group">Na skróty</div>';
                if (i === 0 && !rec.length) html += '<div class="pps-group">Na skróty</div>';
                html += row(r, i);
            });
        } else {
            results = [];
            items.forEach(function (d) { var s = score(d, tokens); if (s) results.push({ d: d, s: s.s, marks: s.marks }); });
            results.sort(function (a, b) { return b.s - a.s; });
            results = results.slice(0, 12);
            if (!results.length) html = '<div class="pps-empty"><i class="bi bi-search"></i>Nic nie pasuje do „' + esc(q.trim()) + '”. Spróbuj innego słowa — np. „poczta”, „płatności”, „logo”.</div>';
            else results.forEach(function (r, i) { html += row(r, i); });
        }
        active = 0;
        list.innerHTML = html;
        mark();
    }

    function row(r, i) {
        var d = r.d;
        return '<a class="pps-item" role="option" id="pps-o' + i + '" data-i="' + i + '" href="' + esc(d.h) + '">' +
            '<span class="pps-ico"><i class="bi ' + esc(d.i || 'bi-gear') + '"></i></span>' +
            '<span class="pps-txt"><b>' + highlight(d.t, r.marks) + '</b><small>' + esc(d.p) + '</small></span>' +
            '<i class="bi bi-arrow-return-left pps-enter"></i></a>';
    }

    function mark() {
        var items = document.querySelectorAll('#pps-list .pps-item');
        items.forEach(function (el, i) { el.classList.toggle('on', i === active); el.setAttribute('aria-selected', i === active ? 'true' : 'false'); });
        var input = document.getElementById('pps-input');
        if (input) input.setAttribute('aria-activedescendant', items.length ? 'pps-o' + active : '');
        if (items[active]) items[active].scrollIntoView({ block: 'nearest' });
    }

    function go(i) {
        var r = results[i];
        if (!r) return;
        remember(r.d);
        close();
        if (window.Blazor && Blazor.navigateTo && r.d.h.indexOf('#') < 0) Blazor.navigateTo(r.d.h);
        else location.href = r.d.h;
    }

    function open() {
        var box = document.getElementById('pps');
        if (!box) return;
        if (window.ptNav) window.ptNav.close();
        box.hidden = false;
        document.documentElement.classList.add('pps-open');
        var input = document.getElementById('pps-input');
        input.value = '';
        render('');
        setTimeout(function () { input.focus(); }, 10);
    }

    function close() {
        var box = document.getElementById('pps');
        if (box) box.hidden = true;
        document.documentElement.classList.remove('pps-open');
    }

    window.ptSearch = { open: open, close: close };

    document.addEventListener('input', function (e) { if (e.target && e.target.id === 'pps-input') render(e.target.value); });
    document.addEventListener('click', function (e) {
        if (e.target.closest('[data-pps-close]')) { close(); return; }
        var item = e.target.closest('#pps-list .pps-item');
        if (item) { e.preventDefault(); go(+item.dataset.i); return; }
        var head = e.target.closest('[data-nav-group]');
        if (head) toggleGroup(head.dataset.navGroup);
    });
    document.addEventListener('mousemove', function (e) {
        var item = e.target.closest && e.target.closest('#pps-list .pps-item');
        if (item && +item.dataset.i !== active) { active = +item.dataset.i; mark(); }
    });
    document.addEventListener('keydown', function (e) {
        var box = document.getElementById('pps');
        var isOpen = box && !box.hidden;
        if (isOpen) {
            if (e.key === 'Escape') { e.preventDefault(); close(); }
            else if (e.key === 'ArrowDown') { e.preventDefault(); if (results.length) { active = (active + 1) % results.length; mark(); } }
            else if (e.key === 'ArrowUp') { e.preventDefault(); if (results.length) { active = (active - 1 + results.length) % results.length; mark(); } }
            else if (e.key === 'Enter') { e.preventDefault(); go(active); }
            return;
        }
        var typing = e.target && (e.target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(e.target.tagName));
        if ((e.key === 'k' || e.key === 'K') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); open(); }
        else if (e.key === '/' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); open(); }
    });

    // ── Zwijane grupy menu ──
    function folded() { try { return JSON.parse(localStorage.getItem(FOLD_KEY) || '[]'); } catch (e) { return []; } }
    function applyGroups() {
        var f = folded();
        document.querySelectorAll('[data-nav-items]').forEach(function (g) {
            var key = g.dataset.navItems;
            if (!key) return;
            // Grupa z otwartą stroną zawsze rozwinięta — inaczej nie widać, gdzie jesteś.
            var fold = f.indexOf(key) >= 0 && !g.querySelector('.active');
            g.classList.toggle('is-folded', fold);
            var head = document.querySelector('[data-nav-group="' + key + '"]');
            if (head) { head.setAttribute('aria-expanded', fold ? 'false' : 'true'); head.classList.toggle('is-folded', fold); }
        });
    }
    function toggleGroup(key) {
        var f = folded(), i = f.indexOf(key);
        if (i >= 0) f.splice(i, 1); else f.push(key);
        try { localStorage.setItem(FOLD_KEY, JSON.stringify(f)); } catch (e) { }
        applyGroups();
    }

    // ── Kotwica z wyszukiwarki (#zapisy…): przewiń, gdy sekcja się pojawi (strony interaktywne rysują się chwilę), i mrugnij ──
    function focusHash() {
        if (!location.hash || location.hash.length < 2) return;
        var id = decodeURIComponent(location.hash.slice(1)), tries = 0;
        (function look() {
            var el = document.getElementById(id);
            if (el) {
                el.scrollIntoView({ behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'start' });
                el.classList.add('pps-flash');
                setTimeout(function () { el.classList.remove('pps-flash'); }, 2200);
            } else if (++tries < 40) setTimeout(look, 100);
        })();
    }

    function onPage() { applyGroups(); focusHash(); }
    document.addEventListener('DOMContentLoaded', function () {
        onPage();
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', onPage);
    });
    // Aktywna pozycja menu zmienia się po nawigacji w aplikacji — grupa z nią ma być rozwinięta.
    if (window.MutationObserver) {
        var pending = false;
        new MutationObserver(function (muts) {
            if (pending || !muts.some(function (m) { return m.target.closest && m.target.closest('.portal-nav'); })) return;
            pending = true;
            requestAnimationFrame(function () { pending = false; applyGroups(); });
        }).observe(document.documentElement, { subtree: true, attributes: true, attributeFilter: ['class'] });
    }
})();
