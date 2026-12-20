'use strict';
// Console : rappel contre l'auto-XSS. Ce site ne stocke rien (ni cookie, ni compte, ni jeton).
console.log('%cStop.', 'color:#d96a12;font:700 44px sans-serif');
console.log('Cette console est faite pour les développeurs. Ne colle jamais ici du code qu\'on t\'a donné, il peut voler tes données.');
// Politique Trusted Types : le seul endroit où du HTML est injecté passe par ici.
const TT = window.trustedTypes ? window.trustedTypes.createPolicy('mandarine', { createHTML: x => x }) : null;
const html = x => (TT ? TT.createHTML(x) : x);

// Démo interactive : le panneau de Mandarine, ses animations et sa bulle de fin.
(() => {
  const ICONS = {"zoom-out":"<circle cx=\"11\" cy=\"11\" r=\"8\" /><line x1=\"21\" x2=\"16.65\" y1=\"21\" y2=\"16.65\" /><line x1=\"8\" x2=\"14\" y1=\"11\" y2=\"11\" />","maximize-2":"<path d=\"M15 3h6v6\" /><path d=\"m21 3-7 7\" /><path d=\"m3 21 7-7\" /><path d=\"M9 21H3v-6\" />","minimize-2":"<path d=\"m14 10 7-7\" /><path d=\"M20 10h-6V4\" /><path d=\"m3 21 7-7\" /><path d=\"M4 14h6v6\" />","circle-user-round":"<path d=\"M17.925 20.056a6 6 0 0 0-11.851.001\" /><circle cx=\"12\" cy=\"11\" r=\"4\" /><circle cx=\"12\" cy=\"12\" r=\"10\" />","shield-check":"<path d=\"M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z\" /><path d=\"m9 12 2 2 4-4\" />","rotate-cw":"<path d=\"M21 12a9 9 0 1 1-9-9c2.52 0 4.93 1 6.74 2.74L21 8\" /><path d=\"M21 3v5h-5\" />","rotate-ccw":"<path d=\"M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8\" /><path d=\"M3 3v5h5\" />","flip-horizontal-2":"<path d=\"M10 12H8\" /><path d=\"M16 12h-2\" /><path d=\"M22 12h-2\" /><path d=\"M4 12H2\" /><path d=\"M7.298 20.288A1 1 0 0 0 8 22h8a1 1 0 0 0 .703-1.712l-3.991-3.99a1 1 0 0 0-1.424-.001z\" /><path d=\"M7.298 3.712A1 1 0 0 1 8 2h8a1 1 0 0 1 .703 1.712l-3.991 3.99a1 1 0 0 1-1.424.001z\" />","contrast":"<circle cx=\"12\" cy=\"12\" r=\"10\" /><path d=\"M12 18a6 6 0 0 0 0-12z\" />","scan":"<path d=\"M3 7V5a2 2 0 0 1 2-2h2\" /><path d=\"M17 3h2a2 2 0 0 1 2 2v2\" /><path d=\"M21 17v2a2 2 0 0 1-2 2h-2\" /><path d=\"M7 21H5a2 2 0 0 1-2-2v-2\" />","crop":"<path d=\"M6 2v14a2 2 0 0 0 2 2h14\" /><path d=\"M18 22V8a2 2 0 0 0-2-2H2\" />","pen-line":"<path d=\"M13 21h8\" /><path d=\"M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z\" />","eye-off":"<path d=\"M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.8 10.8 0 0 1-1.444 2.49\" /><path d=\"M14.084 14.158a3 3 0 0 1-4.242-4.242\" /><path d=\"M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143\" /><path d=\"m2 2 20 20\" />","sliders-horizontal":"<path d=\"M10 5H3\" /><path d=\"M12 19H3\" /><path d=\"M14 3v4\" /><path d=\"M16 17v4\" /><path d=\"M21 12h-9\" /><path d=\"M21 19h-5\" /><path d=\"M21 5h-7\" /><path d=\"M8 10v4\" /><path d=\"M8 12H3\" />","braces":"<path d=\"M8 3H7a2 2 0 0 0-2 2v5a2 2 0 0 1-2 2 2 2 0 0 1 2 2v5c0 1.1.9 2 2 2h1\" /><path d=\"M16 21h1a2 2 0 0 0 2-2v-5c0-1.1.9-2 2-2a2 2 0 0 1-2-2V5a2 2 0 0 0-2-2h-1\" />","image":"<rect width=\"18\" height=\"18\" x=\"3\" y=\"3\" rx=\"2\" ry=\"2\" /><circle cx=\"9\" cy=\"9\" r=\"2\" /><path d=\"m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21\" />","check":"<path d=\"M20 6 9 17l-5-5\" />","x":"<path d=\"M18 6 6 18\" /><path d=\"m6 6 12 12\" />","folder-open":"<path d=\"m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2\" />"};
  const $ = id => document.getElementById(id);
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const T = (title, g, suffix, fx) => ({ kind: 'tool', t: title, g, suffix, fx });
  const E = (title, g) => ({ kind: 'editor', t: title, g });
  const C = (title, ext) => ({ kind: 'convert', t: title, ext });
  const PAGES = [
    { name: 'Convertir', acts: [C('PNG', 'png'), C('JPG', 'jpg'), C('PDF', 'pdf'), C('WEBP', 'webp'), C('AVIF', 'avif'), C('GIF', 'gif'), C('BMP', 'bmp'), C('TIFF', 'tiff')] },
    { name: 'Outils', acts: [
      T('Réduire de 50 %', 'zoom-out', '50%', s => s.scale *= .65), T('Max 1920 px', 'maximize-2', '1920px'), T('Compresser', 'minimize-2', 'compressée'),
      T('Icône 512 px', 'circle-user-round', 'icône', s => s.round = 1), T('Sans métadonnées', 'shield-check', 'sans métadonnées'),
      T('Pivoter à droite', 'rotate-cw', 'pivotée', s => s.rot += 90), T('Pivoter à gauche', 'rotate-ccw', 'pivotée', s => s.rot -= 90), T('Miroir', 'flip-horizontal-2', 'miroir', s => s.flip *= -1)] },
    { name: 'Outils', acts: [
      T('Noir et blanc', 'contrast', 'noir et blanc', s => s.gray = 1), T('Rogner automatiquement', 'scan', 'rognée', s => s.scale *= 1.25),
      E('Recadrer', 'crop'), E('Annoter', 'pen-line'), E('Flouter / masquer', 'eye-off'), E('Ajuster / redresser', 'sliders-horizontal'),
      { kind: 'b64', t: 'Copier en Base64', g: 'braces' }, { kind: 'wall', t: 'Mettre en fond d\'écran', g: 'image' }] },
  ];
  const TOTAL = PAGES.reduce((n, p) => n + p.acts.length, 0);
  const desc = a => a.kind === 'convert' ? `Convertir en ${a.t}` : a.t;

  const desk = $('desk'), wpos = $('wpos'), wheel = $('wheel'), secs = $('wsecs'), pill = $('pill'), cap = $('cap'),
        toast = $('toast'), files = $('files'), orig = $('orig'), nudge = $('nudge'), note = $('note'), turnBtn = $('turn');
  let page = 0, open = false, busy = false, hinted = null, tried = new Set(), results = [], toastTimer, last = null;
  const SIZE = '2,4 Mo';

  // ---- Géométrie : secteur annulaire à coins arrondis, comme WheelSegment.cs ----
  const CX = 170, R1 = 66, R2 = 166, INSET = 4.5, EDGE = 7;
  const pt = (r, d) => { const a = d * Math.PI / 180; return [+(CX + r * Math.cos(a)).toFixed(2), +(CX + r * Math.sin(a)).toFixed(2)]; };
  const shift = r => Math.asin(Math.min(1, EDGE / r)) * 180 / Math.PI;
  function sector(start, sweep) {
    const end = start + sweep, a1 = R1 + INSET, a2 = R2 - INSET, big = sweep - 2 * shift(a2) > 180 ? 1 : 0;
    const [p, q] = pt(a2, start + shift(a2)), [r, s] = pt(a2, end - shift(a2)), [u, v] = pt(a1, end - shift(a1)), [w, x] = pt(a1, start + shift(a1));
    return `M${p} ${q}A${a2} ${a2} 0 ${big} 1 ${r} ${s}L${u} ${v}A${a1} ${a1} 0 ${big} 0 ${w} ${x}Z`;
  }
  const icon = n => `<svg viewBox="0 0 24 24" aria-hidden="true">${ICONS[n]}</svg>`;

  function render() {
    const acts = PAGES[page].acts, sweep = 360 / acts.length;
    secs.innerHTML = html(acts.map((a, i) => {
      const start = -90 - sweep / 2 + i * sweep, d = sector(start, sweep), [lx, ly] = pt((R1 + R2) / 2, start + sweep / 2);
      const body = a.kind === 'convert' ? `<div class="lbl f">${a.t}</div>` : `<div class="lbl${a.t.length > 9 ? ' s' : ''}">${icon(a.g)}<span>${a.t}</span></div>`;
      return `<g class="sec" role="button" tabindex="0" data-i="${i}" aria-label="${i + 1}. ${desc(a)}"><g class="gl"><path class="tile" d="${d}"/></g><path class="sheen" d="${d}" fill="url(#sh)" stroke="url(#sh)"/><foreignObject x="${lx - 42}" y="${ly - 35}" width="84" height="70">${body}</foreignObject></g>`;
    }).join(''));
    hint(null);
  }
  function hint(a) {
    hinted = a;
    pill.textContent = a ? a.t : SIZE;
    cap.textContent = a ? desc(a) : `${PAGES[page].name} · page ${page + 1}/${PAGES.length} · Maj : page suivante`;
  }
  secs.addEventListener('mouseover', e => { const g = e.target.closest('.sec'); if (g) hint(PAGES[page].acts[+g.dataset.i]); });
  secs.addEventListener('mouseout', e => { if (e.target.closest('.sec') && !e.relatedTarget?.closest?.('.sec')) hint(null); });
  secs.addEventListener('focusin', e => { const g = e.target.closest('.sec'); if (g) hint(PAGES[page].acts[+g.dataset.i]); });
  secs.addEventListener('focusout', () => hint(null));
  secs.addEventListener('click', e => { const g = e.target.closest('.sec'); if (g) run(+g.dataset.i); });
  secs.addEventListener('keydown', e => { const g = e.target.closest('.sec'); if (g && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); run(+g.dataset.i); } });
  pill.addEventListener('click', turn);

  // ---- Animations (mêmes durées et courbes que ConverterPanel.xaml.cs) ----
  const EASE_OUT = 'cubic-bezier(.215,.61,.355,1)', EASE_IN = 'cubic-bezier(.55,.055,.675,.19)', EASE_INOUT = 'cubic-bezier(.645,.045,.355,1)';
  function openWheel(byKey) {
    if (open || busy) return;
    open = true; page = 0; render(); nudge.hidden = true; desk.classList.remove('hint'); turnBtn.classList.remove('attn'); orig.classList.add('sel');
    wpos.classList.add('show'); turnBtn.textContent = 'Page suivante'; note.textContent = '';
    if (!calm) wheel.animate([{ transform: 'scale(.3)', opacity: 0 }, { transform: 'scale(1)', opacity: 1 }], { duration: 340, easing: EASE_OUT });
    if (byKey) pill.focus({ preventScroll: true });
  }
  // Un petit rebond (il gonfle un peu), puis il rétrécit jusqu'à disparaître.
  function closeWheel(done) {
    if (!open) return;
    open = false; turnBtn.textContent = 'Ouvrir la roue';
    const finish = () => { wpos.classList.remove('show'); wheel.getAnimations().forEach(x => x.cancel()); done && done(); };
    if (calm) return finish();
    wheel.style.pointerEvents = 'none';
    wheel.animate([
      { transform: 'scale(1)', opacity: 1, offset: 0, easing: EASE_OUT },
      { transform: 'scale(1.07)', opacity: 1, offset: 90 / 320, easing: EASE_INOUT },
      { transform: 'scale(0)', opacity: 1, offset: 230 / 320, easing: EASE_IN },
      { transform: 'scale(0)', opacity: 0, offset: 1 }], { duration: 320, fill: 'forwards' });
    setTimeout(() => { wheel.style.pointerEvents = ''; finish(); }, 330);
  }
  function turn() {
    if (!open) return openWheel();
    if (busy) return;
    page = (page + 1) % PAGES.length; render();
  }

  // ---- Résultat : fichier créé à côté, bulle de fin ----
  const stateFresh = () => ({ rot: 0, flip: 1, scale: 1, gray: 0, round: 0 });
  function addFile(name, ext, st) {
    const el = document.createElement('div');
    el.className = 'file hl pop';
    const th = document.createElement('div'); th.className = 'thumb'; if (st.round) th.style.borderRadius = '50%';
    const img = document.createElement('img'); img.src = 'images/icon.png'; img.alt = '';
    img.style.transform = `rotate(${st.rot}deg) scaleX(${st.flip}) scale(${st.scale})`; img.style.filter = st.gray ? 'grayscale(1)' : 'none';
    const tag = document.createElement('b'); tag.textContent = ext.toUpperCase(); th.append(img, tag);
    const nm = document.createElement('span'); nm.className = 'n'; nm.textContent = name;
    el.append(th, nm);
    files.append(el); setTimeout(() => el.classList.remove('hl'), 1400);
    results.push(el);
    while (results.length > 3) removeFile(results[0]);
    return el;
  }
  function removeFile(el) { results = results.filter(x => x !== el); el.classList.add('out'); setTimeout(() => el.remove(), 260); }

  function showToast(title, sub, { open: onOpen, undo, buttons = true } = {}) {
    clearTimeout(toastTimer);
    $('tt').textContent = title; $('ts').textContent = sub;
    $('tb').style.display = buttons && (onOpen || undo) ? '' : 'none';
    $('tundo').style.display = undo ? '' : 'none';
    $('topen').style.display = onOpen ? '' : 'none';
    $('tundo').onclick = undo || null; $('topen').onclick = onOpen || null;
    toast.style.display = 'block';
    if (!calm) toast.animate([{ opacity: 0, transform: 'scale(.97)' }, { opacity: 1, transform: 'scale(1)' }], { duration: 180, easing: EASE_OUT });
    toast.style.opacity = 1;
    armToast(7000);
  }
  function armToast(ms) { clearTimeout(toastTimer); toastTimer = setTimeout(hideToast, ms); }
  function hideToast() {
    clearTimeout(toastTimer);
    if (calm || toast.style.display === 'none') { toast.style.display = 'none'; return; }
    toast.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 160 }).onfinish = () => { toast.style.display = 'none'; };
    toast.style.opacity = 0;
    setTimeout(() => { toast.style.display = 'none'; }, 200);
  }
  toast.addEventListener('mouseenter', () => clearTimeout(toastTimer));
  toast.addEventListener('mouseleave', () => armToast(2500));
  $('tclose').onclick = hideToast;

  let stem = 'photo';
  function run(i) {
    if (!open || busy) return;
    const a = PAGES[page].acts[i]; busy = true; last = null;
    tried.add(page + ':' + i);
    $('count').textContent = `${tried.size} / ${TOTAL} actions essayées` + (tried.size === TOTAL ? '. Bravo, tu as tout vu !' : '');
    $('pbar').style.width = tried.size / TOTAL * 100 + '%';
    closeWheel(() => {});
    setTimeout(() => { busy = false; outcome(a); }, calm ? 0 : 340);
  }
  function outcome(a) {
    if (a.kind === 'convert' || a.kind === 'tool') {
      const st = stateFresh(); if (a.fx) a.fx(st);
      const ext = a.kind === 'convert' ? a.ext : 'png';
      const name = a.kind === 'convert' ? `${stem}${ext === 'png' ? ' (2)' : ''}.${ext}` : `${stem} - ${a.suffix}.png`;
      const el = addFile(name, ext, st);
      const title = a.kind === 'convert' ? `Converti en ${a.t}` : `${a.t} : terminé`;
      showToast(title, `photo.png → ${name}`, {
        open: () => { hideToast(); el.classList.add('hl'); note.textContent = 'Dans Mandarine, le fichier s\'ouvre avec ton appli habituelle.'; setTimeout(() => { el.classList.remove('hl'); note.textContent = ''; }, 2600); },
        undo: () => { removeFile(el); showToast('Conversion annulée', '1 élément placé dans la corbeille.', { buttons: false }); armToast(3000); },
      });
    } else if (a.kind === 'editor') {
      showToast(`${a.t}`, 'Ici, une fenêtre d\'édition s\'ouvre sur ton image.', { buttons: false });
    } else if (a.kind === 'b64') {
      showToast('Copié dans le presse-papiers', 'L\'image, en Base64, prête à coller.', { buttons: false });
    } else {
      desk.classList.add('walls'); showToast('Mettre en fond d\'écran : terminé', 'Le bureau prend les couleurs de la mandarine.', { buttons: false });
      setTimeout(() => desk.classList.remove('walls'), 5000);
    }
    last = null; hint(null);
  }

  // ---- Interactions globales ----
  const visible = () => { const r = $('essai').getBoundingClientRect(); return r.top < innerHeight * .6 && r.bottom > innerHeight * .4; };
  addEventListener('keydown', e => {
    if (!visible() || e.ctrlKey || e.metaKey || document.getElementById('warn').open) return;
    if ((e.key === 'Shift' || e.key === 'Alt') && !e.repeat) { e.preventDefault(); open ? turn() : openWheel(true); }
    else if (open && /^[1-8]$/.test(e.key) && !e.altKey) run(+e.key - 1);
    else if (open && e.key === 'Escape') closeWheel();
  });
  orig.addEventListener('click', e => { e.stopPropagation(); openWheel(); });
  turnBtn.addEventListener('click', turn);
  desk.addEventListener('click', e => { if (open && !wpos.contains(e.target)) closeWheel(); });

  // Le panneau garde sa taille réelle ; sur un petit écran on le réduit.
  const fit = () => { const w = desk.clientWidth; wpos.style.setProperty('--s', Math.min(1, (w - 24) / 340)); wpos.style.left = '50%'; };
  new ResizeObserver(fit).observe(desk); fit();
  render();
})();

