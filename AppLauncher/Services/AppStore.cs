using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using AppLauncher.Models;

namespace AppLauncher.Services;

/// <summary>
/// 管理下載到本機的各版本：root\&lt;id&gt;\&lt;版本&gt;\...。
/// 使用者替某個 APP 選了安裝位置時，改放在 &lt;選的資料夾&gt;\&lt;id&gt;\&lt;版本&gt;\...。
/// 每個版本各自一個資料夾，更新時不動舊版，所以舊版隨時都還能開。
/// 各 APP 的使用者資料在 %AppData%，與這裡無關，刪除版本不會刪到資料。
/// </summary>
/// <param name="installFolder">APP id → 使用者選的安裝位置；沒選的回傳 null，用 root。</param>
public sealed class AppStore(string root, Func<string, string?>? installFolder = null)
{
    /// <summary>安裝完成才寫入的標記檔，沒有它的資料夾視為沒裝好（例如下載到一半被關掉）。</summary>
    internal const string MarkerFile = ".launcher.json";
    /// <summary>更新後該刪、但當時還開著的舊版，放這個檔做記號，之後關掉或下次啟動時再刪。</summary>
    internal const string DeletePendingFile = ".delete-pending";
    private const string StagingPrefix = ".staging-";
    private const string TrashPrefix = ".trash-";

    private sealed record Marker(string Tag, string Exe, DateTime InstalledAt);

    public string Root { get; } = root;

    public string AppDirectory(AppDefinition app) => AppDirectoryIn(installFolder?.Invoke(app.Id) ?? Root, app);

    /// <summary>安裝位置選 folder 時，這個 APP 實際放的資料夾（folder 裡的 &lt;id&gt;，不會直接用 folder 本身）。</summary>
    public static string AppDirectoryIn(string folder, AppDefinition app) => Path.Combine(Path.GetFullPath(folder), app.Id);

