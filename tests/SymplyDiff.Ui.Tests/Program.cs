using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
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

// ---- 全ボタン走査用のヘルパー ----
void Section(string name, Action body)
{
    try { body(); }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"  FAIL: section '{name}' threw: {ex.GetType().Name}: {ex.Message}");
    }
}

AutomationElement? ById(AutomationElement root, string id) =>
    root.FindFirstDescendant(cf => cf.ByAutomationId(id));

AutomationElement? ButtonByName(AutomationElement root, string name) =>
    root.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
        .FirstOrDefault(b => b.Name == name);

// OS のコモンダイアログのボタン名は OS の言語で変わる（CI ランナーは英語）ため候補を複数持つ
AutomationElement? ButtonByAnyName(AutomationElement root, params string[] names) =>
    names.Select(n => ButtonByName(root, n)).FirstOrDefault(b => b is not null);

string TextOf(AutomationElement root, string id) => ById(root, id)?.Name ?? "";

bool SetText(AutomationElement root, string id, string text)
{
    var el = ById(root, id) ?? throw new InvalidOperationException($"element {id} not found");
    for (int i = 0; i < 3; i++)
    {
        try
        {
            // キーストローク模擬は競合で文字が欠けたり混ざったりするため、
            // ValuePattern.SetValue（原子的）を優先する
            var v = el.Patterns.Value.PatternOrDefault;
            if (v is not null) v.SetValue(text);
            else { el.Focus(); el.AsTextBox().Enter(text); }
        }
        catch { /* リトライへ */ }
        Thread.Sleep(300);
        try { if (el.AsTextBox().Text == text) return true; } catch { /* リトライへ */ }
    }
    Console.WriteLine($"  diag: SetText {id} did not stick (now '{GetText(root, id)}')");
    return false;
}

string GetText(AutomationElement root, string id) =>
    ById(root, id)?.AsTextBox().Text ?? "";

void SetChecked(AutomationElement root, string id, bool on)
{
    var el = ById(root, id) ?? throw new InvalidOperationException($"checkbox {id} not found");
    var cb = el.AsCheckBox();
    if (cb.IsChecked != on) cb.Toggle();
}

void DoubleClick(AutomationElement el)
{
    try { el.DoubleClick(); }
    catch { Mouse.DoubleClick(el.GetClickablePoint()); }
}

// モーダルダイアログは GetAllTopLevelWindows に載らないことがあるため、
// メインウィンドウの ModalWindows と両方を見る。
Window[] AllWindows(Application app, UIA3Automation automation, Window main)
{
    var list = new List<Window>();
    try { list.AddRange(main.ModalWindows); } catch { /* ignore */ }
    try { list.AddRange(app.GetAllTopLevelWindows(automation)); } catch { /* ignore */ }
    return list.ToArray();
}

void DumpWindows(Application app, UIA3Automation automation, Window main)
{
    var seen = new HashSet<IntPtr>();
    var parts = new List<string>();
    foreach (var w in AllWindows(app, automation, main))
    {
        IntPtr h = IntPtr.Zero;
        try { h = w.Properties.NativeWindowHandle.ValueOrDefault; } catch { /* ignore */ }
        if (h != IntPtr.Zero && !seen.Add(h)) continue; // ModalWindows と重複する分を除く
        var extra = w.ClassName == "#32770" ? $" file='{ReadDialogFileName(w)}'" : "";
        parts.Add($"{w.Title} [{w.ClassName}]{extra}");
    }
    Console.WriteLine($"  diag: windows = {string.Join(" | ", parts)}");
}

// 現行 Windows のファイルダイアログではファイル名コンボの ID は FileNameControlHost
// （クラシックなダイアログでは 1148）
AutomationElement? FindFileNameCombo(Window dlg) =>
    dlg.FindFirstDescendant(cf => cf.ByAutomationId("FileNameControlHost"))
    ?? dlg.FindFirstDescendant(cf => cf.ByAutomationId("1148"));

string? ReadDialogFileName(Window dlg)
{
    try
    {
        var combo = FindFileNameCombo(dlg);
        var v = combo?.Patterns.Value.PatternOrDefault?.Value;
        if (!string.IsNullOrEmpty(v)) return v;
        var edit = combo?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit));
        return edit?.AsTextBox().Text;
    }
    catch { return null; }
}

