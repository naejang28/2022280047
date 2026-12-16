using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 캐릭터 설정 패널을 C 키 또는 메뉴의 '캐릭터 설정' 버튼으로 연다.
///
/// - 씬/프리팹 파일은 수정하지 않는다. ThirdPersonCamera처럼 씬 로드 시 GameMenu에 자동 부착되고,
///   기존 ResumeButton을 복제해 같은 디자인의 버튼/패널을 런타임에 만든다.
/// - 패널은 Menu의 자식이므로 메뉴가 닫히면(Esc/Tab/계속하기) 함께 닫힌다.
///   게임 정지(timeScale 0)·이동 잠금·커서 처리는 기존 GameMenu가 그대로 담당한다.
/// - 이 패널 안에 블록 캐릭터 제작 UI가 표시된다.
/// </summary>
[DefaultExecutionOrder(50)]
[RequireComponent(typeof(GameMenu))]
public class CharacterSettingsMenu : MonoBehaviour
{
    /// <summary>캐릭터 설정 패널이 열려 있는가. 다른 스크립트가 참조한다.</summary>
    public static bool IsPanelOpen { get; private set; }

    private GameMenu _gm;
    private GameObject _panel;

    // ───────────────────────── 자동 부착 ─────────────────────────

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Attach();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Attach();

