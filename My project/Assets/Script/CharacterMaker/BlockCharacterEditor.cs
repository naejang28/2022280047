using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 블록 캐릭터 제작 화면 (캐릭터 설정 패널 안에서 동작).
///
/// - 미리보기: 게임 월드에서 멀리 떨어진 곳(StageOrigin)에 블록 메시를 만들고, 전용 카메라(레이어 31만 렌더)가
///   RenderTexture에 그려 RawImage로 보여준다. 마우스 위치를 그 카메라의 광선으로 바꿔 z=0 평면의 칸을 직접 계산한다.
/// - 그리는 칸은 정사각형(Width x Height 격자 + 정사각형 미리보기 화면).
/// - 보기는 앞면/뒷면 두 가지뿐(회전 없음). 뒷면에서 봐도 같은 칸을 편집한다(좌우만 거울상).
/// - 조작: 배치/삭제/채색 모드, 좌클릭(드래그 가능). 블록은 항상 흰색으로 놓이고, 색상 선택은 채색 모드에서만 보인다. 채색은 지금 보고 있는 면(앞면 또는 뒷면)만 칠한다.
///   옆/위/아래 면은 앞면·뒷면 색에서 자동으로 채워진다. 보기 전환은 버튼 1개(뒷면 보기 <-> 앞면 보기).
/// - 입력은 프로젝트와 같은 새 Input System(Mouse.current). Time.timeScale 0에서도 동작(deltaTime 미사용).
/// - 저장은 PlayerPrefs에 한다. 취소는 저장본으로 되돌린다.
/// </summary>
public class BlockCharacterEditor : MonoBehaviour
{
    /// <summary>저장/취소 후 패널을 닫아 달라는 요청. CharacterSettingsMenu가 연결한다.</summary>
    public System.Action CloseRequested;

    private const int PreviewLayer = 31;               // 프로젝트에서 이름 없이 비어 있는 레이어
    private const float EditInset = 0.94f;             // 편집 중에는 블록 사이에 얇은 틈
    private const float ViewPx = 860f;                 // 정사각형 미리보기 한 변(패널 1920x1080 기준)
    private const float BorderPx = 880f;
    private static readonly Vector2 ViewPos = new Vector2(-470f, -50f);
    private static readonly Vector3 StageOrigin = new Vector3(5000f, 5000f, 5000f);

    private enum Mode { Place, Erase, Paint }

    private BlockCharacterData _data;
    private Mode _mode = Mode.Place;
    private int _color = 4;
    private bool _back;
    private bool _meshDirty = true;
    private bool _dragEdit;
    private string _notice = "";
    private string _statusNotice = "";
    private int _statusKey = -1;

    private GameObject _btnTemplate, _textTemplate;
    private GameObject _stage;
    private Transform _pivot;
    private Camera _cam;
    private Mesh _blockMesh, _gridMesh;
    private Material _mat;
    private Texture2D _tex, _checkTex;
    private RenderTexture _rt;
    private RectTransform _viewRt, _frame;
    private Canvas _canvas;
    private TMP_Text _status, _viewLabel;
    private readonly TMP_Text[] _modeLabels = new TMP_Text[3];
    private GameObject _paletteGroup;                      // 채색 모드에서만 보이는 색상 선택
    private TMP_Text _hintText;                            // 배치/삭제 모드에서 보이는 안내
    private const int WhiteColor = 0;                      // 배치되는 블록 색(팔레트 0번 = 흰색)
    private static readonly Color Accent = new Color(1f, 0.85f, 0.3f, 1f);
    private static readonly Color CardColor = new Color(1f, 1f, 1f, 0.10f);
    private static readonly Color ButtonBg = new Color32(0x3A, 0x40, 0x50, 255);     // 기본 버튼: 어두운 청회색 + 흰 글씨
    private static readonly Color ButtonFg = Color.white;
    private static readonly Color AccentFg = new Color32(0x1A, 0x1A, 0x1A, 255);     // 노란 버튼 위 글씨
    private static readonly Color SaveBg = new Color32(0x2F, 0x7B, 0xE0, 255);
    private readonly Button[] _modeBtns = new Button[3];
    private Button _viewBtn, _undoBtn;
    private const int MaxUndo = 50;
    private readonly System.Collections.Generic.List<byte[]> _undo = new System.Collections.Generic.List<byte[]>();   // 편집 한 번(드래그 1회) 전의 상태
    private byte[] _strokeBefore;
    private bool _built;

