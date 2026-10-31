mergeInto(LibraryManager.library, {
  LiftPactDownload: function (fileName, bytes, length) {
    var name = UTF8ToString(fileName);
    var data = HEAPU8.slice(bytes, bytes + length);
    var url = URL.createObjectURL(new Blob([data], { type: "image/png" }));
    var link = document.createElement("a");
    link.href = url;
    link.download = name;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
  },

  LiftPactCopyText: function (text) {
    var value = UTF8ToString(text);
    if (navigator.clipboard) navigator.clipboard.writeText(value);
  }
});
