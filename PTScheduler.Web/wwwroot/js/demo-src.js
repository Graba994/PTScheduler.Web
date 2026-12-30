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
