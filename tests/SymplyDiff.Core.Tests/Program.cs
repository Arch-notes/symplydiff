using SymplyDiff.Core;

// 依存なしの簡易検証ハーネス。全ケース通過で exit 0、失敗で exit 1。
int passed = 0, failed = 0;
void Check(bool cond, string name)
{
    if (cond) { passed++; Console.WriteLine($"  ok: {name}"); }
    else { failed++; Console.WriteLine($"  FAIL: {name}"); }
}
void Eq<T>(T expected, T actual, string name) =>
    Check(EqualityComparer<T>.Default.Equals(expected, actual),
          $"{name} (expected={expected}, actual={actual})");

// ---- LineDiff: 基本ケース ----
var same = LineDiff.Compute(new[] { "a", "b" }, new[] { "a", "b" });
Check(same.All(o => o.Kind == DiffKind.Equal) && !LineDiff.HasChanges(same), "identical");

var ins = LineDiff.Compute(new[] { "a" }, new[] { "a", "b" });
Eq(1, ins.Count(o => o.Kind == DiffKind.Insert), "insert only");

var del = LineDiff.Compute(new[] { "a", "b" }, new[] { "a" });
Eq(1, del.Count(o => o.Kind == DiffKind.Delete), "delete only");

var chg = LineDiff.Compute(new[] { "a", "b", "c" }, new[] { "a", "B", "c" });
Eq(1, chg.Count(o => o.Kind == DiffKind.Delete), "change: 1 delete");
Eq(1, chg.Count(o => o.Kind == DiffKind.Insert), "change: 1 insert");
Eq("B", chg.Single(o => o.Kind == DiffKind.Insert).NewText, "change: inserted text");

Eq(0, LineDiff.Compute(Array.Empty<string>(), Array.Empty<string>()).Count, "both empty");
Eq(2, LineDiff.Compute(Array.Empty<string>(), new[] { "x", "y" })
    .Count(o => o.Kind == DiffKind.Insert), "empty -> 2 inserts");

var jp = LineDiff.Compute(
    new[] { "勘定系システム", "共通基盤" },
    new[] { "勘定系システム", "チャネル系" });
Check(LineDiff.HasChanges(jp) && jp[0].Kind == DiffKind.Equal, "japanese lines");

// ---- オプション ----
var ws = LineDiff.Compute(new[] { "  a  b " }, new[] { "a b" },
    new DiffOptions { IgnoreWhitespace = true });
Check(!LineDiff.HasChanges(ws), "ignore whitespace");
var wsOff = LineDiff.Compute(new[] { "  a  b " }, new[] { "a b" });
Check(LineDiff.HasChanges(wsOff), "whitespace matters by default");

var ic = LineDiff.Compute(new[] { "AbC" }, new[] { "aBc" },
    new DiffOptions { IgnoreCase = true });
Check(!LineDiff.HasChanges(ic), "ignore case");

// ---- CharDiff ----
var cd = CharDiff.Compute("勘定系システム", "勘定系のシステム");
Eq("の", string.Concat(cd.Where(o => o.Kind == DiffKind.Insert).Select(o => o.Text)),
    "char: inserted の");
Eq("勘定系のシステム",
    string.Concat(cd.Where(o => o.Kind != DiffKind.Delete).Select(o => o.Text)),
    "char: reconstruct new");
Eq("勘定系システム",
    string.Concat(cd.Where(o => o.Kind != DiffKind.Insert).Select(o => o.Text)),
    "char: reconstruct old");

// 結合文字（か＋濁点）を1要素として扱い、壊さないこと
var combining = CharDiff.Compute("がく", "がく");
Eq("がく", string.Concat(combining.Where(o => o.Kind != DiffKind.Delete).Select(o => o.Text)),
    "char: combining reconstruct new");
Eq("がく", string.Concat(combining.Where(o => o.Kind != DiffKind.Insert).Select(o => o.Text)),
    "char: combining reconstruct old");

