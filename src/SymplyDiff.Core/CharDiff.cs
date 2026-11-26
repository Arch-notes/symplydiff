using System.Globalization;

namespace SymplyDiff.Core;

/// <summary>行内 diff の1区間（書記素単位）。</summary>
public readonly record struct CharOp(DiffKind Kind, string Text);

/// <summary>
/// 行内の文字単位 diff。日本語の結合文字（濁点など）や絵文字を壊さないよう、
/// char ではなく書記素（テキスト要素）単位で比較する。
/// </summary>
public static class CharDiff
{
    public static List<CharOp> Compute(string oldText, string newText)
    {
        var a = SplitElements(oldText);
        var b = SplitElements(newText);
        var raw = Myers.Compute(a, b, StringComparer.Ordinal);

        // 同種の連続要素を1区間にまとめる
        var result = new List<CharOp>();
        foreach (var op in raw)
        {
            var text = op.Kind == DiffKind.Insert ? b[op.NewIndex] : a[op.OldIndex];
            if (result.Count > 0 && result[result.Count - 1].Kind == op.Kind)
                result[result.Count - 1] = new CharOp(op.Kind, result[result.Count - 1].Text + text);
            else
                result.Add(new CharOp(op.Kind, text));
        }
        return result;
    }

    internal static string[] SplitElements(string s)
    {
        var list = new List<string>();
        var en = StringInfo.GetTextElementEnumerator(s);
        while (en.MoveNext())
            list.Add(en.GetTextElement());
        return list.ToArray();
    }
}
