// IBRA Download Manager — skips YouTube ads by itself: presses "Skip", closes the banners over the video, and runs
// an ad that can't be skipped to its end at once (muted). On/off from the extension's window.
(() => {
  const api = (typeof browser !== 'undefined' && browser.runtime) ? browser : chrome;
  let on = true;
  api.storage.local.get('adSkip').then(r => { on = r.adSkip !== false; }).catch(() => {});
  api.storage.onChanged.addListener(c => { if (c.adSkip) on = c.adSkip.newValue !== false; });

  const SKIP = '.ytp-skip-ad-button, .ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-ad-skip-button-slot button, '
    + 'button[id^="skip-button"], .ytp-ad-skip-button-container button, .videoAdUiSkipButton';
  const CLOSE = '.ytp-ad-overlay-close-button, .ytp-ad-overlay-close-container button';
  // ads in the page itself (beside the video, in the list, the banner at the top)
  const BOXES = 'ytd-ad-slot-renderer, ytd-in-feed-ad-layout-renderer, ytd-promoted-sparkles-web-renderer, ytd-banner-promo-renderer, '
    + '#player-ads, #masthead-ad, ytd-action-companion-ad-renderer, ytm-promoted-sparkles-web-renderer, ad-slot-renderer';
  let inAd = false, wasMuted = false, rate = 1;

  function tick() {
    if (!on) return;
    for (const b of document.querySelectorAll(SKIP)) b.click();
    for (const b of document.querySelectorAll(CLOSE)) b.click();
    for (const e of document.querySelectorAll(BOXES)) if (e.style.display !== 'none') e.style.display = 'none';

    const player = document.querySelector('#movie_player, .html5-video-player');
    const video = player && player.querySelector('video');
    const ad = !!player && (player.classList.contains('ad-showing') || player.classList.contains('ad-interrupting'));
    if (ad && video) {
      if (!inAd) { inAd = true; wasMuted = video.muted; rate = video.playbackRate || 1; }
      video.muted = true;
      if (isFinite(video.duration) && video.duration > 0 && video.currentTime < video.duration - 0.25) video.currentTime = video.duration - 0.1;
      try { video.playbackRate = 16; } catch (e) {}
    } else if (inAd) {
      inAd = false;
      if (video) { video.muted = wasMuted; try { video.playbackRate = rate; } catch (e) {} }
    }
  }
  setInterval(tick, 250);
})();
