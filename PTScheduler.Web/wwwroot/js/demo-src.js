// Publiczne demo: zwijanie i rozwijanie dużego banera. Wybór trwa do zamknięcia karty (sessionStorage, sama jedynka, bez identyfikatora).
(function () {
    var root = document.documentElement, folded = root.hasAttribute('data-demo-fold');
    function apply() { if (root.hasAttribute('data-demo-fold') !== folded) root.toggleAttribute('data-demo-fold', folded); }
    document.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('button[data-demo-fold]');
        if (!b) return;
        folded = b.getAttribute('data-demo-fold') === '1';
        apply();
        try { if (folded) sessionStorage.setItem('demo-fold', '1'); else sessionStorage.removeItem('demo-fold'); } catch (err) { }
        // Kliknięty przycisk właśnie zniknął — klawiatura i czytnik ekranu trafiają na jego odpowiednik.
        var other = document.querySelector('button[data-demo-fold="' + (folded ? '0' : '1') + '"]');
        if (other) other.focus({ preventScroll: true });
    });
    // Przejście między stronami bez przeładowania przywraca atrybuty <html> z serwera — ustawiamy swój od nowa.
    new MutationObserver(apply).observe(root, { attributes: true, attributeFilter: ['data-demo-fold'] });
})();

// Publiczne demo: gość z reklamy ma w adresie ?src=kod. Pierwsza strona dopisuje kod do linków w pasku demo, a my pilnujemy,
// żeby został tam po przejściu dalej — dzięki temu zapis po obejrzeniu demo liczy się właściwej reklamie.
// Kod trzymamy tylko w zmiennej otwartej strony: bez cookie i bez pamięci przeglądarki.
(function () {
    var m = /[?&]src=([a-z0-9]{4,12})(&|$)/.exec(location.search), code = m && m[1];
    if (!code) return;
    function apply() {
        document.querySelectorAll('.demo-bar a[href]').forEach(function (a) {
            var href = a.getAttribute('href');
            if (/[?&]src=/.test(href)) return;
            var at = href.indexOf('#'), path = at < 0 ? href : href.slice(0, at), place = at < 0 ? '' : href.slice(at);
            a.setAttribute('href', path + (path.indexOf('?') >= 0 ? '&' : '?') + 'src=' + code + place);
        });
    }
    var tries = 0;
    (function hook() {
        if (window.Blazor && Blazor.addEventListener) { Blazor.addEventListener('enhancedload', apply); apply(); }
        else if (++tries < 50) setTimeout(hook, 200);
    })();
})();
