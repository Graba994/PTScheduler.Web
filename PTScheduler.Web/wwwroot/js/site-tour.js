// Samouczek edytora strony (/admin/site): osobne kroki na komputer i na telefon (inny układ), sam raz na urządzeniu,
// potem z przycisku „Samouczek”. Rysuje go ptTour (app-tour.js). W oknie konfiguratora „Gotowe” wraca do /witaj.
window.ptSiteTour = (() => {
    const small = () => matchMedia('(max-width: 991.98px)').matches;
    const key = () => 'pt-site-tour-' + (small() ? 'tel' : 'pc');
    const embedded = () => document.documentElement.classList.contains('pt-embed');
    const finish = embedded()
        ? 'Gdy skończysz, kliknij „Gotowe — wróć do konfiguratora”. Stronę opublikujesz tam jednym przyciskiem.'
        : 'Zmiany zapisują się w szkicu — klienci zobaczą je po kliknięciu „Opublikuj”.';
    const desktop = () => [
        { title: 'Edytor Twojej strony', text: 'Po lewej układasz stronę, po prawej od razu widzisz efekt. Pokażę Ci w 30 sekund, gdzie co jest.', icon: 'bi-globe2' },
        { title: 'Zakładki', text: 'Widgety to sekcje strony (opinie, cennik, terminy…). Wygląd to szablon i kolory. Ustawienia — m.in. przycisk zapisów.', target: '.sb-tabs', icon: 'bi-grid-1x2' },
        { title: 'Dodaj widget', text: 'Opinie, cennik, wolne terminy, galeria, pytania i odpowiedzi — kliknij, wybierz, gotowe. Widget na liście kliknij, żeby go edytować.', target: '.sb-add', icon: 'bi-plus-circle', need: '.sb-add' },
        { title: 'Podgląd na żywo', text: 'Tak wygląda strona po zmianach. Przełącznikiem nad podglądem sprawdzisz widok na komputerze i na telefonie.', target: '.sb-preview', icon: 'bi-eye' },
        { title: 'Zapis', text: finish, target: embedded() ? '.sb-embed-bar .btn' : '.sb-publish, .sb-status', icon: 'bi-rocket-takeoff' },
        { title: 'Samouczek wróci', text: 'Zawsze możesz go włączyć ponownie tym przyciskiem.', target: '.sb-tour-btn', icon: 'bi-signpost-split' },
    ];
    const phone = () => [
        { title: 'Edytor Twojej strony', text: 'Na telefonie edycja i podgląd są na zmianę. Pokażę Ci, jak się poruszać.', icon: 'bi-globe2' },
        { title: 'Edycja i podgląd', text: 'Tym przełącznikiem przechodzisz między edycją a podglądem strony.', target: '.sb-mobile-switch', icon: 'bi-phone' },
        { title: 'Zakładki', text: 'Widgety to sekcje strony, Wygląd to szablon i kolory, Ustawienia — m.in. przycisk zapisów.', target: '.sb-tabs', icon: 'bi-grid-1x2' },
        { title: 'Dodaj widget', text: 'Opinie, cennik, wolne terminy… Kliknij widget na liście, żeby go edytować.', target: '.sb-add', icon: 'bi-plus-circle', need: '.sb-add' },
        { title: 'Zapis', text: finish, target: embedded() ? '.sb-embed-bar .btn' : '.sb-publish, .sb-status', icon: 'bi-rocket-takeoff' },
        { title: 'Samouczek wróci', text: 'Włączysz go ponownie przyciskiem „Samouczek”.', target: '.sb-tour-btn', icon: 'bi-signpost-split' },
    ];
    function start() { if (window.ptTour) window.ptTour.start(small() ? phone() : desktop(), null); }
    function auto() {
        try { if (localStorage.getItem(key())) return; localStorage.setItem(key(), '1'); } catch (e) { return; }
        start();
    }
    // „Gotowe” w oknie konfiguratora: daj znać stronie /witaj, że można zamknąć okno i odświeżyć podgląd.
    function done() {
        if (window.parent && window.parent !== window) window.parent.postMessage({ type: 'pt-site-done' }, location.origin);
        else location.href = '/witaj?krok=site';
    }
    return { start, auto, done };
})();
