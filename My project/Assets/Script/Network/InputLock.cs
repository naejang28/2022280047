using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 텍스트 입력(채팅) 등 UI 조작 중에 게임 조작을 막는 전역 잠금.
///  - 이동/시점(FirstPersonMover), E/F 상호작용, Esc·Tab 메뉴, BGM 단축키 등이 IsLocked를 확인한다.
///  - 기존 FirstPersonMover.canMove(메뉴/패널용)와 독립적이라 서로 값을 덮어쓰지 않는다.
///  - 해제된 "그 프레임"까지는 잠금으로 취급해, 채팅을 닫은 Enter/Esc가 다른 스크립트(메뉴 열기 등)로 새지 않게 한다.
/// </summary>
public static class InputLock
{
    private static readonly HashSet<object> Owners = new HashSet<object>();
    private static int _releasedFrame = -1;

    public static bool IsLocked => Owners.Count > 0 || Time.frameCount == _releasedFrame;

    public static bool IsHeldBy(object owner) => owner != null && Owners.Contains(owner);

    public static void Acquire(object owner)
    {
        if (owner != null) Owners.Add(owner);
    }

    public static void Release(object owner)
    {
        if (owner != null && Owners.Remove(owner)) _releasedFrame = Time.frameCount;
    }

    /// <summary>세션 전환/씬 이동 시 남아 있는 잠금을 모두 해제한다.</summary>
    public static void ReleaseAll()
    {
        if (Owners.Count > 0) _releasedFrame = Time.frameCount;
        Owners.Clear();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Owners.Clear();
        _releasedFrame = -1;
    }
}
