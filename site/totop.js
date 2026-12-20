'use strict';
// Pages légales : bouton « remonter » (sur l'accueil, il est géré par site.js).
(() => {
  const b = document.querySelector('.totop');
  if (!b) return;
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const upd = () => b.classList.toggle('show', scrollY > 500);
  addEventListener('scroll', upd, { passive: true }); upd();
  b.addEventListener('click', () => scrollTo({ top: 0, behavior: calm ? 'auto' : 'smooth' }));
})();
