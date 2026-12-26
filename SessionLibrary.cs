using System.IO;
using System.Text.Json;

namespace Scribo;

internal sealed record RecentSession(string File, DateTimeOffset Used, int Pages, string? Preview);
internal sealed record RecoveryDraft(Guid Id, DateTimeOffset Modified);

internal sealed class SessionLibrary(string directory)
{
    internal const int Limit = 10;
    private string IndexPath => Path.Combine(directory, "recent.json");
    internal string DraftPath(Guid id) => Path.Combine(directory, $"{id:N}.scribo");

    internal static SessionLibrary Default()
    {
        string settings = Path.GetDirectoryName(AppSettings.SettingsFilePath)!;
        bool portable = Path.TrimEndingDirectorySeparator(settings).Equals(
            Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        return new SessionLibrary(portable ? Path.Combine(settings, "ScriboData") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scribo", "Sessions"));
    }

    // Never resolve, open, or test the existence of a recent path on startup.
    internal List<RecentSession> Recent()
    {
        if (!File.Exists(IndexPath)) return [];
        try
        {
            using var stream = File.OpenRead(IndexPath);
            if (stream.Length > 3_000_000) return [];
            var list = JsonSerializer.Deserialize<List<RecentSession>>(stream) ?? [];
            return list.Where(entry => entry != null && !string.IsNullOrEmpty(entry.File) &&
                    Path.IsPathFullyQualified(entry.File) && entry.File.EndsWith(".scribo", StringComparison.OrdinalIgnoreCase) &&
                    entry.Preview?.Length is null or <= 200_000)
                .DistinctBy(entry => entry.File, StringComparer.OrdinalIgnoreCase).Take(Limit).ToList();
        }
        catch (JsonException) { return []; }
    }

    internal void Remember(string file, int pages, string? preview)
    {
        string full = Path.GetFullPath(file);
        if (IsDraft(full)) return;
        var list = Recent();
        list.RemoveAll(entry => string.Equals(entry.File, full, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RecentSession(full, DateTimeOffset.Now, pages, preview is { Length: <= 200_000 } ? preview : null));
        Directory.CreateDirectory(directory);
        AtomicFile.Write(IndexPath, output => JsonSerializer.Serialize(output, list.Take(Limit)));
    }

    internal void ClearRecent() => File.Delete(IndexPath);

    internal bool IsDraft(string path) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _);

    internal List<RecoveryDraft> Drafts()
    {
        if (!Directory.Exists(directory)) return [];
        return new DirectoryInfo(directory).EnumerateFiles("*.scribo")
            .Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name), "N", out _))
            .Select(f => new RecoveryDraft(Guid.Parse(Path.GetFileNameWithoutExtension(f.Name)), f.LastWriteTimeUtc))
            .OrderByDescending(d => d.Modified).ToList();
    }

    internal void SaveDraft(Guid id, ScriboSession snapshot)
    {
        Directory.CreateDirectory(directory);
        SessionFile.Write(DraftPath(id), snapshot);
    }

    internal void DeleteDraft(Guid id) => File.Delete(DraftPath(id));
}

// Calls are coordinated on the dispatcher. A clear or document change always
// queues behind an outstanding autosave, so a late write cannot revive a draft.
internal sealed class RecoveryJournal(SessionLibrary library)
{
    private Task _last = Task.CompletedTask;
    private ScriboSession? _written;
    internal Guid? Active { get; private set; }
    internal bool Busy => !_last.IsCompleted;

    internal void Adopt(Guid id)
    {
        if (Active != null || Busy) throw new InvalidOperationException("Finish the current draft before restoring another.");
        Active = id;
        _written = null;
    }

    internal Task SaveAsync(ScriboSession data)
    {
        if (Busy) return _last;
        if (data.SameSnapshot(_written)) return Task.CompletedTask;
        var id = Active ??= Guid.NewGuid();
        return _last = Task.Run(() =>
        {
            library.SaveDraft(id, data);
            _written = data;
        });
    }

    internal Task ClearAsync()
    {
        if (Active is not Guid id) return Busy ? _last : Task.CompletedTask;
        Active = null;
        Task previous = _last;
        return _last = Task.Run(async () =>
        {
            try { await previous.ConfigureAwait(false); }
            catch (Exception ex) { Logger.LogException("Finishing recovery write", ex); }
            _written = null;
            library.DeleteDraft(id);
        });
    }
}