// ---- プロパティテスト: ops を適用すると相手側を再構成できること ----
var rng = new Random(20261122);
string[] vocab = { "alpha", "beta", "gamma", "デルタ", "", "  spaced  ", "x" };
bool propOk = true;
for (int iter = 0; iter < 500 && propOk; iter++)
{
    var a = Enumerable.Range(0, rng.Next(0, 12)).Select(_ => vocab[rng.Next(vocab.Length)]).ToArray();
    var b = Enumerable.Range(0, rng.Next(0, 12)).Select(_ => vocab[rng.Next(vocab.Length)]).ToArray();
    var ops = LineDiff.Compute(a, b);
    var rebuiltNew = ops.Where(o => o.Kind != DiffKind.Delete).Select(o => o.NewText).ToArray();
    var rebuiltOld = ops.Where(o => o.Kind != DiffKind.Insert).Select(o => o.OldText).ToArray();
    propOk = rebuiltNew.SequenceEqual(b) && rebuiltOld.SequenceEqual(a);
}
Check(propOk, "property: line reconstruction x500");

bool charPropOk = true;
const string chars = "あいうえおabcXYZ ";
for (int iter = 0; iter < 500 && charPropOk; iter++)
{
    string Rand() => string.Concat(Enumerable.Range(0, rng.Next(0, 10))
        .Select(_ => chars[rng.Next(chars.Length)]));
    var a = Rand(); var b = Rand();
    var ops = CharDiff.Compute(a, b);
    charPropOk =
        string.Concat(ops.Where(o => o.Kind != DiffKind.Delete).Select(o => o.Text)) == b &&
        string.Concat(ops.Where(o => o.Kind != DiffKind.Insert).Select(o => o.Text)) == a;
}
Check(charPropOk, "property: char reconstruction x500");

// ---- Alignment ----
var al1 = Alignment.Align(LineDiff.Compute(
    new[] { "a", "b", "c" }, new[] { "a", "B", "c" }));
Eq(3, al1.Count, "align: row count");
Eq(RowKind.Changed, al1[1].Kind, "align: changed pair");
Eq(2, al1[1].OldLineNumber ?? -1, "align: old line no");
Eq(2, al1[1].NewLineNumber ?? -1, "align: new line no");

var al2 = Alignment.Align(LineDiff.Compute(
    new[] { "a", "x", "y" }, new[] { "a", "z" }));
Eq(RowKind.Changed, al2[1].Kind, "align: 2del/1ins first is changed");
Eq(RowKind.Removed, al2[2].Kind, "align: 2del/1ins second is removed");
Check(al2[2].NewText is null && al2[2].NewLineNumber is null, "align: removed has blank new side");

var al3 = Alignment.Align(LineDiff.Compute(
    new[] { "a" }, new[] { "a", "n1", "n2" }));
Eq(2, al3.Count(r => r.Kind == RowKind.Added), "align: added rows");
Check(al3[1].OldText is null, "align: added has blank old side");

bool alignPropOk = true;
for (int iter = 0; iter < 500 && alignPropOk; iter++)
{
    var a = Enumerable.Range(0, rng.Next(0, 12)).Select(_ => vocab[rng.Next(vocab.Length)]).ToArray();
    var b = Enumerable.Range(0, rng.Next(0, 12)).Select(_ => vocab[rng.Next(vocab.Length)]).ToArray();
    var rows = Alignment.Align(LineDiff.Compute(a, b));
    alignPropOk =
        rows.Where(r => r.OldText is not null).Select(r => r.OldText).SequenceEqual(a) &&
        rows.Where(r => r.NewText is not null).Select(r => r.NewText).SequenceEqual(b) &&
        rows.Where(r => r.OldLineNumber is not null)
            .Select(r => r.OldLineNumber!.Value).SequenceEqual(Enumerable.Range(1, a.Length)) &&
        rows.Where(r => r.NewLineNumber is not null)
            .Select(r => r.NewLineNumber!.Value).SequenceEqual(Enumerable.Range(1, b.Length));
}
Check(alignPropOk, "property: alignment reconstruction x500");

// ---- TextFileCodec ----
const string jpText = "テストファイル、勘定系システムの差分を確認する。日本語のテキストです。";

var utf8Bom = TextFileCodec.Decode(TextFileCodec.Encode(jpText, TextEncodingKind.Utf8, true));
Eq(TextEncodingKind.Utf8, utf8Bom.Encoding, "codec: utf8 bom kind");
Check(utf8Bom.HasBom && utf8Bom.Text == jpText, "codec: utf8 bom roundtrip");

var utf16 = TextFileCodec.Decode(TextFileCodec.Encode(jpText, TextEncodingKind.Utf16Le, true));
Eq(TextEncodingKind.Utf16Le, utf16.Encoding, "codec: utf16le bom kind");
Check(utf16.Text == jpText, "codec: utf16 roundtrip");