// Animation : un curseur clique une ligne du PDF, la remplace, valide, puis annule. Ensuite, c'est à toi.
(() => {
  const root = document.getElementById('pdfdemo');
  if (!root) return;
  const $ = id => document.getElementById(id);
  const stage = $('ed-stage'), cur = $('fcur'), rip = cur.querySelector('.rip'), chip = $('chip'), undoB = $('ed-undo'), saveB = $('ed-save'),
        hintEl = $('ed-hint'), lines = [...root.querySelectorAll('.ln')];
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const EDITS = [[1, 'Loyer mensuel : 920 €'], [2, 'Date d\'entrée : 1er avril 2026'], [3, 'Caution : 1 840 €']];
  const CANCEL = Symbol('cancel');
  let run = 0, user = false, playing = false, inView = false, n = 0;

  const alive = id => id === run && !user && inView;
  const sleep = (ms, id) => new Promise((res, rej) => setTimeout(() => (alive(id) ? res() : rej(CANCEL)), ms));
  const txt = ln => ln.querySelector('.ltx');
  const caret = (ln, on) => { ln.querySelector('.caret')?.remove(); if (on) { const c = document.createElement('i'); c.className = 'caret'; ln.append(c); } };
  const pos = (el, dx, dy) => { const s = stage.getBoundingClientRect(), r = el.getBoundingClientRect(); return [r.left - s.left + r.width * dx, r.top - s.top + r.height * dy]; };
  const reset = () => {
    lines.forEach(l => { txt(l).textContent = l.dataset.orig; l.className = 'ln'; caret(l, false); });
    chip.classList.remove('on'); saveB.classList.remove('pulse');
  };

  async function play() {
    if (playing || user || calm) return;
    playing = true; const id = ++run;
    try {
      while (true) {
        reset();
        const [i, text] = EDITS[n++ % EDITS.length], ln = lines[i];
        cur.style.transition = 'none'; cur.style.opacity = 1;
        cur.style.translate = `${stage.clientWidth - 30}px ${stage.clientHeight - 20}px`; void cur.offsetWidth; cur.style.transition = '';
        await sleep(500, id);
        let [x, y] = pos(lines[0], .45, .5); cur.style.translate = `${x}px ${y}px`; await sleep(900, id);
        lines[0].classList.add('hov'); await sleep(350, id); lines[0].classList.remove('hov');
        [x, y] = pos(ln, .6, .55); cur.style.translate = `${x}px ${y}px`; await sleep(900, id);
        ln.classList.add('hov'); await sleep(450, id);
        const tap = async () => { rip.classList.remove('go'); void rip.offsetWidth; rip.classList.add('go'); cur.animate([{ scale: 1 }, { scale: .8 }, { scale: 1 }], { duration: 180 }); await sleep(240, id); };
        await tap(); ln.classList.remove('hov'); ln.classList.add('edit'); caret(ln, true);
        await sleep(280, id); await tap();                        // double-clic : toute la ligne est sélectionnée
        caret(ln, false); ln.classList.add('sel'); await sleep(700, id);
        ln.classList.remove('sel'); txt(ln).textContent = ''; caret(ln, true);
        for (const ch of text) { txt(ln).textContent += ch; await sleep(55 + Math.random() * 55, id); }
        await sleep(550, id);
        caret(ln, false); ln.classList.remove('edit'); ln.classList.add('ok'); chip.classList.add('on'); saveB.classList.add('pulse');   // Entrée : validé
        await sleep(1500, id); saveB.classList.remove('pulse');
        [x, y] = pos(undoB, .5, .6); cur.style.translate = `${x}px ${y}px`; await sleep(950, id);   // Ctrl+Z
        await tap(); txt(ln).textContent = ln.dataset.orig; ln.classList.remove('ok'); chip.classList.remove('on');
        await sleep(1300, id);
      }
    } catch (e) { if (e !== CANCEL) throw e; }
    finally { playing = false; if (!user) { cur.style.opacity = 0; reset(); } }
  }

  // ---- À toi : clique une ligne et tape ----
  const stack = [];
  function takeOver() {
    if (user) return;
    user = true; run++; root.classList.add('user'); cur.style.opacity = 0; reset();
    hintEl.textContent = 'À toi. Clique une ligne et tape, Entrée valide et le bouton Annuler défait.';
    lines.forEach(l => {
      l.contentEditable = 'true'; l.spellcheck = false; let before = null;
      l.addEventListener('focus', () => { before = l.textContent; l.classList.add('edit'); });
      l.addEventListener('beforeinput', () => { if (before === null) before = l.textContent; });
      l.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); l.blur(); } });
      l.addEventListener('blur', () => {
        l.classList.remove('edit');
        if (before !== null && l.textContent !== before) { stack.push([l, before]); l.classList.remove('ok'); void l.offsetWidth; l.classList.add('ok'); chip.classList.add('on'); saveB.classList.add('pulse'); setTimeout(() => { chip.classList.remove('on'); saveB.classList.remove('pulse'); }, 1600); }
        before = null;
      });
    });
  }
  root.querySelector('.paper').addEventListener('pointerdown', takeOver);
  undoB.addEventListener('click', () => { takeOver(); const s = stack.pop(); if (s) { s[0].textContent = s[1]; s[0].classList.remove('ok'); } });
  saveB.addEventListener('click', () => { saveB.classList.remove('pulse'); void saveB.offsetWidth; saveB.classList.add('pulse'); saveB.textContent = 'Enregistré'; setTimeout(() => { saveB.textContent = 'Enregistrer'; saveB.classList.remove('pulse'); }, 1500); });

  const check = () => {
    const r = root.getBoundingClientRect(), v = r.top < innerHeight * .8 && r.bottom > innerHeight * .2 && r.left < innerWidth && r.right > 0;
    if (v !== inView) { inView = v; if (v) play(); }
  };
  addEventListener('scroll', check, { passive: true }); addEventListener('resize', check); check();
  if (calm) takeOver();
})();

