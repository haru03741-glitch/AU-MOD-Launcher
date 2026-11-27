using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using MrpLauncher.Core;

namespace MrpLauncher.UI;

// ホームのカード 1 枚分
public sealed class ModVm : INotifyPropertyChanged
{
    public ModVm(ModInfo mod) { Mod = mod; }

    public ModInfo Mod { get; }
    public string Name => Mod.Name;
    public string Short => Mod.Short ?? Mod.Name;
    public string Author => "by " + Mod.Author;
    public string Description => Mod.Description;
    public string KindLabel => Mod.KindLabel;
    public string StatusLabel => Mod.StatusLabel;
    public Brush AccentBrush => Muted(Mod.Color);
    public Brush StatusBrush => Brush(Mod.Status switch { ModStatus.Active => "#FF00E676", ModStatus.Paused => "#FFFFD23F", _ => "#FFFF4D5E" });
    public Brush StatusBack => Brush(Mod.Status switch { ModStatus.Active => "#2200E676", ModStatus.Paused => "#26FFD23F", _ => "#26FF4D5E" });
    // カードの頭のタイル (画像は使わず、略称の文字で見せる)
    public string Initial => Tile(Short);

    public static string Tile(string s)
    {
        // "TOH-K" → "TOK"、"TOR-GMIA" → "TOGM" のように、前と後ろを残して見分けが付くようにする
        var parts = (s ?? "?").Split(new[] { '-', '_', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => new string(p.Where(char.IsLetterOrDigit).ToArray())).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) return "?";
        if (parts.Count > 1) return Cut(parts[0], 2) + Cut(parts[parts.Count - 1], 2);
        return Cut(parts[0], 4);
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n);
    public Visibility JapaneseVisibility => Mod.Japanese && !Mod.Custom ? Visibility.Visible : Visibility.Collapsed;

    private Profile _profile;
    public Profile Profile { get => _profile; set { _profile = value; Changed(); } }

    private Release _latest;
    public Release Latest { get => _latest; set { _latest = value; Changed(); } }

    private string _latestError;
    public string LatestError { get => _latestError; set { _latestError = value; Changed(); } }

    private bool _checking;
    public bool Checking { get => _checking; set { _checking = value; Changed(); } }

    private bool _active;
    public bool Active { get => _active; set { _active = value; Changed(); } }

    // ランチャーの外で入れた物を見せている (まだしまっていない)
    public bool Foreign { get; set; }

    public bool Installed => Profile != null;
    public bool HasUpdate => Installed && Mod.Installable && Latest != null && ModStore.Newer(Latest.Tag, Profile.Tag);

    public bool Favorite => Settings.Current.Favorites.Contains(Mod.Id);
    public Visibility FavVisibility => Favorite ? Visibility.Visible : Visibility.Collapsed;

    public string InstalledText => Installed
        ? "入っている版: " + (Profile.Tag ?? "不明") + (Profile.LastPlayed is DateTime d ? $"  ·  {Ago(d)}に遊んだ ({Profile.PlayCount} 回{(Profile.PlayMinutes > 0 ? ", " + GameTools.Minutes(Profile.PlayMinutes) : "")})" : "")
        : Mod.Installable ? "まだ入っていません" : "入れられません";