var sjisBytes = TextFileCodec.Encode(jpText, TextEncodingKind.ShiftJis, false);
var sjis = TextFileCodec.Decode(sjisBytes);
Eq(TextEncodingKind.ShiftJis, sjis.Encoding, "codec: sjis detected");
Check(sjis.Text == jpText, "codec: sjis roundtrip");
Check(TextFileCodec.Encode(sjis.Text, sjis.Encoding, sjis.HasBom).SequenceEqual(sjisBytes),
    "codec: sjis bytes preserved");

const string hiragana = "あいうえおかきくけこさしすせそたちつてと、これはにほんごのテキストです。";
var eucBytes = TextFileCodec.Encode(hiragana, TextEncodingKind.EucJp, false);
var euc = TextFileCodec.Decode(eucBytes);
Eq(TextEncodingKind.EucJp, euc.Encoding, "codec: euc-jp detected");
Check(euc.Text == hiragana, "codec: euc roundtrip");

var crlf = TextFileCodec.Decode(TextFileCodec.Encode("one\r\ntwo\r\n", TextEncodingKind.Utf8, false));
Eq("\r\n", crlf.NewLine, "codec: crlf detected");
Eq(2, crlf.Lines.Length, "codec: lines split");
var lf = TextFileCodec.Decode(TextFileCodec.Encode("one\ntwo\n", TextEncodingKind.Utf8, false));
Eq("\n", lf.NewLine, "codec: lf detected");

// BOM なし UTF-16（ASCII 中心の文は NUL パターンで推定できる）
const string asciiText = "name = value\r\nmode = production\r\n";
var u16leNoBom = TextFileCodec.Decode(TextFileCodec.Encode(asciiText, TextEncodingKind.Utf16Le, false));
Eq(TextEncodingKind.Utf16Le, u16leNoBom.Encoding, "codec: utf16le no-bom detected");
Check(u16leNoBom.Text == asciiText, "codec: utf16le no-bom text");
var u16beNoBom = TextFileCodec.Decode(TextFileCodec.Encode(asciiText, TextEncodingKind.Utf16Be, false));
Eq(TextEncodingKind.Utf16Be, u16beNoBom.Encoding, "codec: utf16be no-bom detected");
Check(u16beNoBom.Text == asciiText, "codec: utf16be no-bom text");

// BOM なし UTF-16 BE の日本語は手動指定で救える
var u16beJp = TextFileCodec.Decode(
    TextFileCodec.Encode(jpText, TextEncodingKind.Utf16Be, false), TextEncodingKind.Utf16Be);
Check(u16beJp.Text == jpText, "codec: utf16be jp forced roundtrip");

var forced = TextFileCodec.Decode(sjisBytes, TextEncodingKind.EucJp);
Eq(TextEncodingKind.EucJp, forced.Encoding, "codec: forced encoding wins (no BOM)");

// ---- FolderCompare ----
var tempRoot = Path.Combine(Path.GetTempPath(), "archdiff-test-" + Guid.NewGuid().ToString("N"));
var dirL = Path.Combine(tempRoot, "L");
var dirR = Path.Combine(tempRoot, "R");
Directory.CreateDirectory(Path.Combine(dirL, "sub"));
Directory.CreateDirectory(Path.Combine(dirR, "sub"));
Directory.CreateDirectory(Path.Combine(dirL, "subdiff"));
Directory.CreateDirectory(Path.Combine(dirR, "subdiff"));
File.WriteAllText(Path.Combine(dirL, "same.txt"), "abc");
File.WriteAllText(Path.Combine(dirR, "same.txt"), "abc");
File.WriteAllText(Path.Combine(dirL, "diff.txt"), "abc");
File.WriteAllText(Path.Combine(dirR, "diff.txt"), "abd");
File.WriteAllText(Path.Combine(dirL, "leftonly.txt"), "x");
File.WriteAllText(Path.Combine(dirR, "rightonly.txt"), "x");
File.WriteAllText(Path.Combine(dirL, "sub", "inner.txt"), "same");
File.WriteAllText(Path.Combine(dirR, "sub", "inner.txt"), "same");
File.WriteAllText(Path.Combine(dirL, "subdiff", "inner.txt"), "left");
File.WriteAllText(Path.Combine(dirR, "subdiff", "inner.txt"), "right");

