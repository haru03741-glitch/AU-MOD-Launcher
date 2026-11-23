using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MrpLauncher.Core;

// 「Among Us MOD 情報 wiki」(wikiwiki.jp/amonguas) のトップの一覧から、どの MOD が開発終了 (サ終) かを読む。
// 見出し (h2) が分類 (ホストMOD・開発休止中・開発終了 など)、その下の小見出し (h3) が MOD の名前になっている。
// 読めた結果は半日覚えておき、読めない時は前の結果か、ランチャーに書いてある状態を使う。
public static class WikiStatus
{
    public const string Url = "https://wikiwiki.jp/amonguas/";
    private static readonly string CacheFile = Path.Combine(Settings.Dir, "cache", "wiki-status.json");

    // 名前 (Key で比べる) → 状態
    private static Dictionary<string, ModStatus> _status;
    public static DateTime? ReadAt { get; private set; }
    public static int EndedCount => _status?.Count(x => x.Value == ModStatus.Ended) ?? 0;

    // 名前を比べやすくする ("TownOfHost-Y" と "TownOfHost_Y"、"MoreRolesPlus" と "More Roles Plus" を同じに)
    public static string Key(string name) => name == null ? null : Regex.Replace(name.ToLowerInvariant(), @"[\s\-_.()（）]", "");

    // その MOD の wiki での状態 (wiki に無ければ null)
    public static ModStatus? Of(ModInfo m)
    {
        var s = _status;
        if (s == null) return null;
        foreach (string n in new[] { m.WikiName, m.Name, m.Short })
            if (n != null && s.TryGetValue(Key(n), out var st)) return st;
        return null;
    }

    // 起動した時に 1 回。新しく読めたら true
    public static async Task<bool> Refresh(bool force = false)
    {
        if (_status == null) LoadCache();
        if (!force && ReadAt.HasValue && DateTime.Now - ReadAt.Value < TimeSpan.FromHours(12)) return false;
        try
        {
            using var c = GitHub.Client(TimeSpan.FromSeconds(20));
            byte[] bytes = await c.GetByteArrayAsync(Url).ConfigureAwait(false);
            var parsed = Parse(Encoding.UTF8.GetString(bytes));
            // ちゃんと読めた時だけ使う (作りが変わって何も読めない時は前のまま)
            if (parsed.Count < 5 || !parsed.ContainsValue(ModStatus.Active)) return false;
            _status = parsed;
            ReadAt = DateTime.Now;
            SaveCache();
            return true;
        }
        catch { return false; }
    }

    public static Dictionary<string, ModStatus> Parse(string html)
    {
        var result = new Dictionary<string, ModStatus>();
        ModStatus? section = null;
        foreach (Match m in Regex.Matches(html, @"<(h2|h3)[^>]*>(.*?)</h[23]>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            string text = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", "")).Trim();
            if (m.Groups[1].Value.Equals("h2", StringComparison.OrdinalIgnoreCase))
            {
                section = text.Contains("開発終了") || text.Contains("サービス終了") || text.Contains("配布終了") ? ModStatus.Ended
                    : text.Contains("休止") ? ModStatus.Paused
                    : text.Contains("計画") ? null
                    : text.IndexOf("MOD", StringComparison.OrdinalIgnoreCase) >= 0 || text.Contains("その他") ? ModStatus.Active
                    : null;
                continue;
            }
            if (section == null || text.Length == 0) continue;
            // "近アモ(Better CrewLink)" のような書き方は、かっこの中も名前として覚える
            result[Key(text)] = section.Value;
            var paren = Regex.Match(text, @"[(（]([^)）]+)[)）]");
            if (paren.Success) result[Key(paren.Groups[1].Value)] = section.Value;
        }
        return result;
    }

    private static void LoadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return;
            var d = new JavaScriptSerializer().Deserialize<CacheData>(File.ReadAllText(CacheFile));
            if (d?.Status == null) return;
            _status = d.Status.ToDictionary(x => x.Key, x => (ModStatus)Enum.Parse(typeof(ModStatus), x.Value));
            ReadAt = d.ReadAt;
        }
        catch { }
    }

    private static void SaveCache()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
            var d = new CacheData { ReadAt = ReadAt ?? DateTime.Now, Status = _status.ToDictionary(x => x.Key, x => x.Value.ToString()) };
            File.WriteAllText(CacheFile, new JavaScriptSerializer().Serialize(d));
        }
        catch { }
    }

    private sealed class CacheData
    {
        public DateTime ReadAt { get; set; }
        public Dictionary<string, string> Status { get; set; }
    }
}
