using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MrpLauncher.Core;

public enum ModStatus { Active, Paused, Ended }
public enum ModKind { Host, Client, Map, Other }

// ホームに並べる MOD 1 つ分 (GitHub のリリースから最新版を取ってくる)
public sealed class ModInfo
{
    public string Id;          // 保存先のフォルダ名にも使う
    public string Name;
    public string Short;       // 略称 (TOH-K など)
    public string Repo;        // owner/repo (無い物は入れられない)
    public string Dll;         // 本体の DLL の名前 (拡張子なし)。"名前-v1.2.dll" のように版が付いた物も同じと見る
    public string Author;
    public string Description;
    public string Color = "#FF00E676";
    public string WikiName;    // wiki での名前 (Name と違う時だけ)
    private ModStatus _status = ModStatus.Active;
    // wiki に載っていれば wiki の状態を使う (後から開発終了になった MOD も入れられなくなる)
    public ModStatus Status { get => WikiStatus.Of(this) ?? _status; set => _status = value; }
    public bool StatusFromWiki => WikiStatus.Of(this) != null;
    public ModKind Kind = ModKind.Client;
    public bool Japanese = true;
    public bool Addon;         // ほかの MOD に足して使える (マップ MOD)
    public bool Custom;

    public string RepoUrl => Repo == null ? null : "https://github.com/" + Repo;
    public string Owner => Repo?.Split('/')[0];
    public bool Installable => Repo != null && Status != ModStatus.Ended;
    public string DllFile => Dll == null ? null : Dll + ".dll";

    public string KindLabel => Kind switch
    {
        ModKind.Host => "ホスト MOD",
        ModKind.Client => "クライアント MOD",
        ModKind.Map => "マップ MOD",
        _ => "その他",
    };

    public string StatusLabel => Status switch
    {
        ModStatus.Paused => "開発休止中",
        ModStatus.Ended => "開発終了",
        _ => "開発中",
    };

