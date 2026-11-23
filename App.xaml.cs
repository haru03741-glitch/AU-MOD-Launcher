using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MrpLauncher.Core;

namespace MrpLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnError;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => WriteError(a.ExceptionObject as Exception);
        // デスクトップのショートカットから (--play <id>)。窓は出さず、困った時だけ知らせる
        if (Array.IndexOf(e.Args, "--play") >= 0)
        {
            string msg = Shortcuts.Play(e.Args);
            if (msg != null) MessageBox.Show(msg, Core.SelfSetup.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(msg == null ? 0 : 1);
            return;
        }
        bool quiet = Array.IndexOf(e.Args, "--quiet") >= 0;
        // Windows の「アプリ」から消す時 (--self-uninstall)
        if (SelfSetup.WantsUninstall(e.Args))
        {
            if (quiet) { SelfSetup.Uninstall(false); Shutdown(0); return; }
            RunSetupWindow(true);
            return;
        }
        // MrpLauncherSetup.exe (名前に Setup が入っている) か --setup: この PC へ入れる
        if (SelfSetup.Wants(e.Args))
        {
            if (quiet)
            {
                try { SelfSetup.Install(true, (_, _) => { }); Shutdown(0); }
                catch { Shutdown(1); }
                return;
            }
            RunSetupWindow(false);
            return;
        }
        // 自動更新で開き直した時は、前の版を片付ける
        if (Array.IndexOf(e.Args, "--updated") >= 0) SelfUpdate.CleanUp();
        SelfSetup.RefreshEntry();
        var w = new UI.MainWindow();
        MainWindow = w;
        w.Show();
    }

    private void RunSetupWindow(bool uninstall)
    {
        var w = new UI.SetupWindow(uninstall);
        MainWindow = w;
        w.Closed += (_, _) => Shutdown(w.ExitCode);
        w.Show();
    }

    // 思わぬエラーは %AppData%\MrpLauncher\error.log に残し、画面は落とさない
    private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        WriteError(e.Exception);
        MessageBox.Show(e.Exception.Message, Core.SelfSetup.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static void WriteError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
