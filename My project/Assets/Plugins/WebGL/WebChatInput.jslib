// WebGL 한글(IME) 채팅 입력용 DOM <input> 오버레이.
// Unity WebGL의 자체 InputField는 브라우저 IME(한글 조합)를 지원하지 못하므로,
// 채팅 입력 바 위치에 실제 HTML input을 겹쳐 띄우고 Enter/Esc 결과만 Unity로 전달합니다.

mergeInto(LibraryManager.library, {

  WebChat_Show: function (goNamePtr, x, y, w, h, placeholderPtr, maxLength) {
    var goName = UTF8ToString(goNamePtr);
    var placeholder = UTF8ToString(placeholderPtr);
    var st = (window.__webChat = window.__webChat || {});

    // Unity로 메시지 전달 (Unity 버전별 SendMessage 위치 차이 대응)
    st.send = function (method, arg) {
      try { if (typeof SendMessage === 'function') { SendMessage(goName, method, arg); return; } } catch (e) {}
      try { if (typeof Module !== 'undefined' && Module.SendMessage) { Module.SendMessage(goName, method, arg); return; } } catch (e) {}
      try { if (window.unityInstance && window.unityInstance.SendMessage) { window.unityInstance.SendMessage(goName, method, arg); return; } } catch (e) {}
      console.warn('[WebChat] SendMessage 경로를 찾지 못했습니다. window.unityInstance 를 설정하세요.');
    };

    var inp = st.input;
    if (!inp) {
      inp = document.createElement('input');
      inp.type = 'text';
      inp.autocomplete = 'off';
      inp.spellcheck = false;
      inp.setAttribute('autocapitalize', 'off');
      inp.addEventListener('keydown', function (e) {
        e.stopPropagation();                                   // Unity가 키를 가로채지 못하게
        if (e.isComposing || e.keyCode === 229) return;        // 한글 조합 중 Enter는 무시
        if (e.key === 'Enter') { e.preventDefault(); st.send('OnWebChatSubmit', inp.value); }
        else if (e.key === 'Escape') { e.preventDefault(); st.send('OnWebChatCancel', ''); }
      });
      inp.addEventListener('keyup', function (e) { e.stopPropagation(); });
      inp.addEventListener('keypress', function (e) { e.stopPropagation(); });
      inp.addEventListener('blur', function () {
        if (st.visible && !st.closing) st.send('OnWebChatCancel', '');   // 바깥 클릭 = 취소
      });
      st.input = inp;
    }

    var canvas = (typeof Module !== 'undefined' && Module.canvas) ? Module.canvas : document.querySelector('canvas');
    var r = canvas ? canvas.getBoundingClientRect() : { left: 0, top: 0, width: window.innerWidth, height: window.innerHeight };

    var left = r.left + x * r.width;
    var top = r.top + (1 - y - h) * r.height;      // Unity는 좌하단 원점
    var width = w * r.width;
    var height = h * r.height;
    var font = Math.max(16, Math.round(height * 0.40));

    inp.style.cssText =
      'position:fixed;z-index:2147483647;box-sizing:border-box;outline:none;' +
      'left:' + left + 'px;top:' + top + 'px;width:' + width + 'px;height:' + height + 'px;' +
      'padding:0 14px;font-size:' + font + 'px;color:#fff;caret-color:#fff;' +
      'background:rgba(14,16,24,0.92);border:2px solid rgba(255,255,255,0.35);border-radius:10px;' +
      'font-family:"Noto Sans KR","Malgun Gothic","Apple SD Gothic Neo",sans-serif;display:block;';

    var parent = document.fullscreenElement || document.body;     // 전체화면에서도 보이도록
    if (inp.parentNode !== parent) parent.appendChild(inp);

    inp.value = '';
    inp.placeholder = placeholder;
    inp.maxLength = maxLength > 0 ? maxLength : 60;
    st.visible = true;
    st.closing = false;

    // 한 틱 늦게 포커스 → 'Y' 키 글자가 입력창에 딸려 들어가지 않음
    setTimeout(function () { if (st.visible) inp.focus(); }, 0);
  },

  WebChat_Hide: function () {
    var st = window.__webChat;
    if (!st || !st.input) return;
    st.closing = true;
    st.visible = false;
    st.input.blur();
    st.input.style.display = 'none';

    var canvas = (typeof Module !== 'undefined' && Module.canvas) ? Module.canvas : document.querySelector('canvas');
    if (canvas) {
      if (!canvas.hasAttribute('tabindex')) canvas.setAttribute('tabindex', '-1');
      canvas.focus();                                            // 키 입력을 게임으로 되돌림
    }
    st.closing = false;
  }
});
