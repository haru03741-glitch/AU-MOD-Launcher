using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace MrpLauncher.Core;

// ランチャー自身の設定 (%AppData%\AUModLauncher\settings.json)
public sealed class Settings
{
    public static readonly string Dir = Moved(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AUModLauncher"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MrpLauncher"));

    // 前の名前 (MrpLauncher) の時のフォルダがあれば、新しい名前へ移す (設定を引き継ぐ)
    public static string Moved(string dir, string old)
    {
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); }
        catch { }
        return Directory.Exists(dir) || !Directory.Exists(old) ? dir : old;
    }
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public List<string> ExtraFolders { get; set; } = new();
    public string LastGame { get; set; }
    public bool CloseAfterLaunch { get; set; }
    public bool AllowPrerelease { get; set; }
    public bool AutoUpdate { get; set; }
    // ランチャー自身を、開いた時に自動で最新にする
    public bool SelfAutoUpdate { get; set; } = true;
    // 自分で足した MOD (GitHub の owner/repo)
    public List<CustomMod> CustomMods { get; set; } = new();
    // 一覧から隠した MOD の id
    public List<string> HiddenMods { get; set; } = new();
    // お気に入り (上に並ぶ)
    public List<string> Favorites { get; set; } = new();
    // 並べ方 (0: おすすめ 1: 最近遊んだ順 2: よく遊ぶ順 3: 名前順)
    public int SortMode { get; set; }

    private static Settings _current;
    public static Settings Current => _current ??= Load();

    private static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
        }
        catch { }
    }
}

public sealed class CustomMod
{
    public string Repo { get; set; }
    public string Name { get; set; }
    public string Dll { get; set; }
}
