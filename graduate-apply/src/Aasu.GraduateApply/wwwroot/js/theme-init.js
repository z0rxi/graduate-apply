/* Applies the saved theme (or the system setting) before the page paints, so there is no flash.
 * Loaded without defer in <head>. A separate file, not an inline script, so the
 * Content-Security-Policy can stay script-src 'self'. */
try {
    var t = localStorage.getItem('aasu-ga-theme');
    if (t !== 'light' && t !== 'dark') t = matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
    document.documentElement.dataset.theme = t;
} catch (e) { /* storage blocked: follow the system setting */ }
