namespace SymplyDiff.Core;

/// <summary>移動として対応付いた行ブロック（0始まりインデックス、Length は行数）。</summary>
public sealed record MovedBlock(int OldIndex, int NewIndex, int Length);

/// <summary>
/// 行 diff の削除／挿入から「ブロックの移動」を検出する。
/// 削除行列と挿入行列の間で、比較キー（Normalize 済み）が連続して一致する
/// 最長ランを繰り返し拾う。ランは旧・新の双方で実ファイル上も連続している
/// 場合だけを対象とする。1行だけの一致は、そのキーが両側の未使用プールで
/// 一意な場合のみ移動とみなす（"}" や空行のような頻出行の誤検出を防ぐ）。
/// DF が内部で常時「移動あり」で解析するのに相当する処理。
/// </summary>
public static class MoveDetector
{
    public static List<MovedBlock> Detect(
        IReadOnlyList<string> oldLines, IReadOnlyList<string> newLines,
        IReadOnlyList<LineOp> ops, DiffOptions options,
        CancellationToken token = default)
    {
        var blocks = new List<MovedBlock>();
        if (!options.DetectMoves) return blocks;

        var del = new List<(int Index, string Key)>();
        var ins = new List<(int Index, string Key)>();
        foreach (var op in ops)
        {
            if (op.Kind == DiffKind.Delete && op.OldIndex >= 0)
                del.Add((op.OldIndex, LineDiff.Normalize(oldLines[op.OldIndex], options)));
            else if (op.Kind == DiffKind.Insert && op.NewIndex >= 0)
                ins.Add((op.NewIndex, LineDiff.Normalize(newLines[op.NewIndex], options)));
        }
        if (del.Count == 0 || ins.Count == 0) return blocks;

        var delUsed = new bool[del.Count];
        var insUsed = new bool[ins.Count];
        var insByKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int j = 0; j < ins.Count; j++)
        {
            if (!insByKey.TryGetValue(ins[j].Key, out var list))
                insByKey[ins[j].Key] = list = new List<int>();
            list.Add(j);
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int bestLen = 0, bestI = -1, bestJ = -1;
            for (int i = 0; i < del.Count; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                if (delUsed[i]) continue;
                if (!insByKey.TryGetValue(del[i].Key, out var candidates)) continue;
                foreach (int j in candidates)
                {
                    if (insUsed[j]) continue;
                    int len = 0;
                    while (i + len < del.Count && j + len < ins.Count &&
                           !delUsed[i + len] && !insUsed[j + len] &&
                           del[i + len].Index == del[i].Index + len &&
                           ins[j + len].Index == ins[j].Index + len &&
                           del[i + len].Key == ins[j + len].Key)
                        len++;
                    if (len > bestLen) { bestLen = len; bestI = i; bestJ = j; }
                }
            }
            if (bestLen == 0) break;
            if (bestLen == 1)
            {
                var key = del[bestI].Key;
                if (key.Length == 0) break;
                int delCount = 0, insCount = 0;
                for (int i = 0; i < del.Count; i++)
                    if (!delUsed[i] && del[i].Key == key) delCount++;
                for (int j = 0; j < ins.Count; j++)
                    if (!insUsed[j] && ins[j].Key == key) insCount++;
                if (delCount != 1 || insCount != 1) break;
            }
            for (int k = 0; k < bestLen; k++)
            {
                delUsed[bestI + k] = true;
                insUsed[bestJ + k] = true;
            }
            blocks.Add(new MovedBlock(del[bestI].Index, ins[bestJ].Index, bestLen));
        }
        return blocks;
    }
}
