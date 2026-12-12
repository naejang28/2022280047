using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class DropdownTooltip : MonoBehaviour
{
    public static DropdownTooltip Instance { get; private set; }

    public RectTransform panel;     // Tooltip 오브젝트
    public TMP_Text text;           // TooltipText
    [Tooltip("BGM 드롭다운을 못 찾았을 때만 쓰는 마우스 기준 위치.")]
    public Vector2 offset = new Vector2(16f, -20f);
    [Tooltip("BGM 드롭다운 오른쪽 끝에서 툴팁까지의 간격(캔버스 단위).")]
    public float gapFromDropdown = 12f;

    private Canvas canvas;
    private RectTransform dropdownRt;
    private bool visible;
    private static readonly Vector3[] Corners = new Vector3[4];

    void Awake()
    {
        Instance = this;
        canvas = GetComponentInParent<Canvas>();
        // 왼쪽 가운데를 기준점으로: 드롭다운 오른쪽에 붙고, 마우스 높이에 세로 가운데로 맞춘다.
        panel.pivot = new Vector2(0f, 0.5f);
        var dd = FindFirstObjectByType<BGMDropdown>(FindObjectsInactive.Include);
        if (dd != null) dropdownRt = (RectTransform)dd.transform;
        Hide();
    }

    void Update()
    {
        if (!visible || Mouse.current == null) return;

        float scale = canvas != null ? canvas.scaleFactor : 1f;
        Vector2 mouse = Mouse.current.position.ReadValue();
        Vector2 size = panel.rect.size * scale;
        Vector2 pos;

        if (dropdownRt != null)
        {
            // 드롭다운(좌상단) 오른쪽 끝 + 간격. 목록을 가리지 않는다.
            dropdownRt.GetWorldCorners(Corners);
            pos = new Vector2(Corners[2].x + gapFromDropdown * scale, mouse.y);
        }
        else
        {
            pos = mouse + offset;
        }

        // 화면 밖으로 안 나가게 보정 (기준점이 왼쪽 가운데)
        pos.x = Mathf.Clamp(pos.x, 0f, Mathf.Max(0f, Screen.width - size.x));
        pos.y = Mathf.Clamp(pos.y, size.y * 0.5f, Mathf.Max(size.y * 0.5f, Screen.height - size.y * 0.5f));
        panel.position = pos;
    }

    public void Show(string message)
    {
        text.text = message;
        panel.gameObject.SetActive(true);
        visible = true;
        panel.SetAsLastSibling();
    }

    public void Hide()
    {
        visible = false;
        panel.gameObject.SetActive(false);
    }
}
