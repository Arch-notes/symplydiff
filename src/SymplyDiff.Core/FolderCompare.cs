using System.Security.Cryptography;

namespace SymplyDiff.Core;

/// <summary>フォルダ比較での各エントリの状態。</summary>
public enum FolderEntryKind
{
    Same,       // 両方にあり内容も一致
    Different,  // 両方にあるが内容が違う
    LeftOnly,   // 左にだけある
    RightOnly,  // 右にだけある
}

/// <summary>フォルダ比較の1行（同名エントリを左右に整列）。</summary>
public sealed record FolderEntry(
    string Name,
    bool IsDirectory,
    FolderEntryKind Kind,
    long? LeftSize,
    long? RightSize,
    DateTime? LeftModified,
    DateTime? RightModified,
    string LeftFullPath,
    string RightFullPath);

/// <summary>フォルダ比較のオプション（DF のフォルダ比較オプション相当）。</summary>
public sealed record FolderCompareOptions
{
    /// <summary>ファイルの内容まで比較する。false ならサイズ値だけで判定。</summary>
    public bool ContentCompare { get; init; } = true;

    /// <summary>サブフォルダの中まで比較する。false ならフォルダは両方にあれば同一扱い。</summary>
    public bool Recursive { get; init; } = true;

    /// <summary>ファイルの更新日時も比較する（日時が違えば内容が同じでも相違）。</summary>
    public bool CompareModified { get; init; }

    /// <summary>比較する拡張子（"txt;md" 形式、ドットなし）。空なら全ファイル。</summary>
    public string Extensions { get; init; } = "";

    public static FolderCompareOptions Default { get; } = new();

    internal HashSet<string> ExtensionSet() =>
        new HashSet<string>(
            Extensions.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(e => e.Trim().TrimStart('.')),
            StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 1階層分のフォルダ比較（DF のフォルダ比較画面相当）。
/// ファイルはサイズ→内容（バイト列）で判定し、フォルダは中身を
/// 再帰的に見て「中身まで同じか」で判定する。
/// </summary>
public static class FolderCompare
{
    public static List<FolderEntry> Compare(
        string leftDir, string rightDir, FolderCompareOptions? options = null,
        CancellationToken token = default)
    {
        options ??= FolderCompareOptions.Default;
        var exts = options.ExtensionSet();
        var left = ListEntries(leftDir, exts);
        var right = ListEntries(rightDir, exts);
        var names = left.Keys.Union(right.Keys)
            .OrderBy(n => !(GetEntry(left, n)?.IsDirectory ??
                            GetEntry(right, n)?.IsDirectory ?? false))
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var result = new List<FolderEntry>();
        foreach (var name in names)
        {
            token.ThrowIfCancellationRequested();
            var l = GetEntry(left, name);
            var r = GetEntry(right, name);
            var leftPath = Path.Combine(leftDir, name);
            var rightPath = Path.Combine(rightDir, name);

            if (l is null || r is null)
            {
                var only = l is not null ? l : r!;
                result.Add(new FolderEntry(
                    name, only.IsDirectory,
                    l is not null ? FolderEntryKind.LeftOnly : FolderEntryKind.RightOnly,
                    l?.Size, r?.Size, l?.Modified, r?.Modified,
                    leftPath, rightPath));
                continue;
            }

            bool same = (l.IsDirectory, r.IsDirectory) switch
            {
                (true, true) => !options.Recursive ||
                                DirectoryEquals(leftPath, rightPath, options, token),
                (false, false) => FileEquals(leftPath, rightPath, l.Size, r.Size, options) &&
                                  (!options.CompareModified || l.Modified == r.Modified),
                _ => false, // 片方フォルダ・片方ファイルは相違
            };
            result.Add(new FolderEntry(
                name, l.IsDirectory,
                same ? FolderEntryKind.Same : FolderEntryKind.Different,
                l.Size, r.Size, l.Modified, r.Modified,
                leftPath, rightPath));
        }
        return result;
    }

    private sealed record EntryInfo(bool IsDirectory, long? Size, DateTime Modified);

    private static EntryInfo? GetEntry(Dictionary<string, EntryInfo> map, string name) =>
        map.TryGetValue(name, out var entry) ? entry : null;

    private static Dictionary<string, EntryInfo> ListEntries(string dir, HashSet<string> exts)
    {
        var map = new Dictionary<string, EntryInfo>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dir)) return map;
        foreach (var sub in Directory.GetDirectories(dir))
        {
            var info = new DirectoryInfo(sub);
            map[info.Name] = new EntryInfo(true, null, info.LastWriteTime);
        }
        foreach (var file in Directory.GetFiles(dir))
        {
            var info = new FileInfo(file);
            if (exts.Count > 0 &&
                !exts.Contains((info.Extension ?? "").TrimStart('.')))
                continue;
            map[info.Name] = new EntryInfo(false, info.Length, info.LastWriteTime);
        }
        return map;
    }

    private static bool FileEquals(
        string a, string b, long? sizeA, long? sizeB, FolderCompareOptions options)
    {
        if (sizeA != sizeB) return false;
        if (!options.ContentCompare) return true; // サイズ値だけで判定
        // サイズが同じなら内容をハッシュで確認する
        return Hash(a).SequenceEqual(Hash(b));
    }

    private static byte[] Hash(string path)
    {
        using (var stream = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return sha.ComputeHash(stream);
    }

    private static bool DirectoryEquals(
        string a, string b, FolderCompareOptions options, CancellationToken token)
    {
        var exts = options.ExtensionSet();
        var filesA = RelativeFiles(a, exts);
        var filesB = RelativeFiles(b, exts);
        if (!filesA.SequenceEqual(filesB)) return false;
        foreach (var rel in filesA)
        {
            token.ThrowIfCancellationRequested();
            var pa = Path.Combine(a, rel);
            var pb = Path.Combine(b, rel);
            var ia = new FileInfo(pa);
            var ib = new FileInfo(pb);
            if (ia.Length != ib.Length) return false;
            if (options.CompareModified && ia.LastWriteTime != ib.LastWriteTime) return false;
            if (options.ContentCompare && !Hash(pa).SequenceEqual(Hash(pb))) return false;
        }
        return true;
    }

    // Path.GetRelativePath (.NET Core 以降) の代替。.NET Framework には無いので自前で組み立てる
    private static string GetRelativePath(string root, string fullPath)
    {
        var rootFull = Path.GetFullPath(root);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar.ToString()))
            rootFull += Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(fullPath);
        if (full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            return full.Substring(rootFull.Length);
        var rootUri = new Uri(rootFull);
        var fullUri = new Uri(full);
        return Uri.UnescapeDataString(rootUri.MakeRelativeUri(fullUri).ToString())
            .Replace('/', Path.DirectorySeparatorChar);
    }

    private static List<string> RelativeFiles(string root, HashSet<string> exts) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => exts.Count == 0 ||
                        exts.Contains((Path.GetExtension(f) ?? "").TrimStart('.')))
            .Select(f => GetRelativePath(root, f))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
