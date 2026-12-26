// Poczta w Panelu: ramka z oryginałem maila dostaje wysokość treści (bez wewnętrznego przewijania).
// Ramka ma sandbox z allow-same-origin, ale bez allow-scripts — skrypty maila nie działają, a my możemy zmierzyć treść.
(function () {
    function fit(frame) {
        try {
            var doc = frame.contentDocument;
            if (!doc || !doc.documentElement) return;
            var h = Math.max(doc.documentElement.scrollHeight, doc.body ? doc.body.scrollHeight : 0);
            frame.style.height = Math.min(Math.max(h + 6, 120), 8000) + 'px';
        } catch (e) { /* inna domena — zostaje wysokość z CSS */ }
    }
    // load nie „bąbelkuje”, więc łapiemy go w fazie przechwytywania — działa też dla ramek dodanych przez Blazora.
    document.addEventListener('load', function (e) {
        var t = e.target;
        if (t && t.tagName === 'IFRAME' && t.classList.contains('ibx-frame')) {
            fit(t);
            setTimeout(function () { fit(t); }, 400); // czcionki i obrazki z data: mogą jeszcze zmienić układ
        }
    }, true);
    window.addEventListener('resize', function () {
        document.querySelectorAll('iframe.ibx-frame').forEach(fit);
    });
})();
