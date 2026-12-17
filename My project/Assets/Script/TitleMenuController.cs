using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Title 씬: '설정' / '캐릭터 설정' 버튼을 눌러 패널을 연다.
//
// - 버튼은 씬에 배치돼 있다(위치/크기는 에디터에서 수정 가능). 패널은 CharacterSettingsMenu처럼 런타임에 만든다.
// - 설정 값은 월드 씬(SoundSettings, GameMenu)이 읽는 PlayerPrefs 키(bgmVol / sfxVol / look)에 저장한다.
//   그래서 타이틀에서 바꾼 값이 입장 후에도 그대로 적용된다.
// - 캐릭터 설정은 월드 메뉴와 같은 BlockCharacterEditor를 그대로 쓴다(저장 위치도 같다).
// - Esc: 열려 있는 패널 닫기.
public class TitleMenuController : MonoBehaviour
{
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button characterButton;
    [Tooltip("글꼴을 빌려 올 기존 글씨(입장하기 버튼의 글씨)")]
    [SerializeField] private TMP_Text fontSource;

    private const string BgmKey = "bgmVol", SfxKey = "sfxVol", LookKey = "look";
    private const float DefaultVolume = 0.5f;
    private const float DefaultLook = 0.1f, LookMin = 0.02f, LookMax = 0.3f;   // 월드 메뉴 슬라이더와 같은 범위

    private GameObject _settingsPanel, _characterPanel, _templates;
    private GameObject _buttonTemplate, _textTemplate;
    private bool _built;

    private void Awake()
    {
        if (fontSource == null) { Debug.LogWarning("[TitleMenuController] fontSource가 비어 있습니다."); return; }

        BuildTemplates();
        BuildSettingsPanel();
        BuildCharacterPanel();
        _built = true;

        if (settingsButton != null) settingsButton.onClick.AddListener(() => Open(_settingsPanel));
        if (characterButton != null) characterButton.onClick.AddListener(() => Open(_characterPanel));
    }

    private void Update()
    {
        if (!_built) return;
        var kb = Keyboard.current;
        if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;

        if (_characterPanel.activeSelf) _characterPanel.SetActive(false);
        else if (_settingsPanel.activeSelf) CloseSettings();
    }