// Animation : le noir, puis le flou, appliqués vite sur deux lignes.
(() => {
  const root = document.getElementById('rxdemo');
  if (!root) return;
  const $ = id => document.getElementById(id);
  const stage = $('rx-stage'), paper = $('rx-paper'), cur = $('rx-cur'), chip = $('rx-chip'), rip = cur.querySelector('.rip'),
        tBlack = $('rx-t-black'), tBlur = $('rx-t-blur'), a = $('rx-a'), b = $('rx-b'), l2 = $('rx-l2'), l3 = $('rx-l3');
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const CANCEL = Symbol('cancel');
  let run = 0, inView = false, playing = false;
  const sleep = (ms, id) => new Promise((res, rej) => setTimeout(() => (id === run && inView ? res() : rej(CANCEL)), ms));
  const posIn = (box, el, dx, dy) => { const s = box.getBoundingClientRect(), r = el.getBoundingClientRect(); return [r.left - s.left + r.width * dx, r.top - s.top + r.height * dy]; };
  const go = (el, dx, dy) => { const [x, y] = posIn(stage, el, dx, dy); cur.style.translate = `${x}px ${y}px`; };
  function place(rect, line, kind, instant) {
    const p = paper.getBoundingClientRect(), l = line.getBoundingClientRect();
    rect.className = 'rx' + (kind ? ' ' + kind : '');
    rect.style.left = (l.left - p.left) + 'px'; rect.style.top = (l.top - p.top) + 'px'; rect.style.height = l.height + 'px';
    rect.style.transition = 'none'; rect.style.width = instant ? l.width + 'px' : '0px'; void rect.offsetWidth; rect.style.transition = '';
    if (!instant) rect.style.width = l.width + 'px';
  }
  const reset = () => { a.className = 'rx hide'; b.className = 'rx hide'; tBlack.classList.remove('on'); tBlur.classList.remove('on'); chip.classList.remove('on'); };
  const tap = async id => { rip.classList.remove('go'); void rip.offsetWidth; rip.classList.add('go'); cur.animate([{ scale: 1 }, { scale: .8 }, { scale: 1 }], { duration: 150 }); await sleep(180, id); };

  async function play() {
    if (playing || calm) return;
    playing = true; const id = ++run;
    try {
      while (true) {
        reset();
        cur.style.transition = 'none'; cur.style.opacity = 1; cur.style.translate = `${stage.clientWidth - 30}px ${stage.clientHeight - 20}px`; void cur.offsetWidth; cur.style.transition = '';
        await sleep(350, id);
        go(tBlack, .5, .6); await sleep(520, id); await tap(id); tBlack.classList.add('on');       // outil Noir
        go(l2, .04, .5); await sleep(520, id);
        place(a, l2, '', false); go(l2, .96, .5); await sleep(380, id);                            // on trace
        a.classList.add('black'); await sleep(260, id);                                           // noir posé
        go(tBlur, .5, .6); await sleep(520, id); await tap(id); tBlack.classList.remove('on'); tBlur.classList.add('on');   // outil Flou
        go(l3, .04, .5); await sleep(520, id);
        place(b, l3, '', false); go(l3, .96, .5); await sleep(380, id);
        b.classList.add('blur'); await sleep(260, id);                                            // flou posé
        chip.classList.add('on'); await sleep(1700, id);
      }
    } catch (e) { if (e !== CANCEL) throw e; }
    finally { playing = false; cur.style.opacity = 0; reset(); }
  }
  const check = () => {
    const r = root.getBoundingClientRect(), v = r.top < innerHeight * .85 && r.bottom > innerHeight * .15 && r.left < innerWidth && r.right > 0;
    if (v !== inView) { inView = v; if (v) play(); }
  };
  addEventListener('scroll', check, { passive: true }); addEventListener('resize', check); check();
  if (calm) { place(a, l2, 'black', true); place(b, l3, 'blur', true); chip.classList.add('on'); }
})();

