mergeInto(LibraryManager.library, {
  WebLocalStorage_SetItem: function (keyPtr, valuePtr) {
    try {
      var key = UTF8ToString(keyPtr);
      var val = UTF8ToString(valuePtr);
      window.localStorage.setItem(key, val);
    } catch (e) {}
  },
  WebLocalStorage_GetItem: function (keyPtr) {
    try {
      var key = UTF8ToString(keyPtr);
      var val = window.localStorage.getItem(key) || "";
      var len = lengthBytesUTF8(val) + 1;
      var buf = _malloc(len);
      stringToUTF8(val, buf, len);
      return buf;
    } catch (e) {
      var empty = _malloc(1);
      HEAPU8[empty] = 0;
      return empty;
    }
  },
  WebLocalStorage_RemoveItem: function (keyPtr) {
    try {
      var key = UTF8ToString(keyPtr);
      window.localStorage.removeItem(key);
    } catch (e) {}
  }
});
