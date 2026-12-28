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
