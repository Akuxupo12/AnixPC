using Totoro.Core.Modules.Anime;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class AnixartTracker(
    AnixartLocalList localList,
    AnixartMetadataProvider metadataProvider) : IAnimeTracker
{
    public Guid Id => AnixartModule.Id;

    public string Name => nameof(AnimeId.Anixart);

    public bool KeepsListWhenSignedOut => true;

    public Task<Tracking> UpdateAsync(long id, Tracking tracking)
    {
        return Task.FromResult(localList.Update(id, tracking));
    }

    public Task<bool> RemoveAsync(long id)
    {
        return Task.FromResult(localList.Remove(id));
    }

    public async Task<List<AnimeModel>> GetUserListAsync(CancellationToken ct)
    {
        var entries = localList.GetAll();
        var result = new List<AnimeModel>();

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var anime = await metadataProvider.GetAnimeAsync(entry.Key);
                anime.Tracking = entry.Value.Clone();
                result.Add(anime);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // A failed API request must not prevent the rest of the list from loading.
            }
        }

        return result;
    }
}
