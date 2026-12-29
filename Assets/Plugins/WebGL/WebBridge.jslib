// Puente entre el juego y la página (ver Assets/Scripts/Core/WebBridge.cs).
mergeInto(LibraryManager.library, {

  ScrapSync: function () {
    if (Module.scrapSyncing) { Module.scrapSyncAgain = true; return; }
    var run = function () {
      Module.scrapSyncing = true;
      FS.syncfs(false, function (err) {
        Module.scrapSyncing = false;
        if (err) console.warn('[Scraplings] No se pudo guardar en el navegador: ' + err);
        if (Module.scrapSyncAgain) { Module.scrapSyncAgain = false; run(); }
      });
    };
    run();
  },

  ScrapDownload: function (namePtr, dataPtr, length) {
    var bytes = HEAPU8.slice(dataPtr, dataPtr + length);
    var url = URL.createObjectURL(new Blob([bytes], { type: 'application/octet-stream' }));
    var link = document.createElement('a');
    link.href = url;
    link.download = UTF8ToString(namePtr);
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 10000);
  },

  ScrapPickFile: function (targetPtr, acceptPtr, maxBytes) {
    var target = UTF8ToString(targetPtr);
    var input = document.createElement('input');
    input.type = 'file';
    input.accept = UTF8ToString(acceptPtr);
    input.style.display = 'none';
    input.onchange = function () {
      var file = input.files && input.files[0];
      input.remove();
      if (!file) return;
      if (file.size > maxBytes) { SendMessage(target, 'OnFile', '|' + file.name); return; }
      var reader = new FileReader();
      reader.onload = function () {
        var url = reader.result;
        SendMessage(target, 'OnFile', url.substring(url.indexOf(',') + 1) + '|' + file.name);
      };
      reader.readAsDataURL(file);
    };
    document.body.appendChild(input);
    input.click();
  }
});