    // 다리 움직임 미리보기(오른쪽 아래). 그리는 데이터로 게임과 같은 코드(몸통 + 다리)를 만들어 걷는 모습을 계속 보여준다. 그릴 때마다 바로 다시 만든다.
    private const float WalkViewPx = 250f;
    private const float WalkAmp = 44f;                  // 도. 게임 걷기(4m/s)와 같은 흔들림
    private const float WalkRate = 10f;                 // 라디안/초. 게임 걷기(4m/s x 2.5)와 같은 박자
    private const float WalkYaw0 = 40f;                // 도. 시작 각도
    private const float WalkSpin = 25f;                // 도/초. 가로(좌우)로 빙글빙글 도는 속도
    private const float WalkLookY = BlockCharacterData.Height * 0.5f;
    private static readonly Vector2 WalkPos = new Vector2(215f, -235f);
    private static readonly Vector3 WalkOrigin = new Vector3(5200f, 5000f, 5000f);
    private GameObject _walkStage;
    private Transform _walkRoot;
    private Camera _walkCam;
    private RenderTexture _walkRt;
    private Transform _walkRig;
    private float _walkYaw = WalkYaw0;
    private Transform[] _walkLegs = new Transform[0];
    private float[] _walkPhase = new float[0];
    private Mesh[] _walkMeshes = new Mesh[0];
    private float _walkCycle;

    // ───────────────────────── 생성 ─────────────────────────

    public void Init(GameObject buttonTemplate, GameObject textTemplate)
    {
        if (_built) return;
        var baseMat = Resources.Load<Material>("BlockCharacterUnlit");
        if (baseMat == null)
        {
            Debug.LogError("[BlockCharacterEditor] Resources/BlockCharacterUnlit 머티리얼이 없어 제작 화면을 만들지 않습니다.");
            return;
        }

        _btnTemplate = buttonTemplate;
        _textTemplate = textTemplate;

        _tex = BlockCharacterData.CreatePaletteTexture();
        _mat = new Material(baseMat);
        _mat.SetTexture("_BaseMap", _tex);

        BuildStage();
        BuildUi();
        _built = true;
    }

