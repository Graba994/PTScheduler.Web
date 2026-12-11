// Dół ekranu: okienka (instalacja aplikacji, odcisk palca, powiadomienia, cookies) i Hantelek nie wchodzą na siebie.
// Mierzymy, ile miejsca od dołu zajmuje widoczne okienko po prawej stronie, i zapisujemy to w --dock-h —
// Hantelek (app.css) unosi się o tyle w górę. Zmiany wyłapuje MutationObserver (okienka pojawiają się z Blazora).
(() => {
    let queued = false;
    const update = () => {
        queued = false;
        let h = 0;
        const w = window.innerWidth, vh = window.innerHeight;
        document.querySelectorAll('.pwa-banner, .cookie-banner').forEach(el => {
            if (!el.offsetParent && getComputedStyle(el).position !== 'fixed') return;
            const r = el.getBoundingClientRect();
            if (r.width === 0 || r.height === 0) return;
            // Liczy się tylko to, co sięga prawej strony (tam stoi Hantelek).
            if (r.right < w - 140) return;
            h = Math.max(h, vh - r.top);
        });
        document.documentElement.style.setProperty('--dock-h', Math.round(h) + 'px');
    };
    const schedule = () => { if (!queued) { queued = true; requestAnimationFrame(update); } };
    const start = () => {
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
        window.addEventListener('resize', schedule);
        schedule();
    };
    if (document.body) start(); else document.addEventListener('DOMContentLoaded', start);
})();