void DumpDialogTree(Window dlg)
{
    string Safe(Func<string?> f) { try { return f() ?? ""; } catch { return "?"; } }
    try
    {
        var all = dlg.FindAllDescendants();
        Console.WriteLine($"  diag: dialog tree ({all.Length} elements)");
        foreach (var e in all.Take(80))
            Console.WriteLine($"  diag:   {Safe(() => e.ControlType.ToString())} id='{Safe(() => e.Properties.AutomationId.ValueOrDefault)}' name='{Safe(() => e.Properties.Name.ValueOrDefault)}' class='{Safe(() => e.Properties.ClassName.ValueOrDefault)}'");
    }
    catch (Exception ex) { Console.WriteLine($"  diag: tree dump failed: {ex.Message}"); }
}

Window? WaitForDialog(Application app, UIA3Automation automation, Window main, int seconds = 15) =>
    WaitFor(() => AllWindows(app, automation, main)
        .FirstOrDefault(w => w.ClassName == "#32770"), seconds);

Window? WaitForTitle(Application app, UIA3Automation automation, Window main, string title, int seconds = 15) =>
    WaitFor(() => AllWindows(app, automation, main)
        .FirstOrDefault(w => w.Title == title), seconds);

bool SetDialogFileName(Window dlg, string path)
{
    // ファイル名欄はコンボボックス。既定名（SymplyDiff-report.txt 等）が
    // 入っているため、成功判定は「末尾一致」ではなくフルパスの完全一致で見る。
    var combo = FindFileNameCombo(dlg);
    var edit = combo?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))
        ?? dlg.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).LastOrDefault();
    if (edit is null && combo is null) return false;
    // コンボへ値を入れても、フォーカスが移らないとダイアログ側へ確定せず
    // 既定名に戻ってしまう。読み戻しで一致したら Enter キーで確定させる
    // （Enter はそのまま開く／保存の実行になる）。
    bool Commit()
    {
        try { Keyboard.Press(VirtualKeyShort.ENTER); } catch { /* ignore */ }
        Thread.Sleep(700);
        return true;
    }
    // 1) Edit へ実際にタイプする
    if (edit is not null)
    {
        try { edit.Focus(); edit.AsTextBox().Enter(path); } catch { /* 次の手段へ */ }
        if (ReadDialogFileName(dlg) == path) return Commit();
    }
    // 2) コンボ自体へ ValuePattern.SetValue
    var v = (combo ?? edit)?.Patterns.Value.PatternOrDefault;
    if (v is not null)
    {
        try { v.SetValue(path); } catch { /* 判定へ */ }
        if (ReadDialogFileName(dlg) == path) return Commit();
    }
    Console.WriteLine($"  diag: filename set failed, current = '{ReadDialogFileName(dlg)}'");
    DumpDialogTree(dlg);
    return false;
}

// 前セクションから残ったコモンダイアログ（上書き確認含む）を片付ける
void CloseAnyDialogs(Application app, UIA3Automation automation, Window main)
{
    for (int i = 0; i < 3; i++)
    {
        var d = AllWindows(app, automation, main).FirstOrDefault(w => w.ClassName == "#32770");
        if (d is null) return;
        var btn = ButtonByAnyName(d, "キャンセル", "Cancel") ?? ButtonByName(d, "No");
        if (btn is null) return;
        try { btn.AsButton().Invoke(); } catch { return; }
        Thread.Sleep(500);
    }
}

// MDI 子の ✕ ボタンを、その子の中身要素から祖先をたどって探して押す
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

