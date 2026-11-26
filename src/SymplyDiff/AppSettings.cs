using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SymplyDiff;

/// <summary>
/// アプリ設定の永続化（%LOCALAPPDATA%\SymplyDiff\settings.json）。
/// DF のオプションに倣い、ウィンドウ位置・前回のパス・比較オプション・
/// 外部エディタを保持する。読み書きの失敗は無言で無視する
/// （設定が壊れても本体は動くのが道具の前提）。
/// </summary>
[DataContract]
public sealed class AppSettings
{
    [DataMember]
    public double? WindowLeft { get; set; }
    [DataMember]
    public double? WindowTop { get; set; }
    [DataMember]
    public double? WindowWidth { get; set; }
    [DataMember]
    public double? WindowHeight { get; set; }
    [DataMember]
    public string LastLeftPath { get; set; } = "";
    [DataMember]
    public string LastRightPath { get; set; } = "";
    [DataMember]
    public bool IgnoreWhitespace { get; set; }
    [DataMember]
    public bool IgnoreCase { get; set; }
    [DataMember]
    public bool IgnoreTabSpace { get; set; }
    [DataMember]
    public bool CompareNewlines { get; set; }
    /// <summary>コメント以降無視のマーカー（複数は \n リテラル区切り、DF 式）。</summary>
    [DataMember]
    public string CommentMarkers { get; set; } = "";
    [DataMember]
    public int LineRangeLeftStart { get; set; }
    [DataMember]
    public int LineRangeLeftEnd { get; set; }
    [DataMember]
    public int LineRangeRightStart { get; set; }
    [DataMember]
    public int LineRangeRightEnd { get; set; }
    [DataMember]
    public int ColumnStart { get; set; }
    [DataMember]
    public int ColumnEnd { get; set; }
    [DataMember]
    public bool DetectMoves { get; set; } = true;
    [DataMember]
    public bool FolderContentCompare { get; set; } = true;
    [DataMember]
    public bool FolderRecursive { get; set; } = true;
    [DataMember]
    public bool FolderCompareModified { get; set; }
    [DataMember]
    public string FolderExtensions { get; set; } = "";
    /// <summary>外部エディタの起動テンプレート。%P=ファイルパス、%L=行番号。</summary>
    [DataMember]
    public string ExternalEditor { get; set; } = "notepad.exe %P";
    // デザイン設定（色は #RRGGBB 形式の文字列で保持）
    [DataMember]
    public string DesignFontFamily { get; set; } = "Consolas, 'MS Gothic', monospace";
    [DataMember]
    public double DesignFontSize { get; set; } = 13;
    [DataMember]
    public int DesignTabWidth { get; set; } = 4;
    [DataMember]
    public string ColorDiffLeft { get; set; } = "#FFF59D";
    [DataMember]
    public string ColorDiffRight { get; set; } = "#B2EBF2";
    [DataMember]
    public string ColorAdded { get; set; } = "#C8E6C9";
    [DataMember]
    public string ColorRemoved { get; set; } = "#FFCDD2";
    [DataMember]
    public string ColorMoved { get; set; } = "#D1C4E9";
    [DataMember]
    public string ColorAbsent { get; set; } = "#E0E0E0";

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SymplyDiff", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var bytes = File.ReadAllBytes(SettingsPath);
                using (var ms = new MemoryStream(bytes))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    return serializer.ReadObject(ms) as AppSettings ?? new AppSettings();
                }
            }
        }
        catch
        {
            // 壊れた設定は初期値で続行する
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                // v1.0.3 の System.Text.Json (WriteIndented) と同じく
                // 人間が読めるインデント付き JSON で保存する。
                // JsonReaderWriterFactory.CreateJsonWriter の indent 引数が
                // .NET Framework 標準で用意されている。
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(
                    ms, Encoding.UTF8, ownsStream: false, indent: true))
                {
                    serializer.WriteObject(writer, this);
                }
                File.WriteAllBytes(SettingsPath, ms.ToArray());
            }
        }
        catch
        {
            // 保存できなくても本体の動作は止めない
        }
    }
}
