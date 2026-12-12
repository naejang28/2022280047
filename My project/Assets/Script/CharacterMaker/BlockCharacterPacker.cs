using UnityEngine;

/// <summary>
/// 네트워크 전송용 캐릭터 압축.
/// 형식: [버전 1바이트] + [격자 점유 비트마스크 ceil(W*H/8)바이트] + [블록당 1바이트: 앞색(상위 4비트) | 뒷색(하위 4비트)].
/// 칸 순서는 y 바깥, x 안쪽(i = y*Width + x). 최대 1 + 41 + 324 = 366바이트.
/// 잘못된 데이터는 null을 반환한다(상대가 보낸 값이므로 검증을 통과해야만 적용).
/// </summary>
public static class BlockCharacterPacker
{
    public const byte PackedVersion = 1;
    private const int Cells = BlockCharacterData.Width * BlockCharacterData.Height;
    private const int MaskBytes = (Cells + 7) / 8;
    public const int MaxPacked = 1 + MaskBytes + BlockCharacterData.MaxBlocks;

    public static byte[] Pack(BlockCharacterData d)
    {
        if (d == null || d.Count == 0) return null;
        var mask = new byte[MaskBytes];
        var colors = new System.Collections.Generic.List<byte>(d.Count);
        for (int y = 0; y < BlockCharacterData.Height; y++)
            for (int x = 0; x < BlockCharacterData.Width; x++)
            {
                if (!d.IsFilled(x, y)) continue;
                int i = y * BlockCharacterData.Width + x;
                mask[i >> 3] |= (byte)(1 << (i & 7));
                colors.Add((byte)((d.GetColor(x, y, false) << 4) | (d.GetColor(x, y, true) & 0xF)));
            }
        var b = new byte[1 + MaskBytes + colors.Count];
        b[0] = PackedVersion;
        System.Array.Copy(mask, 0, b, 1, MaskBytes);
        colors.CopyTo(b, 1 + MaskBytes);
        return b;
    }

    /// <summary>검증에 실패하면 null. len은 b에서 실제로 쓸 길이.</summary>
    public static BlockCharacterData Unpack(byte[] b, int len)
    {
        if (b == null || len < 1 + MaskBytes || len > MaxPacked || len > b.Length) return null;
        if (b[0] != PackedVersion) return null;

        int count = 0;
        for (int i = 0; i < Cells; i++) if ((b[1 + (i >> 3)] & (1 << (i & 7))) != 0) count++;
        // 마스크의 사용하지 않는 상위 비트는 0이어야 한다.
        for (int i = Cells; i < MaskBytes * 8; i++) if ((b[1 + (i >> 3)] & (1 << (i & 7))) != 0) return null;
        if (count == 0 || count > BlockCharacterData.MaxBlocks) return null;
        if (len != 1 + MaskBytes + count) return null;

        var d = new BlockCharacterData();
        int k = 1 + MaskBytes;
        for (int i = 0; i < Cells; i++)
        {
            if ((b[1 + (i >> 3)] & (1 << (i & 7))) == 0) continue;
            int x = i % BlockCharacterData.Width, y = i / BlockCharacterData.Width;
            byte c = b[k++];
            int front = c >> 4, back = c & 0xF;
            if (front >= BlockCharacterData.PaletteSize || back >= BlockCharacterData.PaletteSize) return null;
            if (!d.Add(x, y, front)) return null;
            if (back != front && !d.Paint(x, y, back, true)) return null;
        }
        return d.Count == count ? d : null;
    }
}
