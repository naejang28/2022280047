using System;
using System.Runtime.InteropServices;
using AOT;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// WebGL 빌드에서 TMP_InputField의 한글(IME) 입력을 가능하게 하는 브리지.
///
/// Unity WebGL 캔버스는 한글 조합 입력을 직접 받지 못하므로, 입력창이 선택되면
/// 같은 위치·크기에 실제 HTML &lt;input&gt;을 겹쳐 띄우고(Plugins/WebGL/WebGLImeInput.jslib),
/// 입력값을 TMP_InputField에 그대로 반영한다.
///  - Enter: 조합 완료 후 TMP_InputField.onSubmit 호출
///  - Esc / 입력창 밖 클릭: Canceled 이벤트
/// 에디터와 WebGL 이외 플랫폼에서는 아무것도 하지 않는다(일반 TMP_InputField 동작).
/// 채팅창뿐 아니라 타이틀의 닉네임 입력창에도 붙여 쓸 수 있다.
/// </summary>
[RequireComponent(typeof(TMP_InputField))]
public class WebGLImeInputField : MonoBehaviour, ISelectHandler
{
    [Tooltip("HTML 입력창 좌우 여백(px, 1920x1080 기준이 아니라 실제 화면 px)")]
    [SerializeField] private float horizontalPadding = 16f;

    /// <summary>Esc 또는 포커스 이탈로 입력이 취소되었을 때.</summary>
    public event Action Canceled;

    public static bool IsSupported
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    public bool IsOverlayOpen { get; private set; }

    private static WebGLImeInputField _active;
    private static bool _initialized;

    private TMP_InputField _field;
    private RectTransform _rect;
    private CanvasGroup _hideGroup; // 오버레이가 열린 동안 TMP 글자(입력·placeholder)를 통째로 숨기는 용도
    private Vector2Int _lastScreen;
    private Rect _lastRect;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void ImeInput_Init(Action<string> onChanged, Action<string> onSubmit, Action<string> onCancel);
    [DllImport("__Internal")] private static extern void ImeInput_Open(string text, string placeholder, int maxLength, float x, float y, float w, float h, float fontPx, float padX);
    [DllImport("__Internal")] private static extern void ImeInput_Move(float x, float y, float w, float h, float fontPx, float padX);
    [DllImport("__Internal")] private static extern void ImeInput_Close();
#endif

    private void Awake()
    {
        _field = GetComponent<TMP_InputField>();
        _rect = _field.textViewport != null ? _field.textViewport : (RectTransform)_field.transform;

        if (IsSupported)
        {
            // 실제 편집은 HTML input이 담당하고, TMP_InputField는 표시용으로만 쓴다.
            _field.readOnly = true;
            _field.shouldHideMobileInput = true;

            // TMP_InputField는 텍스트가 바뀔 때마다 placeholder를 스스로 다시 켠다(UpdateLabel).
            // enabled 토글로는 못 막아서 HTML 입력창의 placeholder와 글자가 겹쳐 보였다 → CanvasGroup 알파로 숨긴다.
            Transform holder = _field.textViewport != null ? _field.textViewport : _field.transform;
            _hideGroup = holder.GetComponent<CanvasGroup>();
            if (_hideGroup == null) _hideGroup = holder.gameObject.AddComponent<CanvasGroup>();
        }
    }

    private void OnDisable()
    {
        if (IsOverlayOpen) CloseOverlay();
    }

    public void OnSelect(BaseEventData eventData)
    {
        if (IsSupported && _field.interactable) OpenOverlay();
    }

    /// <summary>코드에서 입력창을 바로 열 때 사용(예: Y 키).</summary>
    public void Focus()
    {
        if (IsSupported)
        {
            OpenOverlay();
        }
        else
        {
            _field.Select();
            _field.ActivateInputField();
        }
    }

    public void CloseOverlay()
    {
        if (!IsOverlayOpen) return;
        IsOverlayOpen = false;
        if (_active == this) _active = null;
        SetTmpTextVisible(true);

#if UNITY_WEBGL && !UNITY_EDITOR
        ImeInput_Close();
        WebGLInput.captureAllKeyboardInput = true;
#endif
    }

    private void OpenOverlay()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (!_initialized)
        {
            ImeInput_Init(OnJsChanged, OnJsSubmit, OnJsCancel);
            _initialized = true;
        }

        if (_active != null && _active != this) _active.CloseOverlay();
        _active = this;
        IsOverlayOpen = true;

        // HTML input에 포커스가 있는 동안 Unity가 키 입력을 가로채지 않도록 한다.
        WebGLInput.captureAllKeyboardInput = false;
        SetTmpTextVisible(false);

        Rect r = GetScreenRect();
        _lastRect = r;
        _lastScreen = new Vector2Int(Screen.width, Screen.height);
        string placeholder = _field.placeholder is TMP_Text ph ? ph.text : "";
        ImeInput_Open(_field.text, placeholder, _field.characterLimit, r.x, r.y, r.width, r.height, GetFontPx(), PaddingPx);
#endif
    }

    private void LateUpdate()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (!IsOverlayOpen) return;

        // 해상도 변경/레이아웃 변경 시 HTML input 위치를 다시 맞춘다.
        Rect r = GetScreenRect();
        if (_lastScreen.x != Screen.width || _lastScreen.y != Screen.height || r != _lastRect)
        {
            _lastRect = r;
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            ImeInput_Move(r.x, r.y, r.width, r.height, GetFontPx(), PaddingPx);
        }
#endif
    }

    // ───────────────────────── JS → C# 콜백 ─────────────────────────

    [MonoPInvokeCallback(typeof(Action<string>))]
    private static void OnJsChanged(string value)
    {
        if (_active == null) return;
        _active._field.SetTextWithoutNotify(value ?? "");
    }

    [MonoPInvokeCallback(typeof(Action<string>))]
    private static void OnJsSubmit(string value)
    {
        WebGLImeInputField target = _active;
        if (target == null) return;

        target.CloseOverlay();
        target._field.text = value ?? "";
        target._field.onSubmit.Invoke(target._field.text);
    }

    [MonoPInvokeCallback(typeof(Action<string>))]
    private static void OnJsCancel(string value)
    {
        WebGLImeInputField target = _active;
        if (target == null) return;

        target.CloseOverlay();
        target._field.SetTextWithoutNotify(value ?? "");
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == target.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        target.Canceled?.Invoke();
    }

    // ───────────────────────── 유틸 ─────────────────────────

    private void SetTmpTextVisible(bool visible)
    {
        if (_hideGroup != null) _hideGroup.alpha = visible ? 1f : 0f;
    }

    /// <summary>입력 영역의 화면 좌표(px, 좌하단 원점).</summary>
    private Rect GetScreenRect()
    {
        var corners = new Vector3[4];
        _rect.GetWorldCorners(corners);

        Canvas canvas = _rect.GetComponentInParent<Canvas>();
        Camera cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? canvas.worldCamera : null;

        Vector2 min = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private float PaddingPx => horizontalPadding * GetCanvasScale();

    private float GetCanvasScale()
    {
        Canvas canvas = _rect.GetComponentInParent<Canvas>();
        return canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
    }

    private float GetFontPx()
    {
        float size = _field.textComponent != null ? _field.textComponent.fontSize : 18f;
        return size * GetCanvasScale();
    }
}
