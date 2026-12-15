// Strona główna, szablon „Nowa” (HomeLanding.razor):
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

    function showcase(root) {
        var dialog = root.querySelector('.hx-dialog');
        if (!dialog) return;
        var seen = new Set();
        function track(key) {
            if (seen.has(key)) return;
            seen.add(key);
            fetch('/api/landing/' + key, {method:'POST', credentials:'omit', keepalive:true}).catch(function () {});
        }
        root.querySelectorAll('a[href^="/demo"]').forEach(function (a) {
            a.onclick = function () { track(a.classList.contains('hx-dock') ? 'dock' : a.closest('.hs-intro') ? 'hero' : 'demo'); };
        });
        root.querySelectorAll('[data-hx-zoom]').forEach(function (link) {
            link.onclick = function (ev) {
                if (!dialog.showModal || ev.ctrlKey || ev.metaKey || ev.shiftKey) return;
                ev.preventDefault();
                var img = dialog.querySelector('img');
                img.src = link.href;
                img.alt = link.querySelector('img')?.alt || link.textContent;
                dialog.showModal();
                track('zoom');
            };
        });
        dialog.onclick = function (e) { if (e.target === dialog) dialog.close(); };
        var show = root.querySelector('.hx-show a');
        var steps = root.querySelectorAll('[data-hx-step]');
        steps.forEach(function (step) {
            step.onclick = function (ev) {
                if (ev.ctrlKey || ev.metaKey || ev.shiftKey) return;
                ev.preventDefault();
                steps.forEach(function (s) { s.setAttribute('aria-current', s === step ? 'step' : 'false'); });
                show.href = step.href;
                var img = show.querySelector('img');
                img.src = step.href;
                img.alt = step.dataset.alt;
                show.querySelector('span').textContent = step.dataset.role;
                if (!reduce && img.animate) img.animate([{opacity:.3,transform:'translateY(12px)'},{opacity:1,transform:'none'}],{duration:280});
                if (window.innerWidth <= 760) show.scrollIntoView({block:'center',behavior:reduce?'instant':'smooth'});
                track('tour');
            };
        });
        var flight = root.querySelector('.hx-flight');
        var logo = root.querySelector('#hx-logo'), name = root.querySelector('#hx-name');
        var sample = root.querySelector('.hx-sample'), icon = sample.querySelector('img');
        var note = root.querySelector('.hx-form small[role]');
        function preview() {
            var coach = root.querySelector('#hx-coach');
            sample.querySelector('.hx-coach-name').textContent = coach.value.trim() || coach.placeholder;
            var title = name.value.trim() || name.placeholder;
            sample.querySelector('.hx-identity b').textContent = title;
            sample.querySelector('.hx-identity span').textContent = title.split(/\s+/).slice(0,2).map(function (w) { return Array.from(w)[0]; }).join('').toUpperCase();
            var tone = root.querySelector('.hx-form input:checked').dataset.color;
            sample.style.setProperty('--tone',tone);
            flight.style.backgroundColor = tone;
        }
        preview();
        name.form.oninput = function () { preview(); track('brand'); };
        if (!name.name) name.form.onsubmit = function (e) { e.preventDefault(); };
        logo.onchange = function () {
            var file = logo.files[0];
            icon.hidden = true;
            icon.removeAttribute('src');
            note.textContent = 'Logo służy wyłącznie do podglądu na tym urządzeniu.';
            if (!file) return;
            function invalid() { note.textContent = 'Wybierz poprawny plik PNG lub JPG do 3 MB.'; logo.value = ''; }
            if (!['image/png','image/jpeg'].includes(file.type) || file.size > 3*1024*1024) return invalid();
            var reader = new FileReader();
            reader.onload = function () {
                if (logo.files[0] !== file) return;
                icon.onload = function () { icon.hidden = false; };
                icon.onerror = invalid;
                icon.src = reader.result;
            };
            reader.onerror = invalid;
            reader.readAsDataURL(file);
        };
        var questions = root.querySelectorAll('.hx-ask button');
        questions.forEach(function (q) {
            q.onclick = function () {
                questions.forEach(function (b) { b.setAttribute('aria-pressed',String(b === q)); });
                root.querySelector('.hx-ask p').textContent = q.dataset.answer;
                track('assistant');
            };
        });
        var income = root.querySelector('.hx-income');
        var rate = income.querySelector('#hx-rate'), free = income.querySelector('#hx-free');
        function cash() {
            rate.previousElementSibling.querySelector('b').textContent = rate.value + ' zł';
            free.previousElementSibling.querySelector('b').textContent = free.value;
            income.querySelector('output').textContent = (rate.value * free.value * 4).toLocaleString('pl-PL') + ' zł';
        }
        cash();
        income.oninput = function () { cash(); track('income'); };
        var flow = root.querySelector('.hx-flow');
        var target = flow.querySelector('.hx-next');
        var frame = 0, visible = false;
        function draw() {
            frame = 0;
            if (!visible || !flow.isConnected) return;
            var slot = flow.querySelector('.hs-active');
            var start = slot.getBoundingClientRect(), end = target.getBoundingClientRect();
            if (start.width === 0 || end.width === 0) { flight.hidden = true; return; }
            var sy = start.top + start.height / 2, ey = end.top + end.height / 2;
            var progress = Math.min(1,Math.max(0,(innerHeight*.45-sy)/Math.max(1,ey-sy-innerHeight*.09)));
            var t = progress*progress*(3-2*progress);
            var arc = Math.sin(t*Math.PI);
            var x = (start.left+start.width/2)*(1-t)+(end.left+end.width/2)*t;
            var y = sy*(1-t)+ey*t;
            flight.hidden = t <= 0 || t >= 1;
            if (!flight.hidden) {
                var bounded = Math.max(100, Math.min(innerWidth-100,x+arc*40));
                flight.style.transform = 'translate3d('+bounded+'px,'+y+'px,0) translate(-50%,-50%) rotate('+(-6*arc)+'deg) scale('+(.56+t*.44+.23*arc)+')';
                flight.style.opacity = Math.max(0,Math.min(1,t*12,(.91-t)*10));
            }
            sample.style.setProperty('--build',t);
            sample.style.setProperty('--arrive',Math.max(0,(t-.91)/.09));
            sample.style.setProperty('--plan',Math.min(1,Math.max(0,(innerHeight*.58-ey)/110)));
        }
        function schedule() { if (visible && !frame) frame = requestAnimationFrame(draw); }
        if (!reduce && window.IntersectionObserver) {
            var inView = new IntersectionObserver(function (entries) {
                visible = entries[0].isIntersecting;
                if (visible) schedule(); else flight.hidden = true;
            });
            inView.observe(flow);
            flow.querySelector(".hr-slots").addEventListener("booking",schedule);
            window.addEventListener('scroll',schedule,{passive:true});
            window.addEventListener('resize',schedule);
            observers.push({disconnect:function(){
                visible = false;
                inView.disconnect();
                flow.querySelector(".hr-slots").removeEventListener("booking",schedule);
                cancelAnimationFrame(frame);
                window.removeEventListener('scroll',schedule);
                window.removeEventListener('resize',schedule);
            }});
        }
        var anatomy = root.querySelector('#hx-anatomy');
        var lifts = root.querySelectorAll('.hx-lifts button');
        let player, disposed = false;
        let exercise = lifts[0].dataset.exercise;
        if (window.IntersectionObserver && window.ResizeObserver) {
            const lazy = new IntersectionObserver(entries => {
                if (!entries[0].isIntersecting) return;
                lazy.disconnect();
                Promise.all([
                    import('/motion/player.js'),
                    fetch('/motion/trainer.bin').then(response => {
                        if (!response.ok) throw Error('Missing athlete model');
                        return response.arrayBuffer();
                    })
                ]).then(([{ mountPlayer }, geometry]) => {
                    if (!disposed) player = mountPlayer(anatomy.querySelector('.mp-view'), exercise, geometry);
                }).catch(() => { /* The muscle map remains available without the 3D module. */ });
            }, { rootMargin: '350px' });
            lazy.observe(anatomy);
            observers.push({disconnect() {
                disposed = true;
                lazy.disconnect();
                player?.dispose();
            }});
        }
        lifts.forEach(function (btn) {
            btn.onclick = function () {
                lifts.forEach(function (b) { b.setAttribute('aria-pressed',String(b === btn)); });
                exercise = btn.dataset.exercise;
                player?.select(exercise);
                anatomy.querySelector('img').src = btn.dataset.file;
                anatomy.querySelector('h3').textContent = btn.firstElementChild.textContent;
                anatomy.querySelector('b').textContent = btn.dataset.main;
                anatomy.querySelector('.mp-info span').textContent = btn.dataset.extra;
                if (!reduce && anatomy.animate) anatomy.animate([{opacity:.55,transform:'translateY(5px)'},{opacity:1,transform:'none'}],{duration:240});
                track('exercise');
            };
        });
        root.querySelector('#hr-film').onplaying = function () { track('film'); };
        flow.onclick = function (ev) { if (ev.target.closest('[data-hr-hour]')) track('booking'); };
        var dock = root.querySelector('.hx-dock');
        if (dock && root.querySelector('#cennik') && window.IntersectionObserver) {
            var observer = new IntersectionObserver(function () {
                dock.hidden = root.querySelector('.hs-intro').getBoundingClientRect().bottom > 0 ||
                    root.querySelector('#cennik').getBoundingClientRect().top <= window.innerHeight;
            });
            observer.observe(root.querySelector('.hs-intro'));
            observer.observe(root.querySelector('#cennik'));
            observers.push(observer);
        }
    }

    function welcome(root) {
        showcase(root);
        var slots = root.querySelector('.hr-slots');
        if (!slots) return;
        var card = root.querySelector('.hs-art');
        var notice = card.querySelector('.hs-notice');
        slots.hidden = false;
        slots.onclick = function (event) {
            var choice = event.target.closest('[data-hr-hour]');
            if (!choice) return;
            var hour = choice.dataset.hrHour;
            var cell = card.querySelector('[data-hr-cell="' + hour + '"]');
            if (!cell) return;
            slots.querySelectorAll('button').forEach(function (b) {
                b.setAttribute('aria-pressed', String(b === choice));
            });
            var booking = card.querySelector('.hs-active');
            booking.querySelector('small').textContent = hour + ':00';
            cell.appendChild(booking);
            root.querySelectorAll('.hx-flight span,.hx-next strong span').forEach(function (v) { v.textContent = hour + ':00'; });
            slots.dispatchEvent(new Event('booking'));
            notice.querySelector('span').textContent = 'Ola · czwartek, ' + hour + ':00';
            if (!reduce && booking.animate) {
                booking.animate([{ transform:'scale(.7)', opacity:.25 }, { transform:'scale(1)' }], { duration:300 });
                notice.animate([{ transform:'translateY(12px)', opacity:0 }, { transform:'translateY(0)' }], { duration:350 });
            }
        };

        var calc = root.querySelector('.hr-estimate');
        var count = calc.querySelector('#hr-count'), minutes = calc.querySelector('#hr-min');
        function update() {
            [count, minutes].forEach(function (el) {
                el.previousElementSibling.querySelector('b').textContent = el.value;
                el.style.setProperty('--fill', (el.value - el.min) * 100 / (el.max - el.min) + '%');
            });
            var total = count.value * minutes.value * 4;
            calc.querySelector('output').textContent = [total >= 60 ? Math.floor(total / 60) + ' godz.' : '',
                total % 60 ? total % 60 + ' min' : ''].filter(Boolean).join(' ');
        }
        count.disabled = minutes.disabled = false;
        calc.oninput = update;
        update();

        var film = root.querySelector('#hr-film');
        var chapters = Array.from(root.querySelectorAll('[data-hr-start]'));
        function highlight() {
            var current = chapters.filter(function (btn) { return Number(btn.dataset.hrStart) <= film.currentTime * 1000 + 1; }).pop();
            chapters.forEach(function (btn) {
                btn.setAttribute('aria-current', String(btn === current));
                btn.querySelector('i').className = btn === current && !film.paused ? 'bi bi-pause-fill' : 'bi bi-play-fill';
            });
        }
        film.ontimeupdate = film.onplay = film.onpause = highlight;
        chapters.forEach(function (btn) {
            btn.disabled = false;
            btn.onclick = function () {
                if (!film.paused && btn.getAttribute('aria-current') === 'true') {
                    film.pause();
                    return;
                }
                film.currentTime = Number(btn.dataset.hrStart) / 1000;
                film.play().catch(function () { film.focus(); });
                if (window.innerWidth <= 760) film.scrollIntoView({ block:'center', behavior:reduce ? 'instant' : 'smooth' });
            };
        });
        highlight();
    }

    function init() {
        cleanup();
        var root = document.querySelector('.ld');
        if (!root) return;
        document.documentElement.classList.add('ld-js');
        scenes(root); videos(root); tabs(root); reveal(root); laterLink(root); snap(root); welcome(root);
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
