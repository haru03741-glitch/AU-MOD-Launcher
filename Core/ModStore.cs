using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MrpLauncher.Core;

// 入れた MOD 1 つ分の記録 (<ゲーム>\MrpLauncher\profiles\<id>\launcher.json)
public sealed class Profile
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Repo { get; set; }
    public string Tag { get; set; }
    public string Asset { get; set; }
    public string Dll { get; set; }
    public DateTime Installed { get; set; }
    // ゲームのフォルダの直下に置く物 (BepInEx・dotnet・winhttp.dll と、MOD が作ったデータのフォルダなど)
    public List<string> Items { get; set; } = new();
    // 足したマップ MOD
    public List<AddonInfo> Addons { get; set; } = new();
    public DateTime? LastPlayed { get; set; }
    public int PlayCount { get; set; }
    public int PlayMinutes { get; set; }
}

// バックアップ 1 つ分 (<ゲーム>\<保存先>ackups\<id>\<日時>_<種類>ackup.json)
public sealed class BackupInfo
{
    public string Kind { get; set; }   // settings: 設定とデータだけ / version: 前の版の一式
    public string Tag { get; set; }
    public string Reason { get; set; }
    public DateTime Date { get; set; }
    [ScriptIgnore] public string Dir { get; set; }
    [ScriptIgnore] public string Label => (Kind == "version" ? "前の版 " + (Tag ?? "") : "設定とデータ") + $"  ({Date:M/d HH:mm} {Reason})";
}

public sealed class AddonInfo
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Tag { get; set; }
    public List<string> Files { get; set; } = new(); // plugins の中に置いた物
}

// ゲームの直下に何が入っているかの記録 (<ゲーム>\MrpLauncher\state.json)
public sealed class StoreState
{
    public string Active { get; set; }
    // 読み込む前からゲームの直下にあった物。外す時、これに無い物は MOD が作った物としてしまう
    public List<string> Before { get; set; } = new();
    // 読み込んだ時にゲームの直下へ写した物
    public List<string> Loaded { get; set; } = new();
}

// MOD ごとに「ゲームの直下に置く一式」を別のフォルダに保存しておき、遊ぶ時にゲームの直下へ写して入れ直す。
// 外す時は、ゲームの直下の一式 (設定・MOD が作ったデータも) をまず別のフォルダへ保存してから消す。
public sealed class ModStore
{
    public static readonly string[] LoaderItems =
    {
        "BepInEx", "dotnet", "winhttp.dll", "winhttp.dll.disabled", "doorstop_config.ini", ".doorstop_version", "version.dll",
    };

    // 素の Among Us の物とランチャー・インストーラーの物。MOD の物として動かさない
    private static readonly string[] GameItems =
    {
        "Among Us.exe", "Among Us_Data", "GameAssembly.dll", "UnityPlayer.dll", "UnityCrashHandler64.exe", "UnityCrashHandler32.exe",
        "baselib.dll", "steam_api64.dll", "steam_api.dll", "steam_appid.txt", ".egstore", "MonoBleedingEdge", "D3D12", "AUModLauncher", "MrpLauncher",
        "MRP_Backups", "MRP_Language", "Among Us_BurstDebugInformation_DoNotShip",
    };

    // DLL だけの MOD に足す土台 (公式の BepInEx 6 be.735。MRP のインストーラーと同じ版)
    private const string BaseUrl = "https://builds.bepinex.dev/projects/bepinex_be/735/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.735%2B5fef357.zip";
    private const string BaseSha = "BADEF8112853A00939A0DF6CA143BC0A4E3DC02BD4D21B873302731BFA0E4DF4";

    public delegate void Report(double fraction, string message);

    public ModStore(Game game)
    {
        Game = game;
        Root = Settings.Moved(game.P("AUModLauncher"), game.P("MrpLauncher")); // 前の名前のフォルダは移す
        ProfilesDir = Path.Combine(Root, "profiles");
        SavedDir = Path.Combine(Root, "saved");
    }

    public Game Game { get; }
    public string Root { get; }
    public string ProfilesDir { get; }
    public string SavedDir { get; } // 消した MOD の設定 (入れ直した時に戻す)
    private string StateFile => Path.Combine(Root, "state.json");
    public string ProfileDir(string id) => Path.Combine(ProfilesDir, id);
    private static string MetaFile(string dir) => Path.Combine(dir, "launcher.json");

    // ---- 今の様子 ----

    public List<Profile> Profiles()
    {
        var list = new List<Profile>();
        if (!Directory.Exists(ProfilesDir)) return list;
        foreach (string dir in Directory.GetDirectories(ProfilesDir))
        {
            var p = ReadMeta(dir);
            if (p != null) list.Add(p);
        }
        return list;
    }

    public Profile Get(string id) => ReadMeta(ProfileDir(id));

    private static Profile ReadMeta(string dir)
    {
        try { return File.Exists(MetaFile(dir)) ? new JavaScriptSerializer().Deserialize<Profile>(File.ReadAllText(MetaFile(dir))) : null; }
        catch { return null; }
    }

    private void WriteMeta(Profile p) => File.WriteAllText(MetaFile(ProfileDir(p.Id)), new JavaScriptSerializer().Serialize(p));

    private StoreState ReadState()
    {
        try
        {
            if (File.Exists(StateFile)) return new JavaScriptSerializer().Deserialize<StoreState>(File.ReadAllText(StateFile)) ?? new StoreState();
            // 前の版の記録 (active.txt)
            string old = Path.Combine(Root, "active.txt");
            if (File.Exists(old)) return new StoreState { Active = File.ReadAllText(old).Trim() };
        }
        catch { }
        return new StoreState();
    }

