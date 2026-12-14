// Applies the stored theme before the first paint (no light/dark flash). A separate file, not an inline script, so the
// Content-Security-Policy needs no 'unsafe-inline' for scripts (D-041). Loaded synchronously from <head>.
(function() {
    var theme = localStorage.getItem('tm-theme');
    if (theme === '"Dark"' || theme === 'Dark' ||
        (!theme || theme === '"System"' || theme === 'System') &&
        window.matchMedia('(prefers-color-scheme: dark)').matches) {
        document.documentElement.classList.add('dark');
    }
})();
