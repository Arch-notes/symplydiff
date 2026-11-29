using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.UIA3;

// Store 提出用スクリーンショット撮影ツール（FlaUI / UI Automation）。
// 使い方: symplydiff-screenshot-tool <SymplyDiff.exe のパス> <出力フォルダ> [サンプルフォルダ]
// 個人の PC 環境が映らないよう、CI ランナー上で中立なパスのダミーデータを生成し、
// ファイル比較 / フォルダ比較 / バイナリ解析 / 設定ダイアログ / Shift_JIS ペアの5枚を撮る。
// 全て撮れれば exit 0、失敗で exit 1。

int failed = 0;
void Section(string name, Action body)
{
    try { body(); }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"  FAIL: section '{name}' threw: {ex.GetType().Name}: {ex.Message}");
    }
}

T? WaitFor<T>(Func<T?> probe, int seconds = 30) where T : class
{
    var deadline = DateTime.Now.AddSeconds(seconds);
    while (DateTime.Now < deadline)
    {
        var result = probe();
        if (result is not null) return result;
        Thread.Sleep(500);
    }
    return null;
}

AutomationElement? ById(AutomationElement root, string id) =>
    root.FindFirstDescendant(cf => cf.ByAutomationId(id));

AutomationElement? ButtonByName(AutomationElement root, string name) =>
    root.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
        .FirstOrDefault(b => b.Name == name);

// UI テストと同じく、ValuePattern.SetValue（原子的）を優先してテキストを設定する
bool SetText(AutomationElement root, string id, string text)
{
    var el = ById(root, id) ?? throw new InvalidOperationException($"element {id} not found");
    for (int i = 0; i < 3; i++)
    {
        try
        {
            var v = el.Patterns.Value.PatternOrDefault;
            if (v is not null) v.SetValue(text);
            else { el.Focus(); el.AsTextBox().Enter(text); }
        }
        catch { /* リトライへ */ }
        Thread.Sleep(300);
        try { if (el.AsTextBox().Text == text) return true; } catch { /* リトライへ */ }
    }
    Console.WriteLine($"  diag: SetText {id} did not stick");
    return false;
}

Window[] AllWindows(Application app, UIA3Automation automation, Window main)
{
    var list = new List<Window>();
    try { list.AddRange(main.ModalWindows); } catch { /* ignore */ }
    try { list.AddRange(app.GetAllTopLevelWindows(automation)); } catch { /* ignore */ }
    return list.ToArray();
}

Window? WaitForTitle(Application app, UIA3Automation automation, Window main, string title, int seconds = 15) =>
    WaitFor(() => AllWindows(app, automation, main)
        .FirstOrDefault(w => w.Title == title), seconds);

// MDI 子の ✕ ボタンを、その子の中身要素から祖先をたどって探して押す（UI テストと同じ）
bool CloseMdiChildOf(AutomationElement inner)
{
    var node = inner;
    for (int i = 0; i < 10 && node is not null; i++)
    {
        var btn = node.FindFirstDescendant(cf => cf.ByAutomationId("MdiCloseButton"));
        if (btn is not null) { btn.AsButton().Invoke(); return true; }
        node = node.Parent;
    }
    return false;
}

// MDI 子の枠（✕ ボタンを含む最も内側の祖先 = タイトルバー込みの矩形）
AutomationElement? FindFrame(AutomationElement inner)
{
    var node = inner;
    for (int i = 0; i < 10 && node is not null; i++)
    {
        if (node.FindFirstDescendant(cf => cf.ByAutomationId("MdiCloseButton")) is not null)
            return node;
        node = node.Parent;
    }
    return null;
}

