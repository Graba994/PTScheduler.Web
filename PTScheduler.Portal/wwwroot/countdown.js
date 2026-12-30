// Odliczanie do otwarcia zapisów (Countdown.razor): elementy [data-countdown="ISO UTC"] z polami [data-cd].
// Skanujemy co sekundę, więc działa też na stronach renderowanych interaktywnie.
(() => {
    const pad = n => String(n).padStart(2, '0');
    const tick = () => {
        document.querySelectorAll('[data-countdown]').forEach(el => {
            const target = Date.parse(el.dataset.countdown);
            if (Number.isNaN(target)) return;
            const left = Math.max(0, Math.floor((target - Date.now()) / 1000));
            const d = Math.floor(left / 86400), h = Math.floor(left % 86400 / 3600), m = Math.floor(left % 3600 / 60), s = left % 60;
            const set = (k, v) => { const x = el.querySelector(`[data-cd="${k}"]`); if (x && x.textContent !== v) x.textContent = v; };
            set('d', String(d)); set('dl', d === 1 ? 'dzień' : 'dni'); set('h', pad(h)); set('m', pad(m)); set('s', pad(s));
            if (left === 0 && !el.dataset.cdDone) {
                el.dataset.cdDone = '1';
                el.classList.add('is-done');
                if (el.dataset.cdReload === 'true') setTimeout(() => location.reload(), 1500);
            }
        });
    };
    tick();
    setInterval(tick, 1000);
})();
