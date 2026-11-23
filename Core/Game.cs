// GameDetector の元: https://github.com/waffle-ful/Aeterna-End-K-not (Installer/EndKnotInstaller/GameDetector.cs, GPL-3.0)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MrpLauncher.Core;

public enum GamePlatform { Steam, Epic, Manual }

public sealed class LauncherException : Exception
{
    public LauncherException(string message) : base(message) { }
}

// 見つけた Among Us 1 つ分
public sealed class Game
{
    public const string SteamAppId = "945360";

    public Game(string path, GamePlatform platform, string epicAppName = null)
    {
        Path = System.IO.Path.GetFullPath(path).TrimEnd('\\');
        Platform = platform;
        EpicAppName = epicAppName;
    }

    public string Path { get; }
    public GamePlatform Platform { get; }
    public string EpicAppName { get; }
    public string ExePath => P("Among Us.exe");

    public string PlatformLabel => Platform switch
    {
        GamePlatform.Steam => "Steam",
        GamePlatform.Epic => "Epic Games",
        _ => "フォルダ",
    };

    public string Label => $"{PlatformLabel}  —  {Path}";

    public string P(params string[] parts) => System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    public bool Is64Bit
    {
        get
        {
            try
            {
                string file = P("GameAssembly.dll");
                if (!File.Exists(file)) return true;
                using var fs = File.OpenRead(file);
                using var br = new BinaryReader(fs);
                fs.Position = 0x3C;
                int pe = br.ReadInt32();
                fs.Position = pe + 4;
                return br.ReadUInt16() == 0x8664;
            }
            catch { return true; }
        }
    }

    // このフォルダの Among Us が動いているか (場所が読めない時は動いていると見る)
    public bool Running()
    {
        foreach (var p in Process.GetProcessesByName("Among Us"))
        {
            try
            {
                if (string.Equals(System.IO.Path.GetFullPath(p.MainModule.FileName), ExePath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { return true; }
        }
        return false;
    }

    public void Launch()
    {
        if (Running()) throw new LauncherException("Among Us が起動しています。閉じてからもう一度どうぞ。");
        // Epic は exe を直接起動するとログインできないので、ランチャー経由で起動する
        if (Platform == GamePlatform.Epic && !string.IsNullOrEmpty(EpicAppName))
            Open($"com.epicgames.launcher://apps/{EpicAppName}?action=launch&silent=true");
        else if (Platform == GamePlatform.Steam && Path.IndexOf("steamapps", StringComparison.OrdinalIgnoreCase) >= 0)
            Open($"steam://rungameid/{SteamAppId}");
        else
            Process.Start(new ProcessStartInfo(ExePath) { WorkingDirectory = Path, UseShellExecute = true });
    }

    public static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    public override string ToString() => Label;
}

// Steam (ライブラリの全フォルダ)・Epic (ランチャーのマニフェスト)・自分で足したフォルダを探す
public static class GameDetector
{
    public static List<Game> Detect()
    {
        var found = new List<Game>();
        try { found.AddRange(Steam()); } catch { }
        try { found.AddRange(Epic()); } catch { }
        foreach (string dir in Settings.Current.ExtraFolders.ToList())
        {
            if (!File.Exists(Path.Combine(dir, "Among Us.exe"))) continue;
            found.Add(new Game(dir, GuessPlatform(dir), FindEpicAppName(dir)));
        }
        return found.GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    private static IEnumerable<Game> Steam()
    {
        string root = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string
                      ?? Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Valve\Steam", "SteamPath", null) as string;
        if (root == null || !Directory.Exists(root)) yield break;
        var libs = new List<string> { root };
        string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        foreach (string lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string dir = Path.Combine(lib, "steamapps", "common", "Among Us");
            if (File.Exists(Path.Combine(dir, "Among Us.exe"))) yield return new Game(dir, GamePlatform.Steam);
        }
    }

    private static IEnumerable<Game> Epic()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        var json = new JavaScriptSerializer();
        foreach (string item in Directory.GetFiles(dir, "*.item"))
        {
            Game g = null;
            try
            {
                var d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(item));
                string exe = d.TryGetValue("LaunchExecutable", out var e) ? e as string : null;
                string name = d.TryGetValue("DisplayName", out var n) ? n as string : null;
                if (exe != "Among Us.exe" && name != "Among Us") continue;
                string loc = d.TryGetValue("InstallLocation", out var l) ? l as string : null;
                string app = d.TryGetValue("AppName", out var a) ? a as string : null;
                string ns = d.TryGetValue("CatalogNamespace", out var c) ? c as string : null;
                string cat = d.TryGetValue("CatalogItemId", out var ci) ? ci as string : null;
                string launch = ns != null && cat != null && app != null ? $"{ns}%3A{cat}%3A{app}" : app;
                if (loc != null && File.Exists(Path.Combine(loc, "Among Us.exe"))) g = new Game(loc, GamePlatform.Epic, launch);
            }
            catch { }
            if (g != null) yield return g;
        }
    }

    public static GamePlatform GuessPlatform(string dir)
    {
        if (Directory.Exists(Path.Combine(dir, ".egstore")) || dir.IndexOf("Epic Games", StringComparison.OrdinalIgnoreCase) >= 0) return GamePlatform.Epic;
        if (File.Exists(Path.Combine(dir, "steam_appid.txt")) || dir.IndexOf("steamapps", StringComparison.OrdinalIgnoreCase) >= 0) return GamePlatform.Steam;
        return GamePlatform.Manual;
    }

    public static string FindEpicAppName(string dir)
    {
        try
        {
            string full = Path.GetFullPath(dir).TrimEnd('\\');
            return Epic().FirstOrDefault(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase))?.EpicAppName;
        }
        catch { return null; }
    }
}
