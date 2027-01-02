// Light or dark, before the page is drawn, so it never flashes the other one.
// "idmaker." is LocalStore's prefix and "appearance" the desktop app's name for the choice.
(() => {
  let choice = null;
  try { choice = localStorage.getItem('idmaker.appearance'); } catch { /* storage is turned off: the device's own setting is used */ }
  if (choice === 'light' || choice === 'dark') document.documentElement.dataset.theme = choice;
})();
