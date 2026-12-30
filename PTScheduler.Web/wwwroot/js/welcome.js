// Welcome-page animations: scroll reveal + stat counters.
(function () {
    function animateCount(el) {
        var target = parseFloat(el.getAttribute('data-count'));
        if (isNaN(target)) return;
        var suffix = el.getAttribute('data-suffix') || '';
        var prefix = el.getAttribute('data-prefix') || '';
        var dur = 1300, start = null;
        function step(ts) {
            if (!start) start = ts;
            var p = Math.min((ts - start) / dur, 1);
            var eased = 1 - Math.pow(1 - p, 3);
            var val = Math.round(target * eased);
            el.textContent = prefix + val + suffix;
            if (p < 1) requestAnimationFrame(step);
            else el.textContent = prefix + target + suffix;
        }
        el.textContent = prefix + '0' + suffix;
        requestAnimationFrame(step);
    }

    function init() {
        var reveals = document.querySelectorAll('.wp-reveal:not(.wp-revealed)');
        if (!('IntersectionObserver' in window)) {
            // No observer support — just show everything.
            reveals.forEach(function (el) { el.classList.add('wp-revealed'); });
            document.querySelectorAll('.wp-count[data-count]').forEach(animateCount);
            return;
        }
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (e) {
                if (e.isIntersecting) {
                    e.target.classList.add('wp-revealed');
                    e.target.querySelectorAll('.wp-count[data-count]').forEach(animateCount);
                    io.unobserve(e.target);
                }
            });
        }, { threshold: 0.15 });
        reveals.forEach(function (el) { io.observe(el); });
        // Przyklejony przycisk na telefonie nie może zasłaniać formularza kontaktu.
        var lead = document.querySelector('.sp-leadbox'), sticky = document.querySelector('.sp-sticky');
        if (lead && sticky) new IntersectionObserver(function (e) {
            sticky.classList.toggle('sp-sticky-off', e[e.length - 1].isIntersecting);
        }, { rootMargin: '0px 0px -90px 0px' }).observe(lead);
    }

    window.addEventListener('DOMContentLoaded', init);
    document.addEventListener('enhancedload', init);
    if (document.readyState !== 'loading') init();
})();

// „Zostaw kontakt”: wysyłka bez przeładowania strony. Bez skryptu formularz działa zwykłym wysłaniem.
(function () {
    function done(box, text) {
        box.innerHTML = '<div class="sp-lead-done" role="status" tabindex="-1"><i class="bi bi-check-circle-fill"></i><h3>Dziękujemy, wiadomość dotarła!</h3><p></p></div>';
        box.querySelector('p').textContent = text || 'Odezwiemy się najszybciej, jak się da.';
        box.firstChild.focus({ preventScroll: true });
        box.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }
    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (!form.matches || !form.matches('form[data-lead]') || !window.fetch) return;
        e.preventDefault();
        var btn = form.querySelector('button[type=submit]'), err = form.querySelector('.sp-lead-error');
        if (btn.disabled) return;
        btn.disabled = true;
        err.hidden = true;
        fetch(form.action, { method: 'POST', body: new URLSearchParams(new FormData(form)), headers: { Accept: 'application/json' } })
            .then(function (r) { return r.json(); })
            .then(function (r) {
                if (r.ok) return done(form.closest('.sp-leadbox'), r.message);
                throw new Error(r.message);
            })
            .catch(function (x) {
                err.textContent = x instanceof SyntaxError || x instanceof TypeError || !x.message ? 'Nie udało się wysłać. Sprawdź internet i spróbuj ponownie.' : x.message;
                err.hidden = false;
                btn.disabled = false;
            });
    });
})();

// Adres bez dopisków (?z=, fbclid…): serwer już je przeczytał. Bez tego klik w „Cennik” wczytywałby stronę od nowa bez źródła i bez odpowiedzi
// z pytań, a link skopiowany z paska adresu dalej udawałby wejście z Instagrama. Podglądu szkicu nie ruszamy.
(function () {
    function clean() {
        if (location.search && !/[?&]draft=/.test(location.search) && document.querySelector('.sp')) history.replaceState(history.state, '', location.pathname + location.hash);
    }
    document.addEventListener('enhancedload', clean);
    clean();
})();

