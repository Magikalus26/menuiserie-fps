mergeInto(LibraryManager.library, {
  SafariTouchDetect_IsTouchDevice: function () {
    try {
      var hasTouch = ('ontouchstart' in window) ||
        (navigator.maxTouchPoints && navigator.maxTouchPoints > 0) ||
        (window.matchMedia && window.matchMedia('(pointer: coarse)').matches);
      return hasTouch ? 1 : 0;
    } catch (e) {
      return 0;
    }
  }
});