// フォルダ比較用の素材（same=同一、diff=内容相違、onlyA=左のみ）
var dirA = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "dirA"));
var dirB = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "dirB"));
File.WriteAllText(Path.Combine(dirA.FullName, "same.txt"), "same\n");
File.WriteAllText(Path.Combine(dirB.FullName, "same.txt"), "same\n");
File.WriteAllText(Path.Combine(dirA.FullName, "diff.txt"), "alpha\n");
File.WriteAllText(Path.Combine(dirB.FullName, "diff.txt"), "beta\n");
File.WriteAllText(Path.Combine(dirA.FullName, "onlyA.txt"), "only\n");
var reportPath = Path.Combine(tempDir.FullName, "report.txt");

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
        var closed = AllWindows(app, automation, window).All(w => w.Title != "設定");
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

    // ===== 追加カバレッジ: 未検証だったボタン・ダイアログを一通り踏む =====
    // 各セクションは独立に失敗を記録し、後続を巻き込まない。

    Section("binary view buttons", () =>
    {
        ById(window, "BinaryNextDiffButton")?.AsButton().Invoke();
        var st = WaitFor(() =>
        {
            var el = ById(window, "BinaryStatusText");
            return el is not null && el.Name.Contains("選択行") ? el : null;
        }, 10);
        Check(st is not null, "binary next-diff selects a differing row");
        ById(window, "BinaryPrevDiffButton")?.AsButton().Invoke();
        Thread.Sleep(500);
        Check(TextOf(window, "BinaryStatusText").Contains("選択行"),
            "binary prev-diff selects a differing row");
        ById(window, "BinaryCompareGoButton")?.AsButton().Invoke();
        Thread.Sleep(800);
        var rows = ById(window, "BinaryRowsList")!
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(rows.Length == 2, $"binary compare button re-runs (rows = {rows.Length})");
    });

    Section("folder compare with real folders", () =>
    {
        SetText(window, "FolderLeftDirBox", dirA.FullName);
        SetText(window, "FolderRightDirBox", dirB.FullName);
        ById(window, "FolderCompareButton")?.AsButton().Invoke();
        var st = WaitFor(() =>
        {
            var el = ById(window, "FolderStatusText");
            return el is not null && el.Name.Contains("相違フォルダ (2)") ? el : null;
        }, 10);
        Check(st is not null,
            $"folder compare reports 2 differing entries (actual: {TextOf(window, "FolderStatusText")})");
        var list = ById(window, "FolderRowsList");
        Check(list is not null, "folder rows list found");
        var items = list!.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(items.Length == 3, $"folder rows = 3 (actual: {items.Length})");
        var diffItem = items.FirstOrDefault(i =>
            i.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
             .Any(t => t.Name == "diff.txt"));
        Check(diffItem is not null, "folder row for diff.txt found");
        if (diffItem is not null)
        {
            DoubleClick(diffItem);
            var fst = WaitFor(() =>
            {
                var el = ById(window, "StatusText");
                return el is not null && el.Name.Contains("変更 1") ? el : null;
            }, 10);
            Check(fst is not null, "folder double-click opens the file pair");
        }
    });

    Section("folder pick dialogs", () =>
    {
        ById(window, "FolderPickLeftButton")?.AsButton().Invoke();
        var dlg = WaitForDialog(app, automation, window);
        Check(dlg is not null, "folder browser dialog opens (left)");
        if (dlg is null) DumpWindows(app, automation, window);
        if (dlg is not null)
        {
            var cancel = ButtonByAnyName(dlg, "キャンセル", "Cancel");
            Check(cancel is not null, "folder browser dialog has cancel");
            cancel?.AsButton().Invoke();
            Thread.Sleep(500);
            Check(AllWindows(app, automation, window).All(w => w.ClassName != "#32770"),
                "folder browser dialog closes (left)");
        }
        ById(window, "FolderPickRightButton")?.AsButton().Invoke();
        var dlg2 = WaitForDialog(app, automation, window);
        Check(dlg2 is not null, "folder browser dialog opens (right)");
        if (dlg2 is not null)
        {
            ButtonByAnyName(dlg2, "キャンセル", "Cancel")?.AsButton().Invoke();
            Thread.Sleep(500);
        }
    });

    Section("close MDI children", () =>
    {
        var folderRoot = ById(window, "FolderCompareRoot");
        Check(folderRoot is not null && CloseMdiChildOf(folderRoot),
            "folder MDI child closes via X button");
        Thread.Sleep(600);
        Check(ById(window, "FolderCompareRoot") is null, "folder view gone after close");
        var binList = ById(window, "BinaryRowsList");
        Check(binList is not null && CloseMdiChildOf(binList),
            "binary MDI child closes via X button");
        Thread.Sleep(600);
        Check(ById(window, "BinaryRowsList") is null, "binary view gone after close");
    });

    Section("file view options", () =>
    {
        Thread.Sleep(800); // MDI 子を閉じた直後のレイアウト安定待ち
        // フォルダ比較のダブルクリックで変わったペアを元の a/b に戻す
        SetText(window, "FileLeftPathBox", fileA);
        SetText(window, "FileRightPathBox", fileB);
        ById(window, "FileCompareButton")?.AsButton().Invoke();
        var back = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("追加 1") ? el : null;
        }, 10);
        Check(back is not null, "file pair restored to a.txt/b.txt");

        ById(window, "PrevDiffButton")?.AsButton().Invoke();
        Thread.Sleep(500);
        var items = ById(window, "RowsList")!
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(items.Any(i => i.Patterns.SelectionItem.PatternOrDefault?.IsSelected.Value == true),
            "prev-diff keeps a row selected");

        SetChecked(window, "IgnoreCaseCheck", true);
        ById(window, "FileCompareButton")?.AsButton().Invoke();
        var ic = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("変更 0") ? el : null;
        }, 10);
        Check(ic is not null, "ignore-case on: changed count becomes 0");
        SetChecked(window, "IgnoreCaseCheck", false);
        ById(window, "FileCompareButton")?.AsButton().Invoke();
        var ic2 = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("変更 1") ? el : null;
        }, 10);
        Check(ic2 is not null, "ignore-case off: changed count back to 1");

        SetChecked(window, "IgnoreWhitespaceCheck", true);
        ById(window, "FileCompareButton")?.AsButton().Invoke();
        Thread.Sleep(800);
        Check(TextOf(window, "StatusText").Contains("変更 1"),
            "ignore-whitespace on: comparison still runs");
        SetChecked(window, "IgnoreWhitespaceCheck", false);
        ById(window, "FileCompareButton")?.AsButton().Invoke();
        Thread.Sleep(500);
    });

    Section("F5 refresh", () =>
    {
        // ディスク側を変更してから F5 を押すと、読み直して結果が変わる
        File.AppendAllText(fileB, "five\n");
        var rows = ById(window, "RowsList")!
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        rows[0].Click();
        Keyboard.Press(VirtualKeyShort.F5);
        var st = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("追加 2") ? el : null;
        }, 10);
        Check(st is not null, "F5 re-reads the file from disk (added becomes 2)");
        // 元に戻して再び F5（後続セクションは元の4行前提）
        File.WriteAllText(fileB, "one\nTWO\nthree\nfour\n");
        Keyboard.Press(VirtualKeyShort.F5);
        var st2 = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("追加 1") ? el : null;
        }, 10);
        Check(st2 is not null, "F5 refresh restores the original result");
    });

    Section("line jump", () =>
    {
        ById(window, "LineJumpButton")!.AsButton().Invoke();
        var dlg = WaitFor(() => AllWindows(app, automation, window)
            .FirstOrDefault(w => ById(w, "JumpLineBox") is not null), 10);
        Check(dlg is not null, "line jump dialog opens");
        if (dlg is null) return;
        SetText(dlg, "JumpLineBox", "3");
        ById(dlg, "JumpOkButton")!.AsButton().Invoke();
        var st = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("ジャンプしました") ? el : null;
        }, 10);
        Check(st is not null, "jump to left line 3 is reported");
        var items = ById(window, "RowsList")!
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(items.Length == 4 &&
              items[2].Patterns.SelectionItem.PatternOrDefault?.IsSelected == true,
            "row of left line 3 is selected");
    });

    Section("line compare dialog", () =>
    {
        var items = ById(window, "RowsList")!
            .FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Check(items.Length == 4, $"rows present for line compare (actual: {items.Length})");
        DoubleClick(items[1]);
        var dlg = WaitForTitle(app, automation, window, "行比較");
        Check(dlg is not null, "line compare window opens on double-click");
        if (dlg is null) DumpWindows(app, automation, window);
        if (dlg is not null)
        {
            var ok = ById(dlg, "LineCompareOkButton") ?? ButtonByName(dlg, "OK");
            Check(ok is not null, "line compare has an OK button");
            ok?.AsButton().Invoke();
            Thread.Sleep(500);
            Check(AllWindows(app, automation, window).All(w => w.Title != "行比較"),
                "line compare window closes");
        }
    });

    Section("save report", () =>
    {
        CloseAnyDialogs(app, automation, window);
        if (File.Exists(reportPath)) File.Delete(reportPath);
        ById(window, "SaveReportButton")?.AsButton().Invoke();
        var dlg = WaitForDialog(app, automation, window);
        Check(dlg is not null, "save dialog opens");
        if (dlg is null) DumpWindows(app, automation, window);
        if (dlg is not null)
        {
            Check(SetDialogFileName(dlg, reportPath), "save dialog accepts a file name");
            var dlgNow = WaitForDialog(app, automation, window, 3);
            if (dlgNow is not null)
            {
                var save = ButtonByAnyName(dlgNow, "保存", "Save");
                Check(save is not null, "save dialog has a save button");
                save?.AsButton().Invoke();
                Thread.Sleep(500);
            }
            Console.WriteLine($"  diag: after save click, status = {TextOf(window, "StatusText")}");
            DumpWindows(app, automation, window);
            var written = WaitFor(() => File.Exists(reportPath) ? reportPath : null, 10);
            Check(written is not null, "report file is written");
            if (written is null) DumpWindows(app, automation, window);
            if (written is not null)
            {
                var lines = File.ReadAllLines(reportPath);
                Check(lines.Any(l => l.Contains("SymplyDiff 比較結果")), "report has the header");
                Check(lines.Any(l => l.StartsWith("[!]")) && lines.Any(l => l.StartsWith("[=]")),
                    "report lists changed and equal rows");
            }
        }
        // 「差分のみ」ON のレポートには [=]（同じ行）が載らない
        SetChecked(window, "DiffOnlyCheck", true);
        if (File.Exists(reportPath)) File.Delete(reportPath);
        ById(window, "SaveReportButton")?.AsButton().Invoke();
        var dlg2 = WaitForDialog(app, automation, window);
        Check(dlg2 is not null, "save dialog opens (diff-only)");
        if (dlg2 is not null)
        {
            SetDialogFileName(dlg2, reportPath);
            var dlg2Now = WaitForDialog(app, automation, window, 3);
            if (dlg2Now is not null)
            {
                ButtonByAnyName(dlg2Now, "保存", "Save")?.AsButton().Invoke();
                Thread.Sleep(500);
            }
            Console.WriteLine($"  diag: after save2 click, status = {TextOf(window, "StatusText")}");
            DumpWindows(app, automation, window);
            var written2 = WaitFor(() => File.Exists(reportPath) ? reportPath : null, 10);
            Check(written2 is not null, "diff-only report is written");
            if (written2 is null) DumpWindows(app, automation, window);
            if (written2 is not null)
                Check(!File.ReadAllLines(reportPath).Any(l => l.StartsWith("[=]")),
                    "diff-only report omits equal rows");
        }
        SetChecked(window, "DiffOnlyCheck", false);
    });

    Section("open file dialogs", () =>
    {
        CloseAnyDialogs(app, automation, window);
        ById(window, "OpenLeftFileButton")?.AsButton().Invoke();
        var dlg = WaitForDialog(app, automation, window);
        Check(dlg is not null, "open dialog opens (left)");
        if (dlg is null) DumpWindows(app, automation, window);
        if (dlg is not null)
        {
            Check(SetDialogFileName(dlg, fileB), "open dialog accepts a file name");
            var dlgNow = WaitForDialog(app, automation, window, 3);
            if (dlgNow is not null)
            {
                var open = ButtonByAnyName(dlgNow, "開く", "Open");
                Check(open is not null, "open dialog has an open button");
                open?.AsButton().Invoke();
            }
            Thread.Sleep(800);
            Check(GetText(window, "FileLeftPathBox") == fileB,
                "left path updated from the open dialog");
            SetText(window, "FileLeftPathBox", fileA);
            ById(window, "FileCompareButton")?.AsButton().Invoke();
            Thread.Sleep(800);
            Check(TextOf(window, "StatusText").Contains("変更 1"),
                "comparison restored after the open dialog");
        }
        ById(window, "OpenRightFileButton")?.AsButton().Invoke();
        var dlg2 = WaitForDialog(app, automation, window);
        Check(dlg2 is not null, "open dialog opens (right)");
        if (dlg2 is not null)
        {
            ButtonByAnyName(dlg2, "キャンセル", "Cancel")?.AsButton().Invoke();
            Thread.Sleep(500);
        }
    });

    Section("settings presets and OK", () =>
    {
        ById(window, "SettingsButton")?.AsButton().Invoke();
        var dlg = WaitForTitle(app, automation, window, "設定");
        Check(dlg is not null, "settings dialog reopens");
        if (dlg is null) DumpWindows(app, automation, window);
        if (dlg is not null)
        {
            var tab = dlg.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                .FirstOrDefault(t => t.Name == "エディタ");
            Check(tab is not null, "editor tab found");
            tab?.AsTabItem().Select();
            Thread.Sleep(600);
            ById(dlg, "PresetVsCodeButton")?.AsButton().Invoke();
            Check(GetText(dlg, "SettingsEditorBox").StartsWith("code"),
                "VS Code preset fills the editor box");
            ById(dlg, "PresetHidemaruButton")?.AsButton().Invoke();
            Check(GetText(dlg, "SettingsEditorBox").StartsWith("Hidemaru"),
                "Hidemaru preset fills the editor box");
            ById(dlg, "PresetSakuraButton")?.AsButton().Invoke();
            Check(GetText(dlg, "SettingsEditorBox").StartsWith("sakura"),
                "Sakura preset fills the editor box");
            ById(dlg, "PresetNotepadButton")?.AsButton().Invoke();
            Check(GetText(dlg, "SettingsEditorBox") == "notepad.exe %P",
                "Notepad preset fills the editor box");
            var ok = ById(dlg, "SettingsOkButton") ?? ButtonByName(dlg, "OK");
            Check(ok is not null, "settings OK button found");
            ok?.AsButton().Invoke();
            Thread.Sleep(600);
            Check(AllWindows(app, automation, window).All(w => w.Title != "設定"),
                "settings dialog closes on OK");
            Check(!app.HasExited, "app survives settings OK");
        }
    });

    Section("history re-compare", () =>
    {
        ById(window, "HistoryButton")!.AsButton().Invoke();
        // 履歴メニューはポップアップ側に出るため、デスクトップから自プロセス分を探す
        var cf = automation.ConditionFactory;
        var item = WaitFor(() => automation.GetDesktop()
            .FindAllDescendants(new AndCondition(
                cf.ByControlType(ControlType.MenuItem), cf.ByProcessId(app.ProcessId)))
            .FirstOrDefault(m => m.Name.Contains("a.txt")), 10);
        Check(item is not null, "history menu lists the compared pair");
        if (item is null) return;
        item.AsMenuItem().Invoke();
        var st = WaitFor(() =>
        {
            var el = ById(window, "StatusText");
            return el is not null && el.Name.Contains("変更 1") ? el : null;
        }, 10);
        Check(st is not null, "history item re-compares the pair");
    });

    Section("file view folder-compare button", () =>
    {
        ById(window, "FileFolderCompareButton")?.AsButton().Invoke();
        var root = WaitFor(() => ById(window, "FolderCompareRoot"), 10);
        Check(root is not null, "folder compare opens from the file view button");
        if (root is not null)
        {
            Check(CloseMdiChildOf(root), "folder child from file view closes");
            Thread.Sleep(500);
        }
    });

    Section("open folders in explorer", () =>
    {
        ById(window, "ShellFolderCompareButton")!.AsButton().Invoke();
        var folder = WaitFor(() => ById(window, "FolderCompareRoot"), 10);
        Check(folder is not null, "folder child opens for explorer test");
        if (folder is null) return;
        SetText(folder, "FolderLeftDirBox", dirA.FullName);
        SetText(folder, "FolderRightDirBox", dirB.FullName);
        ById(folder, "FolderOpenLeftExplorerButton")!.AsButton().Invoke();
        Thread.Sleep(1500);
        Check(!app.HasExited, "app survives opening left folder in explorer");
        ById(folder, "FolderOpenRightExplorerButton")!.AsButton().Invoke();
        Thread.Sleep(1500);
        Check(!app.HasExited, "app survives opening right folder in explorer");
        // 開いたエクスプローラは閉じておく（後続の邪魔をしない）
        foreach (var w in automation.GetDesktop().FindAllChildren(cf => cf.ByClassName("CabinetWClass")))
        {
            try { w.AsWindow().Close(); } catch { /* 閉じられなくても続行 */ }
        }
        Check(CloseMdiChildOf(folder), "explorer-test folder child closes");
    });

    Section("cancel long folder compare", () =>
    {
        // 内容比較（ハッシュ）が時間のかかるフィクスチャ: 2000ファイル×256KB を両側に
        var bigL = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "bigL"));
        var bigR = Directory.CreateDirectory(Path.Combine(tempDir.FullName, "bigR"));
        var buf = new byte[256 * 1024];
        for (int i = 0; i < buf.Length; i++) buf[i] = (byte)(i % 251);
        for (int i = 0; i < 2000; i++)
        {
            var name = $"f{i:D4}.bin";
            File.WriteAllBytes(Path.Combine(bigL.FullName, name), buf);
            File.WriteAllBytes(Path.Combine(bigR.FullName, name), buf);
        }
        ById(window, "ShellFolderCompareButton")!.AsButton().Invoke();
        var folder = WaitFor(() => ById(window, "FolderCompareRoot"), 10);
        Check(folder is not null, "folder child opens for cancel test");
        if (folder is null) return;
        SetText(folder, "FolderLeftDirBox", bigL.FullName);
        SetText(folder, "FolderRightDirBox", bigR.FullName);
        ById(folder, "FolderCompareButton")!.Click();
        // 「比較中」を捕まえたら ESC で中止する
        bool sawRunning = false;
        var deadline = DateTime.Now.AddSeconds(30);
        while (DateTime.Now < deadline)
        {
            var el = ById(folder, "FolderStatusText");
            if (el is not null && el.Name.Contains("比較中")) { sawRunning = true; break; }
            if (el is not null && el.Name.Contains("相違")) break;
            Thread.Sleep(50);
        }
        Check(sawRunning, "long compare enters the running state");
        if (sawRunning)
        {
            Keyboard.Press(VirtualKeyShort.ESCAPE);
            var st = WaitFor(() =>
            {
                var el = ById(folder, "FolderStatusText");
                return el is not null && el.Name.Contains("中止しました") ? el : null;
            }, 20);
            Check(st is not null, "ESC cancels the running compare");
        }
        Check(CloseMdiChildOf(folder), "cancel-test folder child closes");
    });

    Section("shell binary compare", () =>
    {
        ById(window, "ShellBinaryCompareButton")?.AsButton().Invoke();
        var st = WaitFor(() =>
        {
            var el = ById(window, "BinaryStatusText");
            return el is not null && el.Name.Contains("ファイルを2つ選んで") ? el : null;
        }, 10);
        Check(st is not null, "shell binary compare opens an empty binary view");
        ById(window, "BinaryCompareGoButton")?.AsButton().Invoke();
        Thread.Sleep(500);
        Check(TextOf(window, "BinaryStatusText").Contains("左右両方のファイルを指定してください"),
            "binary compare warns when paths are empty");
        ById(window, "BinaryOpenLeftButton")?.AsButton().Invoke();
        var dlg = WaitForDialog(app, automation, window);
        Check(dlg is not null, "binary open dialog opens (left)");
        if (dlg is not null)
        {
            ButtonByAnyName(dlg, "キャンセル", "Cancel")?.AsButton().Invoke();
            Thread.Sleep(500);
        }
        ById(window, "BinaryOpenRightButton")?.AsButton().Invoke();
        var dlg2 = WaitForDialog(app, automation, window);
        Check(dlg2 is not null, "binary open dialog opens (right)");
        if (dlg2 is not null)
        {
            ButtonByAnyName(dlg2, "キャンセル", "Cancel")?.AsButton().Invoke();
            Thread.Sleep(500);
        }
        var binList = ById(window, "BinaryRowsList");
        Check(binList is not null && CloseMdiChildOf(binList),
            "shell binary MDI child closes");
    });

    Check(!app.HasExited, "app alive at the end of the full sweep");
}
finally
{
    try { app.Close(); } catch { /* ignore */ }
    try { tempDir.Delete(recursive: true); } catch { /* ignore */ }
}

Console.WriteLine(failed == 0 ? "UI TESTS PASSED" : $"UI TESTS FAILED ({failed})");
return failed == 0 ? 0 : 1;
