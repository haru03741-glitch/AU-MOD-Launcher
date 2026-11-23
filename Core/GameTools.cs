using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace MrpLauncher.Core;

// MOD に関係なく使える道具 (Among Us 本体の設定の保存・ファイルの確認など)
public static class GameTools
{
    // Among Us 本体の設定 (名前・音量・サーバーなど) とログがある場所
    public static string UserDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Innersloth", "Among Us");
    public static string GameLog => Path.Combine(UserDataDir, "Player.log");
    private static string BackupDir => Path.Combine(Settings.Dir, "gamecfg");

    public sealed class CfgBackup
    {
        public string File;
        public DateTime Date;
        public long Size;
        public string Label => $"{Date:yyyy/MM/dd HH:mm}  ({ModStore.Size(Size)})";
    }

    public static List<CfgBackup> Backups()
    {
        if (!Directory.Exists(BackupDir)) return new List<CfgBackup>();
        return Directory.GetFiles(BackupDir, "*.zip")
            .Select(f => new CfgBackup { File = f, Date = File.GetLastWriteTime(f), Size = new FileInfo(f).Length })
            .OrderByDescending(b => b.Date).ToList();
    }

    // ログ (大きい・作り直される) は入れない。最近の 10 個だけ残す
    public static CfgBackup Backup()
    {
        if (!Directory.Exists(UserDataDir)) throw new LauncherException("Among Us 本体の設定がまだありません (一度起動すると作られます)。");
        Directory.CreateDirectory(BackupDir);
        string file = Path.Combine(BackupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            foreach (string f in Directory.GetFiles(UserDataDir, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(UserDataDir.Length).TrimStart('\\');
                if (rel.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)) continue;
                try { zip.CreateEntryFromFile(f, rel.Replace('\\', '/')); }
                catch (IOException) { } // 使用中の物は飛ばす
            }
        foreach (var old in Backups().Skip(10)) try { File.Delete(old.File); } catch { }
        return Backups().First(b => b.File == file);
    }

    // 戻す前に今の物も保存しておく
    public static void Restore(CfgBackup b, Game game)
    {
        if (Process.GetProcessesByName("Among Us").Length > 0) throw new LauncherException("Among Us が起動しています。閉じてからもう一度どうぞ。");
        if (Directory.Exists(UserDataDir)) Backup();
        Directory.CreateDirectory(UserDataDir);
        string full = Path.GetFullPath(UserDataDir) + "\\";
        using var zip = ZipFile.OpenRead(b.File);
        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
        {
            string dest = Path.GetFullPath(Path.Combine(UserDataDir, e.FullName.Replace('/', '\\')));
            if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            e.ExtractToFile(dest, true);
        }
    }

    public static long UserDataSize => ModStore.DirSize(UserDataDir);

    // Steam にゲームのファイルを確かめてもらう (壊れた物だけ落とし直す。MOD の物は消えない)
    public static void Verify(Game game)
    {
        if (game.Platform != GamePlatform.Steam) throw new LauncherException("ファイルの確認は Steam 版だけです。Epic Games は、ランチャーのライブラリで Among Us の ⋯ →「管理」→「確認」からどうぞ。");
        Process.Start(new ProcessStartInfo("steam://validate/945360") { UseShellExecute = true });
    }

    public static string Minutes(int m) => m < 60 ? $"{m} 分" : $"{m / 60} 時間 {m % 60} 分";
}
