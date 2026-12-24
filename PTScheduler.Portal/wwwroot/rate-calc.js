// Kalkulator stawki trenera (/kalkulator-stawki-trenera): liczy w przeglądarce, nic nie wysyła.
// Pola można przekazać w adresie (?cel=8000&koszty=2500…) — „Kopiuj link z wynikiem”. Działa też po nawigacji Blazora.
(function () {
    var FIELDS = ['cel', 'koszty', 'podatek', 'treningi', 'tygodnie', 'odwolania', 'poza'];
    var zl = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 0 });
    function up5(x) { return Math.ceil(x / 5) * 5; }
    function num(form, name) { var v = parseFloat(String(form.elements[name].value).replace(',', '.')); return isFinite(v) && v >= 0 ? v : 0; }

    function calc(root) {
        var f = root.querySelector('form');
        var cel = num(f, 'cel'), koszty = num(f, 'koszty'), podatek = Math.min(num(f, 'podatek'), 60) / 100;
        var treningi = num(f, 'treningi'), tygodnie = Math.min(num(f, 'tygodnie'), 52), odw = Math.min(num(f, 'odwolania'), 90) / 100, poza = num(f, 'poza');
        var przychod = (cel + koszty) / (1 - podatek);
        var realne = treningi * tygodnie / 12 * (1 - odw);
        var out = function (k, t) { var el = root.querySelector('[data-out="' + k + '"]'); if (el) el.textContent = t; };
        if (realne < 1) {
            out('cena', '—'); out('opis', 'Wpisz liczbę treningów i tygodni pracy.');
            ['p8', 'p12', 'para', 'godzina'].forEach(function (k) { out(k, '—'); });
            return;
        }
        var cena = up5(przychod / realne);
        var godzinyMies = (treningi * (1 - odw) + poza) * tygodnie / 12;
        out('cena', zl.format(cena) + ' zł');
        out('opis', 'przy ' + zl.format(Math.round(realne)) + ' treningach w miesiącu i ' + zl.format(up5(przychod)) + ' zł przychodu');
        out('p8', zl.format(up5(cena * 8 * 0.95)) + ' zł');
        out('p12', zl.format(up5(cena * 12 * 0.9)) + ' zł');
        out('para', zl.format(up5(cena * 0.65)) + ' zł');
        out('godzina', godzinyMies > 0 ? zl.format(Math.round((cel) / godzinyMies)) + ' zł na rękę' : '—');
    }

    function init() {
        var root = document.querySelector('[data-rate-calc]');
        if (!root || root.dataset.ready) return;
        root.dataset.ready = '1';
        var form = root.querySelector('form');
        var q = new URLSearchParams(location.search);
        FIELDS.forEach(function (k) { if (q.has(k) && form.elements[k]) form.elements[k].value = q.get(k); });
        form.addEventListener('input', function () { calc(root); });
        var share = root.querySelector('[data-rc-share]');
        if (share) share.addEventListener('click', function () {
            var p = new URLSearchParams();
            FIELDS.forEach(function (k) { p.set(k, form.elements[k].value); });
            var url = location.origin + location.pathname + '?' + p.toString() + '#kalkulator';
            var done = function () { share.innerHTML = '<i class="bi bi-check2"></i> Skopiowano'; setTimeout(function () { share.innerHTML = '<i class="bi bi-link-45deg"></i> Kopiuj link z wynikiem'; }, 2000); };
            if (navigator.clipboard) navigator.clipboard.writeText(url).then(done, function () { prompt('Skopiuj link:', url); });
            else prompt('Skopiuj link:', url);
        });
        calc(root);
        // „Wyślij na maila”: przed wysłaniem dokładamy bieżące liczby (wynik liczy serwer z tych samych wzorów).
        var lead = document.querySelector('[data-lead-form]');
        if (lead && !lead.dataset.ready) {
            lead.dataset.ready = '1';
            lead.addEventListener('submit', function () {
                FIELDS.forEach(function (k) { if (lead.elements[k] && form.elements[k]) lead.elements[k].value = form.elements[k].value; });
            });
        }
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
    document.addEventListener('DOMContentLoaded', function () {
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', init);
    });
})();