    private static string Ago(DateTime d)
    {
        var span = DateTime.Now - d;
        if (span.TotalMinutes < 60) return "さっき";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} 時間前";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} 日前";
        return d.ToString("yyyy/MM/dd ");
    }
    public string LatestText => !Mod.Installable ? (Mod.Status == ModStatus.Ended ? "開発が終わったので、新しく入れることはできません" : "配布元が分かりません")
        : Checking ? "最新版: 調べています…"
        : Latest != null ? $"最新版: {Latest.Tag}{(Latest.Prerelease ? " (試験版)" : "")}  ·  {Latest.Published.ToLocalTime():yyyy/MM/dd}"
        : LatestError != null ? "最新版: " + LatestError
        : "最新版: -";

    public string AddonText => Installed && Profile.Addons.Count > 0 ? "＋ " + string.Join(", ", Profile.Addons.Select(a => a.Name)) : null;
    public Visibility AddonVisibility => AddonText != null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility InstallVisibility => Mod.Installable && (!Installed || HasUpdate) ? Visibility.Visible : Visibility.Collapsed;
    public string InstallLabel => !Installed ? "入れる" : "更新";
    public string InstallIcon => !Installed ? "" : "";
    public bool CanInstall => Latest != null;
    public Visibility PlayVisibility => Installed ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ActiveVisibility => Active ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UpdateBadgeVisibility => HasUpdate ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InstalledBadgeVisibility => Installed && !Active && !HasUpdate ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StatusVisibility => Mod.Status != ModStatus.Active ? Visibility.Visible : Visibility.Collapsed;
    public double CardOpacity => Mod.Installable || Installed ? 1.0 : 0.55;

    // ---- 一覧の行・詳しくの欄 ----

    public string Group => Installed ? "入っている MOD" : "入れられる MOD";

    public string RowSub => Installed
        ? (Profile.Tag ?? "版不明") + (HasUpdate ? $" → {Latest.Tag}" : "") + (Profile.LastPlayed is DateTime d ? $"  ·  {Ago(d)}" : "")
        : (Latest != null ? Latest.Tag : Checking ? "調べています…" : LatestError != null ? "今は入れられません" : "") + "  ·  " + Mod.KindLabel;

    public string Tags => Mod.KindLabel + (Mod.Japanese && !Mod.Custom ? "  ·  日本製" : "") + (Favorite ? "  ·  ★ お気に入り" : "");

    public string HaveText => !Installed ? "入っていません"
        : Foreign ? $"{Profile.Tag ?? "不明"}    (ランチャーの外で入れた物)"
        : $"{Profile.Tag ?? "不明"}    ({Profile.Installed:yyyy/MM/dd} に入れた)";

    public string NewestText => !Mod.Installable ? "-"
        : Checking ? "調べています…"
        : Latest != null ? $"{Latest.Tag}{(Latest.Prerelease ? " (試験版)" : "")}    ({Latest.Published.ToLocalTime():yyyy/MM/dd})" + (HasUpdate ? "  ← 新しい版があります" : Installed ? "  (最新です)" : "")
        : LatestError ?? "-";

    public string PlayText => !Installed ? "" : Profile.PlayCount == 0 ? "まだ遊んでいません"
        : $"{Profile.PlayCount} 回{(Profile.PlayMinutes > 0 ? "  ·  " + GameTools.Minutes(Profile.PlayMinutes) : "")}  ·  最後は {Profile.LastPlayed:yyyy/MM/dd HH:mm}";

    public string AddonNames => Installed ? string.Join(", ", Profile.Addons.Select(a => $"{a.Name} {a.Tag}")) : "";

    public string SourceText => Mod.Repo != null ? "github.com/" + Mod.Repo : Installed ? (Profile.Asset ?? "手元のファイル") : "-";

    public string InstallButtonText => !Installed ? $"入れる{(Latest != null ? "  " + Latest.Tag : "")}" : $"{Latest?.Tag} に更新";

    // 自分で入れた物 (手入れの欄を出す)
    public Visibility ManageVisibility => Installed && !Foreign ? Visibility.Visible : Visibility.Collapsed;

    public bool Matches(string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string s = search.Trim();
        return new[] { Mod.Name, Mod.Short, Mod.Author, Mod.Description, Mod.KindLabel }
            .Any(x => x != null && x.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    // 一覧の色は、そのままだと派手すぎるので灰色に少し寄せる
    private static Brush Muted(string c)
    {
        var x = (Color)ColorConverter.ConvertFromString(c);
        byte M(byte v, byte g) => (byte)(v * 0.62 + g * 0.38);
        var b = new SolidColorBrush(Color.FromRgb(M(x.R, 0xA8), M(x.G, 0xA0), M(x.B, 0x92)));
        b.Freeze();
        return b;
    }

    private static Brush Brush(string c)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
        b.Freeze();
        return b;
    }

    public event PropertyChangedEventHandler PropertyChanged;
    // どれか変われば見た目は全部作り直す (数が少ないので気にしない)
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