    /// <summary>
    /// 檢查能不能把這個 APP 裝在 folder，不行時回傳原因（給使用者看的）。
    /// 會建立 folder 並試寫一個檔案，確定有寫入權限。
    /// </summary>
    public string? CheckInstallFolder(AppDefinition app, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            return "請選擇一個完整的資料夾路徑，例如 D:\\Apps";

        var target = AppDirectoryIn(folder, app);
        var current = AppDirectory(app);
        if (!SameFolder(target, current))
        {
            // 搬到自己裡面會一直複製下去
            if (IsInside(target, current)) return "不能選目前安裝位置裡面的資料夾";
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                return $"「{target}」已經有東西了，請選別的資料夾";
        }

        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".launcher-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"這個資料夾無法寫入（{ex.Message}），請選別的資料夾";
        }
    }

    /// <summary>
    /// 把已下載的版本搬到新的安裝位置。同一顆磁碟直接改名；不同磁碟先複製到新位置，
    /// 全部複製成功才刪掉舊的，失敗時新位置的複製品清掉、舊的不動。
    /// </summary>
    /// <param name="alwaysCopy">測試用：同一顆磁碟也走「複製再刪除」。</param>
    public void MoveApp(AppDefinition app, string newFolder, bool alwaysCopy = false)
    {
        var from = AppDirectory(app);
        var to = AppDirectoryIn(newFolder, app);
        if (SameFolder(from, to) || !Directory.Exists(from)) return;
        if (CheckInstallFolder(app, newFolder) is { } problem) throw new IOException(problem);

        if (Directory.Exists(to)) Directory.Delete(to); // 檢查過是空的
        if (!alwaysCopy && string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(from, to);
            return;
        }

        var staging = Path.Combine(Path.GetFullPath(newFolder), StagingPrefix + app.Id + "-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            CopyDirectory(from, staging);
            Directory.Move(staging, to);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
        TryDeleteDirectory(from); // 刪不乾淨也沒關係，新位置已經完整
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith(StagingPrefix) || name.StartsWith(TrashPrefix)) continue; // 殘留檔不用搬
            CopyDirectory(dir, Path.Combine(to, name));
        }
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<InstalledVersion> GetInstalled(AppDefinition app)
    {
        var dir = AppDirectory(app);
        if (!Directory.Exists(dir)) return [];

        var list = new List<InstalledVersion>();
        foreach (var versionDir in Directory.EnumerateDirectories(dir))
        {
            if (Path.GetFileName(versionDir).StartsWith('.')) continue;
            var marker = ReadMarker(versionDir);
            if (marker == null) continue;
            var exe = Path.Combine(versionDir, marker.Exe);
            if (File.Exists(exe))
                list.Add(new InstalledVersion(marker.Tag, versionDir, exe, marker.InstalledAt));
        }
        list.Sort((a, b) => VersionTag.Compare(b.Tag, a.Tag)); // 新的在前
        return list;
    }

    /// <summary>把下載好的檔案（zip 或 exe）裝成一個版本。同版本已存在時覆蓋。</summary>
    public InstalledVersion Install(AppDefinition app, string tag, string assetName, string downloadedFile)
    {
        var appDir = AppDirectory(app);
        Directory.CreateDirectory(appDir);
        var staging = Path.Combine(appDir, StagingPrefix + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                ZipFile.ExtractToDirectory(downloadedFile, staging);
            else
                File.Copy(downloadedFile, Path.Combine(staging, assetName));

            var exe = FindExe(staging, app.Exe)
                ?? throw new InvalidOperationException($"下載的檔案裡找不到 {app.Exe}");
            var relativeExe = Path.GetRelativePath(staging, exe);
            var installedAt = DateTime.Now;
            File.WriteAllText(Path.Combine(staging, MarkerFile),
                JsonSerializer.Serialize(new Marker(tag, relativeExe, installedAt)));

            var target = Path.Combine(appDir, SafeFolderName(tag));
            if (Directory.Exists(target)) MoveToTrashAndDelete(target);
            Directory.Move(staging, target);
            return new InstalledVersion(tag, target, Path.Combine(target, relativeExe), installedAt);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    /// <summary>
    /// 刪除一個版本。先把資料夾改名再刪：程式還開著時改名就會失敗，
    /// 這樣不會刪到一半留下壞掉的版本。
    /// </summary>
    public void Delete(InstalledVersion version)
    {
        try
        {
            MoveToTrashAndDelete(version.Directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{version.Tag} 無法刪除，可能還開著，請先關閉程式再試。", ex);
        }
    }

    /// <summary>
    /// 刪除比 tag 舊的版本（更新完成後用）。刪不掉的（還開著）做記號，回傳在 Kept，
    /// 之後由 DeletePending 或下次啟動的 CleanupLeftovers 再刪。
    /// </summary>
    public (List<string> Deleted, List<string> Kept) DeleteOlderThan(AppDefinition app, string tag)
    {
        var deleted = new List<string>();
        var kept = new List<string>();
        foreach (var v in GetInstalled(app).Where(v => VersionTag.Compare(v.Tag, tag) < 0))
        {
            try
            {
                Delete(v);
                deleted.Add(v.Tag);
            }
            catch (IOException)
            {
                MarkForDeletion(v);
                kept.Add(v.Tag);
            }
        }
        return (deleted, kept);
    }

    /// <summary>有記號的舊版裡，已經關掉的就刪掉。回傳刪掉的版本。</summary>
    public List<string> DeletePending(AppDefinition app)
    {
        var deleted = new List<string>();
        foreach (var v in GetInstalled(app).Where(IsMarkedForDeletion))
        {
            try
            {
                Delete(v);
                deleted.Add(v.Tag);
            }
            catch (IOException) { } // 還開著，下次再試
        }
        return deleted;
    }

    public static bool IsMarkedForDeletion(InstalledVersion version) =>
        File.Exists(Path.Combine(version.Directory, DeletePendingFile));

    private static void MarkForDeletion(InstalledVersion version)
    {
        try { File.WriteAllText(Path.Combine(version.Directory, DeletePendingFile), ""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // 記不了就留著，可以手動刪
    }

    public void DeleteAll(AppDefinition app)
    {
        foreach (var v in GetInstalled(app)) Delete(v);
        // 沒有其他版本了：清掉殘留的暫存資料夾，資料夾空了就一起刪掉。
        // 不整個遞迴刪除，以免使用者選的安裝位置裡剛好有不是啟動器放的檔案。
        var dir = AppDirectory(app);
        if (!Directory.Exists(dir) || GetInstalled(app).Count > 0) return;
        CleanupLeftoversIn(dir);
        try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>開啟這個版本，可以帶參數（例如 --root "D:\文件"）。回傳的 Process 用完要 Dispose。</summary>
    public static Process? Launch(InstalledVersion version, IReadOnlyList<string>? args = null) =>
        Process.Start(new ProcessStartInfo(version.ExePath)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(version.ExePath)!,
            Arguments = JoinArguments(args ?? []),
        });

    /// <summary>
    /// 組成命令列參數：有空白或引號的加上引號。引號前和結尾的反斜線要加倍，
    /// 不然「"D:\"」會被程式讀成「D:"」。
    /// </summary>
    internal static string JoinArguments(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"')) return arg;
        var sb = new System.Text.StringBuilder("\"");
        int backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            sb.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
            backslashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', backslashes * 2);
        return sb.Append('"').ToString();
    }

    /// <summary>清掉上次沒裝完或沒刪完的殘留資料夾，以及更新後當時還開著、沒刪成的舊版。</summary>
    /// <param name="apps">清單上的 APP：另外選了安裝位置的也一起清。</param>
    public void CleanupLeftovers(IEnumerable<AppDefinition>? apps = null)
    {
        var appDirs = Directory.Exists(Root) ? Directory.EnumerateDirectories(Root).ToList() : [];
        foreach (var app in apps ?? [])
        {
            var dir = AppDirectory(app);
            if (Directory.Exists(dir) && !appDirs.Any(d => SameFolder(d, dir))) appDirs.Add(dir);
        }
        foreach (var appDir in appDirs) CleanupLeftoversIn(appDir);
    }

    private static void CleanupLeftoversIn(string appDir)
    {
        IEnumerable<string> dirs;
        try { dirs = Directory.GetDirectories(appDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // 例如 USB 硬碟拔掉了
        foreach (var dir in dirs)
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith(StagingPrefix) || name.StartsWith(TrashPrefix)) TryDeleteDirectory(dir);
            else if (File.Exists(Path.Combine(dir, DeletePendingFile)))
            {
                try { MoveToTrashAndDelete(dir); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // 還開著，之後再刪
            }
        }
    }

    /// <summary>
    /// 在解壓後的資料夾裡找 exe，取最淺的一個。
    /// ClickOnce 安裝包裡的檔案可能是 xxx.exe.deploy，找到時把整個資料夾的 .deploy 去掉。
    /// </summary>
    internal static string? FindExe(string folder, string exeName)
    {
        var exe = Shallowest(Directory.EnumerateFiles(folder, exeName, SearchOption.AllDirectories));
        if (exe != null) return exe;

        var deploy = Shallowest(Directory.EnumerateFiles(folder, exeName + ".deploy", SearchOption.AllDirectories));
        if (deploy == null) return null;
        var deployDir = Path.GetDirectoryName(deploy)!;
        foreach (var file in Directory.GetFiles(deployDir, "*.deploy", SearchOption.AllDirectories))
            File.Move(file, file[..^".deploy".Length], overwrite: true);
        return deploy[..^".deploy".Length];
    }

    private static string? Shallowest(IEnumerable<string> paths) =>
        paths.OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

    internal static string SafeFolderName(string tag)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(tag.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (name.Length == 0 || name.StartsWith('.')) name = "_" + name;
        return name;
    }

    private static Marker? ReadMarker(string versionDir)
    {
        try
        {
            var path = Path.Combine(versionDir, MarkerFile);
            return File.Exists(path) ? JsonSerializer.Deserialize<Marker>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void MoveToTrashAndDelete(string dir)
    {
        var trash = Path.Combine(Path.GetDirectoryName(dir)!, TrashPrefix + Guid.NewGuid().ToString("N")[..8]);
        Directory.Move(dir, trash);
        TryDeleteDirectory(trash); // 刪不乾淨的下次啟動再清
    }

    private static void TryDeleteDirectory(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