    // plugins の DLL の名前がこの MOD の物か ("TownOfHost.dll" と "TownOfHost-K.dll" は別の物と見る)
    public bool MatchesDll(string file)
    {
        if (Dll == null || file == null) return false;
        string n = System.IO.Path.GetFileNameWithoutExtension(file);
        if (n.Equals(Dll, StringComparison.OrdinalIgnoreCase)) return true;
        return n.StartsWith(Dll, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(n.Substring(Dll.Length), @"^[-_]v?\d");
    }
}

// 一覧は「Among Us MOD 情報 wiki」(wikiwiki.jp/amonguas) の分け方に合わせている (2026/11 時点)
public static class Catalog
{
    public static readonly ModInfo[] BuiltIn =
    {
        // ---- クライアント MOD (全員で入れる) ----
        new() { Id = "mrp", Name = "More Roles Plus", Short = "MRP", Repo = "haru03741-glitch/More-Roles-Plus", Dll = "MoreRolesPlus", Author = "haru",
            Description = "たくさんの役職と、マップの地形・天気・乗り物まで動く MOD。", Color = "#FF00E676" },
        new() { Id = "extreme", Name = "Extreme Roles", Short = "ExR", Repo = "yukieiji/ExtremeRoles", Dll = "ExtremeRoles", Author = "yukieiji", WikiName = "ExtremeRoles",
            Description = "独特な役職と細かい設定が売りの大型 MOD。", Color = "#FFFF9100" },
        new() { Id = "snr", Name = "SuperNewRoles 2", Short = "SNR2", Repo = "SuperNewRoles/SuperNewRoles", Dll = "SuperNewRoles", Author = "SuperNewRoles", WikiName = "SuperNewRoles2",
            Description = "SuperNewRoles を一から作り直した版。専用サーバーで気軽に遊べる。", Color = "#FF40C4FF" },
        new() { Id = "gmia", Name = "TheOtherRoles GMIA", Short = "TOR-GMIA", Repo = "GMIA-Nexus/TheOtherRolesGMIA", Dll = "TheOtherRoles", Author = "GMIA-Nexus", WikiName = "TownOtherRoles-GMIA",
            Description = "TOR-GM Edition の流れをくむ、数少ない生き残りの TOR 系。実績や専用サーバーも。", Color = "#FFFF6E6E" },
        new() { Id = "nebula", Name = "Nebula on the Ship", Short = "NoS", Repo = "Dolly1016/Nebula", Dll = "Nebula", Author = "Dolly1016",
            Description = "作り込まれた役職と独自の演出が光る MOD。", Color = "#FF7C4DFF" },
        new() { Id = "tor", Name = "The Other Roles", Short = "TOR", Repo = "TheOtherRolesAU/TheOtherRoles", Dll = "TheOtherRoles", Author = "TheOtherRolesAU",
            Description = "海外の定番の役職 MOD。全員で入れて遊ぶ。", Color = "#FFFF5252", Japanese = false },
        new() { Id = "toumira", Name = "Town of Us Mira", Short = "TOU", Repo = "AU-Avengers/TOU-Mira", Dll = "TownOfUsMira", Author = "AU-Avengers",
            Description = "海外の Town of Us を MiraAPI で作り直した版。", Color = "#FF69F0AE", Japanese = false },

        // ---- ホスト MOD (ホストだけ入れれば遊べる) ----
        new() { Id = "tohk", Name = "TownOfHost-K", Short = "TOH-K", Repo = "KYMario/TownOfHost-K", Dll = "TownOfHost-K", Author = "KYMario",
            Description = "ホスト MOD の限界に挑む、役職がとても多い TOH 系。", Color = "#FFFFB13D", Kind = ModKind.Host },
        new() { Id = "tohy", Name = "TownOfHost_Y", Short = "TOH-Y", Repo = "Yumenopai/TownOfHost_Y", Dll = "TownOfHost_Y", Author = "Yumenopai",
            Description = "117 の役職と多くの属性。とても安定していて不具合が少ない。", Color = "#FFFFD23F", Kind = ModKind.Host },
        new() { Id = "tohl", Name = "TownOfHost_L", Short = "TOH-L", Repo = "haru03741-glitch/TownOfHost_L", Dll = "TownOfHost_L", Author = "haru",
            Description = "TownOfHost-Y を元に、役職や機能をたくさん足したホスト MOD。", Color = "#FF5EC8E5", Kind = ModKind.Host },
        new() { Id = "tohforever", Name = "TownOfHost_ForEver", Short = "TOH-FE", Repo = "mitsuya-new/TownOfHost_ForEver", Dll = "TownOfHost_ForEver", Author = "mitsuya-new",
            Description = "TOH4E の遊び心地を取り戻すために作られたホスト MOD。", Color = "#FFFF8A65", Kind = ModKind.Host },
        new() { Id = "tmhr", Name = "TheMegaHostRoles", Short = "TMHR", Repo = "BVpuropera/TheMegaHostRoles", Dll = "TheMegaHostRoles", Author = "BVpuropera",
            Description = "TOH の不具合を直し、釣り合いの取れた数の役職を足した MOD。", Color = "#FF4DD0E1", Kind = ModKind.Host },
        new() { Id = "ehr", Name = "EndlessHostRoles", Short = "EHR", Repo = "Gurge44/EndlessHostRoles", Dll = "EHR", Author = "Gurge44",
            Description = "役職とゲームモードがとても多い TOH 系。", Color = "#FFB388FF", Kind = ModKind.Host, Japanese = false },
        new() { Id = "tohshell", Name = "TownOfHost-Shell", Short = "TOH-Shell", Repo = "sijimi2222/TownOfHost-Shell", Dll = "TownOfHost-Shell", Author = "sijimi2222",
            Description = "TownOfHost-hamo を受け継ぎ、機能と役職をたくさん足した MOD。", Color = "#FF80CBC4", Kind = ModKind.Host },
        new() { Id = "toh", Name = "Town Of Host", Short = "TOH", Repo = "tukasa0001/TownOfHost", Dll = "TownOfHost", Author = "tukasa0001",
            Description = "ホスト MOD の元祖。今は開発が休みに入っている。", Color = "#FFFFA000", Kind = ModKind.Host, Status = ModStatus.Paused },

        // ---- マップ MOD (単体でも、ほかの MOD に足しても使える) ----
        new() { Id = "submerged", Name = "Submerged", Short = "Submerged", Repo = "SubmergedAmongUs/Submerged", Dll = "Submerged", Author = "SubmergedAmongUs",
            Description = "海の底の新しいマップと、独自のタスクをたくさん足す。", Color = "#FF29B6F6", Kind = ModKind.Map, Addon = true, Japanese = false },
        new() { Id = "levelimposter", Name = "LevelImposter", Short = "LI", Repo = "DigiWorm0/LevelImposter", Dll = "LevelImposter", Author = "DigiWorm0",
            Description = "自分で作ったマップや、みんなが作ったマップで遊べる。", Color = "#FFEF5350", Kind = ModKind.Map, Addon = true, Japanese = false },

        // ---- 開発が終わった MOD: 画面には出さない。DLL や名前で見分けて、入れようとした時に止めるためだけに残す ----
        new() { Id = "tohe", Name = "TownOfHost-Enhanced", Short = "TOHE", Repo = "EnhancedNetwork/TownofHost-Enhanced", Dll = "TOHE", Author = "EnhancedNetwork",
            Description = "開発が終わりました。", Color = "#FF8F9BA6", Kind = ModKind.Host, Status = ModStatus.Ended, Japanese = false },
        new() { Id = "aeterna", Name = "Aeterna End-K-not", Short = "AEK", Repo = "waffle-ful/Aeterna-End-K-not", Dll = "AeternaEndKnot", Author = "waffle-ful",
            Description = "開発が終わりました。", Color = "#FF8F9BA6", Status = ModStatus.Ended },
    };

