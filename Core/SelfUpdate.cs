using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MrpLauncher.Core;

// ランチャー自身を最新にする (入れ直さなくていいように)。
// 新しい版は 2 か所から探す:
//   1. GitHub のリリース (Repo)。セットアップの exe を置いておけば、どの PC でも勝手に新しくなる
//   2. ダウンロードフォルダの AUModLauncherSetup.exe (新しい版を置いただけで、次に開いた時に入れ替わる)
// 動いている exe は消せないが名前は変えられるので、自分を .old にしてから新しい物を置き、開き直す
public static class SelfUpdate
{
    public const string Repo = "haru03741-glitch/AU-MOD-Launcher";
    private const string SetupName = "AUModLauncherSetup.exe";

    public sealed class Found
    {
        public Version Version;
        public string File;     // 手元の物
        public string Url;      // GitHub の物
        public long Size;
        public string From;
        public string Notes;    // GitHub のリリースに書いた「この版の中身」
    }

    public static Version Current => typeof(SelfUpdate).Assembly.GetName().Version;
    private static string SelfPath => Process.GetCurrentProcess().MainModule.FileName;

    private static IEnumerable<string> LocalCandidates()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, "Downloads", SetupName);
        yield return Path.Combine(home, "Downloads", "More-Roles-Plus", "MrpLauncher", "dist", SetupName);
    }

    // この exe が本当にこのランチャーか、版はいくつか (違えば null)
    public static Version VersionOf(string file)
    {
        try
        {
            if (!System.IO.File.Exists(file)) return null;
            var v = FileVersionInfo.GetVersionInfo(file);
            if (v.ProductName != SelfSetup.AppName) return null;
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, 0);
        }
        catch { return null; }
    }

    private static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), 0);

    // 今より新しい版があれば返す (無ければ null)
    public static async Task<Found> Check()
    {
        var cur = Norm(Current);
        Found best = null;
        foreach (string f in LocalCandidates())
        {
            var v = VersionOf(f);
            if (v != null && v > cur && (best == null || v > best.Version))
                best = new Found { Version = v, File = f, From = "ダウンロードフォルダ" };
        }
        try
        {
            var rels = await GitHub.Releases(Repo, true).ConfigureAwait(false);
            foreach (var r in rels.Where(r => !r.Prerelease))
            {
                var v = ModStore.ParseVersion(r.Tag);
                var asset = r.Assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && a.Name.IndexOf("AUModLauncher", StringComparison.OrdinalIgnoreCase) >= 0);
                if (v == null || asset == null) continue;
                v = Norm(v);
                if (best != null && v == best.Version && best.Notes == null) best.Notes = r.Notes; // 手元にある版の説明
                if (v > cur && (best == null || v > best.Version))
                    best = new Found { Version = v, Url = asset.Url, Size = asset.Size, From = "GitHub", Notes = r.Notes };
            }
        }
        catch { } // GitHub に無い・つながらない時は、手元の物だけ見る
        return best;
    }

    // 入れ替えて開き直す。true を返したら、呼んだ側はすぐ閉じる
    public static async Task<bool> Apply(Found f, Action<double> progress)
    {
        string self = SelfPath;
        string dir = Path.GetDirectoryName(self);
        string file = f.File;
        if (file == null)
        {
            file = Path.Combine(Path.GetTempPath(), "AUModLauncher-" + f.Version + ".exe");
            await GitHub.Download(f.Url, f.Size, file, progress).ConfigureAwait(false);
            if (VersionOf(file) is not Version got || Norm(got) != f.Version)
            {
                try { System.IO.File.Delete(file); } catch { }
                throw new LauncherException("ダウンロードした物が、このランチャーの新しい版ではありませんでした。");
            }
        }
        string next = Path.Combine(dir, Path.GetFileNameWithoutExtension(self) + ".new.exe");
        string old = self + ".old";
        System.IO.File.Copy(file, next, true);
        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
        System.IO.File.Move(self, old);           // 動いている自分は名前を変えるだけ
        try { System.IO.File.Move(next, self); }
        catch
        {
            System.IO.File.Move(old, self);       // 戻す
            throw;
        }
        if (f.File == null) try { System.IO.File.Delete(file); } catch { }
        Process.Start(new ProcessStartInfo(self, "--updated") { UseShellExecute = true, WorkingDirectory = dir });
        return true;
    }

    // 前の版の .old を片付ける (開き直した後)
    public static void CleanUp()
    {
        try
        {
            string old = SelfPath + ".old";
            for (int i = 0; i < 10 && System.IO.File.Exists(old); i++)
            {
                try { System.IO.File.Delete(old); }
                catch { System.Threading.Thread.Sleep(300); }
            }
        }
        catch { }
    }
}
