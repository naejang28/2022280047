using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class SceneFader : MonoBehaviour
{
    public float duration = 0.6f;       // 페이드에 걸리는 시간(초)
    public AnimationCurve curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    private Image black;
    private float alpha = 1f;           // 1 은 검은 화면, 0 은 투명
    private string nextScene;           // 넘어갈 씬. 비어 있으면 밝아지는 중
    private static SceneFader current;
    public static System.Func<string, bool> LoadOverride; // hook: return true if someone else handled the scene load
    private bool loading;
    private void Awake()
    {
        current = this;
        black = GetComponent<Image>();
        black.raycastTarget = false;    // 버튼 클릭을 막지 않게
        black.color = Color.black;      // 시작은 검은 화면
    }

    private void Update()
    {
        float target = (nextScene == null) ? 0f : 1f;
        alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime / duration);
        black.color = new Color(0f, 0f, 0f, curve.Evaluate(alpha));
        if (nextScene != null && alpha >= 1f && !loading)
        {
            loading = true;
            if (LoadOverride == null || !LoadOverride(nextScene)) SceneManager.LoadScene(nextScene);
        }
    }
    public static void Go(string sceneName)
    {
        if (current == null) { if (LoadOverride == null || !LoadOverride(sceneName)) SceneManager.LoadScene(sceneName); }
        else current.nextScene = sceneName;
    }
}
