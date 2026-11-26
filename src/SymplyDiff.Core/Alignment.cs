namespace SymplyDiff.Core;

/// <summary>左右整列後の行の種類。</summary>
public enum RowKind
{
    Equal,
    Changed,
    Added,     // 新側にだけある行（旧側は空白）
    Removed,   // 旧側にだけある行（新側は空白）
    MovedFrom, // 移動元：旧側にあって新側の別の場所へ移った行
    MovedTo,   // 移動先：新側にあって旧側の別の場所から来た行
}

/// <summary>
/// 左右を並べて表示するための1行。行番号は1始まり、無い側は null。
/// MovedCounterpart は移動行の相手側の行番号（1始まり、移動行以外は null）。
/// </summary>
public sealed record AlignedRow(
    RowKind Kind,
    int? OldLineNumber,
    string? OldText,
    int? NewLineNumber,
    string? NewText,
    int? MovedCounterpart = null);

/// <summary>
/// LineDiff の結果を左右整列の行列に変換する。
/// 変更ブロック内では、まず移動として検出された行を取り出し、
/// 残りの削除と挿入を順にペアにして Changed とし、
/// 余った削除は Removed、余った挿入は Added とする。
/// </summary>
public static class Alignment
{
    public static List<AlignedRow> Align(
        IReadOnlyList<LineOp> ops, IReadOnlyList<MovedBlock>? moves = null)
    {
        var oldToNew = new Dictionary<int, int>();
        var newToOld = new Dictionary<int, int>();
        if (moves is not null)
        {
            foreach (var b in moves)
            {
                for (int k = 0; k < b.Length; k++)
                {
                    oldToNew[b.OldIndex + k] = b.NewIndex + k;
                    newToOld[b.NewIndex + k] = b.OldIndex + k;
                }
            }
        }

        var rows = new List<AlignedRow>();
        var deletes = new List<LineOp>();
        var inserts = new List<LineOp>();

        void FlushBlock()
        {
            var restDeletes = new List<LineOp>();
            foreach (var d in deletes)
            {
                if (oldToNew.TryGetValue(d.OldIndex, out var nIdx))
                    rows.Add(new AlignedRow(RowKind.MovedFrom,
                        d.OldIndex + 1, d.OldText, null, null, nIdx + 1));
                else
                    restDeletes.Add(d);
            }
            var restInserts = new List<LineOp>();
            foreach (var ins in inserts)
            {
                if (newToOld.TryGetValue(ins.NewIndex, out var oIdx))
                    rows.Add(new AlignedRow(RowKind.MovedTo,
                        null, null, ins.NewIndex + 1, ins.NewText, oIdx + 1));
                else
                    restInserts.Add(ins);
            }

            int pairs = Math.Min(restDeletes.Count, restInserts.Count);
            for (int i = 0; i < pairs; i++)
                rows.Add(new AlignedRow(RowKind.Changed,
                    restDeletes[i].OldIndex + 1, restDeletes[i].OldText,
                    restInserts[i].NewIndex + 1, restInserts[i].NewText));
            for (int i = pairs; i < restDeletes.Count; i++)
                rows.Add(new AlignedRow(RowKind.Removed,
                    restDeletes[i].OldIndex + 1, restDeletes[i].OldText, null, null));
            for (int i = pairs; i < restInserts.Count; i++)
                rows.Add(new AlignedRow(RowKind.Added,
                    null, null, restInserts[i].NewIndex + 1, restInserts[i].NewText));
            deletes.Clear();
            inserts.Clear();
        }

        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case DiffKind.Equal:
                    FlushBlock();
                    rows.Add(new AlignedRow(RowKind.Equal,
                        op.OldIndex + 1, op.OldText, op.NewIndex + 1, op.NewText));
                    break;
                case DiffKind.Delete:
                    deletes.Add(op);
                    break;
                case DiffKind.Insert:
                    inserts.Add(op);
                    break;
            }
        }
        FlushBlock();
        return rows;
    }
}