// フォルダ／バイナリの子はアプリ仕様で最大サイズが決まっており（フォルダ 1040x620、
// バイナリ 1180x620）ワークスペース全面には広がらない。せめてカスケード位置から
// ワークスペース左上へタイトルバードラッグで寄せ、見た目を整えてから撮影する。
void MoveChildToTopLeft(AutomationElement inner, int targetX, int targetY)
{
    var frame = FindFrame(inner);
    if (frame is null) { Console.WriteLine("  diag: MDI frame not found for alignment"); return; }
    var rect = frame.BoundingRectangle;
    int dx = targetX - rect.Left;
    int dy = targetY - rect.Top;
    if (dx == 0 && dy == 0) return;
    var start = new Point(rect.Left + 150, rect.Top + 14);
    var end = new Point(start.X + dx, start.Y + dy);
    Mouse.MoveTo(start);
    Mouse.Down(MouseButton.Left);
    Mouse.MoveTo(new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2));
    Mouse.MoveTo(end);
    Mouse.Up(MouseButton.Left);
    Thread.Sleep(500);
    var now = frame.BoundingRectangle;
    Console.WriteLine($"  child aligned to ({now.Left},{now.Top})");
}

if (args.Length < 2)
{
    Console.WriteLine("usage: symplydiff-screenshot-tool <path to SymplyDiff.exe> <output dir> [samples dir]");
    return 2;
}
var exe = Path.GetFullPath(args[0]);
var outDir = Path.GetFullPath(args[1]);
var samplesDir = args.Length >= 3 ? args[2] : @"C:\SymplyDiffSamples";
Directory.CreateDirectory(outDir);

// ---------- サンプルデータ生成（中立なパスにダミー内容だけを置く） ----------
if (Directory.Exists(samplesDir)) Directory.Delete(samplesDir, recursive: true);
Directory.CreateDirectory(samplesDir);
var utf8 = new UTF8Encoding(false);

string WriteLines(string name, string[] lines, Encoding enc)
{
    var path = Path.Combine(samplesDir, name);
    File.WriteAllLines(path, lines, enc);
    return path;
}

// メインペア: 変更（行内ハイライト）・追加・削除・移動・日本語を含む設定ファイル風テキスト
var configV1 = WriteLines("config_v1.txt", new[]
{
    "# アプリケーション設定ファイル（本番環境）",
    "# 最終更新: 2026-10-15",
    "",
    "[server]",
    "host = localhost",
    "port = 8080",
    "timeout = 30",
    "retry = 3",
    "",
    "[database]",
    "driver = sqlite",
    @"path = C:\data\app.db",
    "pool = 5",
    "backup = on",
    "",
    "[logging]",
    "level = info",
    "file = app.log",
    "rotate = daily",
    "",
    "[features]",
    "cache = on",
    "beta = off",
    "legacy = on",
    "search = on",
    "",
    "[ui]",
    "theme = light",
    "language = ja",
    "font = メイリオ",
}, utf8);
var configV2 = WriteLines("config_v2.txt", new[]
{
    "# アプリケーション設定ファイル（本番環境）",
    "# 最終更新: 2026-11-20",
    "",
    "[server]",
    "host = localhost",
    "port = 9090",
    "timeout = 60",
    "retry = 3",
    "workers = 4",
    "",
    "[logging]",
    "level = info",
    "file = app.log",
    "rotate = daily",
    "",
    "[database]",
    "driver = sqlite",
    @"path = C:\data\app.db",
    "pool = 10",
    "backup = on",
    "",
    "[features]",
    "cache = on",
    "beta = on",
    "search = on",
    "",
    "[ui]",
    "theme = dark",
    "language = ja",
    "font = メイリオ",
}, utf8);

