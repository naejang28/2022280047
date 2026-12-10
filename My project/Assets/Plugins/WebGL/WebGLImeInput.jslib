// WebGL 한글(IME) 입력용 HTML <input> 오버레이.
// Unity WebGL 캔버스는 IME 조합(ㅎ+ㅏ+ㄴ → 한)을 직접 받지 못하므로,
// 입력 중에는 실제 HTML input을 Unity UI 입력창 위에 겹쳐 띄우고 값을 C#으로 전달한다.
var WebGLImeInputLib = {
  $ImeState: { el: null, open: false, closing: false, pendingSubmit: false, cbChanged: 0, cbSubmit: 0, cbCancel: 0 },

  $ImeSend: function (cb, str) {
    if (!cb) return;
    var size = lengthBytesUTF8(str) + 1;
    var buf = _malloc(size);
    stringToUTF8(str, buf, size);
    {{{ makeDynCall('vi', 'cb') }}}(buf);
    _free(buf);
  },

  $ImeLayout: function (el, x, y, w, h, fontPx, padX) {
    var canvas = Module['canvas'];
    if (!canvas || !canvas.width || !canvas.height) return;
    var r = canvas.getBoundingClientRect();
    var sx = r.width / canvas.width;
    var sy = r.height / canvas.height;
    el.style.left = (r.left + x * sx) + 'px';
    el.style.top = (r.top + (canvas.height - y - h) * sy) + 'px';
    el.style.width = (w * sx) + 'px';
    el.style.height = (h * sy) + 'px';
    el.style.fontSize = Math.max(12, fontPx * sy) + 'px';
    el.style.paddingLeft = (padX * sx) + 'px';
    el.style.paddingRight = (padX * sx) + 'px';
  },

  ImeInput_Init__deps: ['$ImeState'],
  ImeInput_Init: function (onChanged, onSubmit, onCancel) {
    ImeState.cbChanged = onChanged;
    ImeState.cbSubmit = onSubmit;
    ImeState.cbCancel = onCancel;
  },

  ImeInput_Open__deps: ['$ImeState', '$ImeSend', '$ImeLayout'],
  ImeInput_Open: function (textPtr, placeholderPtr, maxLen, x, y, w, h, fontPx, padX) {
    var s = ImeState;
    var el = s.el;
    if (!el) {
      var css = document.createElement('style');
      css.textContent = '#unity-ime-input::placeholder{color:rgba(255,255,255,0.55);}';
      document.head.appendChild(css);

      el = document.createElement('input');
      el.id = 'unity-ime-input';
      el.type = 'text';
      el.autocomplete = 'off';
      el.spellcheck = false;
      var st = el.style;
      st.position = 'fixed';
      st.zIndex = '2147483000';
      st.boxSizing = 'border-box';
      st.margin = '0';
      st.border = 'none';
      st.outline = 'none';
      st.background = 'transparent';
      st.color = '#FFFFFF';
      st.caretColor = '#FFFFFF';
      st.fontFamily = '"Noto Sans KR","Apple SD Gothic Neo","Malgun Gothic",sans-serif';
      st.display = 'none';

      s.hide = function () {
        s.closing = true;
        s.open = false;
        s.pendingSubmit = false;
        el.blur();
        el.style.display = 'none';
        s.closing = false;
      };
      s.submit = function () { var v = el.value; s.hide(); ImeSend(s.cbSubmit, v); };
      s.cancel = function () { var v = el.value; s.hide(); ImeSend(s.cbCancel, v); };

      el.addEventListener('input', function () { ImeSend(s.cbChanged, el.value); });
      el.addEventListener('compositionend', function () {
        ImeSend(s.cbChanged, el.value);
        if (s.pendingSubmit) { s.pendingSubmit = false; setTimeout(function () { if (s.open) s.submit(); }, 0); }
      });
      el.addEventListener('keydown', function (e) {
        e.stopPropagation();
        if (e.key === 'Enter' || e.keyCode === 13) {
          e.preventDefault();
          // 한글 조합 중 Enter: 조합이 끝난 뒤(compositionend) 전송
          if (e.isComposing || e.keyCode === 229) { s.pendingSubmit = true; return; }
          s.submit();
        } else if (e.key === 'Escape' || e.keyCode === 27) {
          e.preventDefault();
          s.cancel();
        }
      });
      el.addEventListener('keyup', function (e) { e.stopPropagation(); });
      el.addEventListener('keypress', function (e) { e.stopPropagation(); });
      el.addEventListener('blur', function () { if (s.open && !s.closing) s.cancel(); });

      document.body.appendChild(el);
      s.el = el;
    }

    el.value = UTF8ToString(textPtr);
    el.placeholder = UTF8ToString(placeholderPtr);
    el.maxLength = maxLen > 0 ? maxLen : 524288;
    el.style.display = 'block';
    ImeLayout(el, x, y, w, h, fontPx, padX);
    s.open = true;
    setTimeout(function () {
      if (!s.open) return;
      el.focus();
      var n = el.value.length;
      try { el.setSelectionRange(n, n); } catch (err) {}
    }, 0);
  },

  ImeInput_Move__deps: ['$ImeState', '$ImeLayout'],
  ImeInput_Move: function (x, y, w, h, fontPx, padX) {
    if (ImeState.el && ImeState.open) ImeLayout(ImeState.el, x, y, w, h, fontPx, padX);
  },

  ImeInput_Close__deps: ['$ImeState'],
  ImeInput_Close: function () {
    if (ImeState.el && ImeState.open) ImeState.hide();
  }
};

mergeInto(LibraryManager.library, WebGLImeInputLib);
