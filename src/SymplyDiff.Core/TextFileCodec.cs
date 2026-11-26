using System.Text;

namespace SymplyDiff.Core;

/// <summary>対応する文字コード。</summary>
public enum TextEncodingKind
{
    Utf8,
    Utf16Le,
    Utf16Be,
    ShiftJis,
    EucJp,
}

/// <summary>デコード結果。原文の保持に必要な情報（BOM・改行）も一緒に持つ。</summary>
public sealed record DecodedText(
    string Text,
    TextEncodingKind Encoding,
    bool HasBom,
    string NewLine,
    string[] Lines);

/// <summary>
/// テキストファイルの文字コード判定と読み書き。
/// 判定順：BOM → 厳密な UTF-8 妥当性 → Shift_JIS / EUC-JP のスコアリング。
/// 保存時は元の文字コード・BOM・改行を保持できるよう、Encode は
/// Decode と対になっている。
/// </summary>
public static class TextFileCodec
{
    public static string DisplayName(TextEncodingKind kind) => kind switch
    {
        TextEncodingKind.Utf8 => "UTF-8",
        TextEncodingKind.Utf16Le => "UTF-16 LE",
        TextEncodingKind.Utf16Be => "UTF-16 BE",
        TextEncodingKind.ShiftJis => "Shift_JIS",
        TextEncodingKind.EucJp => "EUC-JP",
        _ => kind.ToString(),
    };

    public static DecodedText Decode(byte[] bytes, TextEncodingKind? force = null)
    {
        TextEncodingKind kind;
        bool hasBom = false;
        int bomLength = 0;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            kind = TextEncodingKind.Utf8; hasBom = true; bomLength = 3;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            kind = TextEncodingKind.Utf16Le; hasBom = true; bomLength = 2;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            kind = TextEncodingKind.Utf16Be; hasBom = true; bomLength = 2;
        }
        else if (force is { } forced)
        {
            kind = forced;
        }
        else if (DetectUtf16WithoutBom(bytes) is { } utf16)
        {
            kind = utf16;
        }
        else if (IsValidUtf8(bytes))
        {
            kind = TextEncodingKind.Utf8;
        }
        else
        {
            kind = ScoreJapanese(bytes) >= 0
                ? TextEncodingKind.ShiftJis
                : TextEncodingKind.EucJp;
        }

        var enc = GetEncoding(kind, hasBom);
        var text = enc.GetString(bytes, bomLength, bytes.Length - bomLength);
        var newLine = DetectNewLine(text);
        return new DecodedText(text, kind, hasBom, newLine, SplitLines(text));
    }

    public static byte[] Encode(string text, TextEncodingKind kind, bool bom)
    {
        var enc = GetEncoding(kind, bom);
        var preamble = enc.GetPreamble();
        var body = enc.GetBytes(text);
        if (preamble.Length == 0) return body;
        var result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result, 0);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    /// <summary>行配列を、指定の改行コードで連結した本文に戻す。</summary>
    public static string JoinLines(IEnumerable<string> lines, string newLine) =>
        string.Join(newLine, lines);

    private static Encoding GetEncoding(TextEncodingKind kind, bool bom) => kind switch
    {
        TextEncodingKind.Utf8 => new UTF8Encoding(bom),
        TextEncodingKind.Utf16Le => new UnicodeEncoding(false, bom),
        TextEncodingKind.Utf16Be => new UnicodeEncoding(true, bom),
        TextEncodingKind.ShiftJis => Encoding.GetEncoding(932),
        TextEncodingKind.EucJp => Encoding.GetEncoding(51932),
        _ => new UTF8Encoding(bom),
    };

    /// <summary>
    /// BOM なし UTF-16 の推定。UTF-8 / Shift_JIS / EUC-JP のテキストには
    /// NUL バイトが現れないため、NUL の位置パターンで LE / BE を見分ける。
    /// ASCII 中心の文では強く効くが、日本語中心の文では NUL 自体が
    /// ほとんど現れず推定できない。その場合は手動指定で救う前提。
    /// </summary>
    private static TextEncodingKind? DetectUtf16WithoutBom(byte[] bytes)
    {
        if (bytes.Length < 4) return null;
        int sample = Math.Min(bytes.Length, 4096);
        sample -= sample % 2;
        int pairs = sample / 2;
        int leZeros = 0, beZeros = 0;
        for (int i = 0; i < pairs; i++)
        {
            if (bytes[2 * i + 1] == 0 && bytes[2 * i] != 0) leZeros++;
            if (bytes[2 * i] == 0 && bytes[2 * i + 1] != 0) beZeros++;
        }
        if (leZeros > pairs * 0.6 && beZeros < pairs * 0.05)
            return TextEncodingKind.Utf16Le;
        if (beZeros > pairs * 0.6 && leZeros < pairs * 0.05)
            return TextEncodingKind.Utf16Be;
        return null;
    }

    private static bool IsValidUtf8(byte[] bytes)
    {
        try
        {
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>
    /// Shift_JIS と EUC-JP のどちららしいかをスコアで判定する。
    /// 正の値なら Shift_JIS 寄り、負の値なら EUC-JP 寄り。
    /// それぞれで復号し、日本語として自然な側を高くする
    /// （全角かな・漢字は加点、置換文字・半角カナ・制御文字は減点）。
    /// </summary>
    private static int ScoreJapanese(byte[] bytes)
    {
        int sjis = ScoreDecoded(Encoding.GetEncoding(932).GetString(bytes));
        int euc = ScoreDecoded(Encoding.GetEncoding(51932).GetString(bytes));
        return sjis - euc;
    }

    private static int ScoreDecoded(string s)
    {
        int score = 0;
        foreach (var c in s)
        {
            if (c == '�') score -= 10;
            else if ((c >= 'ぁ' && c <= 'ん') || (c >= 'ァ' && c <= 'ヶ')) score += 2;
            else if (c >= '一' && c <= '鿿') score += 1;
            else if (c >= '｡' && c <= 'ﾟ') score -= 1;          // 半角カナ
            else if (char.IsControl(c) && c is not ('\r' or '\n' or '\t')) score -= 5;
        }
        return score;
    }

    private static string DetectNewLine(string text)
    {
        int idx = text.IndexOf('\n');
        if (idx > 0 && text[idx - 1] == '\r') return "\r\n";
        if (idx >= 0) return "\n";
        return text.Contains('\r') ? "\r" : "\r\n";
    }

    private static string[] SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length > 0 && lines[lines.Length - 1].Length == 0)
        {
            var trimmed = new string[lines.Length - 1];
            Array.Copy(lines, trimmed, trimmed.Length);
            lines = trimmed;
        }
        return lines;
    }
}