    private void Open(GameObject panel)
    {
        panel.transform.SetAsLastSibling();
        panel.SetActive(true);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void CloseSettings()
    {
        _settingsPanel.SetActive(false);
        PlayerPrefs.Save();
    }

    // 설정 패널

    private void BuildSettingsPanel()
    {
        _settingsPanel = MakePanel("SettingsPanel", new Color(0f, 0f, 0f, 0.6f));
        var card = MakeImage("Card", _settingsPanel.transform, Vector2.zero, new Vector2(620f, 400f));
        UiStyle.Rounded(card, UiStyle.Card, 28f);

        MakeText("Heading", card.transform, "설정", new Vector2(0f, 150f), new Vector2(400f, 50f), 32f, Color.white);

        AddRow(card.transform, "배경음", 70f, BgmKey, 0f, 1f, DefaultVolume,
            v => { if (SoundSettings.Instance != null) SoundSettings.Instance.SetBgm(v); });
        AddRow(card.transform, "효과음", 14f, SfxKey, 0f, 1f, DefaultVolume,
            v => { if (SoundSettings.Instance != null) SoundSettings.Instance.SetSfx(v); });
        AddRow(card.transform, "마우스 감도", -42f, LookKey, LookMin, LookMax, DefaultLook, null);

        var close = MakeButton(card.transform, "닫기", CloseSettings);
        UiStyle.Button(close, new Vector2(0f, -140f), true);

        _settingsPanel.SetActive(false);
    }

    private void AddRow(Transform parent, string label, float y, string prefsKey, float min, float max, float fallback,
                        UnityEngine.Events.UnityAction<float> extra)
    {
        MakeText(label + "_label", parent, label, new Vector2(-190f, y), new Vector2(140f, 40f), 26f, Color.white,
                 TextAlignmentOptions.MidlineLeft);

        var value = MakeText(label + "_value", parent, "", new Vector2(210f, y), new Vector2(100f, 40f), 24f,
                             UiStyle.Accent, TextAlignmentOptions.MidlineRight);

        float start = Mathf.Clamp(PlayerPrefs.GetFloat(prefsKey, fallback), min, max);

        var go = DefaultControls.CreateSlider(new DefaultControls.Resources());
        go.name = label + "_slider";
        go.transform.SetParent(parent, false);
        SetLayerRecursively(go, parent.gameObject.layer);
        var slider = go.GetComponent<Slider>();
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = start;
        UiStyle.Slider(slider, y);
        var srt = (RectTransform)slider.transform;     // 슬라이더 바만 작게
        srt.sizeDelta = new Vector2(200f, 24f);
        srt.anchoredPosition = new Vector2(40f, y);

        slider.onValueChanged.AddListener(v =>
        {
            PlayerPrefs.SetFloat(prefsKey, v);
            value.text = Mathf.RoundToInt(slider.normalizedValue * 100f) + "%";
            extra?.Invoke(v);
        });
        value.text = Mathf.RoundToInt(slider.normalizedValue * 100f) + "%";
    }

    // 캐릭터 설정 패널

    private void BuildCharacterPanel()
    {
        _characterPanel = MakePanel("CharacterSettingsPanel", new Color(0.05f, 0.05f, 0.07f, 1f));   // 불투명: 뒤 화면이 비치지 않고 클릭도 막는다

        // 제작 UI는 1920x1080 기준으로 배치돼 있으므로, 이 캔버스 크기에 맞게 통째로 줄여 쓴다.
        var canvasRect = ((RectTransform)transform).rect;
        float scale = Mathf.Min(canvasRect.width / 1920f, canvasRect.height / 1080f);

        var content = new GameObject("Content", typeof(RectTransform));
        content.layer = gameObject.layer;
        var crt = (RectTransform)content.transform;
        crt.SetParent(_characterPanel.transform, false);
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(1920f, 1080f);
        crt.localScale = Vector3.one * scale;

        MakeText("Title", content.transform, "캐릭터 설정", new Vector2(0f, 470f), new Vector2(1200f, 100f), 44f, Color.white);

        // 제작 UI·저장/취소 버튼은 BlockCharacterEditor가 만든다.
        var editor = content.AddComponent<BlockCharacterEditor>();
        editor.CloseRequested = () => _characterPanel.SetActive(false);
        editor.Init(_buttonTemplate, _textTemplate);

        _characterPanel.SetActive(false);
    }

    // 공용 도우미

    // BlockCharacterEditor가 복제해 쓰는 원본. 비활성 부모 아래에 두어 화면에는 나오지 않는다.
    private void BuildTemplates()
    {
        _templates = new GameObject("Templates", typeof(RectTransform));
        _templates.layer = gameObject.layer;
        _templates.transform.SetParent(transform, false);
        _templates.SetActive(false);

        _textTemplate = MakeText("TextTemplate", _templates.transform, "", Vector2.zero, new Vector2(200f, 50f), 30f, Color.white).gameObject;
        _buttonTemplate = MakeButton(_templates.transform, "Button", null).gameObject;
    }

    private GameObject MakePanel(string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        go.GetComponent<Image>().color = color;
        return go;
    }

    private Image MakeImage(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return go.GetComponent<Image>();
    }

    private TMP_Text MakeText(string name, Transform parent, string text, Vector2 pos, Vector2 size, float fontSize,
                              Color color, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var tmp = go.GetComponent<TextMeshProUGUI>();
        tmp.font = fontSource.font;
        tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = align;
        tmp.raycastTarget = false;
        return tmp;
    }

    // UiStyle.Button이 기대하는 모양: Image + Button, 자식에 TMP 글씨.
    private Button MakeButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
    {
        var img = MakeImage(label + "Button", parent, Vector2.zero, new Vector2(340f, 56f));
        img.color = Color.white;
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        if (onClick != null) btn.onClick.AddListener(onClick);

        var text = MakeText("Text (TMP)", img.transform, label, Vector2.zero, Vector2.zero, 24f, Color.white);
        var trt = text.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        return btn;
    }

    private static void SetLayerRecursively(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform) SetLayerRecursively(child.gameObject, layer);
    }

    private void OnDisable()
    {
        PlayerPrefs.Save();
    }
}