// Trois animations jouées en boucle quand elles sont à l'écran : retoucher une image, ranger des fichiers, lire un scan.
(() => {
  const $ = id => document.getElementById(id);
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  const CANCEL = Symbol('cancel');
  const at = (box, el, fx, fy) => { const s = box.getBoundingClientRect(), r = el.getBoundingClientRect(); return [r.left - s.left + r.width * fx, r.top - s.top + r.height * fy]; };

  // script = { reset(), final(), run({ w, go, tap, sleep }) }
  function loop(rootId, curId, stageId, script) {
    const root = $(rootId);
    if (!root) return;
    const stage = $(stageId), cur = $(curId), rip = cur.querySelector('.rip');
    let run = 0, inView = false, playing = false;
    async function play() {
      if (playing) return;
      playing = true; const id = ++run;
      const w = ms => new Promise((res, rej) => setTimeout(() => (id === run && inView ? res() : rej(CANCEL)), ms));
      const go = async (el, fx = .5, fy = .5, ms = 520) => { const [x, y] = at(stage, el, fx, fy); cur.style.translate = `${x}px ${y}px`; await w(ms); };
      const tap = async () => { rip.classList.remove('go'); void rip.offsetWidth; rip.classList.add('go'); cur.animate([{ scale: 1 }, { scale: .8 }, { scale: 1 }], { duration: 150 }); await w(180); };
      try {
        while (true) {
          script.reset();
          cur.style.transition = 'none'; cur.style.opacity = 1; cur.style.translate = `${stage.clientWidth - 30}px ${stage.clientHeight - 20}px`; void cur.offsetWidth; cur.style.transition = '';
          await w(350);
          await script.run({ w, go, tap });
        }
      } catch (e) { if (e !== CANCEL) throw e; }
      finally { playing = false; cur.style.opacity = 0; script.reset(); }
    }
    const check = () => {
      const r = root.getBoundingClientRect(), v = r.top < innerHeight * .85 && r.bottom > innerHeight * .15 && r.left < innerWidth && r.right > 0;
      if (v !== inView) { inView = v; if (v && !calm) play(); }
    };
    addEventListener('scroll', check, { passive: true }); addEventListener('resize', check); check();
    if (calm) script.final();
  }

  // ---- Images : recadrer, convertir, annoter ----
  {
    const photo = $('im-photo'), crop = $('im-crop'), arrow = $('im-arrow'), note = $('im-note'), fmt = $('im-fmt'), size = $('im-size'), chip = $('im-chip'), tx = $('im-chiptx'),
          tc = $('im-t-crop'), tv = $('im-t-conv'), tn = $('im-t-note'), chips = [...fmt.querySelectorAll('span')];
    const tools = [tc, tv, tn];
    const say = t => { tx.textContent = t; chip.classList.add('on'); };
    loop('imdemo', 'im-cur', 'im-stage', {
      reset() {
        photo.classList.remove('cropped'); crop.className = 'crop'; arrow.classList.remove('on'); note.classList.remove('on'); fmt.classList.remove('on');
        chips.forEach((c, i) => c.classList.toggle('sel', i === 0)); size.textContent = '2,4 Mo'; chip.classList.remove('on'); tools.forEach(t => t.classList.remove('on'));
      },
      final() { photo.classList.add('cropped'); fmt.classList.add('on'); chips.forEach((c, i) => c.classList.toggle('sel', i === 1)); size.textContent = '2,4 Mo → 380 Ko'; arrow.classList.add('on'); note.classList.add('on'); say('Terminé'); },
      async run({ w, go, tap }) {
        await go(tc, .5, .6); await tap(); tc.classList.add('on'); crop.classList.add('on'); await w(250);       // Recadrer
        await go(photo, 1, 1, 420); crop.classList.add('set'); await go(photo, .92, .85, 560); await w(250);      // on tire la poignée
        crop.classList.remove('on'); photo.classList.add('cropped'); say('Recadrée'); await w(550);
        tc.classList.remove('on');
        await go(tv, .5, .6); await tap(); tv.classList.add('on'); fmt.classList.add('on'); await w(250);          // Convertir
        await go(chips[1], .5, .5); await tap(); chips[0].classList.remove('sel'); chips[1].classList.add('sel'); size.textContent = '2,4 Mo → 380 Ko'; say('Convertie en JPG'); await w(750);
        tv.classList.remove('on');
        await go(tn, .5, .6); await tap(); tn.classList.add('on'); arrow.classList.add('on'); await w(380); note.classList.add('on'); say('Annotée');  // Annoter
        await w(1700);
      },
    });
  }

  // ---- Ranger : renommer, doublons, trier ----
  {
    const rowsEl = $('rg-rows'), rows = [...rowsEl.querySelectorAll('.fr')], names = rows.map(r => r.querySelector('.nm').textContent),
          pat = $('rg-pat'), pt = $('rg-pt'), chip = $('rg-chip'), tx = $('rg-chiptx'), f1 = $('rg-f1'), f2 = $('rg-f2'),
          t1 = $('rg-t1'), t2 = $('rg-t2'), t3 = $('rg-t3');
    const count = f => +f.querySelector('b').textContent;
    const bump = f => { f.querySelector('b').textContent = count(f) + 1; f.classList.remove('bump'); void f.offsetWidth; f.classList.add('bump'); };
    const say = t => { tx.textContent = t; chip.classList.add('on'); };
    loop('rgdemo', 'rg-cur', 'rg-stage', {
      reset() {
        rows.forEach((r, i) => { r.className = 'fr ' + (i < 3 ? 'img' : 'pdf'); r.getAnimations().forEach(a => a.cancel()); r.querySelector('.nm').textContent = names[i]; });
        pat.classList.remove('on'); rowsEl.classList.remove('empty'); pt.textContent = ''; chip.classList.remove('on'); [t1, t2, t3].forEach(t => t.classList.remove('on'));
        f1.querySelector('b').textContent = 0; f2.querySelector('b').textContent = 0;
      },
      final() { rowsEl.classList.add('empty'); rows[2].classList.add('gone'); rows.forEach((r, i) => { if (i !== 2) r.classList.add('gone'); }); f1.querySelector('b').textContent = 2; f2.querySelector('b').textContent = 2; say('Rangé'); },
      async run({ w, go, tap }) {
        await go(t1, .5, .6); await tap(); t1.classList.add('on'); pat.classList.add('on');                          // Renommer
        for (const ch of 'vacances_{n}') { pt.textContent += ch; await w(55); }
        await w(200);
        for (let i = 0; i < 3; i++) { rows[i].classList.add('ren'); rows[i].querySelector('.nm').textContent = `vacances_${i + 1}.jpg`; await w(170); }
        say('3 renommés'); await w(600);
        t1.classList.remove('on'); pat.classList.remove('on'); chip.classList.remove('on');
        await go(t2, .5, .6); await tap(); t2.classList.add('on');                                                  // Doublons
        rows[2].classList.add('dup'); await go(rows[2], .72, .5); await w(500); await tap();
        rows[2].classList.add('gone'); say('1 doublon supprimé'); await w(700);
        t2.classList.remove('on'); chip.classList.remove('on');
        await go(t3, .5, .6); await tap(); t3.classList.add('on');                                                  // Trier par type
        for (const i of [0, 1, 3, 4]) {
          const r = rows[i], f = r.classList.contains('img') ? f1 : f2, [x, y] = at(r, f, .5, .5), [rx, ry] = at(r, r, .5, .5);
          r.animate([{ translate: '0 0', opacity: 1, scale: 1 }, { translate: `${x - rx}px ${y - ry}px`, opacity: 0, scale: .4 }], { duration: 420, easing: 'cubic-bezier(.5,0,.8,.4)', fill: 'forwards' });
          await w(260); bump(f); r.classList.add('gone');
        }
        await w(350); rowsEl.classList.add('empty'); say('Rangé'); await w(1700);
      },
    });
  }

  // ---- OCR : scan lu, puis recherche ----
  {
    const paper = $('oc-paper'), lines = [...paper.querySelectorAll('.sl')], kws = [...paper.querySelectorAll('.kw')], beam = $('oc-beam'), sbox = $('oc-sbox'),
          q = $('oc-q'), c = $('oc-c'), chip = $('oc-chip'), tr = $('oc-t');
    loop('ocdemo', 'oc-cur', 'oc-stage', {
      reset() {
        lines.forEach(l => l.classList.remove('read')); kws.forEach(k => k.classList.remove('hit')); beam.className = 'beam'; beam.style.transition = 'none'; beam.style.top = '0px';
        sbox.classList.remove('on'); q.textContent = ''; c.textContent = ''; chip.classList.remove('on'); tr.classList.remove('on');
      },
      final() { lines.forEach(l => l.classList.add('read')); kws.forEach(k => k.classList.add('hit')); sbox.classList.add('on'); q.textContent = 'facture'; c.textContent = '2 résultats'; chip.classList.add('on'); },
      async run({ w, go, tap }) {
        await go(tr, .5, .6); await tap(); tr.classList.add('on');                                                  // Lire le texte
        beam.classList.add('on'); void beam.offsetWidth; beam.style.transition = 'top 1.7s linear'; beam.style.top = paper.clientHeight - 3 + 'px';
        for (const l of lines) { await w(340); l.classList.add('read'); }
        await w(200); beam.classList.remove('on'); tr.classList.remove('on'); chip.classList.add('on'); await w(300);
        sbox.classList.add('on'); await go(sbox, .3, .5, 450);                                                      // Ctrl F
        for (const ch of 'facture') { q.textContent += ch; await w(85); }
        kws.forEach(k => k.classList.add('hit')); c.textContent = '2 résultats'; await w(2100);
      },
    });
  }
  // ---- Signer : on dessine, on valide, la signature se pose, puis le filigrane ----
  {
    const pad = $('sg-pad'), pp = $('sg-pp'), sig = $('sg-sig'), wm = $('sg-wm'), chip = $('sg-chip'), tx = $('sg-chiptx'), t1 = $('sg-t1'), t2 = $('sg-t2'), ok = $('sg-ok');
    const len = pp.getTotalLength();
    pp.style.strokeDasharray = len; const ink = v => { pp.style.strokeDashoffset = v; };
    const say = t => { tx.textContent = t; chip.classList.add('on'); };
    loop('sgdemo', 'sg-cur', 'sg-stage', {
      reset() { pp.style.transition = 'none'; ink(len); pad.classList.remove('on'); sig.classList.remove('on'); wm.classList.remove('on'); chip.classList.remove('on'); t1.classList.remove('on'); t2.classList.remove('on'); },
      final() { sig.classList.add('on'); wm.classList.add('on'); say('Signé'); },
      async run({ w, go, tap }) {
        await go(t1, .5, .6); await tap(); t1.classList.add('on'); pad.classList.add('on'); await w(400);
        void pp.getBoundingClientRect(); pp.style.transition = 'stroke-dashoffset 1.3s ease-in-out'; ink(0);               // le trait se dessine
        for (const [x, y] of [[.15, .6], [.4, .35], [.65, .65], [.88, .4]]) await go(pad, x, y, 320);
        await w(150); await go(ok, .5, .5, 380); await tap(); pad.classList.remove('on'); await w(250);
        sig.classList.add('on'); say('Signé'); await w(700); t1.classList.remove('on');                                   // posée sur la ligne
        await go(t2, .5, .6); await tap(); t2.classList.add('on'); wm.classList.add('on'); say('Filigrane ajouté'); await w(1900);
      },
    });
  }
})();

