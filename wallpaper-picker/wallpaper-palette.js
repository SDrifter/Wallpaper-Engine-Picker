(() => {
  const root = document.documentElement;
  const path = document.querySelector('.dock') ? './native/wallpaper-accent.json' : './wallpaper-accent.json';
  async function refresh() {
    try {
      const response = await fetch(path, {cache: 'no-store'});
      if (!response.ok) return;
      const color = await response.json();
      if (/^#[0-9a-f]{6}$/i.test(color) && color !== root.style.getPropertyValue('--wallpaper')) {
        root.style.setProperty('--wallpaper', color);
        root.dataset.wallpaper = '';
      }
    } catch {
      // A widget can reload while its palette file is being replaced.
    } finally {
      window.setTimeout(refresh, 900);
    }
  }
  refresh();
})();
