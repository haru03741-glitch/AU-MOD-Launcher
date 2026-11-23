using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using MrpLauncher.Core;

namespace MrpLauncher.UI;

// ランチャーと同じ見た目の小さな窓 (確認・知らせ・文字の入力・版の選択)
public static class Dialogs
{
    private static (Window w, StackPanel body, StackPanel buttons) Make(Window owner, string title, string message, double width = 460)
    {
        var w = new Window
        {
            Owner = owner,
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Application.Current.FindResource("Card"),
            Foreground = (Brush)Application.Current.FindResource("Text"),
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont"),
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
            BorderThickness = new Thickness(1),
            ShowInTaskbar = false,
        };
        WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = 30, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0) });
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("H2") });
        if (!string.IsNullOrEmpty(message))
            root.Children.Add(new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 14), LineHeight = 20 });
        var body = new StackPanel();
        root.Children.Add(body);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        root.Children.Add(buttons);
        w.Content = root;
        return (w, body, buttons);
    }

    private static Button Btn(string text, bool primary, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), MinWidth = 90 };
        if (primary)
        {
            b.Style = (Style)Application.Current.FindResource("Primary");
            b.FontSize = 13;
            b.Padding = new Thickness(16, 9, 16, 9);
        }
        b.Click += click;
        return b;
    }

    public static void Message(Window owner, string title, string message)
    {
        var (w, _, buttons) = Make(owner, title, message);
        buttons.Children.Add(Btn("OK", true, (_, _) => w.Close()));
        w.ShowDialog();
    }

    public static bool Confirm(Window owner, string title, string message, string yes = "はい", string no = "やめる")
    {
        var (w, _, buttons) = Make(owner, title, message);
        bool ok = false;
        buttons.Children.Add(Btn(no, false, (_, _) => w.Close()));
        buttons.Children.Add(Btn(yes, true, (_, _) => { ok = true; w.Close(); }));
        w.ShowDialog();
        return ok;
    }

    public static string Input(Window owner, string title, string message)
    {
        var (w, body, buttons) = Make(owner, title, message, 520);
        var box = new TextBox { Height = 32, Padding = new Thickness(6, 5, 6, 5), FontSize = 13 };
        body.Children.Add(box);
        string result = null;
        buttons.Children.Add(Btn("やめる", false, (_, _) => w.Close()));
        var ok = Btn("足す", true, (_, _) => { result = box.Text; w.Close(); });
        ok.IsDefault = true;
        buttons.Children.Add(ok);
        w.Loaded += (_, _) => box.Focus();
        w.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    // 更新内容 (リリースの説明文)。true ならページを開く
    public static bool Notes(Window owner, string title, string notes)
    {
        var (w, body, buttons) = Make(owner, title, null, 640);
        var box = new TextBox
        {
            Text = notes.Replace("\r\n", "\n").Replace("\n", "\r\n"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 380,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10), FontSize = 12.5,
            Background = (Brush)Application.Current.FindResource("Bg"), Foreground = (Brush)Application.Current.FindResource("Text"),
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
        };
        body.Children.Add(box);
        bool open = false;
        buttons.Children.Add(Btn("GitHub で見る", false, (_, _) => { open = true; w.Close(); }));
        buttons.Children.Add(Btn("閉じる", true, (_, _) => w.Close()));
        w.ShowDialog();
        return open;
    }

    private static TextBox TextArea(bool readOnly, double height) => new()
    {
        IsReadOnly = readOnly, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, Height = height,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        Padding = new Thickness(8), FontSize = 12, FontFamily = new FontFamily("Consolas, MS Gothic"),
        Background = (Brush)Application.Current.FindResource("Bg"), Foreground = (Brush)Application.Current.FindResource("Text"),
        BorderBrush = (Brush)Application.Current.FindResource("Line"), CaretBrush = (Brush)Application.Current.FindResource("Accent"),
    };

    private static CheckBox Switch(string text, bool on) => new()
    {
        Content = text, IsChecked = on, Style = (Style)Application.Current.FindResource("Switch"), Margin = new Thickness(0, 0, 0, 10),
    };

    // ログを見る。エラーと警告だけにも絞れる
    public static void Log(Window owner, string title, string path)
    {
        var (w, body, buttons) = Make(owner, title, path, 860);
        string all;
        try
        {
            using var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
            using var sr = new System.IO.StreamReader(fs);
            all = sr.ReadToEnd();
        }
        catch (System.Exception ex) { all = "読めませんでした: " + ex.Message; }
        var lines = all.Replace("\r\n", "\n").Split('\n');
        int errors = lines.Count(l => IsBad(l));
        var only = Switch($"エラーと警告だけ ({errors} 行)", false);
        var box = TextArea(true, 440);
        void Fill()
        {
            box.Text = only.IsChecked == true ? string.Join("\r\n", lines.Where(IsBad)) : string.Join("\r\n", lines);
            box.ScrollToEnd();
        }
        only.Click += (_, _) => Fill();
        body.Children.Add(only);
        body.Children.Add(box);
        Fill();
        buttons.Children.Add(Btn("コピー", false, (_, _) => { try { Clipboard.SetText(box.Text); } catch { } }));
        buttons.Children.Add(Btn("メモ帳で開く", false, (_, _) => Game.Open(path)));
        buttons.Children.Add(Btn("閉じる", true, (_, _) => w.Close()));
        w.ShowDialog();
    }

    private static bool IsBad(string l) =>
        l.IndexOf("[Error", System.StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("[Fatal", System.StringComparison.OrdinalIgnoreCase) >= 0
        || l.IndexOf("[Warning", System.StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("Exception", System.StringComparison.Ordinal) >= 0;

    // プラグインのオン/オフ。変えた物を (名前, オンか) で返す
    public static List<(string name, bool on)> Plugins(Window owner, string modName, List<ModStore.PluginFile> list)
    {
        var (w, body, buttons) = Make(owner, $"{modName} のプラグイン", "切ったプラグインは読み込まれません (消えはしません)。MOD の本体は切れません。調子が悪い時に 1 つずつ切って確かめられます。", 560);
        var panel = new StackPanel();
        var boxes = new List<(CheckBox cb, ModStore.PluginFile f)>();
        foreach (var f in list)
        {
            var cb = Switch($"{f.Name}  ({ModStore.Size(f.Size)}){(f.Main ? "  — 本体" : "")}", f.Enabled);
            cb.IsEnabled = !f.Main;
            boxes.Add((cb, f));
            panel.Children.Add(cb);
        }
        if (list.Count == 0) panel.Children.Add(new TextBlock { Text = "プラグインがありません。" });
        body.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var result = new List<(string, bool)>();
        buttons.Children.Add(Btn("やめる", false, (_, _) => w.Close()));
        buttons.Children.Add(Btn("これにする", true, (_, _) =>
        {
            foreach (var (cb, f) in boxes)
                if ((cb.IsChecked == true) != f.Enabled) result.Add((f.Name, cb.IsChecked == true));
            w.Close();
        }));
        w.ShowDialog();
        return result;
    }

    // 設定ファイルを直す
    public static void EditConfig(Window owner, string modName, List<string> files, System.Func<string, string> read, System.Action<string, string> write)
    {
        var (w, body, buttons) = Make(owner, $"{modName} の設定ファイル", "保存すると、前の物は自動でバックアップに残ります。ゲームを起動している間は、ゲームが上書きすることがあります。", 860);
        var pick = new ComboBox { Margin = new Thickness(0, 0, 0, 8), FontSize = 13 };
        foreach (string f in files) pick.Items.Add(f);
        var box = TextArea(false, 420);
        var find = new TextBox { Width = 220, Height = 28, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8), ToolTip = "探す (Enter で次へ)" };
        string current = null, loaded = null;
        void Load()
        {
            current = pick.SelectedItem as string;
            try { box.Text = loaded = current == null ? "" : read(current); }
            catch (System.Exception ex) { box.Text = loaded = "読めませんでした: " + ex.Message; }
        }
        bool Save()
        {
            if (current == null || box.Text == loaded) return true;
            try { write(current, box.Text); loaded = box.Text; return true; }
            catch (System.Exception ex) { Message(w, "保存できませんでした", ex.Message); return false; }
        }
        pick.SelectionChanged += (_, _) =>
        {
            if (current != null && box.Text != loaded && Confirm(w, "保存しますか？", $"{current} を変えています。保存してから切り替えますか？")) Save();
            Load();
        };
        find.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter || find.Text.Length == 0) return;
            int at = box.Text.IndexOf(find.Text, box.SelectionStart + box.SelectionLength, System.StringComparison.OrdinalIgnoreCase);
            if (at < 0) at = box.Text.IndexOf(find.Text, System.StringComparison.OrdinalIgnoreCase);
            if (at < 0) return;
            box.Focus();
            box.Select(at, find.Text.Length);
            box.ScrollToLine(box.GetLineIndexFromCharacterIndex(at));
        };
        var top = new DockPanel();
        DockPanel.SetDock(find, Dock.Right);
        top.Children.Add(find);
        pick.Margin = new Thickness(0, 0, 8, 8);
        top.Children.Add(pick);
        body.Children.Add(top);
        body.Children.Add(box);
        if (files.Count > 0) pick.SelectedIndex = 0;
        else box.Text = "設定ファイルがまだありません (一度遊ぶと作られます)。";
        buttons.Children.Add(Btn("閉じる", false, (_, _) =>
        {
            if (current != null && box.Text != loaded && Confirm(w, "保存しますか？", "変えたところを保存しますか？") && !Save()) return;
            w.Close();
        }));
        buttons.Children.Add(Btn("保存", true, (_, _) => Save()));
        w.ShowDialog();
    }

    // 一覧から 1 つ選ぶ (無ければ null)
    public static string Pick(Window owner, string title, string message, List<string> items, string okText)
    {
        var (w, body, buttons) = Make(owner, title, message, 520);
        var lb = new ListBox { Height = 260, Style = (Style)Application.Current.FindResource("GameList") };
        foreach (string s in items) lb.Items.Add(s);
        if (items.Count > 0) lb.SelectedIndex = 0;
        body.Children.Add(lb);
        string result = null;
        buttons.Children.Add(Btn("やめる", false, (_, _) => w.Close()));
        buttons.Children.Add(Btn(okText, true, (_, _) => { result = lb.SelectedItem as string; w.Close(); }));
        lb.MouseDoubleClick += (_, _) => { result = lb.SelectedItem as string; w.Close(); };
        w.ShowDialog();
        return result;
    }

    public static string Input(Window owner, string title, string message, string okText)
    {
        var (w, body, buttons) = Make(owner, title, message, 480);
        var box = new TextBox { Height = 32, Padding = new Thickness(6, 5, 6, 5), FontSize = 13 };
        body.Children.Add(box);
        string result = null;
        buttons.Children.Add(Btn("やめる", false, (_, _) => w.Close()));
        var ok = Btn(okText, true, (_, _) => { result = box.Text; w.Close(); });
        ok.IsDefault = true;
        buttons.Children.Add(ok);
        w.Loaded += (_, _) => box.Focus();
        w.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    public static Release PickRelease(Window owner, string name, List<Release> list, GamePlatform platform, ModInfo mod)
    {
        var (w, body, buttons) = Make(owner, $"{name} の版を選ぶ", "入れたい版を選んでください。今入っている物は入れ替わります (設定は引き継ぎます)。", 560);
        var lb = new ListBox { Height = 300, Style = (Style)Application.Current.FindResource("GameList") };
        foreach (var r in list)
        {
            var asset = GitHub.PickAsset(r, platform, mod);
            var sp = new StackPanel { Tag = r };
            sp.Children.Add(new TextBlock { Text = r.Tag + (r.Prerelease ? "  (試験版)" : ""), FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = $"{r.Published.ToLocalTime():yyyy/MM/dd}  ·  {asset?.Name}", Style = (Style)Application.Current.FindResource("Hint") });
            lb.Items.Add(sp);
        }
        lb.SelectedIndex = 0;
        body.Children.Add(lb);
        Release result = null;
        buttons.Children.Add(Btn("やめる", false, (_, _) => w.Close()));
        buttons.Children.Add(Btn("この版を入れる", true, (_, _) => { result = (lb.SelectedItem as StackPanel)?.Tag as Release; w.Close(); }));
        lb.MouseDoubleClick += (_, _) => { result = (lb.SelectedItem as StackPanel)?.Tag as Release; w.Close(); };
        w.ShowDialog();
        return result;
    }
}
