using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MrpLauncher.Core;

public sealed class Asset
{
    public string Name, Url;
    public long Size;
}

public sealed class Release
{
    public string Tag, Name, Url, Notes;
    public bool Prerelease;
    public DateTime Published;
    public List<Asset> Assets = new();
}

// GitHub のリリースを読む。
// API は名前を付けずに読むと 1 時間に 60 回までなので、30 分は覚えておき、使い切った時は普通のページから読む (版の一覧は最新だけになる)
public static class GitHub
{
    private static readonly Dictionary<string, (DateTime at, List<Release> list)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string CacheDir = Path.Combine(Settings.Dir, "cache");
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(30);
    private static DateTime _apiBlockedUntil = DateTime.MinValue;

    public static HttpClient Client(TimeSpan timeout, bool redirect = true)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirect }) { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AUModLauncher/" + typeof(GitHub).Assembly.GetName().Version);
        return c;
    }

    // 記録の形を変えたら v を上げる (前の形の物は読まない)
    private static string DiskFile(string repo) => Path.Combine(CacheDir, "v2_" + repo.Replace('/', '_') + ".json");

    public static async Task<List<Release>> Releases(string repo, bool force = false)
    {
        lock (Cache)
            if (!force && Cache.TryGetValue(repo, out var hit) && DateTime.Now - hit.at < Keep) return hit.list;

        string disk = DiskFile(repo);
        // 開き直した時も、少し前に読んだ物があればそれを使う
        if (!force && File.Exists(disk) && DateTime.Now - File.GetLastWriteTime(disk) < Keep)
        {
            var cached = ReadDisk(disk);
            if (cached != null) { lock (Cache) Cache[repo] = (DateTime.Now, cached); return cached; }
        }

        List<Release> list = null;
        Exception error = null;
        if (DateTime.Now >= _apiBlockedUntil)
        {
            try { list = await FromApi(repo).ConfigureAwait(false); }
            catch (Exception ex) { error = ex; }
        }
        bool notFound = error is LauncherException le && le.Message.Contains("見つかりません");
        if (list == null && !notFound)
        {
            try { list = await FromPage(repo).ConfigureAwait(false); error = null; }
            catch (Exception ex) { error ??= ex; }
        }
        if (list == null)
        {
            // つながらない時は前に読んだ物を使う (古くても)
            var old = File.Exists(disk) ? ReadDisk(disk) : null;
            if (old != null) return old;
            throw error ?? new LauncherException("リリースを読めませんでした。");
        }

        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(disk, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(list));
        }
        catch { }
        lock (Cache) Cache[repo] = (DateTime.Now, list);
        return list;
    }

    private static List<Release> ReadDisk(string file)
    {
        try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Release>>(File.ReadAllText(file)); }
        catch { return null; }
    }

    private static async Task<List<Release>> FromApi(string repo)
    {
        using var c = Client(TimeSpan.FromSeconds(20));
        var res = await c.GetAsync($"https://api.github.com/repos/{repo}/releases?per_page=15").ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.NotFound) throw new LauncherException($"GitHub に {repo} が見つかりません。");
        if ((int)res.StatusCode == 403 || (int)res.StatusCode == 429)
        {
            // 使い切った。しばらく API は使わない
            _apiBlockedUntil = DateTime.Now.AddMinutes(15);
            throw new LauncherException("GitHub に短い間に聞きすぎました。");
        }
        res.EnsureSuccessStatusCode();
        return Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    // API を使わない読み方: /releases/latest の行き先からタグを、expanded_assets のページから配布物を読む
    private static async Task<List<Release>> FromPage(string repo)
    {
        string tag;
        using (var c = Client(TimeSpan.FromSeconds(20), false))
        {
            var res = await c.GetAsync($"https://github.com/{repo}/releases/latest").ConfigureAwait(false);
            string loc = res.Headers.Location?.ToString();
            if (res.StatusCode == HttpStatusCode.NotFound || loc == null || !loc.Contains("/releases/tag/"))
                return new List<Release>();
            tag = Uri.UnescapeDataString(loc.Substring(loc.IndexOf("/releases/tag/", StringComparison.Ordinal) + "/releases/tag/".Length));
        }
        using var c2 = Client(TimeSpan.FromSeconds(20));
        string html = await c2.GetStringAsync($"https://github.com/{repo}/releases/expanded_assets/{Uri.EscapeDataString(tag)}").ConfigureAwait(false);
        var rel = new Release { Tag = CleanTag(tag), Name = tag, Url = $"https://github.com/{repo}/releases/tag/{Uri.EscapeDataString(tag)}" };
        foreach (Match m in Regex.Matches(html, "href=\"(/[^\"]+/releases/download/[^\"]+)\""))
        {
            string url = "https://github.com" + WebUtility.HtmlDecode(m.Groups[1].Value);
            string name = Uri.UnescapeDataString(url.Substring(url.LastIndexOf('/') + 1));
            if (rel.Assets.All(a => a.Name != name)) rel.Assets.Add(new Asset { Name = name, Url = url });
        }
        var dt = Regex.Match(html, "datetime=\"([^\"]+)\"");
        rel.Published = dt.Success && DateTime.TryParse(dt.Groups[1].Value, out var p) ? p : DateTime.Now;
        return new List<Release> { rel };
    }

    private static List<Release> Parse(string json)
    {
        var raw = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(json) ?? new();
        var list = new List<Release>();
        foreach (var r in raw)
        {
            if (r.TryGetValue("draft", out var d) && d is true) continue;
            var rel = new Release
            {
                Tag = CleanTag(r["tag_name"] as string),
                Name = r.TryGetValue("name", out var n) ? n as string : null,
                Url = r["html_url"] as string,
                Notes = r.TryGetValue("body", out var b) ? b as string : null,
                Prerelease = r.TryGetValue("prerelease", out var pre) && pre is true,
                Published = DateTime.TryParse(r["published_at"] as string, out var p) ? p : DateTime.MinValue,
            };
            if (r["assets"] is ArrayList assets)
                foreach (Dictionary<string, object> a in assets)
                    rel.Assets.Add(new Asset { Name = a["name"] as string, Url = a["browser_download_url"] as string, Size = Convert.ToInt64(a["size"]) });
            list.Add(rel);
        }
        return list;
    }

    // "v,v3.7.1.1,110,1668" のような区切りの多いタグは、版らしい所だけにする
    private static string CleanTag(string tag)
    {
        if (tag == null || !tag.Contains(",")) return tag;
        return tag.Split(',').FirstOrDefault(p => Regex.IsMatch(p, @"\d+\.\d+")) ?? tag;
    }

    public static async Task<Release> Latest(ModInfo mod, bool force = false)
    {
        var list = await Releases(mod.Repo, force).ConfigureAwait(false);
        bool pre = Settings.Current.AllowPrerelease;
        // 入れられる物 (zip か dll) があるリリースだけ
        return list.FirstOrDefault(r => (pre || !r.Prerelease) && PickAsset(r, GamePlatform.Steam, mod) != null);
    }

    // そのゲームに合う配布物を選ぶ。BepInEx ごと入った zip が一番良く、無ければ本体の DLL
    public static Asset PickAsset(Release rel, GamePlatform platform, ModInfo mod, bool dllOnly = false) => PickAssets(rel, platform, mod, dllOnly).FirstOrDefault();

    // 良い順に全部 (1 つ目がソースの zip だった時などに次を試す)
    public static List<Asset> PickAssets(Release rel, GamePlatform platform, ModInfo mod, bool dllOnly = false)
    {
        string mine = platform == GamePlatform.Epic ? "epic" : "steam";
        string other = platform == GamePlatform.Epic ? "steam" : "epic";
        int Score(Asset a)
        {
            string n = a.Name.ToLowerInvariant();
            int s = 0;
            if (n.EndsWith(".zip") && !dllOnly) s += 100;
            else if (n.EndsWith(".dll")) s += mod != null && mod.MatchesDll(a.Name) ? 50 : 10;
            else return int.MinValue;
            if (n.Contains(mine)) s += 20;
            else if (n.Contains(other)) s -= 30;
            foreach (string bad in new[] { "itch_only", "x86", "mono", "android", "apk", "source", "linux", "mac" })
                if (n.Contains(bad)) s -= 60;
            if (n.Contains("itch") && !n.Contains("steam")) s -= 40;
            if (n.Contains("msstore") && !n.Contains(mine)) s -= 40; // Microsoft Store 用 (Steam / Epic の名前が無い物)
            if (n.Contains("skin") || n.Contains("cosmetic")) s -= 3;
            if (n.EndsWith(".dll") && (n.Contains("skin") || n.Contains("voice") || n.Contains("-mono"))) s -= 30;
            return s;
        }
        return rel.Assets.Select(a => (a, s: Score(a))).Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.a).ToList();
    }

    public static async Task Download(string url, long size, string dest, Action<double> progress)
    {
        using var c = Client(TimeSpan.FromMinutes(15));
        using var res = await c.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        long total = res.Content.Headers.ContentLength ?? size, done = 0;
        using (var s = await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
        using (var fs = File.Create(dest))
        {
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
            {
                await fs.WriteAsync(buf, 0, n).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Invoke((double)done / total);
            }
        }
        long expect = size > 0 ? size : res.Content.Headers.ContentLength ?? 0;
        if (expect > 0 && new FileInfo(dest).Length != expect)
        {
            File.Delete(dest);
            throw new LauncherException("ダウンロードが途中で切れました。もう一度どうぞ。");
        }
    }
}