// Shift_JIS ペア: 日本語が文字化けせず読めることを見せる
var sjis = Encoding.GetEncoding(932);
var sjisV1 = WriteLines("notes_sjis_v1.txt", new[]
{
    "リリースメモ（社内配布用）",
    "作成日: 2026年10月1日",
    "",
    "■ 今回の変更点",
    "・起動速度を改善しました",
    "・検索画面のレイアウトを変更しました",
    "・印刷プレビューを追加しました",
    "",
    "■ 既知の問題",
    "・大きなファイルを開くと時間がかかります",
    "・ダークモードで一部文字が見づらいです",
    "",
    "■ 連絡先",
    "システム管理室（内線 1234）",
}, sjis);
var sjisV2 = WriteLines("notes_sjis_v2.txt", new[]
{
    "リリースメモ（社内配布用）",
    "作成日: 2026年11月15日",
    "",
    "■ 今回の変更点",
    "・起動速度を改善しました",
    "・レポート画面のレイアウトを変更しました",
    "・印刷プレビューを追加しました",
    "・履歴から再比較できるようになりました",
    "",
    "■ 既知の問題",
    "・ダークモードで一部文字が見づらいです",
    "",
    "■ 連絡先",
    "システム管理室（内線 1234）",
}, sjis);

// フォルダペア（サブフォルダ付き）
string WriteIn(string dir, string rel, string content)
{
    var path = Path.Combine(dir, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, content, utf8);
    return path;
}
var folderOld = Path.Combine(samplesDir, "folder_old");
var folderNew = Path.Combine(samplesDir, "folder_new");
WriteIn(folderOld, "readme.txt", "共通ドキュメント\nこのファイルは両方で同じ内容です。\n");
WriteIn(folderNew, "readme.txt", "共通ドキュメント\nこのファイルは両方で同じ内容です。\n");
WriteIn(folderOld, "settings.ini", "[app]\nmode = standard\ncolor = blue\n");
WriteIn(folderNew, "settings.ini", "[app]\nmode = advanced\ncolor = blue\n");
WriteIn(folderOld, "manual.txt", "旧マニュアル（左のみ）\n");
WriteIn(folderNew, "guide.txt", "新しいガイド（右のみ）\n");
WriteIn(folderOld, @"sub\common.txt", "サブフォルダの共通ファイル\n");
WriteIn(folderNew, @"sub\common.txt", "サブフォルダの共通ファイル\n");
WriteIn(folderOld, @"sub\report.csv", "月,売上\n4月,120\n5月,135\n");
WriteIn(folderNew, @"sub\report.csv", "月,売上\n4月,120\n5月,150\n");
WriteIn(folderNew, @"sub\appendix.txt", "付録（右のサブフォルダのみ）\n");

// バイナリペア（512バイト、同長で15バイト相違）
var binV1Path = Path.Combine(samplesDir, "data_v1.bin");
var binV2Path = Path.Combine(samplesDir, "data_v2.bin");
var bin1 = new byte[512];
for (int i = 0; i < bin1.Length; i++) bin1[i] = (byte)(i % 256);
bin1[0] = (byte)'S'; bin1[1] = (byte)'D'; bin1[2] = (byte)'I'; bin1[3] = (byte)'F';
var bin2 = (byte[])bin1.Clone();
bin2[0x08] = 0x02;
for (int i = 0x40; i <= 0x47; i++) bin2[i] = 0xFF;
bin2[0x102] = 0x99;
bin2[0x180] = 0x42;
for (int i = 0x1F0; i <= 0x1F3; i++) bin2[i] = 0x00;
File.WriteAllBytes(binV1Path, bin1);
File.WriteAllBytes(binV2Path, bin2);
Console.WriteLine($"samples ready under {samplesDir}");

// ---------- 画面解像度（ランナーが小さい場合は 1920x1080 等へ変更を試みる） ----------
{
    var (sw, sh) = DisplaySettings.Current();
    Console.WriteLine($"screen: {sw}x{sh}");
    if (sw > 0 && sw < 1600)
    {
        foreach (var (w, h) in new[] { (1920, 1080), (1600, 900), (1366, 768) })
        {
            if (w >= sw && DisplaySettings.TrySet(w, h))
            {
                Thread.Sleep(2000);
                var (nw, nh) = DisplaySettings.Current();
                Console.WriteLine($"screen changed: {nw}x{nh}");
                if (nw >= 1280) break;
            }
        }
    }
}

// ---------- 撮影 ----------
using var automation = new UIA3Automation();

