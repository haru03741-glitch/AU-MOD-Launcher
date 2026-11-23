using System;
using System.Threading.Tasks;
using System.Windows;
using MrpLauncher.Core;

namespace MrpLauncher.UI;

// セットアップの窓。MrpLauncherSetup.exe で開くと「入れる」、--self-uninstall で開くと「消す」
public partial class SetupWindow : Window
{
    private readonly bool _uninstall;
    private bool _done;
    private bool _working;

    public int ExitCode { get; private set; } = 1;

    public SetupWindow(bool uninstall)
    {
        InitializeComponent();
        _uninstall = uninstall;
        DirText.Text = SelfSetup.Dir;
        Footer.Text = "v" + SelfSetup.Version;
        if (uninstall)
        {
            Title = "AU MOD Launcher を消す";
            Subtitle.Text = "この PC から消します";
            WelcomeTitle.Text = "AU MOD Launcher をこの PC から消しますか？";
            WelcomeText.Text = "ランチャーと、スタートメニュー・デスクトップのショートカットを消します。\nゲームのフォルダにしまってある MOD と、その設定はそのまま残ります。";
            OptDesktop.Content = "ランチャーの設定 (足したフォルダや GitHub の MOD など) も消す";
            OptDesktop.IsChecked = false;
            OptOpen.Visibility = Visibility.Collapsed;
            BtnMainText.Text = "消す";
            BtnMainIcon.Text = "";
            BtnMain.Style = (Style)FindResource("Danger");
            BtnMain.Padding = new Thickness(22, 11, 22, 11);
            return;
        }

        string have = SelfSetup.InstalledVersion;
        Subtitle.Text = "いろんな MOD を入れて、切り替えて遊ぶ";
        if (have == null)
        {
            WelcomeTitle.Text = "この PC に AU MOD Launcher を入れます";
            WelcomeText.Text = "管理者の許可はいりません。入れた後は、スタートメニューやデスクトップから開けます。\n消す時は Windows の「設定 → アプリ」から消せます。";
            BtnMainText.Text = "インストール";
        }
        else
        {
            bool same = have == SelfSetup.Version;
            WelcomeTitle.Text = same ? $"v{have} はもう入っています" : $"v{have} → v{SelfSetup.Version} に更新します";
            WelcomeText.Text = same
                ? "もう一度入れ直せます (ショートカットを作り直したい時など)。\n入れた MOD と設定はそのまま残ります。"
                : "入れた MOD と設定はそのまま残ります。\n開いているランチャーは、いったん閉じます。";
            BtnMainText.Text = same ? "入れ直す" : "更新する";
            BtnMainIcon.Text = "";
        }
    }

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (_done)
        {
            if (!_uninstall && OptOpen.IsChecked == true)
                try { SelfSetup.OpenInstalled(); }
                catch { }
            Close();
            return;
        }
        if (_working) return;
        _working = true;
        PageWelcome.Visibility = Visibility.Collapsed;
        PageWork.Visibility = Visibility.Visible;
        BtnMain.IsEnabled = BtnCancel.IsEnabled = BtnClose.IsEnabled = false;
        WorkTitle.Text = _uninstall ? "消しています…" : "入れています…";
        bool desktop = OptDesktop.IsChecked == true;
        try
        {
            if (_uninstall)
            {
                Bar.IsIndeterminate = true;
                WorkText.Text = "ショートカットと登録を消しています";
                await Task.Run(() => SelfSetup.Uninstall(desktop));
                await Task.Delay(400);
            }
            else
            {
                await Task.Run(() => SelfSetup.Install(desktop, (f, m) => Dispatcher.Invoke(() =>
                {
                    Bar.Value = f;
                    WorkText.Text = m;
                })));
                await Task.Delay(300);
            }
            ExitCode = 0;
            ShowDone(true, null);
        }
        catch (Exception ex)
        {
            ShowDone(false, ex.Message);
        }
        finally
        {
            _working = false;
            BtnMain.IsEnabled = BtnClose.IsEnabled = true;
        }
    }

    private void ShowDone(bool ok, string error)
    {
        _done = true;
        PageWork.Visibility = Visibility.Collapsed;
        PageDone.Visibility = Visibility.Visible;
        BtnCancel.Visibility = Visibility.Collapsed;
        BtnMain.Style = (Style)FindResource("Primary");
        BtnMainIcon.Text = "";
        if (!ok)
        {
            DoneIcon.Text = "";
            DoneIcon.Foreground = (System.Windows.Media.Brush)FindResource("Red");
            DoneTitle.Text = "うまくいきませんでした";
            DoneText.Text = error + "\n\nランチャーが開いていれば閉じてから、もう一度どうぞ。";
            BtnMainText.Text = "閉じる";
            return;
        }
        if (_uninstall)
        {
            DoneTitle.Text = "消しました";
            DoneText.Text = "AU MOD Launcher をこの PC から消しました。\nゲームのフォルダの AUModLauncher にしまってある MOD は残っています (要らなければ消してください)。";
            BtnMainText.Text = "閉じる";
        }
        else
        {
            DoneTitle.Text = "入れ終わりました！";
            DoneText.Text = "スタートメニュー" + (OptDesktop.IsChecked == true ? "とデスクトップ" : "") + "の「AU MOD Launcher」から開けます。\nこのセットアップのファイルは、もう消しても大丈夫です。";
            BtnMainText.Text = OptOpen.IsChecked == true ? "開く" : "閉じる";
            if (OptOpen.IsChecked != true) BtnMainIcon.Text = "";
            else BtnMainIcon.Text = "";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_working) Close();
    }
}
