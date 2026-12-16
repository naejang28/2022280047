using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 메뉴 버튼, 슬라이더 모양 잡는 코드
public static class UiStyle
{
    public static readonly Color Accent = new Color32(255, 217, 76, 255);
    public static readonly Color Surface = new Color32(52, 58, 72, 255);
    public static readonly Color Card = new Color32(20, 23, 31, 235);
    static readonly Color Ink = new Color32(24, 26, 33, 255);

    static Sprite _round;

    // 이미지 따로 안 넣고 여기서 흰 원 만들어서 씀. 늘리면 둥근 네모, 그대로 쓰면 원
    static Sprite Round
    {
        get
        {
            if (_round != null) return _round;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * size * 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - d)));
                }
            tex.Apply();
            _round = Sprite.Create(tex, new Rect(0, 0, size, size), Vector2.one * 0.5f, 100f, 0, SpriteMeshType.FullRect, Vector4.one * 31f);
            return _round;
        }
    }

    public static void Rounded(Image img, Color color, float radius)
    {
        img.sprite = Round;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 32f / radius;
        img.color = color;
    }

    public static void Button(Button button, Vector2 pos, bool primary)
    {
        var rt = (RectTransform)button.transform;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(340f, 56f);

        var img = button.GetComponent<Image>();
        Rounded(img, Color.white, 14f);
        button.targetGraphic = img;

        Color normal = primary ? Accent : Surface;
        var c = button.colors;
        c.normalColor = c.selectedColor = normal;
        c.highlightedColor = Color.Lerp(normal, Color.white, 0.2f);
        c.pressedColor = Color.Lerp(normal, Color.black, 0.2f);
        c.colorMultiplier = 1f;
        c.fadeDuration = 0.1f;
        button.colors = c;

        var label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.color = primary ? Ink : Color.white;
            label.fontSize = 24f;
        }
    }

    public static void Slider(Slider slider, float y)
    {
        var rt = (RectTransform)slider.transform;
        rt.anchoredPosition = new Vector2(30f, y);
        rt.sizeDelta = new Vector2(260f, 30f);

        Track(slider.transform.Find("Background"), Surface);
        if (slider.fillRect != null) Track(slider.fillRect, Accent);

        if (slider.handleRect != null)
        {
            var img = slider.handleRect.GetComponent<Image>();
            img.sprite = Round;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.color = Color.white;
            slider.handleRect.sizeDelta = new Vector2(24f, -6f);
        }

        var c = slider.colors;
        c.highlightedColor = Accent;
        c.pressedColor = Color.Lerp(Accent, Color.black, 0.15f);
        c.selectedColor = Color.white;
        slider.colors = c;
    }

    static void Track(Transform t, Color color)
    {
        var img = t != null ? t.GetComponent<Image>() : null;
        if (img != null) Rounded(img, color, 4f);
        // 바가 두꺼워 보여서 8px로 줄임. Fill은 부모(Fill Area)를 줄여야 먹힘
        var area = t != null && t.name == "Fill" ? (RectTransform)t.parent : t as RectTransform;
        if (area == null) return;
        area.anchorMin = new Vector2(area.anchorMin.x, 0.5f);
        area.anchorMax = new Vector2(area.anchorMax.x, 0.5f);
        area.sizeDelta = new Vector2(area.sizeDelta.x, 8f);
        area.anchoredPosition = new Vector2(area.anchoredPosition.x, 0f);
    }
}