void SizeMainWindow(Window window)
{
    var (sw, sh) = DisplaySettings.Current();
    int targetW = Math.Min(1600, sw > 0 ? sw : 1600);
    int targetH = Math.Min(900, sh > 0 ? sh : 900);
    try
    {
        var transform = window.Patterns.Transform.PatternOrDefault;
        if (transform is not null)
        {
            transform.Move(0, 0);
            transform.Resize(targetW, targetH);
        }
    }
    catch (Exception ex) { Console.WriteLine($"  diag: resize failed: {ex.Message}"); }
    Thread.Sleep(800);
    var rect = window.BoundingRectangle;
    Console.WriteLine($"  window size: {rect.Width}x{rect.Height}");
    if (rect.Width < 1280 || rect.Height < 720)
    {
        try { window.Patterns.Window.PatternOrDefault?.SetWindowVisualState(WindowVisualState.Maximized); } catch { /* ignore */ }
        Thread.Sleep(800);
        rect = window.BoundingRectangle;
        Console.WriteLine($"  window size (maximized): {rect.Width}x{rect.Height}");
    }
}

void Shot(AutomationElement target, string fileName)
{
    Thread.Sleep(700); // 描画の安定待ち
    var path = Path.Combine(outDir, fileName);
    Capture.Element(target).ToFile(path);
    Console.WriteLine($"  shot: {fileName} ({new FileInfo(path).Length:N0} bytes)");
}

AutomationElement? WaitStatus(Window window, string id, string contains, int seconds = 30) =>
    WaitFor(() =>
    {
        var el = ById(window, id);
        return el is not null && el.Name.Contains(contains) ? el : null;
    }, seconds);

(Application app, Window window) LaunchPair(string left, string right)
{
    var psi = new ProcessStartInfo(exe, $"\"{left}\" \"{right}\"");
    var app = Application.Launch(psi);
    var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(30))
        ?? throw new InvalidOperationException("main window did not appear");
    SizeMainWindow(window);
    return (app, window);
}

// 起動1回目: ファイル比較 / フォルダ比較 / バイナリ / 設定
{
    var (app, window) = LaunchPair(configV1, configV2);
    try
    {
        // ワークスペース左上 = ファイル比較の枠の左上（ファイル子は全面表示が仕様）
        var fileFrame = FindFrame(ById(window, "StatusText")!);
        var (wsX, wsY) = fileFrame is not null
            ? (fileFrame.BoundingRectangle.Left, fileFrame.BoundingRectangle.Top)
            : (0, 0);

        Section("file compare", () =>
        {
            var st = WaitStatus(window, "StatusText", "変更");
            if (st is null) throw new InvalidOperationException("file comparison did not finish");
            Console.WriteLine($"  status: {st.Name}");
            Shot(window, "01-file-compare.png");
        });

        Section("folder compare", () =>
        {
            ById(window, "ShellFolderCompareButton")!.AsButton().Invoke();
            var root = WaitFor(() => ById(window, "FolderCompareRoot"), 15)
                ?? throw new InvalidOperationException("folder view did not open");
            SetText(window, "FolderLeftDirBox", folderOld);
            SetText(window, "FolderRightDirBox", folderNew);
            ById(window, "FolderCompareButton")!.AsButton().Invoke();
            var st = WaitStatus(window, "FolderStatusText", "相違");
            if (st is null) throw new InvalidOperationException("folder comparison did not finish");
            Console.WriteLine($"  status: {st.Name}");
            MoveChildToTopLeft(root, wsX, wsY);
            Shot(window, "02-folder-compare.png");
            if (!CloseMdiChildOf(root)) Console.WriteLine("  diag: folder child close failed");
            Thread.Sleep(600);
        });

        Section("binary compare", () =>
        {
            ById(window, "ShellBinaryCompareButton")!.AsButton().Invoke();
            var ready = WaitStatus(window, "BinaryStatusText", "ファイルを2つ選んで", 15);
            if (ready is null) throw new InvalidOperationException("binary view did not open");
            SetText(window, "BinaryLeftPathBox", binV1Path);
            SetText(window, "BinaryRightPathBox", binV2Path);
            ById(window, "BinaryCompareGoButton")!.AsButton().Invoke();
            var st = WaitStatus(window, "BinaryStatusText", "相違");
            if (st is null) throw new InvalidOperationException("binary comparison did not finish");
            Console.WriteLine($"  status: {st.Name}");
            var list = ById(window, "BinaryRowsList");
            if (list is not null) MoveChildToTopLeft(list, wsX, wsY);
            Shot(window, "03-binary-compare.png");
            if (list is not null && !CloseMdiChildOf(list))
                Console.WriteLine("  diag: binary child close failed");
            Thread.Sleep(600);
        });

        Section("settings dialog", () =>
        {
            ById(window, "SettingsButton")!.AsButton().Invoke();
            var dlg = WaitForTitle(app, automation, window, "設定")
                ?? throw new InvalidOperationException("settings dialog did not open");
            Shot(window, "04-settings.png");
            var cancel = ById(dlg, "SettingsCancelButton") ?? ButtonByName(dlg, "キャンセル");
            cancel?.AsButton().Invoke();
            Thread.Sleep(500);
        });
    }
    finally
    {
        try { app.Close(); } catch { /* ignore */ }
    }
}

