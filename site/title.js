// Scrolls the tab title. Skipped when the visitor asks for less motion; paused while the tab is hidden.
(() => {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) { return; }
  const text = document.title + '     ';
  let i = 0;
  setInterval(() => {
    if (document.hidden) { return; }
    i = (i + 1) % text.length;
    document.title = text.slice(i) + text.slice(0, i);
  }, 150);
})();