    private static void Attach()
    {
        foreach (var gm in FindObjectsByType<GameMenu>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (gm.GetComponent<CharacterSettingsMenu>() == null)
                gm.gameObject.AddComponent<CharacterSettingsMenu>();
    }

    // ───────────────────────── 생성 ─────────────────────────

private void Start()
    {
        _gm = GetComponent<GameMenu>();
        if (_gm == null || _gm.menu == null) return;

        Transform menu = _gm.menu.transform;
        var resume = menu.Find("ResumeButton") as RectTransform;
        var title = menu.Find("TitleButton") as RectTransform;
        var info = menu.Find("CloseInfo") as RectTransform;
        if (resume == null || title == null || info == null)
        {
            Debug.LogWarning("[CharacterSettingsMenu] Menu 구조(ResumeButton/TitleButton/CloseInfo)를 찾지 못해 캐릭터 설정 항목을 만들지 않습니다.");
            return;
        }

        // 제작 UI가 ResumeButton을 템플릿으로 복제하므로 꾸미기보다 먼저 만든다.
        BuildPanel(menu, resume, info);
        DecorateMenu(menu, resume, title, info);
    }

private void DecorateMenu(Transform menu, RectTransform resume, RectTransform title, RectTransform info)
    {
        // 카드 760x720, 좌우 여백 80 (내용 폭 -300 ~ 300)
        var card = new GameObject("MenuCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        card.layer = menu.gameObject.layer;
        var crt = (RectTransform)card.transform;
        crt.SetParent(menu, false);
        crt.SetAsFirstSibling();
        crt.sizeDelta = new Vector2(760f, 720f);
        UiStyle.Rounded(card.GetComponent<Image>(), UiStyle.Card, 28f);

        var heading = menu.Find("Text (TMP)") as RectTransform;
        if (heading != null)
        {
            heading.anchoredPosition = new Vector2(0f, 282f);
            heading.sizeDelta = new Vector2(400f, 60f);
            var ht = heading.GetComponent<TMP_Text>();
            ht.fontSize = 44f;
            ht.alignment = TextAlignmentOptions.Center;
        }

        var open = Instantiate(resume.gameObject, menu).GetComponent<Button>();
        open.name = "CharacterSettingsButton";
        open.onClick = new Button.ButtonClickedEvent();   // 복제된 '계속하기' 연결 제거
        open.onClick.AddListener(OpenPanel);
        SetLabel(open.gameObject, "캐릭터 설정");
        open.transform.SetSiblingIndex(resume.GetSiblingIndex() + 1);

        UiStyle.Button(resume.GetComponent<Button>(), new Vector2(0f, -66f), true);
        UiStyle.Button(open, new Vector2(0f, -138f), false);
        UiStyle.Button(title.GetComponent<Button>(), new Vector2(0f, -210f), false);

        DecorateRow(menu, info, "BGMsound_text", _gm.bgmSlider, 176f);
        DecorateRow(menu, info, "SFXsound_text", _gm.sfxSlider, 104f);
        DecorateRow(menu, info, "mouse_text", _gm.lookSlider, 32f);

        info.anchoredPosition = new Vector2(0f, -292f);
        info.sizeDelta = new Vector2(600f, 40f);
        var hint = info.GetComponent<TMP_Text>();
        hint.fontSize = 20f;
        hint.color = new Color32(140, 150, 168, 255);
        hint.alignment = TextAlignmentOptions.Center;
        _panel.transform.SetAsLastSibling();
    }

private static void DecorateRow(Transform menu, RectTransform info, string labelName, Slider slider, float y)
    {
        if (slider == null) return;
        UiStyle.Slider(slider, y);

        var label = menu.Find(labelName) as RectTransform;
        if (label != null)
        {
            label.anchoredPosition = new Vector2(-220f, y);
            label.sizeDelta = new Vector2(160f, 40f);
            var text = label.GetComponent<TMP_Text>();
            text.fontSize = 26f;
            text.alignment = TextAlignmentOptions.MidlineLeft;
        }

        CreateText(info, (RectTransform)menu, labelName + "_value", "", new Vector2(250f, y), 24f);
        var value = menu.Find(labelName + "_value").GetComponent<TMP_Text>();
        value.rectTransform.sizeDelta = new Vector2(100f, 40f);
        value.alignment = TextAlignmentOptions.MidlineRight;
        value.color = UiStyle.Accent;
        value.text = Mathf.RoundToInt(slider.normalizedValue * 100f) + "%";
        slider.onValueChanged.AddListener(_ => value.text = Mathf.RoundToInt(slider.normalizedValue * 100f) + "%");
    }

    private void BuildPanel(Transform menu, RectTransform resume, RectTransform info)
    {
        _panel = new GameObject("CharacterSettingsPanel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _panel.layer = menu.gameObject.layer;
        var prt = (RectTransform)_panel.transform;
        prt.SetParent(menu, false);
        prt.anchorMin = Vector2.zero;
        prt.anchorMax = Vector2.one;
        prt.offsetMin = prt.offsetMax = Vector2.zero;
        _panel.GetComponent<Image>().color = new Color(0.05f, 0.05f, 0.07f, 1f);   // 불투명: 뒤 메뉴가 비치지 않고 클릭도 막는다

        CreateText(info, prt, "Title", "캐릭터 설정", new Vector2(0f, 470f), 44f);

        // 제작 UI·저장/취소 버튼은 BlockCharacterEditor가 이 패널 안에 만든다.
        var editor = _panel.AddComponent<BlockCharacterEditor>();
        editor.CloseRequested = ClosePanel;
        editor.Init(resume.gameObject, info.gameObject);

        _panel.SetActive(false);
    }

    // 기존 CloseInfo(TMP)를 복제해 폰트/색을 그대로 물려받는다.
    private static void CreateText(RectTransform src, RectTransform parent, string name, string text, Vector2 pos, float size)
    {
        var go = Instantiate(src.gameObject, parent);
        go.name = name;
        var rt = (RectTransform)go.transform;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1200f, 100f);
        var tmp = go.GetComponent<TMP_Text>();
        tmp.text = text;
        tmp.fontSize = size;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.raycastTarget = false;
    }

    private static void SetLabel(GameObject button, string text)
    {
        var tmp = button.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) { tmp.text = text; return; }
        var legacy = button.GetComponentInChildren<Text>(true);
        if (legacy != null) legacy.text = text;
    }

    // ───────────────────────── 열기 / 닫기 ─────────────────────────

    private void OpenPanel()
    {
        if (_panel == null || !_gm.menu.activeInHierarchy) return;
        _panel.transform.SetAsLastSibling();
        _panel.SetActive(true);
        IsPanelOpen = true;
        ClearSelection();
    }

    private void ClosePanel()
    {
        if (_panel != null) _panel.SetActive(false);
        IsPanelOpen = false;
        ClearSelection();
    }

    private static void ClearSelection()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void Update()
    {
        // C: 캐릭터 설정 열기/닫기 (메뉴가 닫혀 있으면 메뉴째 열고, 패널이 열려 있으면 메뉴째 닫는다)
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.cKey.wasPressedThisFrame && !InputLock.IsLocked && _panel != null)
        {
            if (_panel.activeSelf) _gm.Show(false);
            else
            {
                if (!_gm.menu.activeSelf) _gm.Show(true);
                OpenPanel();
            }
        }

        // 메뉴가 Esc/Tab/계속하기로 닫히면 패널도 닫아 둔다(다시 열었을 때 패널이 먼저 보이지 않게).
        if (_panel != null && _panel.activeSelf && !_gm.menu.activeSelf) ClosePanel();
    }

    private void OnDisable()
    {
        IsPanelOpen = false;
    }
}
