// ブラウザ版の描画領域（canvas の画素数）を、ブラウザが実際に表示する画素数（CSS の大きさ × devicePixelRatio）に保つ（issue #1843）。
// 画素数が表示の大きさと違うと、ブラウザが描いた絵を拡大縮小して見せる＝文字がぼける（Retina・Windows の表示倍率 125%／150%・ページのズーム）。
// Unity 既定（matchWebGLToCanvasSize）が同じことをするので、一致していれば何もしない。載せ先のページが
// devicePixelRatio を 1 に固定していたり同期を切っていたりしてずれたときだけ、ここで合わせ直す。
mergeInto(LibraryManager.library, {
  KokoSim_KeepCanvasAtDevicePixels: function () {
    var canvas = Module.canvas || document.querySelector("canvas");
    if (!canvas || canvas.__kokoSimKeepPixels) return;
    canvas.__kokoSimKeepPixels = true;

    function sync() {
      var dpr = window.devicePixelRatio || 1;
      var w = Math.round(canvas.clientWidth * dpr);
      var h = Math.round(canvas.clientHeight * dpr);
      if (w < 1 || h < 1) return;
      if (Math.abs(canvas.width - w) > 1 || Math.abs(canvas.height - h) > 1) {
        canvas.width = w;
        canvas.height = h;
      }
    }

    function watchDpr() {
      var mq = window.matchMedia("(resolution: " + (window.devicePixelRatio || 1) + "dppx)");
      var onChange = function () { sync(); watchDpr(); };
      if (mq.addEventListener) mq.addEventListener("change", onChange, { once: true });
    }

    window.addEventListener("resize", function () { setTimeout(sync, 0); });
    document.addEventListener("fullscreenchange", function () { setTimeout(sync, 0); });
    watchDpr();
    sync();
  },
});
