using UnityEngine;

/// <summary>World Space 닉네임 Canvas가 항상 카메라를 정면으로 바라보게 한다(빌보드).</summary>
public class NicknameBillboard : MonoBehaviour
{
    private Camera _cam;

    private void LateUpdate()
    {
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam == null) return;

        // 카메라와 같은 회전값을 쓰면 글자가 뒤집히지 않고 화면과 평행하게 보인다.
        transform.rotation = _cam.transform.rotation;
    }
}
