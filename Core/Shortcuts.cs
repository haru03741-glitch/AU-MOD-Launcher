using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MrpLauncher.Core;

// デスクトップに「Among Us (MOD の名前)」を置く。開くとランチャーが MOD を読み込んで起動する (窓は出さない)
public static class Shortcuts
{
    public static string Create(string id, string name, Game game)
    {
        string exe = Process.GetCurrentProcess().MainModule.FileName;
        string safe = new string(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"Among Us ({safe}).lnk");
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new LauncherException("ショートカットを作れませんでした。");
        dynamic shell = Activator.CreateInstance(type);
        dynamic lnk = shell.CreateShortcut(path);
        lnk.TargetPath = exe;
        lnk.Arguments = $"--play {id} --game \"{game.Path}\"";
        lnk.WorkingDirectory = Path.GetDirectoryName(exe);
        lnk.IconLocation = game.ExePath + ",0";
        lnk.Description = $"{name} を読み込んで Among Us を起動する";
        lnk.Save();
        return path;
    }

    // --play <id> [--game <フォルダ>] : 窓を出さずに MOD を読み込んで起動する。困った時だけ知らせる (戻り値がその文)
    public static string Play(string[] args)
    {
        int i = Array.IndexOf(args, "--play");
        string id = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        int g = Array.IndexOf(args, "--game");
        string dir = g >= 0 && g + 1 < args.Length ? args[g + 1] : Settings.Current.LastGame;
        if (id == null) return "起動する MOD が指定されていません。";
        var game = GameDetector.Detect().FirstOrDefault(x => x.Path.Equals(dir?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (game == null) return "Among Us のフォルダが見つかりません: " + dir;
        try
        {
            var store = new ModStore(game);
            store.Load(id, null);
            game.Launch();
            store.MarkPlayed(id);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