// 起動2回目: Shift_JIS ペア（文字化けしないことの訴求）
{
    var (app, window) = LaunchPair(sjisV1, sjisV2);
    try
    {
        Section("file compare (Shift_JIS)", () =>
        {
            var st = WaitStatus(window, "StatusText", "変更");
            if (st is null) throw new InvalidOperationException("SJIS comparison did not finish");
            Console.WriteLine($"  status: {st.Name}");
            Shot(window, "05-file-compare-sjis.png");
        });
    }
    finally
    {
        try { app.Close(); } catch { /* ignore */ }
    }
}

var expected = new[]
{
    "01-file-compare.png", "02-folder-compare.png", "03-binary-compare.png",
    "04-settings.png", "05-file-compare-sjis.png",
};
foreach (var name in expected)
{
    var path = Path.Combine(outDir, name);
    if (!File.Exists(path) || new FileInfo(path).Length == 0)
    {
        failed++;
        Console.WriteLine($"  FAIL: missing output {name}");
    }
}
Console.WriteLine(failed == 0 ? "SCREENSHOTS DONE" : $"SCREENSHOTS INCOMPLETE ({failed})");
return failed == 0 ? 0 : 1;

// 画面解像度の取得・変更（GitHub ランナーの仮想ディスプレイ向け）。
// 変更できなければそのまま進み、ウィンドウ最大化で代替する。
internal static class DisplaySettings
{
    private const int EnumCurrentSettings = -1;
    private const int CdsUpdateRegistry = 0x00000001;
    private const int DispChangeSuccessful = 0;
    private const int DmPelsWidth = 0x00080000;
    private const int DmPelsHeight = 0x00100000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    private static extern bool EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DevMode lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DevMode lpDevMode, IntPtr hwnd, int dwflags, IntPtr lParam);

    private static DevMode NewDevMode() => new()
    {
        dmDeviceName = string.Empty,
        dmFormName = string.Empty,
        dmSize = (short)Marshal.SizeOf(typeof(DevMode)),
    };

    public static (int Width, int Height) Current()
    {
        var dm = NewDevMode();
        return EnumDisplaySettings(null, EnumCurrentSettings, ref dm)
            ? (dm.dmPelsWidth, dm.dmPelsHeight)
            : (0, 0);
    }

    public static bool TrySet(int width, int height)
    {
        var dm = NewDevMode();
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref dm)) return false;
        dm.dmPelsWidth = width;
        dm.dmPelsHeight = height;
        dm.dmFields = DmPelsWidth | DmPelsHeight;
        return ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero)
            == DispChangeSuccessful;
    }
}
