namespace SymplyDiff.Core;

/// <summary>行 diff の比較オプション。表示ではなく比較のされ方を変える。</summary>
public sealed record DiffOptions
{
    /// <summary>空白の違いを無視する（前後トリム＋連続空白を1つに畳む）。</summary>
    public bool IgnoreWhitespace { get; init; }

    /// <summary>英字の大小文字の違いを無視する。</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>タブ文字とスペースを同一視する（DF の同名オプション）。</summary>
    public bool IgnoreTabSpace { get; init; }

    /// <summary>コメント開始マーカー。これ以降の文字列を比較から外す（複数可）。</summary>
    public IReadOnlyList<string> CommentMarkers { get; init; } = Array.Empty<string>();

    /// <summary>桁比較範囲の開始桁（1始まり、0 は指定なし）。</summary>
    public int ColumnStart { get; init; }

    /// <summary>桁比較範囲の終了桁（1始まり、この桁を含む。0 は指定なし）。</summary>
    public int ColumnEnd { get; init; }

    /// <summary>移動行を検出するか（MoveDetector が使う）。</summary>
    public bool DetectMoves { get; init; } = true;

    public static DiffOptions Default { get; } = new();
}

/// <summary>行単位 diff の1要素。テキストは常に対象側の原文を保持する。</summary>
public readonly record struct LineOp(
    DiffKind Kind, int OldIndex, int NewIndex, string? OldText, string? NewText);

/// <summary>行単位の差分計算。</summary>
public static class LineDiff
{
    public static List<LineOp> Compute(
        IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines,
        DiffOptions? options = null, CancellationToken token = default)
    {
        options ??= DiffOptions.Default;
        token.ThrowIfCancellationRequested();
        var aKeys = oldLines.Select(l => Normalize(l, options)).ToArray();
        var bKeys = newLines.Select(l => Normalize(l, options)).ToArray();

        return Myers.Compute(aKeys, bKeys, StringComparer.Ordinal, token)
            .Select(op => new LineOp(
                op.Kind,
                op.OldIndex,
                op.NewIndex,
                op.OldIndex >= 0 ? oldLines[op.OldIndex] : null,
                op.NewIndex >= 0 ? newLines[op.NewIndex] : null))
            .ToList();
    }

    public static bool HasChanges(IEnumerable<LineOp> ops) =>
        ops.Any(op => op.Kind != DiffKind.Equal);

    internal static string Normalize(string line, DiffOptions options)
    {
        var s = line;
        // コメント以降を切り落とす（最も早く現れるマーカーで切る）
        foreach (var marker in options.CommentMarkers)
        {
            if (marker.Length == 0) continue;
            int idx = s.IndexOf(marker, StringComparison.Ordinal);
            if (idx >= 0) s = s.Substring(0, idx);
        }
        // 桁比較範囲だけを取り出す（桁は文字数で数える）
        if (options.ColumnStart > 0 || options.ColumnEnd > 0)
        {
            int from = Math.Max(0, options.ColumnStart - 1);
            if (from >= s.Length)
            {
                s = "";
            }
            else
            {
                int length = options.ColumnEnd > 0
                    ? Math.Min(options.ColumnEnd - from, s.Length - from)
                    : s.Length - from;
                s = length > 0 ? s.Substring(from, length) : "";
            }
        }
        if (options.IgnoreTabSpace)
            s = s.Replace('\t', ' ');
        if (options.IgnoreWhitespace)
        {
            // 前後を落とし、連続空白（スペース/タブ）を1スペースに畳む
            var parts = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            s = string.Join(" ", parts);
        }
        if (options.IgnoreCase)
            s = s.ToUpperInvariant();
        return s;
    }
}
