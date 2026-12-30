// Konfigurator „Pierwsze ustawienia” (/witaj): zapamiętany krok (wraca się w to samo miejsce) i kod QR z adresem aplikacji.
window.ptFirstSetup = {
    load: function (key) { try { return localStorage.getItem(key) || ''; } catch (e) { return ''; } },
    save: function (key, value) { try { localStorage.setItem(key, value); } catch (e) { } },
    qr: function (el, text) {
        if (!el) return;
        function draw() {
            if (typeof qrcode !== 'function') return;
            var qr = qrcode(0, 'M');
            qr.addData(text);
            qr.make();
            el.innerHTML = qr.createSvgTag({ cellSize: 4, margin: 2, scalable: true });
        }
        if (typeof qrcode === 'function') { draw(); return; }
        var s = document.createElement('script');
        s.src = '/lib/qrcode-generator/qrcode.js';
        s.onload = draw;
        document.head.appendChild(s);
    },
    // Strona główna w telefonie z podglądu: po załadowaniu raz płynnie zjeżdża w dół i wraca na górę,
    // żeby było widać całą wizytówkę. Pierwszy dotyk albo kółko myszy oddaje przewijanie użytkownikowi.
    tour: function (frame) {
        try {
            var win = frame && frame.contentWindow;
            var doc = win && win.document;
            if (!doc || !doc.documentElement) return;
            // Podgląd ogląda trener, nie gość — pasek o cookies tylko zasłaniałby dół „telefonu”.
            var st = doc.createElement('style');
            st.textContent = '.cookie-banner{display:none!important}';
            (doc.head || doc.documentElement).appendChild(st);
            if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
            if (frame._ptToured) return;
            frame._ptToured = true;
            var stopped = false;
            var stop = function () { stopped = true; };
            ['wheel', 'touchstart', 'mousedown', 'keydown'].forEach(function (ev) { doc.addEventListener(ev, stop, { passive: true, once: true }); });
            var max = Math.max(0, doc.documentElement.scrollHeight - win.innerHeight);
            if (max < 50) return;
            var target = Math.min(max, win.innerHeight * 6);
            var start = null, down = 5200, pause = 700, up = 1400;
            var ease = function (t) { return t < .5 ? 2 * t * t : 1 - Math.pow(-2 * t + 2, 2) / 2; };
            var step = function (ts) {
                if (stopped) return;
                if (start === null) start = ts;
                var e = ts - start, y;
                if (e < down) y = target * ease(e / down);
                else if (e < down + pause) y = target;
                else if (e < down + pause + up) y = target * (1 - ease((e - down - pause) / up));
                else { win.scrollTo(0, 0); return; }
                win.scrollTo(0, y);
                win.requestAnimationFrame(step);
            };
            setTimeout(function () { if (!stopped) win.requestAnimationFrame(step); }, 900);
        } catch (e) { }
    },
    // Ruch maskotki wybrany w „Pierwszych ustawieniach” — ten sam zapis co w dymku asystenta (PTHantly).
    setMotion: function (value) {
        try {
            var raw = window.PTHantly ? window.PTHantly.load() : '';
            var prefs = raw ? JSON.parse(raw) : {};
            prefs.Motion = value || '';
            if (window.PTHantly) window.PTHantly.save(JSON.stringify(prefs));
        } catch (e) { }
    },
    getMotion: function () {
        try {
            var raw = window.PTHantly ? window.PTHantly.load() : '';
            return raw ? (JSON.parse(raw).Motion || '') : '';
        } catch (e) { return ''; }
    }
,
    // ── Konfigurator startu: efekty ──
    reduced: function () { return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches); },
    isSmall: function () { return !!(window.matchMedia && window.matchMedia('(max-width: 767.98px)').matches); },
    // Nowy kolor marki „rozlewa się” po podglądzie kołem od miejsca kliknięcia (jak w filmach ze Studia):
    // kopia podglądu w nowym kolorze nad starym, odsłaniana clip-path; pod spodem Blazor podmienia kolory.
    reveal: function (stage, primary, onColor, light, x, y) {
        if (!stage || this.reduced() || !stage.animate) return;
        var r = stage.getBoundingClientRect();
        if (!r.width || !r.height) return;
        var ox = x || y ? Math.min(Math.max(x - r.left, 0), r.width) : 0;
        var oy = x || y ? Math.min(Math.max(y - r.top, 0), r.height) : r.height * 0.3;
        stage.querySelectorAll('.wz-reveal').forEach(function (n) { n.remove(); });
        var clone = stage.cloneNode(true);
        clone.classList.add('wz-reveal');
        clone.removeAttribute('id');
        clone.style.setProperty('--c-primary', primary);
        clone.style.setProperty('--c-primary-hover', primary);
        clone.style.setProperty('--c-primary-light', light);
        clone.style.setProperty('--c-primary-text', onColor);
        clone.querySelectorAll('iframe').forEach(function (f) { f.remove(); });
        stage.appendChild(clone);
        var R = Math.hypot(Math.max(ox, r.width - ox), Math.max(oy, r.height - oy)) + 24;
        var anim = clone.animate(
            [{ clipPath: 'circle(0px at ' + ox + 'px ' + oy + 'px)' }, { clipPath: 'circle(' + R + 'px at ' + ox + 'px ' + oy + 'px)' }],
            { duration: 750, easing: 'cubic-bezier(.2,.8,.2,1)' });
        anim.onfinish = function () { clone.remove(); };
        this.sparks(stage, ox, oy, primary);
    },
    sparks: function (host, x, y, color) {
        if (this.reduced() || !host.animate) return;
        for (var i = 0; i < 10; i++) {
            var s = document.createElement('span');
            s.className = 'wz-spark';
            s.style.left = (x - 5) + 'px'; s.style.top = (y - 5) + 'px'; s.style.background = color;
            host.appendChild(s);
            var a = i / 10 * Math.PI * 2, d = 46 + Math.random() * 40;
            s.animate([{ transform: 'translate(0,0) scale(1)', opacity: 1 }, { transform: 'translate(' + Math.cos(a) * d + 'px,' + Math.sin(a) * d + 'px) scale(.3)', opacity: 0 }],
                { duration: 650, easing: 'ease-out' }).onfinish = (function (n) { return function () { n.remove(); }; })(s);
        }
    },
    // Cała aplikacja od razu w nowym kolorze (bez przeładowania): motyw na <html> i style własnego koloru.
    brand: function (dataTheme, css) {
        var h = document.documentElement;
        if (css) {
            var st = document.getElementById('brand-custom');
            if (!st) { st = document.createElement('style'); st.id = 'brand-custom'; document.head.appendChild(st); }
            st.textContent = css;
        }
        var dark = h.getAttribute('data-effective-mode') === 'dark';
        h.setAttribute('data-theme', dark ? dataTheme + '-dark' : dataTheme);
    },
    // Konfetti w kolorze marki na koniec konfiguratora.
    confetti: function (color) {
        if (this.reduced()) return;
        var colors = [color, '#FBBF24', '#34D399', '#60A5FA', '#F472B6', color];
        var layer = document.createElement('div');
        layer.className = 'wz-confetti';
        document.body.appendChild(layer);
        var W = window.innerWidth, H = window.innerHeight;
        for (var i = 0; i < 90; i++) {
            var p = document.createElement('i');
            p.style.left = (Math.random() * W) + 'px';
            p.style.background = colors[i % colors.length];
            p.style.width = (6 + Math.random() * 6) + 'px';
            p.style.height = (10 + Math.random() * 8) + 'px';
            layer.appendChild(p);
            var drift = (Math.random() - .5) * 240, rot = (Math.random() - .5) * 1080;
            p.animate([{ transform: 'translate(0,-40px) rotate(0deg)', opacity: 1 }, { transform: 'translate(' + drift + 'px,' + (H + 60) + 'px) rotate(' + rot + 'deg)', opacity: .9 }],
                { duration: 1800 + Math.random() * 1600, delay: Math.random() * 500, easing: 'cubic-bezier(.25,.6,.35,1)', fill: 'forwards' });
        }
        setTimeout(function () { layer.remove(); }, 4200);
    }
,
    // Maskotka w kroku „Asystent” od razu pokazuje wybrany ruch (sztuczka z hantly-motion.js).
    mascotTrick: function (el, name) {
        try { if (name && window.PTHmMotion) window.PTHmMotion.trick(el, name); } catch (e) { }
    }
,
    // Okno pełnego edytora strony: blokada przewijania pod spodem i nasłuch „Gotowe” z ramki (site-tour.js).
    editor: function (open, dotnet) {
        document.documentElement.classList.toggle('wz-editor-open', !!open);
        if (this._onMsg) { window.removeEventListener('message', this._onMsg); this._onMsg = null; }
        if (open && dotnet) {
            this._onMsg = function (e) {
                if (e.origin === location.origin && e.data && e.data.type === 'pt-site-done') dotnet.invokeMethodAsync('EditorDone').catch(function () { });
            };
            window.addEventListener('message', this._onMsg);
        }
    }
};
