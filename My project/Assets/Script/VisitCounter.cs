using UnityEngine;
using TMPro;

public class VisitCounter : MonoBehaviour
{
    public int total = 14;          // 작품 Zone 의 개수
    public GameObject reward;       // 다 보면 켜질 것

    [Header("이 패널이 열려 있을 때만 텍스트 표시")]
    public bool showWhenMenuOpen = true;   // 메뉴(ESC/Tab)가 열렸을 때 표시
    public GameObject[] panels;            // 그 외에 연동할 패널들 (하나라도 열려 있으면 표시)

    private int seen = 0;          // 지금까지 본 개수
    private TMP_Text label;

    private void Awake()
    {
        label = GetComponent<TMP_Text>();
    }

    private void Start()
    {
        label.text = "관람 0 / " + total;
        if (reward != null) reward.SetActive(false);
    }

    private void Update()
    {
        bool show = showWhenMenuOpen && GameMenu.IsOpen;

        if (!show && panels != null)
        {
            foreach (var p in panels)
            {
                if (p != null && p.activeInHierarchy) { show = true; break; }
            }
        }

        // 오브젝트를 끄지 않고 글자만 숨겨서, 꺼진 동안에도 카운트가 유지되게 함
        label.enabled = show;
    }

    public void Add()
    {
        seen = seen + 1;
        label.text = "관람 " + seen + " / " + total;
        if (seen >= total && reward != null) reward.SetActive(true);
    }
}