    private void WriteState(StoreState s)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(StateFile, new JavaScriptSerializer().Serialize(s));
        string old = Path.Combine(Root, "active.txt");
        if (File.Exists(old)) File.Delete(old);
    }

    public bool HasLoader => LoaderItems.Any(i => File.Exists(Game.P(i)) || Directory.Exists(Game.P(i)));

    public List<string> GamePlugins()
    {
        string dir = Game.P("BepInEx", "plugins");
        return Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.dll", SearchOption.AllDirectories).Select(Path.GetFileName).ToList()
            : new List<string>();
    }

    // 今ゲームに入っている MOD の id。ランチャーの外で入れた物が入っている時は "?"、何も無ければ null
    public string Active()
    {
        if (!HasLoader) return null;
        string id = ReadState().Active;
        var p = id != null ? Get(id) : null;
        if (p != null && (p.Dll == null || GamePlugins().Contains(p.Dll, StringComparer.OrdinalIgnoreCase))) return id;
        return "?";
    }

    // ランチャーの外で入れた物が、一覧のどの MOD か (分からなければ null)
    public string ForeignId() => Catalog.ByDll(GamePlugins())?.Id;

    public string ForeignName()
    {
        var plugins = GamePlugins();
        var mod = Catalog.ByDll(plugins);
        if (mod != null) return mod.Name;
        return plugins.Count > 0 ? string.Join(", ", plugins.Take(3)) : "BepInEx";
    }

    // その MOD の plugins の場所 (読み込み中ならゲームの方)
    public string PluginsDirOf(string id) => Active() == id ? Game.P("BepInEx", "plugins") : Path.Combine(ProfileDir(id), "BepInEx", "plugins");

    public string ConfigDirOf(string id) => Active() == id ? Game.P("BepInEx", "config") : Path.Combine(ProfileDir(id), "BepInEx", "config");

    private List<string> RootEntries() => Directory.GetFileSystemEntries(Game.Path).Select(Path.GetFileName).ToList();

    // ---- 切り替え (保存してから入れ直す) ----
    //
    // しまってある一式 (profiles\<id>) は、遊んでいる間も消さずに残しておく。
    //   読み込む (Load)  : しまってある一式から、ゲームの直下へ「写して」入れ直す。しまってある方はそのまま
    //   外す   (Unload) : ゲームの直下の一式を、まず別のフォルダ (<id>.saving) へ丸ごと写して保存する。
    //                     写し終わってから古い一式と入れ替え、最後にゲームの直下から消す。
    //                     途中で失敗した時はゲームの直下には何もしないので、設定やデータが消えることはない。
    // 外す前には、その時の設定とデータを backups にも残す (最近の 5 回分)。

    private void Check()
    {
        if (Game.Running()) throw new LauncherException("Among Us が起動しています。閉じてからもう一度どうぞ。");
    }

    // ゲームの直下から MOD を外して、保存しておく (素の Among Us に戻る)
    public void Unload(Report report)
    {
        Check();
        string active = Active();
        var state = ReadState();
        if (active == null) { WriteState(new StoreState()); return; }
        if (active == "?") { Import(report); return; }

        var p = Get(active);
        string dir = ProfileDir(active);

        // ゲームから持ち帰る物: 土台・読み込んだ物・遊んでいる間に MOD がゲームの直下に作った物 (データのフォルダなど)
        var take = new List<string>(LoaderItems.Where(ExistsInGame));
        if (state.Loaded.Count > 0) take.AddRange(state.Loaded.Where(ExistsInGame));
        else take.AddRange(p.Items.Where(i => ExistsInGame(i) && !Exists(Path.Combine(dir, i)))); // 前の版の記録 (動かしていた頃)
        if (state.Before.Count > 0)
        {
            var before = new HashSet<string>(state.Before, StringComparer.OrdinalIgnoreCase);
            foreach (string n in RootEntries())
                if (!before.Contains(n) && !n.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) take.Add(n);
        }
        take = take.Where(i => !GameItems.Contains(i, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (string n in take) if (!p.Items.Contains(n, StringComparer.OrdinalIgnoreCase)) p.Items.Add(n);

        // 1. 別のフォルダへ丸ごと写して保存する
        string saving = dir + ".saving";
        TryDelete(saving);
        Directory.CreateDirectory(saving);
        try
        {
            long total = take.Sum(i => SizeOf(Game.P(i))), done = 0;
            foreach (string item in take)
                CopyItem(Game.P(item), Path.Combine(saving, item), n =>
                {
                    done += n;
                    report?.Invoke(0.05 + 0.5 * (total == 0 ? 1 : (double)done / total), $"{p.Name} を保存しています ({Size(done)} / {Size(total)})");
                });
            // ゲームに出さなかった物 (素のゲームに同じ名前があった物) は、しまってある方から持ってくる
            if (Directory.Exists(dir))
                foreach (string entry in Directory.GetFileSystemEntries(dir))
                {
                    string n = Path.GetFileName(entry);
                    if (n.Equals("launcher.json", StringComparison.OrdinalIgnoreCase) || Exists(Path.Combine(saving, n))) continue;
                    CopyItem(entry, Path.Combine(saving, n), null);
                }
            File.WriteAllText(MetaFile(saving), new JavaScriptSerializer().Serialize(p));
        }
        catch
        {
            TryDelete(saving); // ゲームの直下はそのまま
            throw;
        }

        // 2. 今の設定とデータを backups にも残す
        report?.Invoke(0.6, "設定のバックアップを取っています");
        try { BackupSettings(active, saving, "切り替え"); }
        catch { }

        // 3. 保存した物と、古い一式を入れ替える
        string trash = dir + ".old";
        TryDelete(trash);
        if (Directory.Exists(dir)) Directory.Move(dir, trash);
        Directory.Move(saving, dir);
        TryDelete(trash);

        // 4. 保存できたので、ゲームの直下から消す
        report?.Invoke(0.75, $"{p.Name} を外しています");
        foreach (string item in take) DeletePath(Game.P(item));
        WriteState(new StoreState());
    }

    // ランチャーの外で入れた物を、MOD 1 つとして保存する (後でまた選べる)
    public Profile Import(Report report)
    {
        Check();
        // 前に読み込んでいた物が外から上書きされて空になっていれば、片付ける
        string last = ReadState().Active;
        if (last != null && Directory.Exists(ProfileDir(last)) && !Directory.Exists(Path.Combine(ProfileDir(last), "BepInEx"))) Retire(last, "空になっていた");

        var plugins = GamePlugins();
        var mod = Catalog.ByDll(plugins);
        string dll = (mod != null ? plugins.FirstOrDefault(mod.MatchesDll) : null)
                     ?? plugins.OrderByDescending(f => SafeSize(Game.P("BepInEx", "plugins", f))).FirstOrDefault();
        string id = mod?.Id ?? "imported-" + (dll != null ? Path.GetFileNameWithoutExtension(dll).ToLowerInvariant() : DateTime.Now.ToString("yyyyMMddHHmmss"));
        string dir = ProfileDir(id);
        string name = mod?.Name ?? dll ?? "MOD";
        string ver = DllVersion(dll != null ? Game.P("BepInEx", "plugins", dll) : null);
        var items = LoaderItems.Where(ExistsInGame).ToList();

        // 別のフォルダへ写して保存してから、ゲームの直下から消す
        string saving = dir + ".saving";
        TryDelete(saving);
        Directory.CreateDirectory(saving);
        var p = new Profile
        {
            Id = id,
            Name = mod?.Name ?? (dll != null ? Path.GetFileNameWithoutExtension(dll) : "取り込んだ MOD"),
            Repo = mod?.Repo,
            Tag = ver,
            Asset = "(取り込み)",
            Dll = dll,
            Installed = DateTime.Now,
            Items = items,
        };
        try
        {
            long total = items.Sum(i => SizeOf(Game.P(i))), done = 0;
            foreach (string item in items)
                CopyItem(Game.P(item), Path.Combine(saving, item), n =>
                {
                    done += n;
                    report?.Invoke(0.05 + 0.5 * (total == 0 ? 1 : (double)done / total), $"入っていた {name} を保存しています ({Size(done)} / {Size(total)})");
                });
            File.WriteAllText(MetaFile(saving), new JavaScriptSerializer().Serialize(p));
        }
        catch
        {
            TryDelete(saving);
            throw;
        }
        // 同じ MOD を前に保存してあれば、古い方はバックアップへ (今入っていた方を使う)
        if (Directory.Exists(dir)) Retire(id, "取り込みで入れ替え");
        Directory.CreateDirectory(ProfilesDir);
        Directory.Move(saving, dir);
        try { BackupSettings(id, dir, "取り込み"); }
        catch { }
        foreach (string item in items) DeletePath(Game.P(item));
        WriteState(new StoreState());
        return p;
    }

    // 名前だけで wiki の開発終了に当たるか (zip の名前や、自分で足した MOD 用)
    public static bool IsEndedName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return WikiStatus.Of(new ModInfo { Name = name }) == ModStatus.Ended
               || Catalog.All().Any(m => m.Status == ModStatus.Ended && (WikiStatus.Key(m.Name) == WikiStatus.Key(name) || WikiStatus.Key(m.Short) == WikiStatus.Key(name)));
    }

    public static string DllVersion(string path)
    {
        try
        {
            if (path == null || !File.Exists(path)) return null;
            string v = FileVersionInfo.GetVersionInfo(path).ProductVersion;
            return string.IsNullOrEmpty(v) ? null : "v" + v.Split('+', ' ')[0];
        }
        catch { return null; }
    }

    // 保存してある一式から、ゲームの直下へ写して入れ直す (保存してある方はそのまま残る)
    public void Load(string id, Report report)
    {
        Check();
        if (Active() == id) return;
        var p = Get(id) ?? throw new LauncherException("その MOD は入っていません。");
        Unload(report);
        string dir = ProfileDir(id);
        var before = RootEntries();
        var items = p.Items.Where(i => Exists(Path.Combine(dir, i)) && !ExistsInGame(i)).ToList(); // 素のゲームの物は上書きしない
        var loaded = new List<string>();
        try
        {
            long total = items.Sum(i => SizeOf(Path.Combine(dir, i))), done = 0;
            foreach (string item in items)
            {
                CopyItem(Path.Combine(dir, item), Game.P(item), n =>
                {
                    done += n;
                    report?.Invoke(0.8 + 0.2 * (total == 0 ? 1 : (double)done / total), $"{p.Name} を入れ直しています ({Size(done)} / {Size(total)})");
                });
                loaded.Add(item);
            }
        }
        catch
        {
            // 途中で失敗したら、写した分を消して素のゲームに戻す (保存してある方は無事)
            foreach (string item in loaded) DeletePath(Game.P(item));
            throw;
        }
        WriteState(new StoreState { Active = id, Before = before, Loaded = loaded });
    }

    // 遊んだ日と回数を残す
    public void MarkPlayed(string id)
    {
        try
        {
            var p = Get(id);
            if (p == null) return;
            p.LastPlayed = DateTime.Now;
            p.PlayCount++;
            WriteMeta(p);
        }
        catch { }
    }

    // keepSettings: 設定と MOD のデータを saved に残す (同じ MOD を入れ直すと戻る)
    public void Remove(string id, bool keepSettings, Report report)
    {
        Check();
        if (Active() == id) Unload(report);
        string dir = ProfileDir(id);
        report?.Invoke(0.5, "消しています");
        if (keepSettings && Directory.Exists(dir)) SaveSettings(id);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        if (!keepSettings)
        {
            TryDelete(Path.Combine(SavedDir, id));
            TryDelete(Path.Combine(BackupsDir, id));
        }
    }

    public bool HasSaved(string id) => Directory.Exists(Path.Combine(SavedDir, id));

    // 一式のうち、自分の設定と MOD のデータだけを saved\<id> へ写す
    private void SaveSettings(string id)
    {
        string src = ProfileDir(id), dest = Path.Combine(SavedDir, id);
        TryDelete(dest);
        Directory.CreateDirectory(dest);
        CopyKeep(src, dest);
    }

    // 古い一式を、丸ごとバックアップへ移す (前の版に戻せる)
    private void Retire(string id, string reason)
    {
        var old = Get(id);
        string dest = NewBackupDir(id, "version");
        Directory.Move(ProfileDir(id), dest);
        WriteBackupInfo(dest, new BackupInfo { Kind = "version", Tag = old?.Tag, Reason = reason, Date = DateTime.Now });
        Prune(id, "version", 1);
    }

    // ---- バックアップ ----

    public string BackupsDir => Path.Combine(Root, "backups");

    private string NewBackupDir(string id, string kind)
    {
        string dir = Path.Combine(BackupsDir, id, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "_" + kind);
        Directory.CreateDirectory(Path.GetDirectoryName(dir));
        return dir;
    }

    private static void WriteBackupInfo(string dir, BackupInfo b)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "backup.json"), new JavaScriptSerializer().Serialize(b));
    }

    // 設定とデータだけのバックアップ (小さい)
    private void BackupSettings(string id, string from, string reason)
    {
        string dest = NewBackupDir(id, "settings");
        Directory.CreateDirectory(dest);
        CopyKeep(from, dest);
        if (!Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Any()) { TryDelete(dest); return; }
        WriteBackupInfo(dest, new BackupInfo { Kind = "settings", Tag = Get(id)?.Tag, Reason = reason, Date = DateTime.Now });
        Prune(id, "settings", 5);
    }

    private void Prune(string id, string kind, int keep)
    {
        foreach (var b in Backups(id).Where(b => b.Kind == kind).Skip(keep)) TryDelete(b.Dir);
    }

    public List<BackupInfo> Backups(string id)
    {
        var list = new List<BackupInfo>();
        string dir = Path.Combine(BackupsDir, id);
        if (!Directory.Exists(dir)) return list;
        foreach (string d in Directory.GetDirectories(dir))
        {
            try
            {
                string f = Path.Combine(d, "backup.json");
                if (!File.Exists(f)) continue;
                var b = new JavaScriptSerializer().Deserialize<BackupInfo>(File.ReadAllText(f));
                b.Dir = d;
                list.Add(b);
            }
            catch { }
        }
        return list.OrderByDescending(b => b.Date).ToList();
    }

    // バックアップから戻す。設定のバックアップは設定とデータだけ、前の版のバックアップは中身ごと戻す (今の設定は残す)
    public void Restore(string id, BackupInfo b, Report report)
    {
        Check();
        bool wasActive = Active() == id;
        if (wasActive) Unload(report);
        string dir = ProfileDir(id);
        report?.Invoke(0.4, "バックアップから戻しています");
        if (b.Kind == "settings")
        {
            // 戻す前の設定もバックアップしておく
            try { BackupSettings(id, dir, "戻す前"); }
            catch { }
            foreach (string f in Directory.GetFiles(b.Dir, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(b.Dir.Length).TrimStart('\\');
                if (rel.Equals("backup.json", StringComparison.OrdinalIgnoreCase)) continue;
                string dest = Path.Combine(dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(f, dest, true);
            }
        }
        else
        {
            var cur = Get(id);
            string stage = dir + ".restore";
            TryDelete(stage);
            CopyItem(b.Dir, stage, null);
            File.Delete(Path.Combine(stage, "backup.json"));
            if (cur != null && Directory.Exists(dir)) Carry(dir, stage, cur.Addons);
            var restored = ReadMeta(stage) ?? cur;
            if (Directory.Exists(dir)) Retire(id, "前の版に戻す前");
            Directory.Move(stage, dir);
            if (restored != null)
            {
                restored.Items = Directory.GetFileSystemEntries(dir).Select(Path.GetFileName)
                    .Where(n => !n.Equals("launcher.json", StringComparison.OrdinalIgnoreCase)).ToList();
                restored.LastPlayed = cur?.LastPlayed;
                restored.PlayCount = cur?.PlayCount ?? 0;
                WriteMeta(restored);
            }
        }
        if (wasActive) Load(id, report);
        report?.Invoke(1, "バックアップから戻しました");
    }

    // 作り直せる物 (interop・cache) を消す。ゲームが更新されて MOD が起動しない時に効く
    public long ClearCache(string id)
    {
        Check();
        long freed = 0;
        var dirs = new List<string> { ProfileDir(id) };
        if (Active() == id) dirs.Add(Game.Path);
        foreach (string root in dirs)
            foreach (string d in new[] { "interop", "cache", "unity-libs" })
            {
                string path = Path.Combine(root, "BepInEx", d);
                if (!Directory.Exists(path)) continue;
                freed += DirSize(path);
                Directory.Delete(path, true);
            }
        return freed;
    }

    public string LogPath(string id) => Active() == id ? Game.P("BepInEx", "LogOutput.log") : Path.Combine(ProfileDir(id), "BepInEx", "LogOutput.log");

    // Among Us 本体が最後に更新された日 (GameAssembly.dll の日付)
    public DateTime? GameUpdated
    {
        get
        {
            try { return File.Exists(Game.P("GameAssembly.dll")) ? File.GetLastWriteTime(Game.P("GameAssembly.dll")) : null; }
            catch { return null; }
        }
    }

    private bool ExistsInGame(string item) => Exists(Game.P(item));
    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    // ---- 入れる ----

    // GitHub のリリースから入れる (入っていれば入れ替える。設定とデータは全部引き継ぐ)
    public async Task<Profile> Install(ModInfo mod, Release rel, Report report)
    {
        report ??= (_, _) => { };
        Check();
        if (!mod.Installable) throw new LauncherException($"{mod.Name} は開発が終わっているので入れられません。");
        string file = await FetchUsable(rel, mod, report, 0.02, 0.6).ConfigureAwait(false);
        return await InstallFile(mod.Id, mod.Name, mod.Repo, rel.Tag, mod, file, report).ConfigureAwait(false);
    }

    // 良い順に落としてみて、使える物を返す (ソースコードの zip などは飛ばす)
    private async Task<string> FetchUsable(Release rel, ModInfo mod, Report report, double from, double span)
    {
        var assets = GitHub.PickAssets(rel, Game.Platform, mod);
        if (assets.Count == 0) throw new LauncherException("このリリースには入れられる物 (zip か dll) がありません。");
        foreach (var asset in assets)
        {
            string file = await Fetch(asset, report, from, span).ConfigureAwait(false);
            if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !IsSourceZip(file)) return file;
            File.Delete(file);
        }
        throw new LauncherException("このリリースには、ソースコード以外に入れられる物がありません。");
    }

    // ビルドする前のソースコードの zip か (BepInEx が無く、.csproj や .sln がある)
    private static bool IsSourceZip(string file)
    {
        try
        {
            using var z = ZipFile.OpenRead(file);
            var names = z.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            if (BepInExPrefix(z.Entries.Where(e => e.Name.Length > 0).ToList()) != null) return false;
            return names.Any(n => n.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".sln", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private async Task<string> Fetch(Asset asset, Report report, double from, double span)
    {
        Directory.CreateDirectory(Root);
        string tmp = Path.Combine(Root, "tmp");
        Directory.CreateDirectory(tmp);
        string file = Path.Combine(tmp, asset.Name);
        report(from, $"{asset.Name} をダウンロードしています");
        await GitHub.Download(asset.Url, asset.Size, file, f => report(from + span * f, $"{asset.Name} をダウンロード中 {f:P0}")).ConfigureAwait(false);
        return file;
    }

    // 手元の zip / dll から入れる
    public async Task<Profile> InstallFile(string id, string name, string repo, string tag, ModInfo mod, string file, Report report)
    {
        report ??= (_, _) => { };
        Check();
        // 開発が終わった MOD は、どこから (GitHub・zip・dll) でも入れない
        var known = mod ?? Catalog.Find(id);
        if (known?.Status == ModStatus.Ended || IsEndedName(name))
            throw new LauncherException($"{known?.Name ?? name} は開発が終わっている (サ終した) ので入れられません。");
        if (!Game.Is64Bit) throw new LauncherException("このゲームは 32bit 版 (itch.io など) なので入れられません。");
        string tmp = Path.Combine(Root, "tmp");
        Directory.CreateDirectory(tmp);
        string stage = Path.Combine(tmp, "stage-" + id);
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        Directory.CreateDirectory(stage);

        report(0.65, "展開しています");
        string mainDll;
        if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) mainDll = ExtractZip(file, stage, known);
        else
        {
            string plugins = Path.Combine(stage, "BepInEx", "plugins");
            Directory.CreateDirectory(plugins);
            File.Copy(file, Path.Combine(plugins, Path.GetFileName(file)), true);
            mainDll = Path.GetFileName(file);
        }

        // BepInEx が入っていない (DLL だけの) 時は土台を足す
        if (!File.Exists(Path.Combine(stage, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll")) || !File.Exists(Path.Combine(stage, "winhttp.dll")))
        {
            report(0.75, "BepInEx (MOD の土台) を用意しています");
            string baseZip = await BaseZip(f => report(0.75 + 0.1 * f, $"BepInEx をダウンロード中 {f:P0}")).ConfigureAwait(false);
            using var z = ZipFile.OpenRead(baseZip);
            foreach (var e in z.Entries.Where(e => e.Name.Length > 0))
            {
                string dest = Path.Combine(stage, e.FullName.Replace('/', '\\'));
                if (File.Exists(dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                e.ExtractToFile(dest);
            }
        }

        report(0.88, "入れ替えています (設定とデータは引き継ぎます)");
        string dir = ProfileDir(id);
        bool wasActive = Active() == id;
        // ランチャーの外で入れた同じ MOD がゲームに入っていれば、先に取り込んでから入れ替える
        if (!wasActive && Active() == "?" && ForeignId() == id)
        {
            Import(report);
            wasActive = true;
        }
        if (wasActive && Active() == id) Unload(report);
        var old = Get(id);
        if (old != null && Directory.Exists(dir)) Carry(dir, stage, old.Addons);
        else if (HasSaved(id)) Carry(Path.Combine(SavedDir, id), stage, null); // 前に消した時の設定を戻す
        // 前の版は丸ごとバックアップへ (「前の版に戻す」で戻せる)
        if (Directory.Exists(dir))
        {
            if (old != null) Retire(id, "更新する前");
            else Directory.Delete(dir, true);
        }
        Directory.CreateDirectory(ProfilesDir);
        Directory.Move(stage, dir);
        TryDelete(Path.Combine(SavedDir, id));

        var items = Directory.GetFileSystemEntries(dir).Select(Path.GetFileName)
            .Where(n => !n.Equals("launcher.json", StringComparison.OrdinalIgnoreCase))
            .Where(n => !GameItems.Contains(n, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var p = new Profile
        {
            Id = id, Name = name, Repo = repo, Tag = tag, Asset = Path.GetFileName(file), Dll = mainDll, Installed = DateTime.Now, Items = items,
            Addons = old?.Addons ?? new List<AddonInfo>(),
            LastPlayed = old?.LastPlayed,
            PlayCount = old?.PlayCount ?? 0,
        };
        WriteMeta(p);
        TryDelete(tmp);
        if (wasActive) Load(id, report);
        report(1, $"{name} {tag} を入れました");
        return p;
    }

    // zip の中の BepInEx の場所を探して、その階層ごと取り出す。BepInEx が無ければ DLL を plugins へ
    private static string ExtractZip(string zipPath, string stage, ModInfo mod)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = zip.Entries.Where(e => e.Name.Length > 0).ToList();
        string prefix = BepInExPrefix(files);

        string stageFull = Path.GetFullPath(stage) + "\\";
        if (prefix != null)
        {
            foreach (var e in files)
            {
                string n = e.FullName.Replace('\\', '/');
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string rel = n.Substring(prefix.Length);
                string top = rel.Split('/')[0];
                if (GameItems.Contains(top, StringComparer.OrdinalIgnoreCase)) continue;
                string dest = Path.GetFullPath(Path.Combine(stage, rel.Replace('/', '\\')));
                if (!dest.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase)) continue; // zip の外へ書く名前は無視
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                e.ExtractToFile(dest, true);
            }
        }
        else
        {
            string plugins = Path.Combine(stage, "BepInEx", "plugins");
            Directory.CreateDirectory(plugins);
            foreach (var e in files.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                e.ExtractToFile(Path.Combine(plugins, e.Name), true);
        }

        string pluginsDir = Path.Combine(stage, "BepInEx", "plugins");
        var dlls = Directory.Exists(pluginsDir) ? Directory.GetFiles(pluginsDir, "*.dll", SearchOption.AllDirectories) : new string[0];
        if (dlls.Length == 0) throw new LauncherException("zip の中に MOD の DLL が見つかりませんでした。");
        var main = mod != null ? dlls.FirstOrDefault(f => mod.MatchesDll(Path.GetFileName(f))) : null;
        return Path.GetFileName(main ?? dlls.OrderByDescending(f => new FileInfo(f).Length).First());
    }

    private static string BepInExPrefix(List<ZipArchiveEntry> files)
    {
        string prefix = null;
        foreach (var e in files)
        {
            string n = e.FullName.Replace('\\', '/');
            int at;
            if (n.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase)) at = 0;
            else
            {
                int i = n.IndexOf("/BepInEx/", StringComparison.OrdinalIgnoreCase);
                if (i < 0) continue;
                at = i + 1;
            }
            string pre = n.Substring(0, at);
            if (prefix == null || pre.Length < prefix.Length) prefix = pre;
        }
        return prefix;
    }

    // 入れ替える前の物から、自分で変えた設定・MOD のデータ・足したマップ MOD・作り直しに時間のかかる物を引き継ぐ
    private static void Carry(string oldDir, string stage, List<AddonInfo> addons)
    {
        CopyKeep(oldDir, stage);
        // 自分で切ったプラグイン (.dll.off) は、新しい版でも切ったままにする
        string sp = Path.Combine(stage, "BepInEx", "plugins");
        if (Directory.Exists(sp))
            foreach (string off in Directory.GetFiles(sp, "*.dll.off", SearchOption.AllDirectories))
            {
                string on = off.Substring(0, off.Length - 4);
                if (File.Exists(on)) File.Delete(on);
            }
        // 足したマップ MOD の DLL
        if (addons != null)
            foreach (string f in addons.SelectMany(a => a.Files))
            {
                string from = Path.Combine(oldDir, "BepInEx", "plugins", f), to = Path.Combine(stage, "BepInEx", "plugins", f);
                if (File.Exists(from) && !File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to); }
            }
        // BepInEx の土台が同じなら interop なども使い回せる (初回起動が速い)
        string a = Path.Combine(oldDir, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll");
        string b = Path.Combine(stage, "BepInEx", "core", "BepInEx.Unity.IL2CPP.dll");
        if (File.Exists(a) && File.Exists(b) && Hash(a) == Hash(b))
            foreach (string d in new[] { "interop", "unity-libs", "cache" })
            {
                string from = Path.Combine(oldDir, "BepInEx", d), to = Path.Combine(stage, "BepInEx", d);
                if (Directory.Exists(from) && !Directory.Exists(to)) CopyDir(from, to);
            }
    }

    // 設定とデータを写す。設定 (BepInEx\config) は自分の方を優先し、それ以外は新しい物に無い物だけ足す。
    // MOD の本体 (plugins / patchers / core の DLL)・土台・ログ・作り直す物は写さない
    private static void CopyKeep(string from, string to)
    {
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string rel = f.Substring(from.Length).TrimStart('\\');
            string low = rel.ToLowerInvariant();
            if (low == "launcher.json") continue;
            string top = low.Split('\\')[0];
            bool inBep = top == "bepinex";
            if (!inBep && LoaderItems.Contains(rel.Split('\\')[0], StringComparer.OrdinalIgnoreCase)) continue; // dotnet・winhttp.dll など
            if (inBep)
            {
                string sub = low.Split('\\').Length > 1 ? low.Split('\\')[1] : "";
                if (sub is "core" or "interop" or "unity-libs" or "cache" or "patchers") continue;
                if (sub == "plugins" && (low.EndsWith(".dll") || low.EndsWith(".pdb"))) continue;
                if (low.EndsWith(".log")) continue;
            }
            string dest = Path.Combine(to, rel);
            bool config = low.StartsWith(@"bepinex\config\");
            if (File.Exists(dest) && !config) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(f, dest, true);
        }
    }

    // ---- マップ MOD を足す ----

    public async Task AddAddon(string id, ModInfo addon, Release rel, Report report)
    {
        report ??= (_, _) => { };
        Check();
        var p = Get(id) ?? throw new LauncherException("足す先の MOD が入っていません。");
        if (addon.Status == ModStatus.Ended) throw new LauncherException($"{addon.Name} は開発が終わっているので入れられません。");
        string file = await FetchUsable(rel, addon, report, 0.05, 0.75).ConfigureAwait(false);
        report(0.85, $"{p.Name} に {addon.Name} を足しています");

        string plugins = PluginsDirOf(id);
        Directory.CreateDirectory(plugins);
        var old = p.Addons.FirstOrDefault(a => a.Id == addon.Id);
        if (old != null)
            foreach (string f in old.Files) { string path = Path.Combine(plugins, f); if (File.Exists(path)) File.Delete(path); }

        var placed = new List<string>();
        if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(file);
            var files = zip.Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList();
            string prefix = BepInExPrefix(zip.Entries.Where(e => e.Name.Length > 0).ToList());
            if (prefix != null) files = files.Where(e => e.FullName.Replace('\\', '/').StartsWith(prefix + "BepInEx/plugins/", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var e in files)
            {
                string dest = Path.Combine(plugins, e.Name);
                bool main = addon.MatchesDll(e.Name);
                // 足りない物 (Reactor など) だけ足す。元の MOD が持っている物は上書きしない
                if (File.Exists(dest) && !main) continue;
                e.ExtractToFile(dest, true);
                placed.Add(e.Name);
            }
        }
        else
        {
            File.Copy(file, Path.Combine(plugins, Path.GetFileName(file)), true);
            placed.Add(Path.GetFileName(file));
        }
        if (placed.Count == 0) throw new LauncherException("足せる DLL が見つかりませんでした。");
        p.Addons.RemoveAll(a => a.Id == addon.Id);
        p.Addons.Add(new AddonInfo { Id = addon.Id, Name = addon.Name, Tag = rel.Tag, Files = placed });
        WriteMeta(p);
        TryDelete(Path.Combine(Root, "tmp"));
        report(1, $"{p.Name} に {addon.Name} {rel.Tag} を足しました");
    }

    public void RemoveAddon(string id, string addonId)
    {
        Check();
        var p = Get(id);
        var a = p?.Addons.FirstOrDefault(x => x.Id == addonId);
        if (a == null) return;
        string plugins = PluginsDirOf(id);
        foreach (string f in a.Files) { string path = Path.Combine(plugins, f); if (File.Exists(path)) File.Delete(path); }
        p.Addons.Remove(a);
        WriteMeta(p);
    }

    // ---- 設定の書き出し・読み込み ----

    public string ExportSettings(string id, string zipPath)
    {
        string cfg = ConfigDirOf(id);
        if (!Directory.Exists(cfg)) throw new LauncherException("まだ設定がありません (一度遊ぶと作られます)。");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        ZipFile.CreateFromDirectory(cfg, zipPath);
        return zipPath;
    }

    public void ImportSettings(string id, string zipPath)
    {
        Check();
        string cfg = ConfigDirOf(id);
        Directory.CreateDirectory(cfg);
        using var zip = ZipFile.OpenRead(zipPath);
        string full = Path.GetFullPath(cfg) + "\\";
        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
        {
            string dest = Path.GetFullPath(Path.Combine(cfg, e.FullName.Replace('/', '\\')));
            if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            e.ExtractToFile(dest, true);
        }
    }

    private static async Task<string> BaseZip(Action<double> progress)
    {
        string dir = Path.Combine(Settings.Dir, "cache");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.735.zip");
        if (File.Exists(file) && Sha256(file) == BaseSha) return file;
        string tmp = file + ".download";
        await GitHub.Download(BaseUrl, 0, tmp, progress).ConfigureAwait(false);
        if (Sha256(tmp) != BaseSha)
        {
            File.Delete(tmp);
            throw new LauncherException("BepInEx のダウンロードが壊れていました。もう一度どうぞ。");
        }
        if (File.Exists(file)) File.Delete(file);
        File.Move(tmp, file);
        return file;
    }

    // ---- 遊んだ時間 ----

    public void AddPlayTime(string id, int minutes)
    {
        try
        {
            var p = Get(id);
            if (p == null || minutes <= 0) return;
            p.PlayMinutes += minutes;
            WriteMeta(p);
        }
        catch { }
    }

    // ---- プラグインのオン/オフ (.dll ⇔ .dll.off) ----

    public sealed class PluginFile
    {
        public string Name;     // 拡張子 .dll の名前
        public bool Enabled;
        public bool Main;       // MOD の本体 (切れない)
        public long Size;
    }

    public List<PluginFile> Plugins(string id)
    {
        var p = Get(id);
        string dir = PluginsDirOf(id);
        var list = new List<PluginFile>();
        if (!Directory.Exists(dir)) return list;
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            bool on = f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            bool off = f.EndsWith(".dll.off", StringComparison.OrdinalIgnoreCase);
            if (!on && !off) continue;
            string rel = f.Substring(dir.Length).TrimStart('\\');
            string name = off ? rel.Substring(0, rel.Length - 4) : rel;
            list.Add(new PluginFile
            {
                Name = name, Enabled = on, Size = SafeSize(f),
                Main = p?.Dll != null && Path.GetFileName(name).Equals(p.Dll, StringComparison.OrdinalIgnoreCase),
            });
        }
        return list.OrderByDescending(x => x.Main).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void SetPlugin(string id, string name, bool enabled)
    {
        Check();
        var p = Get(id);
        if (p?.Dll != null && Path.GetFileName(name).Equals(p.Dll, StringComparison.OrdinalIgnoreCase))
            throw new LauncherException("MOD の本体は切れません。");
        string dir = PluginsDirOf(id);
        string on = Path.Combine(dir, name), off = on + ".off";
        if (enabled && File.Exists(off)) { if (File.Exists(on)) File.Delete(on); File.Move(off, on); }
        else if (!enabled && File.Exists(on)) { if (File.Exists(off)) File.Delete(off); File.Move(on, off); }
    }

    // ---- 設定ファイル ----

    public List<string> ConfigFiles(string id)
    {
        string dir = ConfigDirOf(id);
        if (!Directory.Exists(dir)) return new List<string>();
        return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => new[] { ".cfg", ".json", ".txt", ".ini", ".yaml", ".yml", ".xml" }.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => SafeSize(f) < 4 << 20)
            .Select(f => f.Substring(dir.Length).TrimStart('\\'))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string ReadConfig(string id, string rel) => File.ReadAllText(SafeConfigPath(id, rel));

    public void WriteConfig(string id, string rel, string text)
    {
        string path = SafeConfigPath(id, rel);
        // 書き換える前の物を残しておく
        try { BackupConfig(id, "設定ファイルの編集"); }
        catch { }
        File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
    }

    private string SafeConfigPath(string id, string rel)
    {
        string dir = Path.GetFullPath(ConfigDirOf(id)) + "\\";
        string path = Path.GetFullPath(Path.Combine(dir, rel));
        if (!path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) throw new LauncherException("その場所は開けません。");
        return path;
    }

    // 設定 (BepInEx\config) だけのバックアップ。遊んでいる最中でも取れる
    private void BackupConfig(string id, string reason)
    {
        string cfg = ConfigDirOf(id);
        if (!Directory.Exists(cfg)) return;
        string dest = NewBackupDir(id, "settings");
        CopyDir(cfg, Path.Combine(dest, "BepInEx", "config"));
        WriteBackupInfo(dest, new BackupInfo { Kind = "settings", Tag = Get(id)?.Tag, Reason = reason, Date = DateTime.Now });
        Prune(id, "settings", 5);
    }

    // ---- 設定セット (同じ MOD で、遊び方ごとの設定を切り替える) ----

    private string SetsDir(string id) => Path.Combine(Root, "configsets", id);

    public List<string> ConfigSets(string id) =>
        Directory.Exists(SetsDir(id)) ? Directory.GetDirectories(SetsDir(id)).Select(Path.GetFileName).OrderBy(n => n).ToList() : new List<string>();

    public void SaveConfigSet(string id, string name)
    {
        name = new string(name.Where(c => Path.GetInvalidFileNameChars().All(x => x != c)).ToArray()).Trim();
        if (name.Length == 0) throw new LauncherException("名前を入れてください。");
        string cfg = ConfigDirOf(id);
        if (!Directory.Exists(cfg)) throw new LauncherException("まだ設定がありません (一度遊ぶと作られます)。");
        string dest = Path.Combine(SetsDir(id), name);
        TryDelete(dest);
        CopyDir(cfg, dest);
        Directory.CreateDirectory(dest);
    }

    public void ApplyConfigSet(string id, string name)
    {
        Check();
        string src = Path.Combine(SetsDir(id), name);
        if (!Directory.Exists(src)) throw new LauncherException("その設定セットがありません。");
        BackupConfig(id, $"設定セット「{name}」にする前");
        string cfg = ConfigDirOf(id);
        Directory.CreateDirectory(cfg);
        CopyDir(src, cfg); // セットに無いファイルは今の物を残す (新しく増えた設定を消さない)
    }

    public void DeleteConfigSet(string id, string name) => TryDelete(Path.Combine(SetsDir(id), name));

    // ---- おそうじ ----

    public long TmpSize => DirSize(Path.Combine(Root, "tmp")) + (Directory.Exists(ProfilesDir)
        ? Directory.GetDirectories(ProfilesDir).Where(d => d.EndsWith(".saving") || d.EndsWith(".old") || d.EndsWith(".restore")).Sum(DirSize)
        : 0);
    public long BackupsSize => DirSize(BackupsDir);
    public long SavedSize => DirSize(SavedDir);

    public void CleanTmp()
    {
        Check();
        TryDelete(Path.Combine(Root, "tmp"));
        if (Directory.Exists(ProfilesDir))
            foreach (string d in Directory.GetDirectories(ProfilesDir).Where(d => d.EndsWith(".saving") || d.EndsWith(".old") || d.EndsWith(".restore")))
                TryDelete(d);
    }

    // MOD ごとに、いちばん新しい設定のバックアップだけ残す (前の版の一式は消す)
    public long CleanOldBackups()
    {
        long before = BackupsSize;
        if (!Directory.Exists(BackupsDir)) return 0;
        foreach (string dir in Directory.GetDirectories(BackupsDir))
        {
            string id = Path.GetFileName(dir);
            var list = Backups(id);
            var keep = list.FirstOrDefault(b => b.Kind == "settings");
            foreach (var b in list.Where(b => b != keep)) TryDelete(b.Dir);
        }
        return before - BackupsSize;
    }

    public long ClearAllCache() => Profiles().Sum(p => { try { return ClearCache(p.Id); } catch { return 0L; } });

    // 全部の MOD の設定を 1 つの zip に (MOD ごとのフォルダ)
    public int ExportAll(string zipPath)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        int n = 0;
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var p in Profiles())
        {
            string cfg = ConfigDirOf(p.Id);
            if (!Directory.Exists(cfg)) continue;
            foreach (string f in Directory.GetFiles(cfg, "*", SearchOption.AllDirectories))
                zip.CreateEntryFromFile(f, p.Id + "/" + f.Substring(cfg.Length).TrimStart('\\').Replace('\\', '/'));
            n++;
        }
        return n;
    }

    // ---- 小物 ----

    // ファイルかフォルダを写す (写した分のバイト数を progress へ)
    private static void CopyItem(string src, string dest, Action<long> progress)
    {
        if (Directory.Exists(src))
        {
            Directory.CreateDirectory(dest);
            foreach (string d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(dest, d.Substring(src.Length).TrimStart('\\')));
            foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(dest, f.Substring(src.Length).TrimStart('\\'));
                File.Copy(f, to, true);
                progress?.Invoke(SafeSize(f));
            }
        }
        else if (File.Exists(src))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(src, dest, true);
            progress?.Invoke(SafeSize(src));
        }
    }

    private static void DeletePath(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    private static long SizeOf(string path) => Directory.Exists(path) ? DirSize(path) : File.Exists(path) ? SafeSize(path) : 0;

    public static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0} MB" : $"{b / 1024.0:0} KB";

    private static void MoveItem(string src, string dest)
    {
        if (Directory.Exists(src))
        {
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            Directory.Move(src, dest);
        }
        else if (File.Exists(src))
        {
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(src, dest);
        }
    }

    private static void CopyDir(string from, string to)
    {
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(to, f.Substring(from.Length).TrimStart('\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(f, dest, true);
        }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch { }
    }

    private static long SafeSize(string f)
    {
        try { return new FileInfo(f).Length; }
        catch { return 0; }
    }

    private static string Hash(string f)
    {
        using var md5 = MD5.Create();
        using var s = File.OpenRead(f);
        return BitConverter.ToString(md5.ComputeHash(s));
    }

    private static string Sha256(string f)
    {
        using var sha = SHA256.Create();
        using var s = File.OpenRead(f);
        return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
    }

    public static long DirSize(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0; }
        catch { return 0; }
    }

    // "v1.2.3" / "1.2.3-beta" / "v519.27.1" → 比べられる版 (読めなければ null)
    public static Version ParseVersion(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"\d+(\.\d+){1,3}");
        return m.Success && Version.TryParse(m.Value, out var v) ? v : null;
    }

    // リリースの方が新しいか
    public static bool Newer(string latest, string have)
    {
        if (latest == null) return false;
        if (have == null) return true;
        if (have.StartsWith("手元")) return false;
        var a = ParseVersion(latest);
        var b = ParseVersion(have);
        if (a != null && b != null)
        {
            if (Norm(a) != Norm(b)) return Norm(a) > Norm(b);
            // 1.2.3-beta → 1.2.3 は新しい
            return have.Contains("-") && !latest.Contains("-") && !string.Equals(latest.TrimStart('v', 'V'), have.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
        }
        return !string.Equals(latest, have, StringComparison.OrdinalIgnoreCase);
    }

    private static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