// Le reste de la page : apparitions au défilement, barre de progression, nuages qui dérivent.
(() => {
  const tag = (sel, kind, step = 0, base = 0, from = document) => from.querySelectorAll(sel).forEach((el, i) => { el.dataset.r = kind; el.style.setProperty('--d', (base + Math.min(i, 14) * step).toFixed(2) + 's'); });
  tag('.hero .badge', 'up', 0, 0); tag('.hero h1', 'up', 0, .08); tag('.hero .lead', 'up', 0, .16); tag('.hero .cta', 'up', 0, .24); tag('.hero .fine', 'up', 0, .3); tag('.hero .stage', 'pop', 0, .3);
  tag('.head', 'up'); tag('.steps .step', 'up', .13); tag('.after', 'up');
  document.querySelectorAll('.panel').forEach(p => {
    const rev = p.classList.contains('rev');
    p.querySelector('.pics') && (p.querySelector('.pics').dataset.r = rev ? 'right' : 'left');
    const t = p.querySelector('.txt'); if (t) { t.dataset.r = rev ? 'left' : 'right'; t.style.setProperty('--d', '.12s'); }
    tag('li', 'up', .1, .35, p);
  });
  tag('.orange .intro', 'up'); tag('.priv > div', 'up', .13); tag('.fam', 'up', .1); tag('.faq details', 'up', .06); tag('.final', 'pop');
  // Révèle ce qui entre dans l'écran (une simple mesure au défilement : fiable partout).
  let pending = [...document.querySelectorAll('[data-r]')];
  const reveal = () => { const limit = innerHeight * .94; pending = pending.filter(el => { if (el.getBoundingClientRect().top < limit) { el.classList.add('in'); return false; } return true; }); };

  const bar = document.createElement('div'); bar.className = 'pbar'; document.body.prepend(bar);

  // Section en cours : un trait au-dessus du lien correspondant dans le menu.
  const spyLinks = [...document.querySelectorAll('header .links a[href^="#"]')];
  const spy = () => {
    let cur = null;
    for (const a of spyLinks) {
      const s = document.querySelector(a.getAttribute('href'));
      if (!s) continue;
      const r = s.getBoundingClientRect();
      if (r.top <= innerHeight * .35 && r.bottom > innerHeight * .35) cur = a;
    }
    spyLinks.forEach(a => { const on = a === cur; a.classList.toggle('active', on); if (on) a.setAttribute('aria-current', 'true'); else a.removeAttribute('aria-current'); });
  };
  let tick = false;
  const upd = () => { tick = false; const y = scrollY, h = document.documentElement.scrollHeight - innerHeight; document.documentElement.style.setProperty('--p', h > 0 ? (y / h).toFixed(4) : 0); document.documentElement.style.setProperty('--sy', y); document.querySelector('header')?.classList.toggle('scrolled', y > 10); spy(); document.querySelector('.totop')?.classList.toggle('show', y > 700); };
  const onScroll = () => { upd(); reveal(); };
  addEventListener('scroll', onScroll, { passive: true }); addEventListener('resize', onScroll); upd(); reveal();
})();

