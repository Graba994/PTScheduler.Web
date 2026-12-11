// Generator regulaminu treningów (/wzor-regulaminu-treningow): tekst składa się w przeglądarce, nic nie wysyłamy.
// Kopiuj / pobierz .txt / drukuj. Działa po zwykłym wczytaniu i po nawigacji Blazora (enhancedload).
(function () {
    function esc(s) { return String(s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
    function hours(n) { n = Number(n) || 0; return n + ' ' + (n === 1 ? 'godzinę' : (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? 'godziny' : 'godzin'); }
    function weeks(n) { n = Number(n) || 0; return n + ' ' + (n === 1 ? 'tydzień' : (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? 'tygodnie' : 'tygodni'); }

    function build(f) {
        var v = function (n) { return (f.elements[n].value || '').trim(); };
        var nazwa = v('nazwa') || '[nazwa usługodawcy]', miasto = v('miasto') || '[miasto]', kontakt = v('kontakt') || '[e-mail lub telefon]';
        var czas = v('czas') || '60', odw = v('odwolanie') || '12', wazn = v('waznosc') || '6';
        var plat = f.elements.platnosc.value, online = f.elements.online.checked, para = f.elements.para.checked;
        var platTxt = plat === 'gory' ? 'z góry — przy zapisie na trening albo przy zakupie pakietu'
            : plat === 'przed' ? 'przed rozpoczęciem treningu' : 'po treningu, w dniu jego odbycia';
        var S = [];
        S.push(['Postanowienia ogólne', [
            'Regulamin określa zasady korzystania z treningów personalnych prowadzonych przez ' + nazwa + ', ' + miasto + ' (dalej: Trener).',
            'Kontakt z Trenerem: ' + kontakt + '.',
            'Zapisanie się na pierwszy trening oznacza zapoznanie się z regulaminem i jego akceptację.'
        ]]);
        S.push(['Zapisy i treningi', [
            'Na treningi można zapisać się przez aplikację, stronę internetową albo bezpośrednio u Trenera.',
            'Standardowy trening trwa ' + czas + ' minut, o ile oferta nie stanowi inaczej.',
            'Trener ustala plan treningowy na podstawie celów, możliwości i stanu zdrowia klienta.'
        ].concat(para ? ['Trening w parze prowadzony jest dla dwóch osób jednocześnie; zasady odwołań dotyczą każdej z osób osobno.'] : [])]);
        S.push(['Płatności i pakiety', [
            'Płatność za trening następuje ' + platTxt + '.',
            'Pakiety treningów są ważne przez ' + weeks(wazn) + ' od dnia zakupu. Niewykorzystane treningi po tym terminie przepadają.',
            'W uzasadnionych przypadkach (np. choroba potwierdzona zaświadczeniem) Trener może przedłużyć ważność pakietu.',
            'Aktualny cennik jest dostępny w aplikacji, na stronie internetowej albo u Trenera.'
        ]]);
        S.push(['Odwołania i spóźnienia', [
            'Trening można odwołać bez kosztów najpóźniej ' + hours(odw) + ' przed jego rozpoczęciem.',
            'Trening odwołany później albo nieobecność bez odwołania traktowane są jak trening odbyty (w pakiecie wejście jest odliczane).',
            'Spóźnienie klienta skraca trening — kończy się on o ustalonej godzinie.',
            'Jeśli trening odwołuje Trener, klient otrzymuje nowy termin albo zwrot za ten trening.'
        ]]);
        if (online) S.push(['Treningi online', [
            'Treningi online odbywają się przez połączenie wideo; link do spotkania klient otrzymuje przed treningiem.',
            'Klient zapewnia bezpieczne miejsce do ćwiczeń, odpowiedni sprzęt i stabilne połączenie z internetem.',
            'Brak połączenia z winy klienta traktowany jest jak nieobecność; problem po stronie Trenera — jak odwołanie przez Trenera.'
        ]]);
        S.push(['Zdrowie i bezpieczeństwo', [
            'Przed pierwszym treningiem klient wypełnia ankietę zdrowotną i informuje Trenera o chorobach, urazach, przyjmowanych lekach i ciąży.',
            'Klient niezwłocznie zgłasza Trenerowi złe samopoczucie, ból lub zmianę stanu zdrowia — także w trakcie treningu.',
            'Trener może przerwać trening albo zmienić ćwiczenia, jeśli wymaga tego bezpieczeństwo klienta.',
            'W razie wątpliwości co do stanu zdrowia Trener może poprosić o konsultację lekarską przed rozpoczęciem treningów.'
        ]]);
        S.push(['Dane osobowe', [
            'Administratorem danych osobowych klientów jest ' + nazwa + '. Dane przetwarzane są w celu prowadzenia treningów i rozliczeń, zgodnie z RODO.',
            'Informacje o stanie zdrowia przetwarzane są wyłącznie na podstawie wyraźnej zgody klienta, którą można w każdej chwili wycofać.',
            'Szczegóły, w tym prawa klienta, opisuje polityka prywatności.'
        ]]);
        var d = new Date(), date = ('0' + d.getDate()).slice(-2) + '.' + ('0' + (d.getMonth() + 1)).slice(-2) + '.' + d.getFullYear();
        S.push(['Postanowienia końcowe', [
            'O zmianach regulaminu Trener informuje klientów z co najmniej 14-dniowym wyprzedzeniem.',
            'W sprawach nieuregulowanych regulaminem zastosowanie mają przepisy prawa polskiego.',
            'Regulamin obowiązuje od ' + date + '.'
        ]]);
        return S;
    }

    function render(root) {
        var f = root.querySelector('form'), out = root.querySelector('[data-doc-out]');
        var S = build(f), html = '<h2>Regulamin treningów personalnych</h2>', txt = 'REGULAMIN TRENINGÓW PERSONALNYCH\n';
        S.forEach(function (sec, i) {
            html += '<h3>§ ' + (i + 1) + '. ' + esc(sec[0]) + '</h3><ol>';
            txt += '\n§ ' + (i + 1) + '. ' + sec[0] + '\n';
            sec[1].forEach(function (p, j) { html += '<li>' + esc(p) + '</li>'; txt += (j + 1) + '. ' + p + '\n'; });
            html += '</ol>';
        });
        out.innerHTML = html;
        root._txt = txt;
    }

    function flash(btn, text) {
        var old = btn.innerHTML; btn.innerHTML = '<i class="bi bi-check2"></i> ' + text;
        setTimeout(function () { btn.innerHTML = old; }, 1800);
    }

    function init() {
        var root = document.querySelector('[data-rules-gen]');
        if (!root || root.dataset.ready) return;
        root.dataset.ready = '1';
        var f = root.querySelector('form');
        f.addEventListener('input', function () { render(root); });
        f.addEventListener('change', function () { render(root); });
        root.querySelector('[data-doc-copy]').addEventListener('click', function (e) {
            var btn = e.currentTarget;
            if (navigator.clipboard) navigator.clipboard.writeText(root._txt).then(function () { flash(btn, 'Skopiowano'); });
        });
        root.querySelector('[data-doc-download]').addEventListener('click', function () {
            var a = document.createElement('a');
            a.href = URL.createObjectURL(new Blob([root._txt], { type: 'text/plain;charset=utf-8' }));
            a.download = 'regulamin-treningow.txt';
            document.body.appendChild(a); a.click(); a.remove();
            setTimeout(function () { URL.revokeObjectURL(a.href); }, 1000);
        });
        render(root);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
    document.addEventListener('DOMContentLoaded', function () {
        if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', init);
    });
})();