// „Jaki masz cel?”: odsłaniamy kolejne pytania i gotową odpowiedź. Odpowiedzi jadą w adresie rezerwacji, nigdzie ich nie zapisujemy.
(function () {
    function go(q, at) {
        q.dataset.at = at;
        var h = q.querySelector('[data-step="' + at + '"] h3');
        if (h) h.focus({ preventScroll: true });
        var top = q.getBoundingClientRect().top;
        if (top < 70 || top > window.innerHeight * .6) q.scrollIntoView({ block: 'start', behavior: 'smooth' });
    }
    function label(q, name) {
        var b = q.querySelector('[data-pick="' + name + '"][aria-pressed="true"] span');
        return b ? b.textContent : '';
    }
    function result(q) {
        ['tempo', 'pora'].forEach(function (name) {
            q.querySelectorAll('[data-for-' + name + ']').forEach(function (el) { el.hidden = el.getAttribute('data-for-' + name) !== q.dataset[name]; });
        });
        q.querySelector('[data-q-sum]').textContent = [label(q, 'cel'), label(q, 'tempo'), label(q, 'pora')].join(' · ');
        var tail = 'cel=' + q.dataset.cel + '&tempo=' + q.dataset.tempo + '&pora=' + q.dataset.pora;
        q.querySelectorAll('a[data-plan]').forEach(function (a) {
            var base = a.dataset.base || (a.dataset.base = a.getAttribute('href'));
            if (base.indexOf('/book') === 0) a.href = base + (base.indexOf('?') < 0 ? '?' : '&') + tail;
        });
    }
    document.addEventListener('click', function (e) {
        if (!e.target.closest) return;
        var q = e.target.closest('[data-quiz]');
        if (!q) return;
        var pick = e.target.closest('[data-pick]'), back = e.target.closest('[data-back]');
        if (pick) {
            var step = pick.closest('[data-step]');
            step.querySelectorAll('[data-pick]').forEach(function (b) { b.setAttribute('aria-pressed', b === pick); });
            q.dataset[pick.dataset.pick] = pick.dataset.v;
            var next = +step.dataset.step + 1;
            if (next === 4) result(q);
            go(q, next);
        } else if (back) {
            go(q, +back.dataset.back);
        } else if (e.target.closest('[data-plan-lead]')) {
            var form = document.querySelector('form[data-lead]');
            if (!form) return;
            var goal = label(q, 'cel'), note = form.querySelector('[data-lead-plan-note]');
            form.querySelector('[data-lead-plan]').value = [q.dataset.cel, q.dataset.tempo, q.dataset.pora].join('.');
            note.querySelector('span').textContent = q.querySelector('[data-q-sum]').textContent;
            note.hidden = false;
            form.querySelectorAll('input[name="cel"]').forEach(function (r) { r.checked = r.value === goal; });
        }
    });
})();

// Film w nagłówku: najpierw strona, potem film. Przy oszczędzaniu danych, wolnym łączu i ograniczonych animacjach zostaje kadr
// z przyciskiem odtwarzania.
(function () {
    function setup(box) {
        if (box.dataset.film) return;
        box.dataset.film = '1';
        var v = box.querySelector('video'), btn = box.querySelector('[data-film-btn]');
        function look() {
            btn.setAttribute('aria-label', v.paused ? 'Odtwórz film' : 'Zatrzymaj film');
            btn.firstElementChild.className = 'bi ' + (v.paused ? 'bi-play-fill' : 'bi-pause-fill');
            box.classList.add('has-btn');
        }
        function play() {
            if (!v.src) v.src = v.dataset.src;
            v.muted = true;
            var p = v.play();
            if (p) p.catch(look);
        }
        v.addEventListener('playing', function () { box.classList.add('is-ready'); look(); });
        v.addEventListener('pause', look);
        v.addEventListener('error', function () { box.classList.remove('is-ready', 'has-btn'); });
        btn.addEventListener('click', function () { if (v.paused) play(); else v.pause(); });
        var net = navigator.connection || {};
        if (matchMedia('(prefers-reduced-motion: reduce)').matches || net.saveData || /(^|-)[23]g/.test(net.effectiveType || '')) { look(); return; }
        if (document.readyState === 'complete') play(); else window.addEventListener('load', play, { once: true });
    }
    function init() { document.querySelectorAll('[data-film]').forEach(setup); }
    document.addEventListener('enhancedload', init);
    if (document.readyState !== 'loading') init(); else document.addEventListener('DOMContentLoaded', init);
})();
