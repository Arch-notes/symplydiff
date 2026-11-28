using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

// UI 自動テスト（FlaUI / UI Automation）。
// 使い方: symplydiff-ui-tests <SymplyDiff.exe のパス>
// 起動 → 比較結果（ステータス・行数）→ 差分ジャンプ → 設定ダイアログ開閉 を検証する。
// 全て通れば exit 0、失敗で exit 1。

int failed = 0;
void Check(bool cond, string name)
{
    if (cond) Console.WriteLine($"  ok: {name}");
    else { failed++; Console.WriteLine($"  FAIL: {name}"); }
}

T? WaitFor<T>(Func<T?> probe, int seconds = 20) where T : class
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

if (args.Length < 1 || !File.Exists(args[0]))
{
    Console.WriteLine("usage: symplydiff-ui-tests <path to SymplyDiff.exe>");
    return 2;
}
var exe = Path.GetFullPath(args[0]);

var tempDir = Directory.CreateDirectory(
    Path.Combine(Path.GetTempPath(), "archdiff-ui-" + Guid.NewGuid().ToString("N")));
var fileA = Path.Combine(tempDir.FullName, "a.txt");
var fileB = Path.Combine(tempDir.FullName, "b.txt");
File.WriteAllText(fileA, "one\ntwo\nthree\n");
File.WriteAllText(fileB, "one\nTWO\nthree\nfour\n");

using var automation = new UIA3Automation();
var psi = new ProcessStartInfo(exe, $"\"{fileA}\" \"{fileB}\"");
using var app = Application.Launch(psi);
try
{
    var window = app.GetMainWindow(automation, TimeSpan.FromSeconds(30));
    Check(window is not null, "main window appears");
    if (window is null) return 1;
    Check(window.Title.Contains("SymplyDiff"), $"window title (actual: {window.Title})");

    var status = WaitFor(() =>
    {
        var el = window.FindFirstDescendant(cf => cf.ByAutomationId("StatusText"));
        return el is not null && el.Name.Contains("変更") ? el : null;
    });
    Check(status is not null, "status bar shows comparison result");
    if (status is not null)
    {
        Check(status.Name.Contains("変更 1"), $"changed count is 1 (actual: {status.Name})");
        Check(status.Name.Contains("追加 1"), $"added count is 1 (actual: {status.Name})");
    }

    var list = window.FindFirstDescendant(cf => cf.ByAutomationId("RowsList"));
    Check(list is not null, "result list found");
    AutomationElement[] items = Array.Empty<AutomationElement>();
    if (list is not null)
    {
        items = list.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(items.Length == 4, $"aligned rows = 4 (actual: {items.Length})");
    }

    var nextButton = window.FindFirstDescendant(cf => cf.ByAutomationId("NextDiffButton"));
    Check(nextButton is not null, "next-diff button found");
    nextButton?.AsButton().Invoke();
    Thread.Sleep(800);
    var anySelected = items.Any(i =>
        i.Patterns.SelectionItem.PatternOrDefault?.IsSelected.Value == true);
    Check(anySelected, "next-diff jumps: a row becomes selected");

    var settingsButton = window.FindFirstDescendant(cf => cf.ByAutomationId("SettingsButton"));
    Check(settingsButton is not null, "settings button found");
    settingsButton?.AsButton().Invoke();
    var dialog = WaitFor(() =>
        window.ModalWindows.FirstOrDefault() ??
        app.GetAllTopLevelWindows(automation).FirstOrDefault(w => w.Title == "設定"), 15);
    if (dialog is null)
    {
        var titles = app.GetAllTopLevelWindows(automation)
            .Select(w => $"{w.Title} [{w.ClassName}]");
        Console.WriteLine($"  diag: app exited = {app.HasExited}");
        Console.WriteLine($"  diag: top-level windows = {string.Join(" | ", titles)}");
    }
    Check(dialog is not null, "settings dialog opens");
    if (dialog is not null)
    {
        var cancel = dialog.FindFirstDescendant(cf => cf.ByName("キャンセル"));
        Check(cancel is not null, "settings dialog has cancel button");
        cancel?.AsButton().Invoke();
        Thread.Sleep(500);
        var closed = app.GetAllTopLevelWindows(automation).All(w => w.Title != "設定");
        Check(closed, "settings dialog closes");
    }

    // バイナリ比較（Issue #1 の再現テスト）: ファイル比較の「バイナリ」ボタンで
    // MDI 子が開き、相違サマリが表示される。アプリが落ちたら FAIL として記録する。
    try
    {
        var binaryButton = window.FindFirstDescendant(
            cf => cf.ByAutomationId("BinaryCompareButton"));
        Check(binaryButton is not null, "binary button found");
        binaryButton?.AsButton().Invoke();
        Thread.Sleep(1000);
        Console.WriteLine($"  diag: after binary click, app exited = {app.HasExited}");
        Check(!app.HasExited, "app survives opening binary compare");
        if (!app.HasExited)
        {
            var binaryStatus = WaitFor(() =>
            {
                var el = window.FindFirstDescendant(cf => cf.ByAutomationId("BinaryStatusText"));
                return el is not null && el.Name.Contains("相違") ? el : null;
            }, 10);
            Console.WriteLine($"  diag: after binary wait, app exited = {app.HasExited}");
            Check(binaryStatus is not null, "binary compare shows difference summary");
            var binaryList = window.FindFirstDescendant(cf => cf.ByAutomationId("BinaryRowsList"));
            Check(binaryList is not null, "binary rows list found");
            if (binaryList is null)
            {
                var titles = app.GetAllTopLevelWindows(automation)
                    .Select(w => $"{w.Title} [{w.ClassName}]");
                Console.WriteLine($"  diag: top-level windows = {string.Join(" | ", titles)}");
                var crashLog = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SymplyDiff", "crash.log");
                Console.WriteLine(File.Exists(crashLog)
                    ? $"  diag: crash.log:\n{File.ReadAllText(crashLog)}"
                    : "  diag: no crash.log");
            }
        }
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"  FAIL: binary compare threw: {ex.GetType().Name}: {ex.Message}");
        Console.WriteLine($"  diag: app exited = {app.HasExited}");
    }

    var shellFolderButton = window.FindFirstDescendant(
        cf => cf.ByAutomationId("ShellFolderCompareButton"));
    Check(shellFolderButton is not null, "shell folder-compare button found");
    shellFolderButton?.AsButton().Invoke();
    var folderView = WaitFor(() =>
        window.FindFirstDescendant(cf => cf.ByAutomationId("FolderCompareRoot")), 10);
    Check(folderView is not null, "folder compare opens as MDI child inside main window");
}
finally
{
    try { app.Close(); } catch { /* ignore */ }
    try { tempDir.Delete(recursive: true); } catch { /* ignore */ }
}

Console.WriteLine(failed == 0 ? "UI TESTS PASSED" : $"UI TESTS FAILED ({failed})");
return failed == 0 ? 0 : 1;
