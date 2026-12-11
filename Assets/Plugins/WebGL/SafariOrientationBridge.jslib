mergeInto(LibraryManager.library, {
  SafariOrientation_SetMode: function (mode) {
    try {
      if (typeof window.setUnityOrientationMode === 'function') {
        window.setUnityOrientationMode(mode);
      }
    } catch (e) {}
  }
});