var folderRows = FolderCompare.Compare(dirL, dirR);
FolderEntryKind KindOf(string name) => folderRows.Single(r => r.Name == name).Kind;
Eq(FolderEntryKind.Same, KindOf("same.txt"), "folder: same file");
Eq(FolderEntryKind.Different, KindOf("diff.txt"), "folder: different content, same size");
Eq(FolderEntryKind.LeftOnly, KindOf("leftonly.txt"), "folder: left only");
Eq(FolderEntryKind.RightOnly, KindOf("rightonly.txt"), "folder: right only");
Eq(FolderEntryKind.Same, KindOf("sub"), "folder: same subfolder (recursive)");
Eq(FolderEntryKind.Different, KindOf("subdiff"), "folder: different subfolder (recursive)");
Directory.Delete(tempRoot, recursive: true);

// ---- 関数単位 In/Out: 境界ケース ----
Check(LineDiff.Compute(Array.Empty<string>(), Array.Empty<string>()).Count == 0,
    "fn: both empty -> 0 ops");
var fromEmpty = LineDiff.Compute(Array.Empty<string>(), new[] { "a", "b" });
Check(fromEmpty.Count == 2 && fromEmpty.All(o => o.Kind == DiffKind.Insert),
    "fn: empty -> all Insert");
var toEmpty = LineDiff.Compute(new[] { "a" }, Array.Empty<string>());
Check(toEmpty.Count == 1 && toEmpty[0].Kind == DiffKind.Delete && toEmpty[0].OldText == "a",
    "fn: to empty -> Delete keeps original text");
var wsOps = LineDiff.Compute(new[] { "a \t b" }, new[] { "a b" },
    new DiffOptions { IgnoreWhitespace = true });
Check(!LineDiff.HasChanges(wsOps), "fn: ignore-whitespace collapses tab/space mix");
Check(LineDiff.HasChanges(LineDiff.Compute(new[] { "a \t b" }, new[] { "a b" })),
    "fn: strict mode sees whitespace diff");
var caseOps = LineDiff.Compute(new[] { "あ A" }, new[] { "あ a" },
    new DiffOptions { IgnoreCase = true });
Check(!LineDiff.HasChanges(caseOps), "fn: ignore-case leaves japanese untouched");

// ---- 関数単位 In/Out: CharDiff の書記素安全性 ----
var emojiOps = CharDiff.Compute("a\U0001F363b", "a\U0001F37Ab");
Eq("a\U0001F363b",
    string.Concat(emojiOps.Where(o => o.Kind != DiffKind.Insert).Select(o => o.Text)),
    "fn: char reconstruct old side (surrogate pair intact)");
Check(emojiOps.All(o => o.Text.Length == 0 || !char.IsLowSurrogate(o.Text[0])),
    "fn: no element starts with a lone low surrogate");
var combOps = CharDiff.Compute("か\u3099く", "き\u3099く");
Check(combOps.All(o => o.Text != "\u3099"), "fn: combining mark never isolated");
Eq(0, CharDiff.Compute("", "").Count, "fn: char both empty -> 0");
Check(CharDiff.Compute("", "あい").All(o => o.Kind == DiffKind.Insert),
    "fn: char from empty -> all Insert");

// ---- 関数単位 In/Out: TextFileCodec のラウンドトリップ ----
var codecCases = new (TextEncodingKind Kind, bool Bom, string Text)[]
{
    (TextEncodingKind.Utf8, true, "あいう\r\nえお"),
    (TextEncodingKind.Utf8, false, "abc\ndef"),
    (TextEncodingKind.Utf16Le, true, "日本語\r\nテキスト"),
    (TextEncodingKind.Utf16Be, true, "日本語\r\nテキスト"),
    (TextEncodingKind.ShiftJis, false, "東京は\r\n晴れ"),
    (TextEncodingKind.EucJp, false, "大阪\n京都"),
};
foreach (var (kind, bom, text) in codecCases)
{
    var bytes = TextFileCodec.Encode(text, kind, bom);
    var decoded = TextFileCodec.Decode(bytes);
    Eq(kind, decoded.Encoding, $"fn: codec detects {kind}");
    Eq(text, decoded.Text, $"fn: codec roundtrip text {kind}");
    Check(TextFileCodec.Encode(decoded.Text, decoded.Encoding, decoded.HasBom)
            .SequenceEqual(bytes), $"fn: codec roundtrip bytes {kind}");
}
var crlfDecoded = TextFileCodec.Decode(
    TextFileCodec.Encode("a\r\nb", TextEncodingKind.Utf8, false));