    public static List<ModInfo> All()
    {
        var list = BuiltIn.ToList();
        foreach (var c in Settings.Current.CustomMods)
        {
            if (list.Any(m => m.Repo != null && m.Repo.Equals(c.Repo, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(FromCustom(c));
        }
        return list;
    }

    public static ModInfo Find(string id) => All().FirstOrDefault(m => m.Id == id);

    public static ModInfo FromCustom(CustomMod c) => new()
    {
        Id = "gh-" + c.Repo.Replace('/', '_').ToLowerInvariant(),
        Name = string.IsNullOrWhiteSpace(c.Name) ? c.Repo.Split('/').Last() : c.Name,
        Short = c.Repo.Split('/').Last(),
        Repo = c.Repo,
        Dll = c.Dll == null ? null : System.IO.Path.GetFileNameWithoutExtension(c.Dll),
        Author = c.Repo.Split('/').First(),
        Description = "自分で足した MOD (" + c.Repo + ")",
        Color = "#FF8F9BA6",
        Kind = ModKind.Other,
        Custom = true,
    };

    // "https://github.com/owner/repo/releases" や "owner/repo" から owner/repo を取り出す
    public static string ParseRepo(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = text.Trim();
        int gh = s.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
        if (gh >= 0) s = s.Substring(gh + "github.com/".Length);
        var parts = s.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        string owner = parts[0], repo = parts[1];
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repo = repo.Substring(0, repo.Length - 4);
        bool ok(string x) => x.Length > 0 && x.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.');
        return ok(owner) && ok(repo) ? owner + "/" + repo : null;
    }

    // 入っている DLL の名前から、どの MOD か当てる (マップ MOD は足されているだけのことが多いので後回し)
    public static ModInfo ByDll(IEnumerable<string> plugins)
    {
        var files = plugins.ToList();
        return All().Where(m => !m.Addon).FirstOrDefault(m => files.Any(m.MatchesDll))
               ?? All().FirstOrDefault(m => files.Any(m.MatchesDll));
    }
}
