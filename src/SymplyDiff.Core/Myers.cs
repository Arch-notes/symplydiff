namespace SymplyDiff.Core;

/// <summary>差分の種類。</summary>
public enum DiffKind
{
    Equal,
    Insert,
    Delete,
}

/// <summary>汎用 Myers diff の1要素。OldIndex / NewIndex は該当しない側が -1。</summary>
public readonly record struct DiffOp(DiffKind Kind, int OldIndex, int NewIndex);

/// <summary>
/// Myers の O(ND) アルゴリズムによる最短編集列の計算。
/// 共通の接頭・接尾を先に取り除いてから本体を計算する。
/// </summary>
internal static class Myers
{
    public static List<DiffOp> Compute<T>(
        IReadOnlyList<T> a, IReadOnlyList<T> b, IEqualityComparer<T>? comparer = null,
        CancellationToken token = default)
    {
        comparer ??= EqualityComparer<T>.Default;
        var ops = new List<DiffOp>();
        token.ThrowIfCancellationRequested();

        // 共通接頭
        int prefix = 0;
        int minLen = Math.Min(a.Count, b.Count);
        while (prefix < minLen && comparer.Equals(a[prefix], b[prefix]))
        {
            prefix++;
            if ((prefix & 8191) == 0) token.ThrowIfCancellationRequested();
        }
        for (int i = 0; i < prefix; i++)
            ops.Add(new DiffOp(DiffKind.Equal, i, i));

        // 共通接尾
        int suffix = 0;
        while (suffix < minLen - prefix &&
               comparer.Equals(a[a.Count - 1 - suffix], b[b.Count - 1 - suffix]))
            suffix++;

        int aMid = a.Count - prefix - suffix;
        int bMid = b.Count - prefix - suffix;
        if (aMid > 0 || bMid > 0)
        {
            var aSlice = new T[aMid];
            var bSlice = new T[bMid];
            for (int i = 0; i < aMid; i++) aSlice[i] = a[prefix + i];
            for (int i = 0; i < bMid; i++) bSlice[i] = b[prefix + i];
            foreach (var op in ComputeCore(aSlice, bSlice, comparer, token))
            {
                ops.Add(new DiffOp(
                    op.Kind,
                    op.OldIndex < 0 ? -1 : op.OldIndex + prefix,
                    op.NewIndex < 0 ? -1 : op.NewIndex + prefix));
            }
        }

        for (int i = 0; i < suffix; i++)
            ops.Add(new DiffOp(DiffKind.Equal,
                a.Count - suffix + i, b.Count - suffix + i));
        return ops;
    }

    private static List<DiffOp> ComputeCore<T>(
        IReadOnlyList<T> a, IReadOnlyList<T> b, IEqualityComparer<T> comparer,
        CancellationToken token)
    {
        int n = a.Count, m = b.Count, max = n + m;
        int offset = max;
        var v = new int[2 * max + 1];
        var trace = new List<int[]>();
        int foundD = -1;

        for (int d = 0; d <= max; d++)
        {
            // 長い比較の中止（DF の Cancel／ESC 相当）。d の周回ごとに確認する
            if ((d & 15) == 0) token.ThrowIfCancellationRequested();
            trace.Add((int[])v.Clone());
            for (int k = -d; k <= d; k += 2)
            {
                int x;
                if (k == -d || (k != d && v[k - 1 + offset] < v[k + 1 + offset]))
                    x = v[k + 1 + offset];       // 下方向 = b の挿入
                else
                    x = v[k - 1 + offset] + 1;   // 右方向 = a の削除
                int y = x - k;
                while (x < n && y < m && comparer.Equals(a[x], b[y]))
                {
                    x++;
                    y++;
                }
                v[k + offset] = x;
                if (x >= n && y >= m)
                {
                    foundD = d;
                    break;
                }
            }
            if (foundD >= 0) break;
        }

        // バックトラック
        var reversed = new List<DiffOp>();
        int cx = n, cy = m;
        for (int d = foundD; d > 0; d--)
        {
            var vPrev = trace[d];
            int k = cx - cy;
            int prevK;
            if (k == -d || (k != d && vPrev[k - 1 + offset] < vPrev[k + 1 + offset]))
                prevK = k + 1;   // 挿入で来た
            else
                prevK = k - 1;   // 削除で来た
            int prevX = vPrev[prevK + offset];
            int prevY = prevX - prevK;

            while (cx > prevX && cy > prevY)
            {
                reversed.Add(new DiffOp(DiffKind.Equal, cx - 1, cy - 1));
                cx--;
                cy--;
            }
            if (cx == prevX)
            {
                reversed.Add(new DiffOp(DiffKind.Insert, -1, cy - 1));
                cy--;
            }
            else
            {
                reversed.Add(new DiffOp(DiffKind.Delete, cx - 1, -1));
                cx--;
            }
        }
        while (cx > 0 && cy > 0)
        {
            reversed.Add(new DiffOp(DiffKind.Equal, cx - 1, cy - 1));
            cx--;
            cy--;
        }
        reversed.Reverse();
        return reversed;
    }
}
