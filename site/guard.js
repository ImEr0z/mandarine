'use strict';
// Garde du site : dissuade l'inspection (clic droit, raccourcis, outils de développement, console).
// À savoir : tout ce qui est envoyé au navigateur reste lisible par un développeur motivé. Ce n'est pas une protection
// de secret (il n'y en a aucun ici), c'est un frein. La vraie sécurité est dans la CSP et les en-têtes (vercel.json).
(() => {
  const stop = e => { e.preventDefault(); e.stopPropagation(); };

  // Clic droit et glisser-déposer des images.
  addEventListener('contextmenu', stop, true);
  addEventListener('dragstart', e => { if (e.target instanceof HTMLImageElement) stop(e); }, true);

  // Raccourcis qui ouvrent les outils, le code source ou l'enregistrement de la page.
  addEventListener('keydown', e => {
    const k = (e.key || '').toLowerCase(), c = e.ctrlKey || e.metaKey;
    const devtools = k === 'f12' || (c && e.shiftKey && 'ijckmne'.includes(k)) || (e.metaKey && e.altKey && 'ijcu'.includes(k));
    if (devtools || (c && (k === 'u' || k === 's'))) stop(e);
  }, true);

  // Outils ouverts : un « debugger » met la page en pause, ce qu'on mesure. Une sonde observe aussi la console.
  let lastHit = 0;
  const probe = new Image();
  Object.defineProperty(probe, 'id', { get() { lastHit = Date.now(); return ''; } });
  const log = console.debug.bind(console), clear = console.clear.bind(console);
  setInterval(() => {
    if (document.hidden) return; // onglet en arrière-plan : rien à mesurer
    const t = performance.now();
    debugger;
    if (performance.now() - t > 120) lastHit = Date.now();
    log(probe);
    clear();
    document.documentElement.classList.toggle('locked', Date.now() - lastHit < 2500);
  }, 1000);
})();