Eq("\r\n", crlfDecoded.NewLine, "fn: CRLF detected");
var lfDecoded = TextFileCodec.Decode(
    TextFileCodec.Encode("a\nb", TextEncodingKind.Utf8, false));
Eq("\n", lfDecoded.NewLine, "fn: LF detected");

// ---- 関数単位 In/Out: FolderCompare の空フォルダ ----
var emptyRoot = Directory.CreateDirectory(
    Path.Combine(Path.GetTempPath(), "archdiff-empty-" + Guid.NewGuid().ToString("N")));
var emptyL = Directory.CreateDirectory(Path.Combine(emptyRoot.FullName, "L"));
var emptyR = Directory.CreateDirectory(Path.Combine(emptyRoot.FullName, "R"));
Eq(0, FolderCompare.Compare(emptyL.FullName, emptyR.FullName).Count,
    "fn: empty folders -> 0 rows");
Directory.Delete(emptyRoot.FullName, recursive: true);

// ---- 関数単位 In/Out: 比較オプション拡張 ----
Check(!LineDiff.HasChanges(LineDiff.Compute(new[] { "a\tb" }, new[] { "a b" },
    new DiffOptions { IgnoreTabSpace = true })), "fn: tab-space equivalence");
Check(LineDiff.HasChanges(LineDiff.Compute(new[] { "a\tb" }, new[] { "a b" })),
    "fn: tab-space strict by default");
var commentOpts = new DiffOptions { CommentMarkers = new[] { "//" } };
Check(!LineDiff.HasChanges(LineDiff.Compute(
    new[] { "x = 1; // first" }, new[] { "x = 1; // second" }, commentOpts)),
    "fn: comment tail ignored");
Check(LineDiff.HasChanges(LineDiff.Compute(
    new[] { "x = 1; // a" }, new[] { "x = 2; // a" }, commentOpts)),
    "fn: code before comment still compared");
var colOpts = new DiffOptions { ColumnStart = 3, ColumnEnd = 4 };
Check(!LineDiff.HasChanges(LineDiff.Compute(
    new[] { "11AA22" }, new[] { "99AA88" }, colOpts)), "fn: column range equal inside");
Check(LineDiff.HasChanges(LineDiff.Compute(
    new[] { "11AA22" }, new[] { "11BB22" }, colOpts)), "fn: column range diff inside");

var optRoot = Directory.CreateDirectory(
    Path.Combine(Path.GetTempPath(), "archdiff-opt-" + Guid.NewGuid().ToString("N")));
var oL = Directory.CreateDirectory(Path.Combine(optRoot.FullName, "L"));
var oR = Directory.CreateDirectory(Path.Combine(optRoot.FullName, "R"));
File.WriteAllText(Path.Combine(oL.FullName, "same-size.txt"), "AAAA");
File.WriteAllText(Path.Combine(oR.FullName, "same-size.txt"), "AAAB");
File.WriteAllText(Path.Combine(oL.FullName, "timed.txt"), "same");
File.WriteAllText(Path.Combine(oR.FullName, "timed.txt"), "same");
File.SetLastWriteTime(Path.Combine(oL.FullName, "timed.txt"), new DateTime(2020, 1, 1));
File.SetLastWriteTime(Path.Combine(oR.FullName, "timed.txt"), new DateTime(2021, 1, 1));
File.WriteAllText(Path.Combine(oL.FullName, "note.md"), "only-left-md");
Directory.CreateDirectory(Path.Combine(oL.FullName, "sub"));
Directory.CreateDirectory(Path.Combine(oR.FullName, "sub"));
File.WriteAllText(Path.Combine(oL.FullName, "sub", "inner.txt"), "left");
File.WriteAllText(Path.Combine(oR.FullName, "sub", "inner.txt"), "right");
FolderEntryKind KindOfOpt(List<FolderEntry> rows, string name) =>
    rows.Single(r => r.Name == name).Kind;
Eq(FolderEntryKind.Different,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName), "same-size.txt"),
    "fn: folder content compare (default)");
Eq(FolderEntryKind.Same,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName,
        new FolderCompareOptions { ContentCompare = false }), "same-size.txt"),
    "fn: folder size-only compare");
Eq(FolderEntryKind.Same,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName), "timed.txt"),
    "fn: folder modified ignored by default");
Eq(FolderEntryKind.Different,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName,
        new FolderCompareOptions { CompareModified = true }), "timed.txt"),
    "fn: folder modified compared when enabled");
Eq(FolderEntryKind.Different,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName), "sub"),
    "fn: folder recursive (default)");
