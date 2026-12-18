// Panel admina jako aplikacja (PWA): rejestracja service workera i przycisk „Zainstaluj panel”.
(function () {
  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('/panel-sw.js', { scope: '/panel' }).catch(() => { });
  }
  const standalone = window.matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
  const ios = /iphone|ipad|ipod/i.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  let deferred = null;

  function buttons() { return document.querySelectorAll('[data-panel-install]'); }
  function show(on) { buttons().forEach(b => { b.hidden = !on; }); }

  window.addEventListener('beforeinstallprompt', e => { e.preventDefault(); deferred = e; show(true); });
  window.addEventListener('appinstalled', () => { deferred = null; show(false); });

  // Blazor podmienia menu przy nawigacji — stan przycisku ustawiamy na nowo.
  new MutationObserver(() => show(!standalone && (deferred !== null || ios))).observe(document.documentElement, { childList: true, subtree: true });
  document.addEventListener('DOMContentLoaded', () => show(!standalone && (deferred !== null || ios)));

  document.addEventListener('click', async e => {
    const btn = e.target.closest('[data-panel-install]');
    if (!btn) return;
    if (deferred) {
      deferred.prompt();
      await deferred.userChoice.catch(() => null);
      deferred = null;
      show(false);
    } else if (ios) {
      alert('Na iPhonie / iPadzie: otwórz panel w Safari, stuknij „Udostępnij”, a potem „Do ekranu początkowego”.');
    }
  });
})();