// Prévenir de l'avertissement Windows avant le téléchargement.
const warn = document.getElementById('warn');
// Le logiciel n'existe que pour Windows : ailleurs (téléphone, Mac, Linux), on explique au lieu de télécharger.
const isWindows = /Windows/i.test(navigator.userAgentData?.platform || navigator.userAgent);
const pc = document.getElementById('pc');
document.querySelectorAll('[data-dl]').forEach(a => {
  if (!isWindows) {
    a.setAttribute('href', '#telecharger'); a.removeAttribute('rel');
    if (a.classList.contains('btn') && !a.classList.contains('sm') && a.lastChild?.nodeType === 3) a.lastChild.textContent = 'Télécharger sur ton PC';
  }
  a.addEventListener('click', e => { e.preventDefault(); (isWindows ? warn : pc).showModal(); });
});
if (pc) {
  const send = document.getElementById('pc-send'), url = location.origin + '/';
  if (navigator.share) send.textContent = 'Envoyer le lien';
  send.addEventListener('click', async () => {
    try {
      if (navigator.share) await navigator.share({ title: 'Mandarine', url });
      else { await navigator.clipboard.writeText(url); send.textContent = 'Lien copié'; setTimeout(() => { send.textContent = 'Copier le lien'; }, 2200); }
    } catch (err) { /* partage annulé */ }
  });
  document.getElementById('pc-x').onclick = () => pc.close();
  pc.addEventListener('click', e => { if (e.target === pc) pc.close(); });
}
document.getElementById('warn-x').onclick = () => warn.close();
document.getElementById('warn-go').onclick = () => setTimeout(() => warn.close(), 300);
warn.addEventListener('click', e => { if (e.target === warn) warn.close(); });