Eq(FolderEntryKind.Same,
    KindOfOpt(FolderCompare.Compare(oL.FullName, oR.FullName,
        new FolderCompareOptions { Recursive = false }), "sub"),
    "fn: folder non-recursive");
var txtOnly = FolderCompare.Compare(oL.FullName, oR.FullName,
    new FolderCompareOptions { Extensions = "txt" });
Check(txtOnly.All(r => r.Name != "note.md"), "fn: folder extension filter excludes .md");
Directory.Delete(optRoot.FullName, recursive: true);

// ---- 移動行の検出 ----
var mvOld = new[] { "alpha", "bravo", "charlie", "delta", "echo" };
var mvNew = new[] { "delta", "echo", "alpha", "bravo", "charlie" };
var mvOps = LineDiff.Compute(mvOld, mvNew);
var mvBlocks = MoveDetector.Detect(mvOld, mvNew, mvOps, DiffOptions.Default);
Check(mvBlocks.Sum(b => b.Length) >= 2, "fn: moved block detected");
var mvRows = Alignment.Align(mvOps, mvBlocks);
Check(mvRows.Any(r => r.Kind == RowKind.MovedFrom) &&
      mvRows.Any(r => r.Kind == RowKind.MovedTo),
    "fn: moved rows marked");
Check(mvRows.Where(r => r.Kind is RowKind.MovedFrom or RowKind.MovedTo)
        .All(r => r.MovedCounterpart is not null),
    "fn: moved counterpart set");
Check(mvRows.Count(r => r.Kind == RowKind.MovedFrom) ==
      mvRows.Count(r => r.Kind == RowKind.MovedTo),
    "fn: moved from/to counts match");

var sOld = new[] { "one", "two", "unique-line", "three" };
var sNew = new[] { "unique-line", "one", "two", "three" };
var sOps = LineDiff.Compute(sOld, sNew);
Check(MoveDetector.Detect(sOld, sNew, sOps, DiffOptions.Default).Sum(b => b.Length) >= 1,
    "fn: single unique line move");

var rOld = new[] { "a", "}", "b", "}", "c" };
var rNew = new[] { "a", "b", "c", "}" };
var rOps = LineDiff.Compute(rOld, rNew);
Eq(0, MoveDetector.Detect(rOld, rNew, rOps, DiffOptions.Default).Count,
    "fn: repeated brace not a move");

var eOld = new[] { "a", "", "b" };
var eNew = new[] { "a", "b", "" };
var eOps = LineDiff.Compute(eOld, eNew);
Eq(0, MoveDetector.Detect(eOld, eNew, eOps, DiffOptions.Default).Count,
    "fn: empty line not a move");

Eq(0, MoveDetector.Detect(mvOld, mvNew, mvOps,
        new DiffOptions { DetectMoves = false }).Count,
    "fn: detect moves off");

// ---- バイナリ比較 ----
var binSame = BinaryCompare.Compare(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3 });
Check(binSame.Count == 1 && !binSame[0].Differs, "fn: binary identical");
var binSameSummary = BinaryCompare.Summarize(
    new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3 }, binSame);
Check(binSameSummary.DifferentBytes == 0 && binSameSummary.FirstDifference is null,
    "fn: binary identical summary");

var binLeft = new byte[32];
var binRight = new byte[32];
binRight[5] = 0xFF;
binRight[16] = 0xEE;
var binRows = BinaryCompare.Compare(binLeft, binRight);
var binSummary = BinaryCompare.Summarize(binLeft, binRight, binRows);
Eq(2, binSummary.DifferentBytes, "fn: binary different bytes");
Eq(5L, binSummary.FirstDifference ?? -1, "fn: binary first difference");
Check(binRows[0].Differs && binRows[1].Differs, "fn: binary differing rows");
Check(BinaryCompare.DifferentOffsets(binRows[0]).SequenceEqual(new long[] { 5 }),
    "fn: binary offsets in row");

var binLenRows = BinaryCompare.Compare(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3, 4, 5 });
var binLenSummary = BinaryCompare.Summarize(
    new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3, 4, 5 }, binLenRows);
Eq(2, binLenSummary.DifferentBytes, "fn: binary length difference bytes");
Eq(3L, binLenSummary.FirstDifference ?? -1, "fn: binary length first difference");
Eq(0, BinaryCompare.Compare(Array.Empty<byte>(), Array.Empty<byte>()).Count, "fn: binary empty");

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
