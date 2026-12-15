// Strona główna, szablon „Nowa” (HomeLanding.razor):
//  - podgląd aplikacji w hero: wpisana nazwa i kolor od razu na telefonie (bez wpisywania — przykładowe marki po kolei),
//  - sceny (HomeScene.razor): oś czasu z data-at / data-count / data-type / kursorem („-” chowa kursor), grają tylko na ekranie,
//  - filmy z aplikacji grają tylko, gdy są na ekranie (i nie przy „ogranicz ruch”),
//  - zakładki funkcji (klawiatura: strzałki, Home, End),
//  - wejście elementów przy przewijaniu.
// Działa po zwykłym wczytaniu i po nawigacji Blazora (enhancedload).
(function () {
    var reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    var observers = [];
    var syncScenes = function () { };

    function cleanup() {
        observers.forEach(function (o) { o.disconnect(); });
        observers = [];
        document.querySelectorAll('[data-ld-scene]').forEach(function (sc) { if (sc.__ld) stop(sc); });
        syncScenes = function () { };
    }

    function videos(root) {
        var list = root.querySelectorAll('video[data-ld-video]');
        if (!list.length) return;
        if (!('IntersectionObserver' in window)) { list.forEach(function (v) { v.setAttribute('controls', ''); }); return; }
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) {
                var v = e.target;
                if (e.isIntersecting && !reduce) {
                    if (v.preload !== 'auto') { v.preload = 'auto'; }
                    var p = v.play(); if (p && p.catch) p.catch(function () { });
                } else if (!v.paused) {
                    v.pause();
                }
            });
        }, { threshold: 0.35 });
        list.forEach(function (v) { io.observe(v); });
        observers.push(io);
        if (reduce) list.forEach(function (v) { v.setAttribute('controls', ''); });
    }


    // ── Podgląd aplikacji w hero ──
    function monogram(name) {
        var words = name.split(/\s+/).filter(function (w) { return w && /[\p{L}\p{N}]/u.test(w[0]); });
        if (!words.length) return 'PT';
        if (words.length === 1) return words[0].length > 1 ? words[0][0].toUpperCase() + words[0][1].toLowerCase() : words[0][0].toUpperCase();
        return (words[0][0] + words[1][0]).toUpperCase();
    }

    function live(root) {
        var box = root.querySelector('[data-ld-live]');
        if (!box || box.__ldLive) return; box.__ldLive = 1;
        var input = box.querySelector('input[name="nazwa"]');
        var phone = box.querySelector('.ldl-phone');
        var radios = Array.prototype.slice.call(box.querySelectorAll('input[name="kolor"]'));
        var nameEl = box.querySelector('[data-ldl-name]'), monoEl = box.querySelector('[data-ldl-mono]');
        var samples = [['Kasia Fit Studio', 0], ['Strefa Ruchu', 1], ['Marek Trener', 2], ['Joga z Olą', 3], ['Power Gym', 4]];
        var touched = false, timer = null;

        function color(r) {
            phone.style.setProperty('--app', r.getAttribute('data-hex'));
            phone.style.setProperty('--app2', r.getAttribute('data-hex2'));
            box.style.setProperty('--ldl-c', r.getAttribute('data-hex'));
        }
        function show(name) {
            nameEl.textContent = name;
            monoEl.textContent = monogram(name);
            monoEl.classList.remove('ldl-flash'); void monoEl.offsetWidth; monoEl.classList.add('ldl-flash');
        }
        function user() {
            touched = true; clearTimeout(timer);
            show(input.value.trim() || 'Twoje studio');
        }
        input.addEventListener('input', user);
        box.querySelector('.wx-logo input')?.addEventListener('change', user);
        input.addEventListener('focus', function () { touched = true; clearTimeout(timer); });
        radios.forEach(function (r) {
            r.addEventListener('change', function () { touched = true; clearTimeout(timer); color(r); });
        });
        // Bez wpisywania: przykładowe marki i kolory po kolei, żeby było widać, co się zmienia.
        if (reduce) return;
        var i = 0;
        function next() {
            if (touched) return;
            i = (i + 1) % samples.length;
            var sm = samples[i], r = radios[sm[1] % radios.length];
            show(sm[0]); color(r); r.checked = true;
            timer = setTimeout(next, 2800);
        }
        timer = setTimeout(next, 2400);
    }

    // ── Sceny ──
    function fmt(n) { return String(Math.round(n)).replace(/\B(?=(\d{3})+(?!\d))/g, '\u00a0'); }

    function scenes(root) {
        var list = Array.prototype.slice.call(root.querySelectorAll('[data-ld-scene]'));
        if (!list.length) return;
        list.forEach(function (sc) {
            if (sc.__ld) return;
            sc.__ld = { timers: [] };
            sc.querySelectorAll('[data-type]').forEach(function (el) { el.__text = el.textContent.trim(); });
            sc.querySelectorAll('[data-count]').forEach(function (el) { var p = el.getAttribute('data-count').split(':'); el.__from = +p[0]; el.__to = +p[1]; });
        });
        if (reduce || !('IntersectionObserver' in window)) { list.forEach(finalState); return; }

        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) { e.target.__ld.vis = e.isIntersecting; });
            sync();
        }, { threshold: 0.35 });
        list.forEach(function (sc) { io.observe(sc); });
        observers.push(io);
        syncScenes = sync;

        function sync() {
            list.forEach(function (sc) {
                var want = sc.__ld.vis && !sc.closest('[hidden]');
                if (want && !sc.__ld.run) play(sc);
                else if (!want && sc.__ld.run) stop(sc);
            });
        }
    }

    function later(sc, ms, fn) { sc.__ld.timers.push(setTimeout(fn, ms)); }
    function stop(sc) { sc.__ld.run = false; sc.__ld.timers.forEach(clearTimeout); sc.__ld.timers.forEach(clearInterval); sc.__ld.timers = []; }

    function reset(sc) {
        sc.querySelectorAll('[data-at]').forEach(function (el) { el.classList.remove('on', 'typing'); });
        sc.querySelectorAll('[data-type]').forEach(function (el) { el.textContent = ''; });
        sc.querySelectorAll('[data-count]').forEach(function (el) { el.textContent = fmt(el.__from); });
        var cur = sc.querySelector('.sc-cur');
        if (cur && cur.offsetParent) {
            var b = cur.offsetParent;
            cur.classList.remove('show', 'click'); cur.style.transition = 'none';
            cur.style.transform = 'translate(' + b.offsetWidth * .78 + 'px, ' + b.offsetHeight * .96 + 'px)';
            void cur.offsetWidth; cur.style.transition = '';
        }
    }

    function finalState(sc) {
        sc.classList.add('sc-final');
        sc.querySelectorAll('[data-at]').forEach(function (el) { el.classList.add('on'); });
        sc.querySelectorAll('[data-type]').forEach(function (el) { el.textContent = el.__text; });
        sc.querySelectorAll('[data-count]').forEach(function (el) { el.textContent = fmt(el.__to); });
    }

    function count(sc, el) {
        var t0 = performance.now(), from = el.__from, to = el.__to, dur = 900;
        (function step(now) {
            if (!sc.__ld.run) return;
            var k = Math.min(1, (now - t0) / dur), e = 1 - Math.pow(1 - k, 3);
            el.textContent = fmt(from + (to - from) * e);
            if (k < 1) requestAnimationFrame(step);
        })(t0);
    }

    function type(sc, el) {
        var text = el.__text, i = 0;
        el.classList.add('typing');
        var id = setInterval(function () {
            i += 2; el.textContent = text.slice(0, i);
            if (i >= text.length) { clearInterval(id); el.classList.remove('typing'); }
        }, 32);
        sc.__ld.timers.push(id);
    }

    function moveCursor(sc, cur, step) {
        if (step === '-') { cur.classList.remove('show'); return; }
        var click = step.slice(-1) === '!', name = click ? step.slice(0, -1) : step;
        var target = sc.querySelector('[data-target="' + name + '"]');
        if (!target) return;
        var box = cur.offsetParent.getBoundingClientRect(), r = target.getBoundingClientRect();
        var x = r.left - box.left + r.width / 2, y = r.top - box.top + r.height / 2;
        cur.classList.add('show');
        cur.style.transform = 'translate(' + x + 'px, ' + y + 'px)';
        if (click) {
            cur.classList.remove('click'); void cur.offsetWidth; cur.classList.add('click');
            target.classList.add('hit');
            later(sc, 180, function () { target.classList.remove('hit'); });
        }
    }

    function play(sc) {
        stop(sc);
        sc.__ld.run = true;
        reset(sc);
        sc.querySelectorAll('[data-at]').forEach(function (el) {
            later(sc, +el.getAttribute('data-at'), function () {
                el.classList.add('on');
                if (el.__from !== undefined) count(sc, el);
                if (el.__text !== undefined) type(sc, el);
            });
        });
        var cur = sc.querySelector('.sc-cur');
        if (cur && cur.getAttribute('data-moves')) {
            cur.getAttribute('data-moves').split(';').forEach(function (m) {
                var p = m.split('>');
                later(sc, +p[0], function () { moveCursor(sc, cur, p[1]); });
            });
        }
        if (sc.getAttribute('data-loop') === '1') {
            later(sc, +sc.getAttribute('data-len') + 2600, function () { if (sc.__ld.run) play(sc); });
        }
    }

    function showcase(root) {
        const stage = root.querySelector('.wx-stage');
        if (!stage || stage.dataset.ready) return;
        stage.dataset.ready = '1';
        const el = selector => root.querySelector(selector);
        const all = selector => Array.from(root.querySelectorAll(selector));
        const hours = all('.wx-options button');
        const next = el('.wx-next'), playButton = el('.wx-play');
        let slot = 18, step = 0, timer;
        const hour = n => String(n).padStart(2,'0') + ':00';
        function render() {
            const time = hour(slot);
            stage.dataset.step = step;
            hours.forEach((b,i) => {
                b.setAttribute('aria-pressed', b.textContent === time);
                b.disabled = step > 0;
                all('.wx-entry time')[i].textContent = hour(slot+i-1);
            });
            el('.wx-status').textContent = [
                'Wybrano '+time+' • 1 osoba', 'Czwartek '+time+' • 150 zł',
                'Opłacono • widzimy się o '+time, 'Nowy rekord • przysiad 55 kg!'
            ][step];
            next.textContent = ['Zarezerwuj →','Symuluj BLIK • 150 zł','Zakończ trening →','Powtórz demo ↻'][step];
            el('.wx-current b').textContent = step ? 'Marta S.' : 'Wolny termin';
            el('.wx-current small').textContent = ['60 minut','Do opłacenia','Opłacono • 150 zł','Trening ukończony'][step];
            el('.wx-current i').className = step ? 'bi bi-check-circle-fill' : 'bi bi-plus-circle';
            el('.wx-toast span').textContent = ['Oczekiwanie na zapis','Nowa rezerwacja • '+time,'Wpłata zaksięgowana','Postępy zapisane'][step];
            all('.wx-rail i').forEach((bar,i) => bar.classList.toggle('on',i<=step));
            if (!reduce && stage.animate) [el('.wx-toast'),el('.wx-status')].forEach(node =>
                node.animate([{opacity:.3,transform:'translateY(7px)'},{opacity:1,transform:'none'}],{duration:380}));
        }
        function pause() {
            clearInterval(timer); timer = null;
            playButton.querySelector('span').textContent = step === 3 ? 'Powtórz pokaz' : step ? 'Wznów pokaz' : 'Odtwórz pokaz';
            playButton.querySelector('i').className = 'bi bi-play-fill';
        }
        playButton.onclick = () => {
            if (timer) { pause(); return; }
            if (step === 3) step = 0;
            render();
            playButton.querySelector('span').textContent = 'Wstrzymaj pokaz';
            playButton.querySelector('i').className = 'bi bi-pause-fill';
            timer = setInterval(() => {
                if (!stage.isConnected || document.hidden) { pause(); return; }
                step++; render();
                if (step === 3) pause();
            }, 2400);
        };
        hours.forEach(b => b.onclick = () => { pause(); slot = parseInt(b.textContent,10); render(); });
        next.onclick = () => { step = (step+1)%4; pause(); render(); };
        render();
        all('.wx-ask button').forEach(btn => btn.onclick = () => {
            all('.wx-ask button').forEach(b => b.setAttribute('aria-pressed',b === btn));
            const reply = el('.wx-ask p');
            reply.textContent = btn.dataset.answer;
            if (!reduce && reply.animate) reply.animate([{opacity:.1},{opacity:1}],{duration:450});
        });
        const logo = el('.wx-logo input'), mark = el('.wx-mark');
        logo.onchange = () => {
            const file = logo.files[0];
            if (!file) return;
            logo.value = '';
            const feedback = el('.wx-file');
            if (file.size > 2097152 || !['image/png','image/jpeg','image/webp'].includes(file.type)) {
                feedback.textContent = 'Wybierz PNG, JPG lub WebP do 2 MB.'; return;
            }
            const reader = new FileReader();
            reader.onload = () => {
                mark.onload = () => {
                    mark.hidden = false; el('[data-ldl-mono]').hidden = true;
                    feedback.textContent = 'Logo tylko w podglądzie • kliknij, by zmienić';
                };
                mark.onerror = () => {
                    mark.hidden = true; el('[data-ldl-mono]').hidden = false;
                    feedback.textContent = 'Nie udało się odczytać obrazu.';
                };
                mark.src = reader.result;
            };
            reader.readAsDataURL(file);
        };
        const sliders = all('.wx-calc input'), fields = all('.wx-fit input');
        function suggest() {
            if (!fields.length) return;
            const valid = fields.every(f => f.value && f.validity.valid);
            const match = valid && all('.wx-fit [data-cap]').find(p =>
                (+p.dataset.cap >= 9999 || +p.dataset.cap >= +fields[0].value) &&
                (+p.dataset.team >= 9999 || Math.max(1, +p.dataset.team) >= +fields[1].value));
            const listed = match && all('[data-package]').some(p => p.dataset.package === match.textContent);
            el('.wx-fit strong').textContent = !valid ? 'Podaj dodatnie liczby całkowite' :
                match ? match.textContent + (listed ? "" : " • w tabeli porównawczej") : 'Zapytaj o większe limity';
            all('[data-package]').forEach(p => p.classList.toggle('wx-picked',!!match && p.dataset.package === match.textContent));
        }
        function calculate() {
            const [clients,visits,mins,price] = sliders.map(s => +s.value);
            const total = clients*visits*mins;
            const outputs = all('.wx-calc output');
            sliders.forEach((s,i) => outputs[i].textContent = s.value + (i===3 ? ' zł' : ''));
            el('.wx-yield strong').textContent = Math.floor(total/60)+' godz.'+(total%60 ? ' '+total%60+' min' : '');
            el('.wx-yield b').textContent = Math.round(total*price/60).toLocaleString('pl-PL')+' zł';
        }
        sliders.forEach(s => s.oninput = () => {
            calculate();
            if (s === sliders[0] && fields.length) { fields[0].value = s.value; suggest(); }
        });
        fields.forEach(f => f.oninput = suggest);
        calculate(); suggest();
    }

    function tabs(root) {
        root.querySelectorAll('[data-ld-tabs]').forEach(function (box) {
            if (box.__ldTabs) return; box.__ldTabs = 1;
            var list = Array.prototype.slice.call(box.querySelectorAll('[role="tab"]'));
            function select(t, focus) {
                list.forEach(function (x) {
                    var on = x === t;
                    x.setAttribute('aria-selected', on ? 'true' : 'false');
                    x.tabIndex = on ? 0 : -1;
                    var panel = document.getElementById(x.getAttribute('aria-controls'));
                    if (panel) panel.hidden = !on;
                });
                if (focus) t.focus();
                syncScenes();
            }
            if (box.querySelector('[data-scene]')) {
                root.querySelectorAll('[data-feature]').forEach(function (link) {
                    link.addEventListener('click', function () {
                        var tab = list.find(function (t) { return t.dataset.scene === link.dataset.feature; });
                        if (tab) select(tab, false);
                    });
                });
            }
            list.forEach(function (t, i) {
                t.addEventListener('click', function () { select(t, false); });
                t.addEventListener('keydown', function (e) {
                    var n = e.key === 'ArrowRight' ? i + 1 : e.key === 'ArrowLeft' ? i - 1 : e.key === 'Home' ? 0 : e.key === 'End' ? list.length - 1 : null;
                    if (n === null) return;
                    e.preventDefault();
                    select(list[(n + list.length) % list.length], true);
                });
            });
        });
    }

    function reveal(root) {
        var items = root.querySelectorAll('[data-ld-reveal]:not(.is-in)');
        if (!items.length) return;
        if (!('IntersectionObserver' in window) || reduce) { items.forEach(function (el) { el.classList.add('is-in'); }); return; }
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) { if (e.isIntersecting) { e.target.classList.add('is-in'); io.unobserve(e.target); } });
        }, { rootMargin: '0px 0px -10% 0px' });
        items.forEach(function (el) { io.observe(el); });
        observers.push(io);
    }

    // „Wyślij mi link”: nazwa studia i kolor z kreatora na żywo jadą razem z e-mailem (link otworzy kreator z nimi).
    function laterLink(root) {
        root.querySelectorAll('form[data-ld-later]').forEach(function (form) {
            if (form.__ld) return;
            form.__ld = true;
            form.addEventListener('submit', function () {
                var name = root.querySelector('#ldl-name');
                var color = root.querySelector('input[name="kolor"]:checked');
                if (name) form.elements.nazwa.value = name.value.trim();
                if (color) form.elements.kolor.value = color.value;
            });
        });
    }

    // Cennik na telefonie to przewijane karty — startujemy od wyróżnionego planu.
    function snap(root) {
        root.querySelectorAll('[data-ld-snap]').forEach(function (track) {
            if (track.scrollWidth <= track.clientWidth + 4) return;
            var featured = track.querySelector('.featured');
            if (!featured) return;
            track.scrollLeft = featured.offsetLeft - (track.clientWidth - featured.offsetWidth) / 2;
        });
    }

    function init() {
        cleanup();
        var root = document.querySelector('.ld');
        if (!root) return;
        document.documentElement.classList.add('ld-js');
        live(root); showcase(root); scenes(root); videos(root); tabs(root); reveal(root); laterLink(root); snap(root);
    }

    // Dla stron interaktywnych (np. prezentacja w Panelu): ponowne uruchomienie scen po renderze Blazora,
    // pełny ekran i ustawienie fokusu dla skrótów klawiszowych.
    window.PTLanding = {
        init: init,
        full: function () {
            var d = document.documentElement;
            if (!document.fullscreenElement) { if (d.requestFullscreen) d.requestFullscreen(); }
            else if (document.exitFullscreen) document.exitFullscreen();
        },
        focus: function (el) { if (el && el.focus) el.focus({ preventScroll: true }); }
    };

    document.addEventListener('DOMContentLoaded', function () {
        init();
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', init);
    });
})();
