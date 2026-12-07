// IBRA Download Manager — YouTube ads: nothing is blocked, hidden or sped up (that makes YouTube stop the video).
// When YouTube shows its own "Skip" button, it is pressed for you, like clicking it yourself. On/off from the extension's window.
(() => {
  const api = (typeof browser !== 'undefined' && browser.runtime) ? browser : chrome;
  let on = true;
  api.storage.local.get('adSkip').then(r => { on = r.adSkip !== false; }).catch(() => {});
  api.storage.onChanged.addListener(c => { if (c.adSkip) on = c.adSkip.newValue !== false; });

  const SKIP = '.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button, '
    + 'button[id^="skip-button"], .ytp-ad-skip-button-container button, .videoAdUiSkipButton';
  const pressed = new WeakSet();

  // visible on screen and not still counting down
  function ready(b) {
    if (b.disabled || !b.isConnected) return false;
    const r = b.getBoundingClientRect();
    if (r.width < 4 || r.height < 4) return false;
    const s = getComputedStyle(b);
    return s.visibility !== 'hidden' && s.display !== 'none' && parseFloat(s.opacity || '1') > 0.1;
  }

  // the same events a real mouse click makes
  function press(b) {
    const r = b.getBoundingClientRect();
    const o = { bubbles: true, cancelable: true, view: window, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2, button: 0 };
    try {
      b.dispatchEvent(new PointerEvent('pointerdown', { ...o, pointerType: 'mouse', isPrimary: true }));
      b.dispatchEvent(new MouseEvent('mousedown', o));
      b.dispatchEvent(new PointerEvent('pointerup', { ...o, pointerType: 'mouse', isPrimary: true }));
      b.dispatchEvent(new MouseEvent('mouseup', o));
    } catch (e) { }
    b.click();
  }

  function tick() {
    if (!on) return;
    const player = document.querySelector('#movie_player, .html5-video-player');
    if (player && !(player.classList.contains('ad-showing') || player.classList.contains('ad-interrupting'))) return;
    for (const b of document.querySelectorAll(SKIP)) {
      if (!ready(b)) continue;
      // one press; if YouTube did not take it, try again a moment later
      if (pressed.has(b)) { pressed.delete(b); continue; }
      pressed.add(b);
      press(b);
    }
  }
  setInterval(tick, 400);
})();
