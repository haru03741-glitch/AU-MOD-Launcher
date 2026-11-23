using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace MrpLauncher.Core;

// インストール式: 同じ exe を AUModLauncherSetup.exe の名前で配る (または --setup)。
// 動かすと自分を %LOCALAPPDATA%\Programs\AUModLauncher へ写し、スタートメニューとデスクトップにショートカットを作り、
// Windows の「アプリ」(インストールされているアプリ) に載せる。管理者は要らない (利用者ごと)。
// 消す時は「アプリ」からか --self-uninstall。ゲームのフォルダにしまってある MOD と設定はそのまま残す
public static class SelfSetup
{
    public const string AppName = "AU MOD Launcher";
    private const string ExeName = "AUModLauncher.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AUModLauncher";
    // 前の名前 (MRP Launcher) の時の場所。入れる時に片付けて、こちらへ移す
    private const string OldName = "MRP Launcher";
    private const string OldUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MrpLauncher";
    private static string OldDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MrpLauncher");
    private static string OldExe => Path.Combine(OldDir, "MrpLauncher.exe");

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AUModLauncher");
    public static string InstalledExe => Path.Combine(Dir, ExeName);
    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

    private static string SelfPath => Process.GetCurrentProcess().MainModule.FileName;
    public static string Version => typeof(SelfSetup).Assembly.GetName().Version.ToString(3);
    public static bool IsInstalledCopy => string.Equals(Path.GetFullPath(SelfPath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    // この起動はインストール式として動くか (名前に Setup が入っている・--setup)
    public static bool Wants(string[] args) =>
        Array.IndexOf(args, "--setup") >= 0
        || Path.GetFileNameWithoutExtension(SelfPath).IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 && !IsInstalledCopy;

    public static bool WantsUninstall(string[] args) => Array.IndexOf(args, "--self-uninstall") >= 0;

    // 前に入れた版 (無ければ null)
    public static string InstalledVersion
    {
        get
        {
            try
            {
                if (!File.Exists(InstalledExe)) return null;
                var v = FileVersionInfo.GetVersionInfo(InstalledExe);
                return $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}";
            }
            catch { return null; }
        }
    }

    public delegate void Step(double fraction, string message);

    // 入れる。開いている前の版は閉じてもらう (exe を置き換えられない)
    public static void Install(bool desktop, Step step)
    {
        step(0.1, "前の版が開いていれば閉じています");
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            try
            {
                if (p.Id == Process.GetCurrentProcess().Id) continue;
                if (!string.Equals(p.MainModule.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase)) continue;
                p.CloseMainWindow();
                if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
        }

        step(0.35, "ファイルを写しています");
        Directory.CreateDirectory(Dir);
        string tmp = InstalledExe + ".new";
        File.Copy(SelfPath, tmp, true);
        if (File.Exists(InstalledExe)) File.Delete(InstalledExe);
        File.Move(tmp, InstalledExe);

        step(0.6, "スタートメニューにショートカットを作っています");
        Link(StartMenuLink, InstalledExe);
        if (desktop)
        {
            step(0.75, "デスクトップにショートカットを作っています");
            Link(DesktopLink, InstalledExe);
        }
        else TryDelete(DesktopLink);

        step(0.9, "Windows の「アプリ」に登録しています");
        WriteUninstallEntry();
        RemoveOldName();
        step(1, "入れ終わりました");
    }

    // 前の名前 (MRP Launcher) で入れてあれば片付ける。MOD ごとのショートカットは新しい方を指すように直す
    private static void RemoveOldName()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("MrpLauncher"))
                try { if (string.Equals(p.MainModule.FileName, OldExe, StringComparison.OrdinalIgnoreCase)) { p.CloseMainWindow(); if (!p.WaitForExit(5000)) p.Kill(); } }
                catch { }
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldName + ".lnk"));
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string oldDesk = Path.Combine(desk, OldName + ".lnk");
            if (File.Exists(oldDesk)) { TryDelete(oldDesk); Link(DesktopLink, InstalledExe); }
            foreach (string lnk in Directory.GetFiles(desk, "Among Us (*).lnk"))
                if (LinkTarget(lnk) is string t && t.Equals(OldExe, StringComparison.OrdinalIgnoreCase)) Retarget(lnk, InstalledExe);
            Registry.CurrentUser.DeleteSubKeyTree(OldUninstallKey, false);
            if (Directory.Exists(OldDir)) Directory.Delete(OldDir, true);
        }
        catch { }
    }

    private static void Retarget(string path, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type);
        try
        {
            dynamic lnk = shell.CreateShortcut(path);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = Path.GetDirectoryName(target);
            lnk.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    public static void OpenInstalled() => Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = Dir });

    // 入れてある方が開いた時、「アプリ」の版を今の版に合わせる
    public static void RefreshEntry()
    {
        try
        {
            if (!IsInstalledCopy) return;
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            if (key == null || key.GetValue("DisplayVersion") as string == Version) return;
            WriteUninstallEntry();
        }
        catch { }
    }

    private static void WriteUninstallEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        if (key == null) return;
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "haru");
        key.SetValue("DisplayIcon", $"\"{InstalledExe}\",0");
        key.SetValue("InstallLocation", Dir);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --self-uninstall");
        key.SetValue("QuietUninstallString", $"\"{InstalledExe}\" --self-uninstall --quiet");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        try { key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord); }
        catch { }
    }

    // 消す: ショートカット (MOD ごとの物も)・「アプリ」の項目・入れたフォルダ。removeSettings でランチャーの設定も
    public static void Uninstall(bool removeSettings)
    {
        TryDelete(StartMenuLink);
        TryDelete(DesktopLink);
        // 「Among Us (MOD の名前)」のショートカットも、このランチャーを指している物は消す
        try
        {
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            foreach (string lnk in Directory.GetFiles(desk, "Among Us (*).lnk"))
                if (LinkTarget(lnk) is string t && t.Equals(InstalledExe, StringComparison.OrdinalIgnoreCase)) TryDelete(lnk);
        }
        catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); }
        catch { }
        if (removeSettings)
            try { Directory.Delete(Settings.Dir, true); }
            catch { }
        // 動いている自分は消せないので、閉じた後に cmd で消す
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{Dir}\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    private static string LinkTarget(string path)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return null;
        dynamic shell = Activator.CreateInstance(type);
        try { return shell.CreateShortcut(path).TargetPath as string; }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    // .lnk を作る (Windows の WScript.Shell を借りる)
    private static void Link(string path, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return;
        dynamic shell = Activator.CreateInstance(type);
        try
        {
            dynamic lnk = shell.CreateShortcut(path);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = Path.GetDirectoryName(target);
            lnk.IconLocation = target + ",0";
            lnk.Description = "いろんな Among Us の MOD を入れて、切り替えて遊ぶ";
            lnk.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}
