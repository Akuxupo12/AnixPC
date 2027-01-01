using System.Text.Json;
using System.Text.Json.Serialization;
using Totoro.Core.Helpers;
using Totoro.Core.Modules.Anime;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class AnixartLocalList
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Lock _lock = new();
    private Dictionary<long, Tracking>? _entries;

    internal static string FilePath => FileHelper.GetPath("anixart-list.json");

    public Dictionary<long, Tracking> GetAll()
    {
        lock (_lock)
        {
            return new(Entries);
        }
    }

    public Tracking? Get(long id)
    {
        lock (_lock)
        {
            return Entries.GetValueOrDefault(id);
        }
    }

    public Tracking Update(long id, Tracking changes)
    {
        lock (_lock)
        {
            var current = Entries.GetValueOrDefault(id);

            var tracking = new Tracking
            {
                Status = changes.Status ?? current?.Status,
                Score = changes.Score ?? current?.Score,
                WatchedEpisodes = changes.WatchedEpisodes ?? current?.WatchedEpisodes,
                StartDate = changes.StartDate ?? current?.StartDate,
                FinishDate = changes.FinishDate ?? current?.FinishDate,
                UpdatedAt = DateTime.Now
            };

            Entries[id] = tracking;
            Write();

            return tracking.Clone();
        }
    }

    public bool Remove(long id)
    {
        lock (_lock)
        {
            if (!Entries.Remove(id))
                return false;

            Write();
            return true;
        }
    }

    private Dictionary<long, Tracking> Entries => _entries ??= File.Exists(FilePath)
        ? JsonSerializer.Deserialize<Dictionary<long, Tracking>>(
            File.ReadAllText(FilePath), s_json) ?? []
        : [];

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_entries, s_json));
        File.Move(temp, FilePath, true);
    }
}
