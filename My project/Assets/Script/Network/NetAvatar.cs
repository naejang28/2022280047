using Fusion;
using TMPro;
using UnityEngine;

/// <summary>
/// 네트워크 아바타(다른 관람객에게 보이는 몸체 + 머리 위 닉네임).
///
/// 이동/카메라는 기존 1인칭 Player(FirstPersonMover)가 그대로 담당한다.
/// StateAuthority(= 본인)는 이 아바타를 로컬 Player의 위치/방향에 맞춰 움직이고,
/// NetworkTransform이 그 값을 다른 클라이언트에 전달한다.
/// 본인 화면에서는 몸체/닉네임을 숨긴다(1인칭 카메라 가림 방지).
/// </summary>
public class NetAvatar : NetworkBehaviour
{
    [Header("Visual")]
    [Tooltip("몸체와 닉네임 Canvas를 모두 포함한 자식 루트. 본인 화면에서는 꺼진다.")]
    [SerializeField] private GameObject visualRoot;
    [SerializeField] private TMP_Text nicknameText;

    [Networked, OnChangedRender(nameof(OnNicknameChanged))]
    public NetworkString<_32> Nickname { get; set; }

    private Transform _localPlayer;

    public override void Spawned()
    {
        if (HasStateAuthority)
        {
            Nickname = PlayerProfile.Nickname;
            gameObject.name = "NetAvatar (Local)";
            if (visualRoot != null) visualRoot.SetActive(false);
        }
        else
        {
            gameObject.name = "NetAvatar (Remote)";
        }

        // 늦게 입장한 클라이언트도 현재 닉네임이 바로 보이도록 최초 1회 수동 갱신
        UpdateNicknameLabel();
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority) return;

        if (TryGetLocalPose(out Vector3 pos, out float yaw))
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
    }

    // [Networked] Nickname이 바뀌면 모든 클라이언트에서 호출됨
    private void OnNicknameChanged()
    {
        UpdateNicknameLabel();
    }

    private void UpdateNicknameLabel()
    {
        if (nicknameText != null) nicknameText.text = Nickname.ToString();
    }

    /// <summary>현재 씬의 로컬 Player(Tag: Player)의 발 위치와 바라보는 방향(yaw)을 구한다.</summary>
    public static bool TryGetLocalPose(out Vector3 position, out float yaw)
    {
        position = Vector3.zero;
        yaw = 0f;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null) return false;

        // 발 위치: CharacterController 바운드의 바닥 기준
        var cc = player.GetComponent<CharacterController>();
        if (cc != null)
        {
            Bounds b = cc.bounds;
            position = new Vector3(b.center.x, b.min.y, b.center.z);
        }
        else
        {
            position = player.transform.position;
        }

        // 방향: 시점 카메라가 있으면 그 yaw, 없으면 Player 자체의 yaw
        var mover = player.GetComponent<FirstPersonMover>();
        yaw = (mover != null && mover.cam != null) ? mover.cam.eulerAngles.y : player.transform.eulerAngles.y;
        return true;
    }
}
