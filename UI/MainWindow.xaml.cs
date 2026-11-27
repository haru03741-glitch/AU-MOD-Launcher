using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MrpLauncher.Core;
using WinForms = System.Windows.Forms;

namespace MrpLauncher.UI;

public partial class MainWindow : Window
{
    private readonly List<ModVm> _all = new();                 // 全部の MOD (絞り込む前)
    private readonly ObservableCollection<ModVm> _shown = new(); // ホームに出ている物
    private List<Game> _games = new();
    private ModStore _store;
    private bool _busy;
    private bool _autoDone;

    public MainWindow()
    {
        InitializeComponent();
        // 一覧は「入っている MOD」「入れられる MOD」に分けて見せる
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(_shown);
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ModVm.Group)));
        ModList.ItemsSource = view;
        SideVersion.Text = "v" + typeof(MainWindow).Assembly.GetName().Version.ToString(3);
        SetClose.IsChecked = Settings.Current.CloseAfterLaunch;
        SetPre.IsChecked = Settings.Current.AllowPrerelease;
        SetAuto.IsChecked = Settings.Current.AutoUpdate;
        SetSelfAuto.IsChecked = Settings.Current.SelfAutoUpdate;
        SelfUpdateInfo.Text = $"今の版: v{SelfSetup.Version}";
        ShowSetupInfo();
        Loaded += async (_, _) =>
        {
            LoadGames();
            // wiki の一覧で、開発が終わった (サ終した) MOD を調べる。変わっていれば並べ直す
            _ = CheckSelf(Settings.Current.SelfAutoUpdate);
            var wiki = WikiStatus.Refresh();
            await CheckLatest(false);
            if (await wiki) RefreshState();
        };
    }

    // ---- ランチャー自身の更新 ----

    private bool _selfUpdating;

    // ask: 新しい版が見つかったら「アップデートしますか？」と聞く
    private async Task CheckSelf(bool ask)
    {
        SelfUpdate.Found f;
        try { f = await SelfUpdate.Check(); }
        catch { f = null; }
        if (f == null)
        {
            SelfUpdateInfo.Text = $"今の版: v{SelfSetup.Version}  ·  最新です ({DateTime.Now:HH:mm} に確かめました)";
            return;
        }
        SelfUpdateInfo.Text = $"今の版: v{SelfSetup.Version}  ·  新しい版 v{f.Version.ToString(3)} があります";
        if (!ask) return;
        // MOD を入れている最中なら、終わるまで待ってから聞く
        while (_busy) await Task.Delay(1000);
        await AskSelf(f);
    }

    private async Task AskSelf(SelfUpdate.Found f)
    {
        if (_selfUpdating) return;
        string msg = $"ランチャーの新しい版 v{f.Version.ToString(3)} が出ています (今は v{SelfSetup.Version})。\nアップデートしますか？\n\n入れた MOD と設定はそのままです。すぐに開き直します。";
        string notes = SelfNotes(f.Notes);
        if (notes != null) msg += "\n\n── この版の中身 ──\n" + notes;
        if (Dialogs.Confirm(this, "アップデート", msg, "アップデートする", "あとで"))
            await ApplySelf(f);
        else
            SetStatus($"ランチャーの新しい版 v{f.Version.ToString(3)} があります。設定の「今すぐ確かめる」からいつでも入れられます");
    }

    // リリースの説明から「この版の中身」の所だけ取り出す (無ければ全体を短くして)
    private static string SelfNotes(string notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;
        var lines = notes.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();
        int at = lines.FindIndex(l => l.StartsWith("#") && l.Contains("中身"));
        var pick = (at >= 0 ? lines.Skip(at + 1).TakeWhile(l => !l.StartsWith("#")) : lines.Where(l => !l.StartsWith("#")))
            .Where(l => l.Length > 0).Take(12).Select(l => l.StartsWith("- ") ? "・" + l.Substring(2) : l).ToList();
        return pick.Count == 0 ? null : string.Join("\n", pick);
    }

    private async Task ApplySelf(SelfUpdate.Found f)
    {
        if (_selfUpdating) return;
        _selfUpdating = true;
        SetEnabled(false);
        Progress.Visibility = Visibility.Visible;
        try
        {
            SetStatus($"ランチャーを v{f.Version.ToString(3)} に更新しています…");
            if (await SelfUpdate.Apply(f, p => Dispatcher.Invoke(() => Progress.Value = p)))
            {
                Application.Current.Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            SetStatus("ランチャーを更新できませんでした: " + ex.Message);
        }
        Progress.Visibility = Visibility.Hidden;
        SetEnabled(true);
        _selfUpdating = false;
    }

    private async void SelfUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        BtnSelfUpdate.IsEnabled = false;
        SelfUpdateInfo.Text = "確かめています…";
        SelfUpdate.Found f = null;
        try { f = await SelfUpdate.Check(); }
        catch { }
        BtnSelfUpdate.IsEnabled = true;
        if (f == null) { SelfUpdateInfo.Text = $"今の版: v{SelfSetup.Version}  ·  最新です"; return; }
        SelfUpdateInfo.Text = $"今の版: v{SelfSetup.Version}  ·  新しい版 v{f.Version.ToString(3)} があります";
        await AskSelf(f);
    }

    // ---- ゲームと MOD の一覧 ----

    private void LoadGames()
    {
        _games = GameDetector.Detect();
        var last = _games.FirstOrDefault(g => g.Path.Equals(Settings.Current.LastGame, StringComparison.OrdinalIgnoreCase));
        SelectGame(last ?? _games.FirstOrDefault(g => g.Platform == GamePlatform.Steam) ?? _games.FirstOrDefault());
        if (_games.Count == 0) SetStatus("Among Us が見つかりませんでした。設定の「フォルダを足す」から選んでください。");
    }

    private void SelectGame(Game g)
    {
        _store = g == null ? null : new ModStore(g);
        GameLabel.Text = g == null ? "Among Us が見つかりません" : $"{g.PlatformLabel}  ·  {g.Path}";
        if (g != null)
        {
            Settings.Current.LastGame = g.Path;
            Settings.Current.Save();
        }
        RefreshState();
    }

    private void GameBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = GameBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var g in _games)
        {
            var mi = new MenuItem { Header = $"{g.PlatformLabel}  —  {g.Path}", IsCheckable = true, IsChecked = _store?.Game.Path == g.Path, IsEnabled = !_busy };
            mi.Click += (_, _) => SelectGame(g);
            menu.Items.Add(mi);
        }
        if (_games.Count > 0) menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "フォルダを足す…" };
        add.Click += AddFolder_Click;
        menu.Items.Add(add);
        menu.IsOpen = true;
    }

    // MOD の並びと、それぞれが入っているか・読み込まれているかを作り直す
    private void RefreshState()
    {
        var hidden = new HashSet<string>(Settings.Current.HiddenMods, StringComparer.OrdinalIgnoreCase);
        var catalog = Catalog.All().Where(m => !hidden.Contains(m.Id)).ToList();
        var profiles = _store?.Profiles() ?? new List<Profile>();

        // カタログに無い MOD (zip から入れた・取り込んだ物) もカードにする
        foreach (var p in profiles.Where(p => catalog.All(m => m.Id != p.Id)))
            catalog.Add(new ModInfo
            {
                Id = p.Id, Name = p.Name, Short = p.Name, Repo = p.Repo, Dll = p.Dll == null ? null : Path.GetFileNameWithoutExtension(p.Dll),
                Author = p.Repo?.Split('/')[0] ?? "手元のファイル", Description = "手元のファイルから入れた MOD (" + (p.Asset ?? "-") + ")",
                Color = "#FF8F9BA6", Kind = ModKind.Other, Custom = true,
            });

        var old = _all.ToDictionary(v => v.Mod.Id);
        _all.Clear();
        string active = SafeActive();
        // ランチャーの外で入れた物でも、一覧の MOD なら「読み込み中」として見せる
        string foreign = active == "?" ? _store.ForeignId() : null;
        foreach (var m in catalog)
        {
            var vm = old.TryGetValue(m.Id, out var o) && o.Mod.Repo == m.Repo ? o : new ModVm(m);
            vm.Profile = profiles.FirstOrDefault(p => p.Id == m.Id);
            vm.Foreign = m.Id == foreign;
            if (vm.Foreign)
            {
                string dll = _store.GamePlugins().FirstOrDefault(m.MatchesDll);
                vm.Profile = new Profile { Id = m.Id, Name = m.Name, Tag = ModStore.DllVersion(dll == null ? null : _store.Game.P("BepInEx", "plugins", dll)), Dll = dll };
            }
            vm.Active = active == m.Id || vm.Foreign;
            _all.Add(vm);
        }
        ApplyFilter();
        RefreshHeader(active, profiles);
        RefreshUpdates();

        StoreInfo.Text = _store == null ? "-" : $"{_store.ProfilesDir}  ({profiles.Count} 個, {Size(ModStore.DirSize(_store.ProfilesDir))})";
        HiddenInfo.Text = hidden.Count == 0 ? "ありません" : string.Join(", ", Catalog.All().Where(m => hidden.Contains(m.Id)).Select(m => m.Name));
        SideStats.Text = $"入っている MOD: {_all.Count(v => v.Installed)} 個";
    }

    private void RefreshHeader(string active, List<Profile> profiles)
    {
        CurrentIconBack.Background = (Brush)FindResource("Card2");
        CurrentInitial.Text = "";
        if (_store == null)
        {
            CurrentName.Text = "ゲームが選ばれていません";
            CurrentSub.Text = "";
            CurrentNameRun.Text = CurrentName.Text;
            BtnPlayCurrent.IsEnabled = BtnUnload.IsEnabled = false;
            return;
        }
        var vm = _all.FirstOrDefault(v => v.Active);
        if (active == null)
        {
            CurrentName.Text = "素の Among Us";
            CurrentSub.Text = "MOD は入っていません。一覧で MOD を選んで「遊ぶ」を押すと、読み込んで起動します。";
            CurrentInitial.Text = "AU";
            CurrentInitial.FontSize = 20;
            CurrentInitial.Foreground = (Brush)FindResource("Sub");
            BtnUnload.IsEnabled = false;
        }
        else
        {
            var p = vm?.Profile ?? profiles.FirstOrDefault(x => x.Id == active);
            CurrentName.Text = vm?.Name ?? (active == "?" ? _store.ForeignName() : p?.Name ?? active);
            string addons = p?.Addons.Count > 0 ? "  ·  ＋" + string.Join(", ", p.Addons.Select(a => a.Name)) : "";
            CurrentSub.Text = vm?.Foreign == true || active == "?"
                ? $"版: {p?.Tag ?? "不明"}  ·  ランチャーの外で入れた物 (切り替える時に自動で保存します)"
                : $"版: {p?.Tag ?? "不明"}  ·  入れた日: {p?.Installed:yyyy/MM/dd}{addons}";
            // Among Us の方が MOD より後に更新されていたら、動かないかもしれないと知らせる
            if (p != null && active != "?" && vm?.Foreign != true && _store.GameUpdated is DateTime gu && gu > p.Installed)
                CurrentSub.Text += $"  ·  ⚠ Among Us が {gu:M/d} に更新されています (起動しない時は MOD を更新するか、キャッシュを消してください)";
            if (vm != null)
            {
                CurrentIconBack.Background = vm.AccentBrush;
                CurrentInitial.Text = vm.Initial;
                CurrentInitial.Foreground = new SolidColorBrush(Color.FromRgb(0x1B, 0x1A, 0x18));
            }
            BtnUnload.IsEnabled = !_busy;
        }
        BtnPlayCurrent.IsEnabled = !_busy;
        CurrentNameRun.Text = CurrentName.Text;
    }

    // 更新できる物 (入っている MOD と、足したマップ MOD)
    private List<(ModVm vm, string what)> Updates()
    {
        var list = new List<(ModVm, string)>();
        foreach (var v in _all.Where(v => v.HasUpdate)) list.Add((v, $"{v.Short} {v.Profile.Tag} → {v.Latest.Tag}"));
        foreach (var v in _all.Where(v => v.Installed && !v.Foreign))
            foreach (var a in v.Profile.Addons)
            {
                var addon = _all.FirstOrDefault(x => x.Mod.Id == a.Id);
                if (addon?.Latest != null && addon.Mod.Installable && ModStore.Newer(addon.Latest.Tag, a.Tag)) list.Add((v, $"{v.Short} の {a.Name} {a.Tag} → {addon.Latest.Tag}"));
            }
        return list;
    }

    private void RefreshUpdates()
    {
        var ups = Updates();
        UpdateBanner.Visibility = ups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTitle.Text = $"新しい版が {ups.Count} 個あります";
        UpdateList.Text = string.Join("  ·  ", ups.Select(u => u.what));
        UpdateCount.Visibility = ups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCountText.Text = ups.Count.ToString();
        BtnUpdateAll.IsEnabled = !_busy;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (ModList == null) return;
        string q = SearchBox.Text;
        // 開発が終わった (サ終した) MOD は出さない。ただし入れてある物は、遊んだり消したりできるように出す
        // 開発が終わった・休んでいる MOD は出さない (入れてある物だけは、遊んだり消したりできるように出す)
        IEnumerable<ModVm> list = _all.Where(v => (v.Mod.Status == ModStatus.Active && (v.Mod.Installable || v.Mod.Custom)) || v.Installed).Where(v => v.Matches(q));
        list = FilterBox.SelectedIndex switch
        {
            1 => list.Where(v => v.Installed),
            2 => list.Where(v => v.HasUpdate),
            3 => list.Where(v => v.Mod.Kind == ModKind.Host),
            4 => list.Where(v => v.Mod.Kind == ModKind.Client),
            5 => list.Where(v => v.Mod.Kind == ModKind.Map),
            6 => list.Where(v => v.Mod.Japanese && !v.Mod.Custom),
            7 => list.Where(v => v.Favorite),
            _ => list,
        };
        // 入っている物が上。その中で 使用中 → お気に入り → (並べ方) の順
        var ordered = list.OrderByDescending(v => v.Installed).ThenByDescending(v => v.Active).ThenByDescending(v => v.Favorite);
        int mode = Settings.Current.SortMode;
        ordered = mode switch
        {
            1 => ordered.ThenByDescending(v => v.Profile?.LastPlayed ?? DateTime.MinValue),
            2 => ordered.ThenByDescending(v => v.Profile?.PlayCount ?? -1),
            3 => ordered.ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => ordered.ThenByDescending(v => v.Installed).ThenBy(v => v.Mod.Status),
        };
        SortBtn.Content = "並び: " + SortNames[Math.Max(0, Math.Min(SortNames.Length - 1, mode))];
        var sorted = ordered.ToList();
        // 選んでいた MOD は、並べ直しても選んだままにする
        string keep = (ModList.SelectedItem as ModVm)?.Mod.Id ?? _selectedId;
        _shown.Clear();
        foreach (var v in sorted) _shown.Add(v);
        ModList.SelectedItem = _shown.FirstOrDefault(v => v.Mod.Id == keep) ?? _shown.FirstOrDefault();
        EmptyText.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowDetail();

    }

    private static readonly string[] SortNames = { "おすすめ", "最近遊んだ順", "よく遊ぶ順", "名前順" };

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.SortMode = (Settings.Current.SortMode + 1) % SortNames.Length;
        Settings.Current.Save();
        ApplyFilter();
    }

    private string SafeActive()
    {
        try { return _store?.Active(); }
        catch { return null; }
    }

    // 全部の MOD の最新版を GitHub に聞く (同時に聞きすぎないよう 4 つずつ)
    private async Task CheckLatest(bool force)
    {
        var targets = _all.Where(v => v.Mod.Installable).ToList();
        SetStatus("最新版を調べています…");
        using var gate = new System.Threading.SemaphoreSlim(4);
        int failed = 0;
        await Task.WhenAll(targets.Select(async v =>
        {
            await gate.WaitAsync();
            v.Checking = true;
            try
            {
                v.Latest = await GitHub.Latest(v.Mod, force);
                v.LatestError = v.Latest != null ? null
                    : (await GitHub.Releases(v.Mod.Repo)).Count == 0 ? "GitHub にリリースがありません"
                    : "GitHub のリリースに、入れられるファイル (zip / dll) がありません";
            }
            catch (Exception ex)
            {
                failed++;
                v.LatestError = ex is LauncherException ? ex.Message : "調べられませんでした";
            }
            finally
            {
                v.Checking = false;
                gate.Release();
            }
        }));
        ApplyFilter();
        RefreshUpdates();
        int updates = Updates().Count;
        SetStatus(failed > 0 ? $"最新版を調べ終わりました ({failed} 個は調べられませんでした)"
            : updates > 0 ? $"新しい版が {updates} 個あります。「全部更新」でまとめて最新にできます" : "全部の MOD を調べ終わりました");
        if (Settings.Current.AutoUpdate && !_autoDone && updates > 0)
        {
            _autoDone = true;
            await UpdateAll();
        }
    }

    // ---- カードの操作 ----

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ModVm vm || vm.Latest == null) return;
        await InstallRelease(vm, vm.Latest);
    }

    private async Task InstallRelease(ModVm vm, Release rel)
    {
        if (!NeedStore()) return;
        var store = _store;
        await Run($"{vm.Name} {rel.Tag} を入れています", async report => await store.Install(vm.Mod, rel, report));
    }

    private async void UpdateAll_Click(object sender, RoutedEventArgs e) => await UpdateAll();

    // ボタン 1 つで、入っている MOD と足したマップ MOD を全部最新にする (設定はそのまま)
    private async Task UpdateAll()
    {
        if (!NeedStore()) return;
        var store = _store;
        var mods = _all.Where(v => v.HasUpdate).Select(v => (v.Mod, v.Latest, v.Name)).ToList();
        var addons = new List<(string id, ModInfo addon, Release rel, string label)>();
        foreach (var v in _all.Where(v => v.Installed && !v.Foreign))
            foreach (var a in v.Profile.Addons)
            {
                var addon = _all.FirstOrDefault(x => x.Mod.Id == a.Id);
                if (addon?.Latest != null && addon.Mod.Installable && ModStore.Newer(addon.Latest.Tag, a.Tag)) addons.Add((v.Mod.Id, addon.Mod, addon.Latest, $"{v.Short} の {addon.Name}"));
            }
        int total = mods.Count + addons.Count;
        if (total == 0) { SetStatus("全部最新です"); return; }
        var failed = new List<string>();
        await Run("全部更新しています", async report =>
        {
            int i = 0;
            foreach (var (mod, rel, name) in mods)
            {
                int n = i++;
                try { await store.Install(mod, rel, (f, m) => report((n + f) / total, $"[{n + 1}/{total}] {m}")); }
                catch (Exception ex) { failed.Add($"{name}: {Clean(ex).Message}"); }
            }
            foreach (var (id, addon, rel, label) in addons)
            {
                int n = i++;
                try { await store.AddAddon(id, addon, rel, (f, m) => report((n + f) / total, $"[{n + 1}/{total}] {m}")); }
                catch (Exception ex) { failed.Add($"{label}: {Clean(ex).Message}"); }
            }
        });
        if (failed.Count > 0) Dialogs.Message(this, "いくつか更新できませんでした", string.Join("\n", failed));
        else SetStatus($"{total} 個を最新にしました (設定はそのままです)");
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ModVm vm || !NeedStore()) return;
        if (vm.Active) { Launch(); return; }
        var store = _store;
        await Run($"{vm.Name} を読み込んでいます", report =>
        {
            store.Load(vm.Mod.Id, report);
            return Task.CompletedTask;
        });
        if (SafeActive() == vm.Mod.Id) Launch();
    }

    private void PlayCurrent_Click(object sender, RoutedEventArgs e) => Launch();

    private async void Unload_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        var store = _store;
        await Run("MOD を外しています", report =>
        {
            store.Unload(report);
            return Task.CompletedTask;
        });
        SetStatus("素の Among Us に戻しました (MOD と設定は保存してあるので、いつでも戻せます)");
    }

    private void Launch()
    {
        try
        {
            _store.Game.Launch();
            string id = SafeActive();
            if (id != null && id != "?")
            {
                _store.MarkPlayed(id);
                RefreshState();
            }
            SetStatus("Among Us を起動しています…");
            if (Settings.Current.CloseAfterLaunch) Close();
            else if (id != null && id != "?") _ = WatchGame(_store, id);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    // 起動した Among Us が閉じるまで見て、遊んだ時間を足す
    private bool _watching;
    private async Task WatchGame(ModStore store, string id)
    {
        if (_watching) return;
        _watching = true;
        try
        {
            DateTime? start = null;
            for (int i = 0; i < 60 && start == null; i++) // 起動を 3 分まで待つ
            {
                await Task.Delay(3000);
                if (await Task.Run(() => store.Game.Running())) start = DateTime.Now;
            }
            if (start == null) return;
            SetStatus($"{store.Get(id)?.Name ?? "MOD"} で遊んでいます");
            while (await Task.Run(() => store.Game.Running())) await Task.Delay(5000);
            int minutes = (int)Math.Round((DateTime.Now - start.Value).TotalMinutes);
            store.AddPlayTime(id, minutes);
            if (_store == store) RefreshState();
            SetStatus(minutes > 0 ? $"おつかれさまでした ({GameTools.Minutes(minutes)} 遊びました)" : "Among Us が閉じました");
        }
        catch { }
        finally { _watching = false; }
    }

    // ---- ツールのページ ----

    private void RefreshTools()
    {
        try { FillTools(); }
        catch (Exception ex) { SetStatus("ツールの情報を読めませんでした: " + ex.Message); }
    }

    private void FillTools()
    {
        var profiles = _store?.Profiles() ?? new List<Profile>();
        var played = profiles.Where(p => p.PlayCount > 0).OrderByDescending(p => p.PlayMinutes).ThenByDescending(p => p.PlayCount).ToList();
        PlayStats.Text = played.Count == 0 ? "まだ記録がありません。ランチャーから遊ぶと数えます。"
            : $"合計 {GameTools.Minutes(played.Sum(p => p.PlayMinutes))}  ·  {played.Sum(p => p.PlayCount)} 回\n"
              + string.Join("\n", played.Take(8).Select(p => $"・{p.Name}: {GameTools.Minutes(p.PlayMinutes)} ({p.PlayCount} 回, 最後 {p.LastPlayed:M/d})"));
        var gb = GameTools.Backups();
        GameCfgInfo.Text = (System.IO.Directory.Exists(GameTools.UserDataDir) ? $"今の設定: {ModStore.Size(GameTools.UserDataSize)}" : "まだ本体の設定がありません")
                           + "  ·  " + (gb.Count == 0 ? "保存した物はありません" : $"保存した物: {gb.Count} 個 (最後 {gb[0].Date:M/d HH:mm})");
        if (_store == null) { CleanInfo.Text = "ゲームが選ばれていません"; return; }
        long cache = 0;
        try { cache = ModStore.DirSize(Path.Combine(Settings.Dir, "cache")); }
        catch { }
        CleanInfo.Text = $"入れている MOD: {ModStore.Size(ModStore.DirSize(_store.ProfilesDir))}\n"
                         + $"バックアップ: {ModStore.Size(_store.BackupsSize)}   消した MOD の設定: {ModStore.Size(_store.SavedSize)}\n"
                         + $"一時ファイル: {ModStore.Size(_store.TmpSize)}   ダウンロードのキャッシュ: {ModStore.Size(cache)}";
    }

    private void ToolRun(string done, Func<string> work)
    {
        if (_busy) return;
        try { SetStatus(work() ?? done); }
        catch (Exception ex) { ShowError(ex); }
        RefreshTools();
    }

    private void VerifyGame_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        ToolRun("Steam でファイルの確認を始めました (MOD の物は消えません)", () => { GameTools.Verify(_store.Game); return null; });
    }

    private async void ClearAllCache_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore() || !Dialogs.Confirm(this, "キャッシュを消す", "入れている全部の MOD の、作り直せる物 (interop・cache) を消します。\n設定は消えません。次の起動は少し時間がかかります。")) return;
        var store = _store;
        long freed = 0;
        await Run("キャッシュを消しています", r => { freed = store.ClearAllCache(); return Task.CompletedTask; });
        SetStatus($"キャッシュを消しました ({ModStore.Size(freed)})");
        RefreshTools();
    }

    private void OpenGameLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(GameTools.GameLog)) Dialogs.Log(this, "Among Us 本体のログ", GameTools.GameLog);
        else SetStatus("まだログがありません");
    }

    private void GameCfgBackup_Click(object sender, RoutedEventArgs e) =>
        ToolRun(null, () => $"Among Us 本体の設定を保存しました ({ModStore.Size(GameTools.Backup().Size)})");

    private void GameCfgRestore_Click(object sender, RoutedEventArgs e)
    {
        var list = GameTools.Backups();
        if (list.Count == 0) { SetStatus("保存した設定がまだありません"); return; }
        string pick = Dialogs.Pick(this, "保存した設定に戻す", "戻したい時の物を選んでください。今の設定も、戻す前に自動で保存します。", list.Select(b => b.Label).ToList(), "これに戻す");
        var b = list.FirstOrDefault(x => x.Label == pick);
        if (b == null) return;
        ToolRun($"Among Us 本体の設定を {b.Date:M/d HH:mm} の時に戻しました", () => { GameTools.Restore(b, _store?.Game); return null; });
    }

    private void GameCfgOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(GameTools.UserDataDir)) Game.Open(GameTools.UserDataDir);
        else SetStatus("まだ本体の設定がありません");
    }

    private void CleanTmp_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        ToolRun(null, () => { long n = _store.TmpSize; _store.CleanTmp(); return $"一時ファイルを消しました ({ModStore.Size(n)})"; });
    }

    private void CleanBackups_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore() || !Dialogs.Confirm(this, "古いバックアップを消す", "MOD ごとに、いちばん新しい設定のバックアップだけ残して、ほかのバックアップ (前の版の一式も) を消します。")) return;
        ToolRun(null, () => $"古いバックアップを消しました ({ModStore.Size(_store.CleanOldBackups())})");
    }

    private void CleanCache_Click(object sender, RoutedEventArgs e) => ToolRun(null, () =>
    {
        string dir = Path.Combine(Settings.Dir, "cache");
        long n = ModStore.DirSize(dir);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        return $"ダウンロードのキャッシュを消しました ({ModStore.Size(n)})";
    });

    private void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "zip (*.zip)|*.zip", FileName = $"AU-MOD-設定-{DateTime.Now:yyyyMMdd}.zip" };
        if (dlg.ShowDialog(this) != true) return;
        ToolRun(null, () => $"{_store.ExportAll(dlg.FileName)} 個の MOD の設定を書き出しました: {dlg.FileName}");
    }

    // ---- プラグイン ----

    private void EditPlugins(ModVm vm)
    {
        try
        {
            var changes = Dialogs.Plugins(this, vm.Name, _store.Plugins(vm.Mod.Id));
            foreach (var (name, on) in changes) _store.SetPlugin(vm.Mod.Id, name, on);
            if (changes.Count > 0) SetStatus($"{vm.Name} のプラグインを {changes.Count} 個切り替えました");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private List<string> SafeSets(string id)
    {
        try { return _store.ConfigSets(id); }
        catch { return new List<string>(); }
    }

    // ---- 窓に落とす・キー ----

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(DataFormats.FileDrop)
                  && ((string[])e.Data.GetData(DataFormats.FileDrop)).All(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        foreach (string f in (string[])e.Data.GetData(DataFormats.FileDrop))
            if (f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                await InstallLocal(f);
    }

    private async void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var mods = System.Windows.Input.Keyboard.Modifiers;
        if (e.Key == System.Windows.Input.Key.F && mods == System.Windows.Input.ModifierKeys.Control)
        {
            NavHome.IsChecked = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.F5 && !_busy)
        {
            e.Handled = true;
            RefreshState();
            await CheckLatest(true);
        }
        else if (e.Key == System.Windows.Input.Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
            e.Handled = true;
        }
    }

    // ⋯ のメニュー
    private void More_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ModVm vm) return;
        BuildMenu(vm, (UIElement)sender).IsOpen = true;
    }

    // ⋯ のメニュー (詳しくの欄の「手入れ」もここの項目を使う)
    private ContextMenu BuildMenu(ModVm vm, UIElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        MenuItem Add(ItemsControl parent, string text, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled && !_busy };
            if (act != null) mi.Click += (_, _) => act();
            parent.Items.Add(mi);
            return mi;
        }
        bool real = vm.Installed && !vm.Foreign;

        if (real && !vm.Active) Add(menu, "読み込むだけ (起動しない)", async () =>
        {
            var store = _store;
            await Run($"{vm.Name} を読み込んでいます", r => { store.Load(vm.Mod.Id, r); return Task.CompletedTask; });
        });
        if (vm.Mod.Installable)
        {
            Add(menu, vm.Installed ? "最新版を入れ直す" : "最新版を入れる", async () => { if (vm.Latest != null) await InstallRelease(vm, vm.Latest); }, vm.Latest != null);
            Add(menu, "版を選んで入れる…", async () => await PickVersion(vm));
        }
        if (vm.Mod.Repo != null)
        {
            Add(menu, "更新内容を見る", () => ShowNotes(vm), vm.Latest != null);
            Add(menu, "GitHub のページを開く", () => Game.Open(vm.Mod.RepoUrl + "/releases"));
        }

        // マップ MOD: 入っているほかの MOD に足す
        if (vm.Mod.Addon && vm.Mod.Installable)
        {
            var sub = Add(menu, "ほかの MOD に足す", null);
            var targets = _all.Where(v => v.Installed && !v.Foreign && !v.Mod.Addon).ToList();
            foreach (var t in targets)
            {
                bool has = t.Profile.Addons.Any(a => a.Id == vm.Mod.Id);
                Add(sub, (has ? "✓ " : "") + t.Name + (has ? " (入れ直す)" : ""), async () =>
                {
                    if (vm.Latest == null) return;
                    var store = _store;
                    await Run($"{t.Name} に {vm.Name} を足しています", r => store.AddAddon(t.Mod.Id, vm.Mod, vm.Latest, r));
                }, vm.Latest != null);
            }
            if (targets.Count == 0) Add(sub, "(先にほかの MOD を入れてください)", null, false);
        }
        // この MOD に足してあるマップ MOD を外す
        if (real && vm.Profile.Addons.Count > 0)
        {
            var sub = Add(menu, "足したマップ MOD を外す", null);
            foreach (var a in vm.Profile.Addons.ToList())
                Add(sub, $"{a.Name} {a.Tag}", async () =>
                {
                    var store = _store;
                    await Run($"{a.Name} を外しています", r => { store.RemoveAddon(vm.Mod.Id, a.Id); return Task.CompletedTask; });
                });
        }

        if (vm.Installed || vm.Mod.Installable)
            Add(menu, vm.Favorite ? "★ お気に入りから外す" : "☆ お気に入りにする", () =>
            {
                if (!Settings.Current.Favorites.Remove(vm.Mod.Id)) Settings.Current.Favorites.Add(vm.Mod.Id);
                Settings.Current.Save();
                vm.Changed();
                ApplyFilter();
            });

        if (real)
        {
            // バックアップから戻す (切り替える時の設定と、更新する前の版)
            var backups = SafeBackups(vm.Mod.Id);
            var bsub = Add(menu, "バックアップから戻す", null);
            foreach (var b in backups)
                Add(bsub, b.Label, async () =>
                {
                    string what = b.Kind == "version"
                        ? $"{vm.Name} を前の版 ({b.Tag}) に戻します。\n今の設定はそのまま使います。今の版もバックアップに残ります。"
                        : $"{vm.Name} の設定とデータを {b.Date:M/d HH:mm} の時に戻します。\n今の設定もバックアップに残ります。";
                    if (!Dialogs.Confirm(this, "バックアップから戻す", what)) return;
                    var store = _store;
                    await Run("バックアップから戻しています", r => { store.Restore(vm.Mod.Id, b, r); return Task.CompletedTask; });
                    SetStatus($"{vm.Name} をバックアップから戻しました");
                });
            if (backups.Count == 0) Add(bsub, "(まだありません。切り替えや更新の時に自動で取ります)", null, false);

            menu.Items.Add(new Separator());
            Add(menu, "キャッシュを消す (起動しない時に)", async () =>
            {
                if (!Dialogs.Confirm(this, "キャッシュを消す", $"{vm.Name} の作り直せる物 (BepInEx の interop・cache) を消します。\n設定は消えません。次の起動は少し時間がかかります。")) return;
                var store = _store;
                long freed = 0;
                await Run("キャッシュを消しています", r => { freed = store.ClearCache(vm.Mod.Id); return Task.CompletedTask; });
                SetStatus($"{vm.Name} のキャッシュを消しました ({ModStore.Size(freed)})");
            });
            Add(menu, "ログを見る…", () =>
            {
                string log = _store.LogPath(vm.Mod.Id);
                if (File.Exists(log)) Dialogs.Log(this, $"{vm.Name} のログ", log);
                else SetStatus("まだログがありません (一度遊ぶと作られます)");
            });
            Add(menu, "プラグインのオン/オフ…", () => EditPlugins(vm));
            Add(menu, "設定ファイルを直す…", () =>
            {
                var store = _store;
                try { Dialogs.EditConfig(this, vm.Name, store.ConfigFiles(vm.Mod.Id), f => store.ReadConfig(vm.Mod.Id, f), (f, t) => store.WriteConfig(vm.Mod.Id, f, t)); }
                catch (Exception ex) { ShowError(ex); }
            });
            var csub = Add(menu, "設定セット", null);
            Add(csub, "今の設定をセットとして保存…", () =>
            {
                string name = Dialogs.Input(this, "設定セットを保存", $"{vm.Name} の今の設定に名前を付けて保存します (例: 身内用・大人数用)。後でいつでもこの設定に切り替えられます。", "保存");
                if (name == null) return;
                try { _store.SaveConfigSet(vm.Mod.Id, name); SetStatus($"設定セット「{name}」を保存しました"); }
                catch (Exception ex) { ShowError(ex); }
            });
            var sets = SafeSets(vm.Mod.Id);
            if (sets.Count > 0) csub.Items.Add(new Separator());
            foreach (string set in sets)
            {
                var one = Add(csub, set, null);
                Add(one, "この設定にする", () =>
                {
                    if (!Dialogs.Confirm(this, "設定セット", $"{vm.Name} の設定を「{set}」にします。\n今の設定はバックアップに残ります。")) return;
                    try { _store.ApplyConfigSet(vm.Mod.Id, set); SetStatus($"{vm.Name} の設定を「{set}」にしました"); }
                    catch (Exception ex) { ShowError(ex); }
                });
                Add(one, "今の設定で上書きする", () =>
                {
                    try { _store.SaveConfigSet(vm.Mod.Id, set); SetStatus($"設定セット「{set}」を上書きしました"); }
                    catch (Exception ex) { ShowError(ex); }
                });
                Add(one, "消す", () =>
                {
                    if (!Dialogs.Confirm(this, "設定セットを消す", $"設定セット「{set}」を消します。")) return;
                    _store.DeleteConfigSet(vm.Mod.Id, set);
                    SetStatus($"設定セット「{set}」を消しました");
                });
            }
            Add(menu, $"大きさ: {ModStore.Size(ModStore.DirSize(_store.ProfileDir(vm.Mod.Id)))}", null, false);

            menu.Items.Add(new Separator());
            Add(menu, "デスクトップにショートカットを作る", () =>
            {
                try { SetStatus("ショートカットを作りました: " + Shortcuts.Create(vm.Mod.Id, vm.Name, _store.Game)); }
                catch (Exception ex) { ShowError(ex); }
            });
            Add(menu, "設定を書き出す (zip)…", () => ExportSettings(vm));
            Add(menu, "設定を読み込む (zip)…", () => ImportSettings(vm));
            Add(menu, "保存してあるフォルダを開く", () => Game.Open(_store.ProfileDir(vm.Mod.Id)));
            Add(menu, "この MOD を消す (設定は残す)", async () =>
            {
                if (!Dialogs.Confirm(this, "確認", $"{vm.Name} をこのゲームから消します。\n設定とデータは残しておくので、また入れると元に戻ります。")) return;
                var store = _store;
                await Run($"{vm.Name} を消しています", r => { store.Remove(vm.Mod.Id, true, r); return Task.CompletedTask; });
                SetStatus($"{vm.Name} を消しました (設定は残してあります)");
            });
            Add(menu, "設定ごと完全に消す", async () =>
            {
                if (!Dialogs.Confirm(this, "確認", $"{vm.Name} を設定とデータごと消します。\n元に戻せません。よろしいですか？")) return;
                var store = _store;
                await Run($"{vm.Name} を消しています", r => { store.Remove(vm.Mod.Id, false, r); return Task.CompletedTask; });
                SetStatus($"{vm.Name} を設定ごと消しました");
            });
        }
        if (!vm.Installed)
        {
            menu.Items.Add(new Separator());
            if (vm.Mod.Custom && Settings.Current.CustomMods.Any(c => c.Repo == vm.Mod.Repo))
                Add(menu, "一覧から外す", () =>
                {
                    Settings.Current.CustomMods.RemoveAll(c => c.Repo == vm.Mod.Repo);
                    Settings.Current.Save();
                    RefreshState();
                });
            else if (!vm.Mod.Custom)
                Add(menu, "一覧から隠す", () =>
                {
                    Settings.Current.HiddenMods.Add(vm.Mod.Id);
                    Settings.Current.Save();
                    RefreshState();
                });
        }
        return menu;
    }

    // ---- 詳しくの欄 ----

    private string _selectedId;

    private void ModList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModList.SelectedItem is ModVm vm) _selectedId = vm.Mod.Id;
        ShowDetail();
    }

    private void ShowDetail()
    {
        var vm = ModList.SelectedItem as ModVm;
        Detail.DataContext = vm;
        Detail.Visibility = vm != null ? Visibility.Visible : Visibility.Collapsed;
        NoSelText.Visibility = vm != null ? Visibility.Collapsed : Visibility.Visible;
    }

    // メニューの項目を、そのまま押したことにする
    private void RunMenuItem(object sender, string header)
    {
        if ((sender as FrameworkElement)?.Tag is not ModVm vm) return;
        var menu = BuildMenu(vm, (UIElement)sender);
        var item = Find(menu.Items, header);
        if (item == null || !item.IsEnabled) return;
        if (item.Items.Count > 0)
        {
            // 下にさらに項目がある物は、その中身を開く
            var sub = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var x in item.Items.Cast<object>().ToList())
            {
                item.Items.Remove(x);
                sub.Items.Add(x);
            }
            sub.IsOpen = true;
        }
        else item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static MenuItem Find(ItemCollection items, string header) =>
        items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.StartsWith(header) == true);

    private void DLog_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "ログを見る");
    private void DPlugins_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "プラグインのオン/オフ");
    private void DConfig_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "設定ファイルを直す");
    private void DSets_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "設定セット");
    private void DBackup_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "バックアップから戻す");
    private void DCache_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "キャッシュを消す");
    private void DFolder_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "保存してあるフォルダを開く");
    private void DShortcut_Click(object sender, RoutedEventArgs e) => RunMenuItem(sender, "デスクトップにショートカット");

    private List<BackupInfo> SafeBackups(string id)
    {
        try { return _store.Backups(id); }
        catch { return new List<BackupInfo>(); }
    }

    private void ShowNotes(ModVm vm)
    {
        if (vm.Latest == null) return;
        if (string.IsNullOrWhiteSpace(vm.Latest.Notes)) { Game.Open(vm.Latest.Url); return; }
        if (Dialogs.Notes(this, $"{vm.Name} {vm.Latest.Tag} の更新内容", vm.Latest.Notes)) Game.Open(vm.Latest.Url);
    }

    private void ExportSettings(ModVm vm)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "zip (*.zip)|*.zip", FileName = $"{vm.Short}-設定-{DateTime.Now:yyyyMMdd}.zip" };
        if (dlg.ShowDialog(this) != true) return;
        try { SetStatus("設定を書き出しました: " + _store.ExportSettings(vm.Mod.Id, dlg.FileName)); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ImportSettings(ModVm vm)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "zip (*.zip)|*.zip", Title = "読み込む設定の zip" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _store.ImportSettings(vm.Mod.Id, dlg.FileName);
            SetStatus($"{vm.Name} に設定を読み込みました");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    // 前の版も選べる
    private async Task PickVersion(ModVm vm)
    {
        if (!NeedStore()) return;
        List<Release> list;
        try
        {
            SetStatus($"{vm.Name} の版の一覧を読んでいます…");
            list = (await GitHub.Releases(vm.Mod.Repo)).Where(r => GitHub.PickAsset(r, _store.Game.Platform, vm.Mod) != null).ToList();
        }
        catch (Exception ex) { ShowError(ex); return; }
        if (list.Count == 0) { SetStatus("入れられる版がありません"); return; }
        var rel = Dialogs.PickRelease(this, vm.Name, list, _store.Game.Platform, vm.Mod);
        SetStatus("準備ができました");
        if (rel != null) await InstallRelease(vm, rel);
    }

    // ---- 一覧に足す ----

    private async void AddRepo_Click(object sender, RoutedEventArgs e)
    {
        string text = Dialogs.Input(this, "GitHub から MOD を足す", "MOD の GitHub のページ (例: https://github.com/owner/repo) か owner/repo を入れてください。\nリリースに zip か dll がある MOD なら入れられます。");
        if (text == null) return;
        string repo = Catalog.ParseRepo(text);
        if (repo == null) { SetStatus("GitHub の場所が読めませんでした"); return; }
        var known = Catalog.All().FirstOrDefault(m => repo.Equals(m.Repo, StringComparison.OrdinalIgnoreCase));
        if (known != null)
        {
            if (known.Status == ModStatus.Ended) { Dialogs.Message(this, "入れられません", $"{known.Name} は開発が終わっているので入れられません。"); return; }
            SetStatus($"{known.Name} はもう一覧にあります");
            Settings.Current.HiddenMods.Remove(known.Id);
            Settings.Current.Save();
            RefreshState();
            return;
        }
        if (ModStore.IsEndedName(repo.Split('/')[1]))
        {
            Dialogs.Message(this, "入れられません", $"{repo} は wiki で開発終了 (サ終) になっている MOD なので入れられません。");
            return;
        }
        SetStatus($"{repo} を調べています…");
        try
        {
            var rels = await GitHub.Releases(repo, true);
            var rel = rels.FirstOrDefault(r => GitHub.PickAsset(r, GamePlatform.Steam, null) != null);
            if (rel == null) { SetStatus($"{repo} には入れられるリリース (zip か dll) がありません"); return; }
            string dll = rel.Assets.FirstOrDefault(a => a.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))?.Name;
            Settings.Current.CustomMods.Add(new CustomMod { Repo = repo, Name = repo.Split('/')[1], Dll = dll });
            Settings.Current.Save();
            RefreshState();
            await CheckLatest(false);
            SetStatus($"{repo} を一覧に足しました");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async void InstallZip_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "MOD (*.zip;*.dll)|*.zip;*.dll", Title = "入れる MOD の zip か dll" };
        if (dlg.ShowDialog(this) != true) return;
        await InstallLocal(dlg.FileName);
    }

    // 手元の zip / dll から入れる (窓に落とした時も)
    private async Task InstallLocal(string file)
    {
        if (!NeedStore() || _busy) return;
        string name = Path.GetFileNameWithoutExtension(file);
        // 知っている MOD の DLL なら、その MOD として入れる
        ModInfo known = null;
        try
        {
            if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) known = Catalog.ByDll(new[] { Path.GetFileName(file) });
            else
            {
                using var z = System.IO.Compression.ZipFile.OpenRead(file);
                known = Catalog.ByDll(z.Entries.Where(x => x.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Select(x => x.Name));
            }
        }
        catch { }
        if (known?.Status == ModStatus.Ended || ModStore.IsEndedName(name))
        {
            Dialogs.Message(this, "入れられません", $"{known?.Name ?? name} は開発が終わっている (サ終した) ので入れられません。");
            return;
        }
        string id = known?.Id ?? "local-" + new string(name.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        var store = _store;
        await Run($"{Path.GetFileName(file)} を入れています", async report =>
        {
            await store.InstallFile(id, known?.Name ?? name, known?.Repo, "手元: " + Path.GetFileName(file), known, file, report);
        });
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new WinForms.FolderBrowserDialog { Description = "Among Us.exe があるフォルダを選んでください" };
        if (dlg.ShowDialog() != WinForms.DialogResult.OK) return;
        if (!File.Exists(Path.Combine(dlg.SelectedPath, "Among Us.exe"))) { SetStatus("そのフォルダには Among Us.exe がありません"); return; }
        string dir = Path.GetFullPath(dlg.SelectedPath).TrimEnd('\\');
        if (!Settings.Current.ExtraFolders.Contains(dir, StringComparer.OrdinalIgnoreCase)) Settings.Current.ExtraFolders.Add(dir);
        Settings.Current.LastGame = dir;
        Settings.Current.Save();
        LoadGames();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshState();
        await CheckLatest(true);
    }

    // ---- ページ・設定 ----

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageHome == null) return;
        PageHome.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageTools.Visibility = NavTools.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavTools.IsChecked == true) RefreshTools();
        if (NavSettings.IsChecked == true) RefreshState();
    }

    private async void Setting_Changed(object sender, RoutedEventArgs e)
    {
        bool preChanged = Settings.Current.AllowPrerelease != (SetPre.IsChecked == true);
        Settings.Current.CloseAfterLaunch = SetClose.IsChecked == true;
        Settings.Current.AllowPrerelease = SetPre.IsChecked == true;
        Settings.Current.AutoUpdate = SetAuto.IsChecked == true;
        Settings.Current.SelfAutoUpdate = SetSelfAuto.IsChecked == true;
        Settings.Current.Save();
        if (preChanged) await CheckLatest(false);
    }

    private void OpenStore_Click(object sender, RoutedEventArgs e)
    {
        if (!NeedStore()) return;
        Directory.CreateDirectory(_store.ProfilesDir);
        Game.Open(_store.ProfilesDir);
    }

    private void OpenGame_Click(object sender, RoutedEventArgs e)
    {
        if (NeedStore()) Game.Open(_store.Game.Path);
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.ExtraFolders.Clear();
        Settings.Current.Save();
        LoadGames();
        SetStatus("足したフォルダを一覧から外しました (ファイルは消していません)");
    }

    private void ShowSetupInfo()
    {
        bool installed = SelfSetup.IsInstalledCopy;
        string have = SelfSetup.InstalledVersion;
        SetupInfo.Text = installed
            ? $"この PC に入れてあります (v{SelfSetup.Version}, {SelfSetup.Dir})。消す時は下のボタンか、Windows の「設定 → アプリ」から。"
            : have != null
                ? $"今開いているのは入れていない方の exe です。この PC には v{have} が入っています。"
                : "今はファイルを直接開いています。この PC に入れると、スタートメニューやデスクトップから開けて、Windows の「アプリ」から消せます。";
        BtnSetupInstall.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        BtnSetupInstall.Content = have != null ? "この版で入れ直す" : "この PC に入れる";
        BtnSetupRemove.Visibility = have != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetupInstall_Click(object sender, RoutedEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName, "--setup") { UseShellExecute = true });
        Close();
    }

    private void SetupRemove_Click(object sender, RoutedEventArgs e)
    {
        string exe = File.Exists(SelfSetup.InstalledExe) ? SelfSetup.InstalledExe : System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--self-uninstall") { UseShellExecute = true });
        Close();
    }

    private void ShowHidden_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.HiddenMods.Clear();
        Settings.Current.Save();
        RefreshState();
        _ = CheckLatest(false);
    }

    private static T FindChild<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) return t;
            var r = FindChild<T>(c);
            if (r != null) return r;
        }
        return null;
    }

    // ---- 共通 ----

    private bool NeedStore()
    {
        if (_store != null) return true;
        SetStatus("先に Among Us のフォルダを選んでください");
        return false;
    }

    // 時間のかかる操作。進み具合を下の帯に出し、終わったら一覧を作り直す
    private async Task Run(string title, Func<ModStore.Report, Task> work)
    {
        if (_busy) return;
        _busy = true;
        SetEnabled(false);
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        SetStatus(title);
        void Report(double f, string msg) => Dispatcher.BeginInvoke(new Action(() =>
        {
            Progress.Value = f;
            if (!string.IsNullOrEmpty(msg)) SetStatus(msg);
        }));
        try
        {
            await Task.Run(() => work(Report));
        }
        catch (Exception ex) { ShowError(ex); }
        finally
        {
            _busy = false;
            SetEnabled(true);
            Progress.Visibility = Visibility.Hidden;
            RefreshState();
        }
    }

    private void SetEnabled(bool on)
    {
        ModList.IsEnabled = on;
        GameBtn.IsEnabled = on;
        BtnUnload.IsEnabled = BtnPlayCurrent.IsEnabled = BtnUpdateAll.IsEnabled = on;
    }

    private static Exception Clean(Exception ex)
    {
        while (ex is AggregateException { InnerException: not null } ag) ex = ag.InnerException;
        return ex;
    }

    private void ShowError(Exception ex)
    {
        ex = Clean(ex);
        string msg = ex switch
        {
            LauncherException => ex.Message,
            UnauthorizedAccessException => "ゲームのフォルダに書き込めませんでした。ランチャーを右クリック →「管理者として実行」で開き直してください。\n\n" + ex.Message,
            IOException => "ファイルを動かせませんでした。Among Us やエクスプローラーで開いていないか確かめてください。\n\n" + ex.Message,
            System.Net.Http.HttpRequestException => "インターネットにつながりませんでした。\n\n" + ex.Message,
            TaskCanceledException => "時間がかかりすぎたので止めました。もう一度どうぞ。",
            _ => ex.Message,
        };
        SetStatus(msg.Split('\n')[0]);
        Dialogs.Message(this, "うまくいきませんでした", msg);
    }

    private void SetStatus(string text) => Status.Text = text;

    private static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):F2} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):F0} MB" : $"{b / 1024.0:F0} KB";

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