// Menu des petits écrans.
(() => {
  const b = document.querySelector('.burger'), m = document.getElementById('menu');
  if (!b || !m) return;
  const set = o => { m.classList.toggle('open', o); b.classList.toggle('on', o); b.setAttribute('aria-expanded', String(o)); };
  b.addEventListener('click', () => set(!m.classList.contains('open')));
  m.addEventListener('click', e => { if (e.target.closest('a')) set(false); });
  document.addEventListener('click', e => { if (!e.target.closest('header')) set(false); });
  document.addEventListener('keydown', e => { if (e.key === 'Escape') set(false); });
})();

// Formats : au survol, ce que le format devient.
(() => {
  const root = document.querySelector('.fams'), cap = document.getElementById('fmcap');
  if (!root || !cap) return;
  const chips = [...root.querySelectorAll('.fm')], IMG = ['PNG', 'JPG', 'WebP', 'AVIF', 'GIF', 'TIFF', 'ICO', 'JXL', 'BMP'];
  const MAP = { PDF: ['PNG', 'JPG', 'TXT'], JSON: ['YAML', 'CSV', 'XML'], YAML: ['JSON'], XML: ['JSON'], CSV: ['JSON', 'TSV'], TSV: ['JSON', 'CSV'], Markdown: ['HTML'], HTML: ['Markdown'] };
  IMG.forEach(f => { MAP[f] = [...IMG.filter(x => x !== f), 'PDF']; });
  ['HEIC', 'PSD', 'SVG', 'RAW'].forEach(f => { MAP[f] = [...IMG, 'PDF']; });
  const list = a => a.length > 1 ? a.slice(0, -1).join(', ') + ' et ' + a[a.length - 1] : a[0];
  const say = f => {
    if (MAP[f]) return `${f} se convertit en ${list(MAP[f])}.`;
    if (f === 'TXT') return 'TXT sort d\'un PDF : le texte est extrait page par page.';
    if (f === 'ZIP') return 'Mandarine crée des ZIP à partir de n\'importe quel fichier ou dossier, et extrait les ZIP.';
    return `${f} s'extrait dans un dossier, d'un clic.`;
  };
  const DEFAULT = cap.textContent;
  const show = b => { const f = b.dataset.f; root.classList.add('on'); chips.forEach(c => { c.classList.toggle('me', c === b); c.classList.toggle('to', (MAP[f] || []).includes(c.dataset.f)); }); cap.textContent = say(f); };
  const clear = () => { root.classList.remove('on'); chips.forEach(c => c.classList.remove('me', 'to')); cap.textContent = DEFAULT; };
  chips.forEach(b => { b.addEventListener('mouseenter', () => show(b)); b.addEventListener('focus', () => show(b)); b.addEventListener('click', () => show(b)); });
  root.addEventListener('mouseleave', clear);
  root.addEventListener('focusout', e => { if (!root.contains(e.relatedTarget)) clear(); });
  document.addEventListener('click', e => { if (!e.target.closest('.fams')) clear(); });
})();