    private void BuildStage()
    {
        _stage = new GameObject("BlockCharacterStage");
        _stage.transform.position = StageOrigin;

        _pivot = new GameObject("Pivot").transform;
        _pivot.SetParent(_stage.transform, false);

        _blockMesh = new Mesh { name = "BlockCharacter" };
        MakeMeshObject("Blocks", _blockMesh);
        _gridMesh = BlockCharacterData.BuildGridMesh();
        MakeMeshObject("Grid", _gridMesh);

        var camGo = new GameObject("PreviewCamera");
        camGo.transform.SetParent(_stage.transform, false);
        camGo.transform.localPosition = new Vector3(0f, 0f, 30f);
        camGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);     // +Z에서 캐릭터 정면을 바라봄
        _cam = camGo.AddComponent<Camera>();
        _cam.orthographic = true;
        _cam.orthographicSize = (Mathf.Max(BlockCharacterData.Width, BlockCharacterData.Height) + 1) * 0.5f;   // 격자 + 가장자리 반 칸 여백, 정사각형 화면
        _cam.nearClipPlane = 0.1f;
        _cam.farClipPlane = 100f;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);                 // 투명: 뒤의 체크무늬가 비쳐 보인다
        _cam.cullingMask = 1 << PreviewLayer;
        _rt = new RenderTexture(1024, 1024, 24) { name = "BlockCharacterPreview", antiAliasing = 1 };
        _rt.Create();
        _cam.targetTexture = _rt;
        BuildWalkStage();
        _cam.enabled = false;                                                 // 패널이 열려 있을 때만 그린다
    }

    private void BuildWalkStage()
    {
        _walkStage = new GameObject("BlockCharacterWalkStage");
        _walkStage.transform.position = WalkOrigin;
        _walkRoot = new GameObject("WalkRoot") { layer = PreviewLayer }.transform;
        _walkRoot.SetParent(_walkStage.transform, false);

        // 3/4 시점(옆 40도, 위 12도). 정면에서는 다리가 앞뒤로 흔들리는 모습이 거의 안 보인다.
        var rig = new GameObject("WalkRig").transform;
        rig.SetParent(_walkStage.transform, false);
        rig.localPosition = new Vector3(0f, WalkLookY, 0f);
        rig.localRotation = Quaternion.Euler(-12f, WalkYaw0, 0f);
        _walkRig = rig;
        var camGo = new GameObject("WalkCamera");
        camGo.transform.SetParent(rig, false);
        camGo.transform.localPosition = new Vector3(0f, 0f, 30f);
        camGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        _walkCam = camGo.AddComponent<Camera>();
        _walkCam.orthographic = true;
        _walkCam.orthographicSize = (BlockCharacterData.Height + 6) * 0.5f;
        _walkCam.nearClipPlane = 0.1f;
        _walkCam.farClipPlane = 100f;
        _walkCam.clearFlags = CameraClearFlags.SolidColor;
        _walkCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _walkCam.cullingMask = 1 << PreviewLayer;
        _walkRt = new RenderTexture(512, 512, 24) { name = "BlockCharacterWalkPreview", antiAliasing = 1 };
        _walkRt.Create();
        _walkCam.targetTexture = _walkRt;
        _walkCam.enabled = false;
    }

    // 그리고 있는 데이터로 몸통 + 다리를 다시 만든다(게임에서 적용될 때와 같은 코드).
    private void RebuildWalker()
    {
        ClearWalker();
        if (_data.Count == 0) return;

        BlockCharacterApplier.GetBounds(_data, out int minX, out int maxX, out int minY, out _);
        var body = new GameObject("Body") { layer = PreviewLayer };
        body.transform.SetParent(_walkRoot, false);
        body.transform.localPosition = BlockCharacterApplier.FootOffset(minX, maxX, minY);
        BlockCharacterApplier.BuildParts(_data, body.transform, _mat, out _walkLegs, out _walkPhase, out _walkMeshes, out _);
    }

    private void ClearWalker()
    {
        foreach (var m in _walkMeshes) if (m != null) Destroy(m);
        _walkMeshes = new Mesh[0]; _walkLegs = new Transform[0]; _walkPhase = new float[0];
        for (int i = _walkRoot.childCount - 1; i >= 0; i--) Destroy(_walkRoot.GetChild(i).gameObject);
    }

    // 메뉴로 timeScale 0이어도 움직이도록 unscaledDeltaTime을 쓴다.
    private void AnimateWalker()
    {
        _walkCycle += Time.unscaledDeltaTime * WalkRate;
        _walkYaw = Mathf.Repeat(_walkYaw + Time.unscaledDeltaTime * WalkSpin, 360f);
        _walkRig.localRotation = Quaternion.Euler(-12f, _walkYaw, 0f);
        BlockCharacterLegs.Pose(_walkLegs, _walkPhase, WalkAmp, _walkCycle, 0f);
    }

    private GameObject MakeMeshObject(string name, Mesh mesh)
    {
        var go = new GameObject(name) { layer = PreviewLayer };
        go.transform.SetParent(_pivot, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = _mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return go;
    }

    private void BuildUi()
    {
        var panel = (RectTransform)transform;

        // 왼쪽: 정사각형 미리보기(테두리 + 화면)
        MakeCard("PreviewBorder", panel, ViewPos, new Vector2(BorderPx, BorderPx), new Color(1f, 1f, 1f, 0.16f));
        // 배경: 밝은/어두운 칸이 번갈아 나오는 체크무늬(검정·흰색·회색 블록 모두 어느 한쪽과는 확실히 구분된다)
        MakeCard("PreviewBack", panel, ViewPos, new Vector2(ViewPx, ViewPx), new Color(0.50f, 0.53f, 0.60f, 1f));
        _checkTex = MakeCheckerTexture();
        var chGo = new GameObject("PreviewChecker", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        chGo.layer = gameObject.layer;
        var chRt = (RectTransform)chGo.transform;
        chRt.SetParent(panel, false);
        float unit = ViewPx / (Mathf.Max(BlockCharacterData.Width, BlockCharacterData.Height) + 1f);   // 카메라가 보여주는 칸 크기
        Place(chRt, ViewPos, new Vector2(unit * BlockCharacterData.Width, unit * BlockCharacterData.Height));
        var chRaw = chGo.GetComponent<RawImage>();
        chRaw.texture = _checkTex;
        chRaw.raycastTarget = false;

        var viewGo = new GameObject("PreviewView", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        viewGo.layer = gameObject.layer;
        _viewRt = (RectTransform)viewGo.transform;
        _viewRt.SetParent(panel, false);
        Place(_viewRt, ViewPos, new Vector2(ViewPx, ViewPx));
        var raw = viewGo.GetComponent<RawImage>();
        raw.texture = _rt;
        raw.raycastTarget = false;

        // 오른쪽 위: 도구 카드 (1줄 모드 3개, 2줄 되돌리기/보기/전체 지우기)
        MakeCard("ToolsCard", panel, new Vector2(450f, 310f), new Vector2(800f, 200f), CardColor);
        var sz = new Vector2(240f, 64f);
        _modeLabels[0] = Label(MakeButton("배치", new Vector2(190f, 360f), sz, () => SetMode(Mode.Place)));
        _modeLabels[1] = Label(MakeButton("삭제", new Vector2(450f, 360f), sz, () => SetMode(Mode.Erase)));
        _modeLabels[2] = Label(MakeButton("채색", new Vector2(710f, 360f), sz, () => SetMode(Mode.Paint)));
        for (int i = 0; i < _modeBtns.Length; i++) _modeBtns[i] = _modeLabels[i].GetComponentInParent<Button>(true);

        _undoBtn = MakeButton("되돌리기", new Vector2(190f, 265f), sz, Undo);
        _viewLabel = Label(MakeButton("뒷면 보기", new Vector2(450f, 265f), sz, () => SetView(!_back)));
        MakeButton("전체 지우기", new Vector2(710f, 265f), sz, ClearAll);
        _viewBtn = _viewLabel.GetComponentInParent<Button>(true);

        // 오른쪽 가운데: 색상 카드. 채색 모드면 색상 선택, 아니면 안내 문구.
        MakeCard("ColorCard", panel, new Vector2(450f, 60f), new Vector2(800f, 260f), CardColor);

        _hintText = MakeText("HintText", "", new Vector2(450f, 60f), new Vector2(720f, 160f), 28f);

        _paletteGroup = new GameObject("PaletteGroup", typeof(RectTransform));
        _paletteGroup.layer = gameObject.layer;
        var grt = (RectTransform)_paletteGroup.transform;
        grt.SetParent(panel, false);
        Place(grt, Vector2.zero, Vector2.zero);

        var title = MakeText("PaletteTitle", "색상 선택", new Vector2(450f, 162f), new Vector2(400f, 40f), 28f);
        title.transform.SetParent(grt, false);

        // 선택 표시 틀을 먼저 만들어 스와치 뒤에 깔리게 한다.
        var frameGo = new GameObject("ColorFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        frameGo.layer = gameObject.layer;
        _frame = (RectTransform)frameGo.transform;
        _frame.SetParent(grt, false);
        _frame.sizeDelta = new Vector2(86f, 86f);
        frameGo.GetComponent<Image>().color = Accent;
        frameGo.GetComponent<Image>().raycastTarget = false;

        for (int i = 0; i < BlockCharacterData.PaletteSize; i++)
        {
            int idx = i;
            var go = new GameObject("Color" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.layer = gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(grt, false);
            Place(rt, SwatchPos(i), new Vector2(68f, 68f));
            var img = go.GetComponent<Image>();
            img.color = BlockCharacterData.Palette[i];
            var ol = go.AddComponent<UnityEngine.UI.Outline>();
            ol.effectColor = new Color(1f, 1f, 1f, 0.55f);
            ol.effectDistance = new Vector2(2f, 2f);
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => SelectColor(idx));
        }

        var note = MakeText("PaletteNote", "채색은 보는 면만 칠해지고, 옆·위·아래 면은 자동으로 채워집니다", new Vector2(450f, -38f), new Vector2(760f, 40f), 22f);
        note.transform.SetParent(grt, false);

        // 오른쪽 아래: 다리 움직임 미리보기(그리는 대로 바로 반영)
        MakeCard("WalkBorder", panel, WalkPos, new Vector2(WalkViewPx + 8f, WalkViewPx + 8f), new Color(1f, 1f, 1f, 0.16f));
        MakeCard("WalkBack", panel, WalkPos, new Vector2(WalkViewPx, WalkViewPx), new Color(0.20f, 0.22f, 0.28f, 1f));
        var walkGo = new GameObject("WalkView", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        walkGo.layer = gameObject.layer;
        var walkRt = (RectTransform)walkGo.transform;
        walkRt.SetParent(panel, false);
        Place(walkRt, WalkPos, new Vector2(WalkViewPx, WalkViewPx));
        var walkRaw = walkGo.GetComponent<RawImage>();
        walkRaw.texture = _walkRt;
        walkRaw.raycastTarget = false;

        // 아래: 상태 + 저장/취소
        _status = MakeText("Status", "", new Vector2(620f, -158f), new Vector2(440f, 140f), 26f);

        Style(MakeButton("저장", new Vector2(260f, -440f), new Vector2(360f, 76f), Save), SaveBg, Color.white);
        MakeButton("취소", new Vector2(640f, -440f), new Vector2(360f, 76f), () => CloseRequested?.Invoke());
        _useLabel = Label(MakeButton("", new Vector2(620f, -300f), new Vector2(440f, 64f), ToggleUse));
        UpdateUseLabel();

        SelectColor(_color);
    }

    private static Texture2D MakeCheckerTexture()
    {
        var tex = new Texture2D(BlockCharacterData.Width, BlockCharacterData.Height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "BlockCheckerBg"
        };
        var dark = new Color(0.40f, 0.43f, 0.50f, 1f);
        var light = new Color(0.62f, 0.65f, 0.72f, 1f);
        for (int y = 0; y < tex.height; y++)
            for (int x = 0; x < tex.width; x++)
                tex.SetPixel(x, y, ((x + y) & 1) == 0 ? dark : light);
        tex.Apply(false, true);
        return tex;
    }

    private void MakeCard(string name, RectTransform parent, Vector2 pos, Vector2 size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        Place(rt, pos, size);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
    }

    // 8열 x 2행
    private static Vector2 SwatchPos(int i) => new Vector2(450f + (i % 8 - 3.5f) * 92f, 100f - (i / 8) * 80f);

    private static void Place(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private Button MakeButton(string label, Vector2 pos, Vector2 size, UnityAction onClick)
    {
        var go = Instantiate(_btnTemplate, transform);
        go.name = "Btn_" + label;
        Place((RectTransform)go.transform, pos, size);
        var btn = go.GetComponent<Button>();
        btn.onClick = new Button.ButtonClickedEvent();      // 복제된 '메뉴 닫기' 리스너 제거
        btn.onClick.AddListener(onClick);
        var tmp = go.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            tmp.text = label;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 16f;
            tmp.fontSizeMax = 32f;
        }
        Style(btn, ButtonBg, ButtonFg);
        return btn;
    }

    // 배경색/글씨색을 정하고, 마우스 올림은 밝게/누름은 어둡게 보이게 한다.
    private static void Style(Button b, Color bg, Color fg)
    {
        var img = b.GetComponent<Image>();
        if (img != null) img.color = bg;
        var cb = b.colors;
        cb.normalColor = new Color(0.9f, 0.9f, 0.9f, 1f);
        cb.selectedColor = cb.normalColor;
        cb.highlightedColor = Color.white;
        cb.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        cb.colorMultiplier = 1f;
        b.colors = cb;
        var tmp = b.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null) { tmp.color = fg; tmp.outlineWidth = 0f; }
    }

    private TMP_Text _useLabel;

    // 저장한 캐릭터 <-> 기본 캐릭터 전환(내 아바타에 즉시 반영).
    private void ToggleUse()
    {
        if (!BlockCharacterData.UseCustom)
        {
            BlockCharacterData saved = null;
            try { saved = BlockCharacterData.LoadSaved(); } catch { }
            if (saved == null || saved.Count == 0)
            {
                _notice = "저장된 캐릭터가 없습니다. 먼저 저장하세요.";
                _statusKey = -1;
                return;
            }
        }
        BlockCharacterData.UseCustom = !BlockCharacterData.UseCustom;
        BlockCharacterApplier.Refresh();
        UpdateUseLabel();
    }

    private void UpdateUseLabel()
    {
        if (_useLabel == null) return;
        bool on = BlockCharacterData.UseCustom;
        _useLabel.text = on ? "기본 캐릭터로 변경" : "내가 그린 캐릭터로 변경";   // 누르면 바뀌는 쪽을 적는다. 색은 항상 동일
    }

    private static TMP_Text Label(Button b) => b.GetComponentInChildren<TMP_Text>(true);

    private TMP_Text MakeText(string name, string text, Vector2 pos, Vector2 size, float fontSize)
    {
        var go = Instantiate(_textTemplate, transform);
        go.name = name;
        Place((RectTransform)go.transform, pos, size);
        var tmp = go.GetComponent<TMP_Text>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.enableAutoSizing = false;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.raycastTarget = false;
        return tmp;
    }

    // ───────────────────────── 열기 / 닫기 ─────────────────────────

    private void OnEnable()
    {
        if (!_built) return;
        UpdateUseLabel();
        _data = BlockCharacterData.LoadSaved() ?? new BlockCharacterData();   // 열 때마다 저장본으로 시작 = 취소는 자동으로 되돌림
        _undo.Clear();
        _strokeBefore = null;
        _notice = "";
        _meshDirty = true;
        _dragEdit = false;
        SetView(false);
        SetMode(Mode.Place);
        _cam.enabled = true;
        _walkCam.enabled = true;
    }

    private void OnDisable()
    {
        if (_built && _cam != null) _cam.enabled = false;
        if (_built && _walkCam != null) _walkCam.enabled = false;
    }

    private void OnDestroy()
    {
        if (_stage != null) Destroy(_stage);
        if (_walkStage != null) Destroy(_walkStage);
        if (_walkRt != null) { _walkRt.Release(); Destroy(_walkRt); }
        foreach (var m in _walkMeshes) if (m != null) Destroy(m);
        if (_rt != null) { _rt.Release(); Destroy(_rt); }
        if (_blockMesh != null) Destroy(_blockMesh);
        if (_gridMesh != null) Destroy(_gridMesh);
        if (_mat != null) Destroy(_mat);
        if (_tex != null) Destroy(_tex);
        if (_checkTex != null) Destroy(_checkTex);
    }

    // ───────────────────────── 버튼 동작 ─────────────────────────

    private void SetMode(Mode m)
    {
        _mode = m;
        _notice = "";
        for (int i = 0; i < _modeLabels.Length; i++)
        {
            if (_modeLabels[i] == null) continue;
            bool sel = i == (int)m;
            if (_modeBtns[i] != null) Style(_modeBtns[i], sel ? Accent : ButtonBg, sel ? AccentFg : ButtonFg);
            _modeLabels[i].fontStyle = sel ? FontStyles.Bold : FontStyles.Normal;
        }
        bool paint = m == Mode.Paint;
        if (_paletteGroup != null) _paletteGroup.SetActive(paint);
        if (_hintText != null)
        {
            _hintText.gameObject.SetActive(!paint);
            _hintText.text = m == Mode.Place
                ? "블록은 흰색으로 놓입니다\n색을 칠하려면 위의 '채색'을 누르세요"
                : "지울 블록을 누르세요\n누른 채 끌면 여러 개를 지울 수 있습니다";
        }
        _statusKey = -1;
    }

    private void SetView(bool back)
    {
        _back = back;
        _pivot.localRotation = Quaternion.Euler(0f, back ? 180f : 0f, 0f);
        if (_viewLabel != null) _viewLabel.text = back ? "앞면 보기" : "뒷면 보기";
        if (_viewBtn != null) Style(_viewBtn, back ? Accent : ButtonBg, back ? AccentFg : ButtonFg);
        _statusKey = -1;
    }

    private void SelectColor(int i)
    {
        _color = i;
        _frame.anchoredPosition = SwatchPos(i);
        _frame.anchorMin = _frame.anchorMax = _frame.pivot = new Vector2(0.5f, 0.5f);
        _notice = "";
        _statusKey = -1;
    }

    private void ClearAll()
    {
        if (_data.Count == 0) return;
        PushUndo(_data.ToBytes());
        _data.Clear();
        _notice = "";
        _meshDirty = true;
    }

    private void PushUndo(byte[] state)
    {
        _undo.Add(state);
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    // 직전 편집(드래그 1회 또는 전체 지우기)을 취소한다. Ctrl+Z도 같다.
    private void Undo()
    {
        if (_dragEdit || _undo.Count == 0) return;
        var d = BlockCharacterData.FromBytes(_undo[_undo.Count - 1]);
        if (d == null) return;
        _undo.RemoveAt(_undo.Count - 1);
        _data = d;
        _meshDirty = true;
        _notice = "";
        _statusKey = -1;
    }

    private void EndStroke()
    {
        _dragEdit = false;
        if (_strokeBefore != null && !System.Linq.Enumerable.SequenceEqual(_strokeBefore, _data.ToBytes())) PushUndo(_strokeBefore);
        _strokeBefore = null;
    }

    private void Save()
    {
        if (_data.Count == 0)
        {
            _notice = "블록을 1개 이상 배치해야 저장할 수 있습니다.";
            _statusKey = -1;
            return;
        }
        // 저장은 저장만 한다. 처음 저장하는 경우에만 자동으로 적용을 켠다. 이미 '기본 캐릭터'로 돌려 둔 상태면 그대로 두고, 적용 중이면 바뀐 모양을 다시 반영한다.
        BlockCharacterData prev = null;
        try { prev = BlockCharacterData.LoadSaved(); } catch { }
        bool firstSave = prev == null || prev.Count == 0;
        BlockCharacterData.SaveToPrefs(_data);
        if (firstSave) BlockCharacterData.UseCustom = true;
        BlockCharacterApplier.Refresh();
        UpdateUseLabel();
        CloseRequested?.Invoke();
    }

    // ───────────────────────── 매 프레임 ─────────────────────────

    private void Update()
    {
        if (!_built || _data == null) return;
        var mouse = Mouse.current;
        if (mouse == null) return;

        var kb = Keyboard.current;
        if (kb != null && kb.zKey.wasPressedThisFrame && (kb.ctrlKey.isPressed || kb.leftCommandKey.isPressed)) Undo();

        bool hover = TryGetLocalRay(mouse.position.ReadValue(), out Ray ray);

        if (mouse.leftButton.wasPressedThisFrame && hover) { _dragEdit = true; _strokeBefore = _data.ToBytes(); }
        if (!mouse.leftButton.isPressed && _dragEdit) EndStroke();
        if (_dragEdit && hover) Act(ray);
        if (_undoBtn != null) _undoBtn.interactable = _undo.Count > 0 && !_dragEdit;

        if (_meshDirty)
        {
            _data.BuildMesh(EditInset, _blockMesh);
            _meshDirty = false;
            RebuildWalker();
        }
        AnimateWalker();
        UpdateStatus();
    }

    /// <summary>광선이 z=0 평면과 만나는 칸에 현재 모드를 적용한다. 앞/뒤 어느 쪽에서 봐도 같은 칸이다.</summary>
    private void Act(Ray ray)
    {
        if (Mathf.Abs(ray.direction.z) < 1e-5f) return;
        float t = -ray.origin.z / ray.direction.z;
        BlockCharacterData.CellFromLocal(ray.origin + ray.direction * t, out int x, out int y);

        switch (_mode)
        {
            case Mode.Place:
                if (_data.Add(x, y, WhiteColor)) { _meshDirty = true; _notice = ""; }
                else if (BlockCharacterData.InRange(x, y) && !_data.IsFilled(x, y) && _data.Count >= BlockCharacterData.MaxBlocks)
                    _notice = "블록은 최대 " + BlockCharacterData.MaxBlocks + "개까지 놓을 수 있습니다.";
                break;

            case Mode.Erase:
                if (_data.Remove(x, y)) { _meshDirty = true; _notice = ""; }
                break;

            case Mode.Paint:
                if (_data.Paint(x, y, _color, _back)) _meshDirty = true;
                break;
        }
    }

    /// <summary>마우스 위치 → 미리보기 카메라 광선 → 캐릭터 로컬 공간 광선. 미리보기 밖이면 false.</summary>
    private bool TryGetLocalRay(Vector2 screen, out Ray local)
    {
        local = default;
        if (_canvas == null) _canvas = GetComponentInParent<Canvas>().rootCanvas;
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewRt, screen, uiCam, out Vector2 lp)) return false;

        Rect r = _viewRt.rect;
        float nx = (lp.x - r.x) / r.width, ny = (lp.y - r.y) / r.height;
        if (nx < 0f || nx > 1f || ny < 0f || ny > 1f) return false;

        Ray w = _cam.ViewportPointToRay(new Vector3(nx, ny, 0f));
        Matrix4x4 inv = _pivot.worldToLocalMatrix;
        local = new Ray(inv.MultiplyPoint3x4(w.origin), inv.MultiplyVector(w.direction));
        return true;
    }

    private void UpdateStatus()
    {
        int key = (int)_mode * 1000000 + _data.Count * 10 + (_back ? 1 : 0);
        if (key == _statusKey && _notice == _statusNotice) return;
        _statusKey = key;
        _statusNotice = _notice;

        string s = "보기: " + (_back ? "뒷면" : "앞면") + "<space=60>블록 " + _data.Count + "/" + BlockCharacterData.MaxBlocks;
        if (_notice.Length > 0) s += "\n" + _notice;
        _status.text = s;
    }
}
