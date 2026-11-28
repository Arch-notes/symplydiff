namespace SymplyDiff.Core;

/// <summary>バイナリ比較の1行（16バイト分）。ファイル終端を超えた側は短い配列になる。</summary>
public sealed record BinaryRow(long Offset, byte[] Left, byte[] Right, bool Differs)
{
    public string LeftHex => BinaryCompare.FormatHex(Left);
    public string RightHex => BinaryCompare.FormatHex(Right);
    public string LeftAscii => BinaryCompare.FormatAscii(Left);
    public string RightAscii => BinaryCompare.FormatAscii(Right);
}

/// <summary>バイナリ比較の集計。</summary>
public sealed record BinarySummary(int DifferentBytes, long? FirstDifference, int DifferentRows);

/// <summary>
/// バイト列同士の比較（DF のバイナリ解析モード相当）。
/// 16バイトを行として左右に並べ、行単位の一致／不一致と
/// バイト単位の集計（相違バイト数・最初の相違位置）を返す。
/// </summary>
public static class BinaryCompare
{
    public const int BytesPerRow = 16;

    public static List<BinaryRow> Compare(
        byte[] left, byte[] right, CancellationToken token = default)
    {
        int rowCount = (Math.Max(left.Length, right.Length) + BytesPerRow - 1) / BytesPerRow;
        var rows = new List<BinaryRow>(rowCount);
        for (int r = 0; r < rowCount; r++)
        {
            if ((r & 8191) == 0) token.ThrowIfCancellationRequested();
            int offset = r * BytesPerRow;
            var l = Slice(left, offset);
            var rr = Slice(right, offset);
            bool differs = l.Length != rr.Length || !l.SequenceEqual(rr);
            rows.Add(new BinaryRow(offset, l, rr, differs));
        }
        return rows;
    }

    public static BinarySummary Summarize(
        byte[] left, byte[] right, IReadOnlyList<BinaryRow> rows)
    {
        int different = 0;
        long? first = null;
        int min = Math.Min(left.Length, right.Length);
        for (int i = 0; i < min; i++)
        {
            if (left[i] != right[i])
            {
                different++;
                first ??= i;
            }
        }
        if (left.Length != right.Length)
        {
            different += Math.Abs(left.Length - right.Length);
            first ??= min;
        }
        return new BinarySummary(different, first, rows.Count(r => r.Differs));
    }

    /// <summary>行の中で相違しているバイトの絶対オフセット一覧。</summary>
    public static List<long> DifferentOffsets(BinaryRow row)
    {
        var result = new List<long>();
        int max = Math.Max(row.Left.Length, row.Right.Length);
        for (int i = 0; i < max; i++)
        {
            byte? l = i < row.Left.Length ? row.Left[i] : null;
            byte? r = i < row.Right.Length ? row.Right[i] : null;
            if (l != r) result.Add(row.Offset + i);
        }
        return result;
    }

    public static string FormatHex(byte[] bytes) =>
        string.Join(" ", bytes.Select(b => b.ToString("X2"))).PadRight(BytesPerRow * 3 - 1);

    public static string FormatAscii(byte[] bytes) =>
        new string(bytes.Select(b => b is >= 0x20 and <= 0x7E ? (char)b : '.').ToArray())
            .PadRight(BytesPerRow);

    private static byte[] Slice(byte[] data, int offset)
    {
        if (offset >= data.Length) return Array.Empty<byte>();
        int length = Math.Min(BytesPerRow, data.Length - offset);
        var slice = new byte[length];
        Array.Copy(data, offset, slice, 0, length);
        return slice;
    }
}