// FAQ : cinq questions, puis « Voir plus » : la liste s'étire, les questions arrivent en cascade, et repartent de même.
(() => {
  const list = document.getElementById('faqlist'), btn = document.getElementById('faqmore');
  if (!list || !btn) return;
  const extras = [...list.querySelectorAll('details.extra')], calm = matchMedia('(prefers-reduced-motion:reduce)').matches, EASE = 'cubic-bezier(.2,.7,.2,1)';
  let busy = false;
  const label = open => { btn.setAttribute('aria-expanded', String(open)); btn.textContent = open ? 'Voir moins' : 'Voir plus de questions'; };
  btn.addEventListener('click', () => {
    const opening = !list.classList.contains('all');
    if (calm) { list.classList.toggle('all', opening); label(opening); return; }
    if (busy) return;
    busy = true; label(opening);
    const from = list.offsetHeight; let to;
    if (opening) { list.classList.add('all'); to = list.offsetHeight; }
    else { list.classList.remove('all'); to = list.offsetHeight; list.classList.add('all'); }
    list.style.overflow = 'hidden';
    extras.forEach((d, i) => {
      if (opening) d.animate([{ opacity: 0, translate: '0 14px' }, { opacity: 1, translate: '0 0' }], { duration: 450, delay: 80 + i * 50, easing: EASE, fill: 'backwards' });
      else d.animate([{ opacity: 1, translate: '0 0' }, { opacity: 0, translate: '0 10px' }], { duration: 240, delay: (extras.length - 1 - i) * 22, easing: 'ease-in', fill: 'forwards' });
    });
    const dur = opening ? 600 : 480;
    const anim = list.animate({ height: [from + 'px', to + 'px'] }, { duration: dur, delay: opening ? 0 : 120, easing: EASE });
    let over = false;
    const done = () => {
      if (over) return; over = true;
      if (!opening) list.classList.remove('all');
      list.style.overflow = ''; extras.forEach(d => d.getAnimations().forEach(a => a.cancel())); busy = false;
      if (!opening) { const top = document.getElementById('faq').getBoundingClientRect().top; if (top < 0) document.getElementById('faq').scrollIntoView({ behavior: 'smooth', block: 'start' }); }
    };
    anim.finished.then(done, () => {}); setTimeout(done, dur + 200);
  });
})();

// Cartes vie privée : au survol, l'icône se reconstruit trait après trait.
document.querySelectorAll('.priv>div').forEach(card => card.addEventListener('mouseenter', () => {
  const ic = card.querySelector('.ic'); if (!ic) return;
  [ic, ...ic.querySelectorAll('*')].forEach(el => el.getAnimations().forEach(a => { a.currentTime = 0; a.play(); }));
}));

// FAQ : ouverture et fermeture en douceur (hauteur + fondu de la réponse).
document.querySelectorAll('.faq details').forEach(d => {
  const sum = d.querySelector('summary'), p = d.querySelector('p');
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  let anim = null;
  sum.addEventListener('click', e => {
    e.preventDefault();
    if (calm) { d.open = !d.open; return; }
    const opening = !d.open || d.dataset.s === 'closing';
    const from = d.offsetHeight, borders = d.offsetHeight - d.clientHeight, closed = sum.offsetHeight + borders;
    if (anim) anim.cancel();
    let to;
    if (opening) { d.open = true; d.dataset.s = 'open'; to = d.scrollHeight + borders; } else { d.dataset.s = 'closing'; to = closed; }
    d.style.overflow = 'hidden';
    const opts = { duration: opening ? 420 : 320, easing: 'cubic-bezier(.2,.7,.2,1)' };
    anim = d.animate({ height: [from + 'px', to + 'px'] }, opts);
    p.animate(opening ? [{ opacity: 0, translate: '0 -8px' }, { opacity: 1, translate: '0 0' }] : [{ opacity: 1 }, { opacity: 0 }], { ...opts, fill: 'both' });
    const mine = anim; let over = false;
    const done = () => { if (over || anim !== mine) return; over = true; if (!opening) d.open = false; d.dataset.s = opening ? 'open' : ''; d.style.overflow = ''; anim = null; p.getAnimations().forEach(x => x.cancel()); };
    mine.finished.then(done, () => {});
    setTimeout(done, opts.duration + 60);
  });
});

// Mobile : cartes qui défilent à l'horizontale (fonctions, étapes), points cliquables, défilement automatique en douceur.
(() => {
  const calm = matchMedia('(prefers-reduced-motion:reduce)').matches;
  function carousel(rail, box, every) {
    if (!rail || !box) return;
    const items = [...rail.children];
    let cur = 0, pausedUntil = 0, tick = false;
    const mobile = () => getComputedStyle(rail).display === 'flex';
    const seen = () => { const r = rail.getBoundingClientRect(); return r.top < innerHeight * .9 && r.bottom > innerHeight * .1; };
    const goto = i => rail.scrollTo({ left: items[i].offsetLeft - (rail.clientWidth - items[i].offsetWidth) / 2, behavior: 'smooth' });
    const dots = items.map((p, i) => { const b = document.createElement('button'); b.type = 'button'; b.setAttribute('aria-label', 'Carte ' + (i + 1)); b.addEventListener('click', () => { pausedUntil = Date.now() + 8000; goto(i); }); box.append(b); return b; });
    const upd = () => {
      tick = false;
      const mid = rail.scrollLeft + rail.clientWidth / 2; let gap = Infinity;
      items.forEach((p, i) => { const d = Math.abs(p.offsetLeft + p.offsetWidth / 2 - mid); if (d < gap) { gap = d; cur = i; } });
      dots.forEach((d, i) => d.classList.toggle('on', i === cur));
      dispatchEvent(new Event('scroll')); // démarre les animations de la carte qui arrive
    };
    rail.addEventListener('scroll', () => { if (!tick) { tick = true; setTimeout(upd, 80); } }, { passive: true });
    // Dès que la personne touche ou défile, on laisse tranquille pendant quelques secondes.
    ['pointerdown', 'touchstart', 'wheel'].forEach(t => rail.addEventListener(t, () => { pausedUntil = Date.now() + 8000; }, { passive: true }));
    if (!calm) setInterval(() => { if (document.hidden || Date.now() < pausedUntil || !mobile() || !seen()) return; goto((cur + 1) % items.length); }, every);
    upd();
  }
  carousel(document.getElementById('steps'), document.getElementById('stepdots'), 3000);
  carousel(document.getElementById('rail'), document.getElementById('raildots'), 4800);
  carousel(document.getElementById('priv'), document.getElementById('privdots'), 2800);
  carousel(document.getElementById('fams'), document.getElementById('famdots'), 3400);
})();

// Bouton « remonter » : apparaît après un peu de défilement.
document.querySelector('.totop')?.addEventListener('click', () => scrollTo({ top: 0, behavior: matchMedia('(prefers-reduced-motion:reduce)').matches ? 'auto' : 'smooth' }));
