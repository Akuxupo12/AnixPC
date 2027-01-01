using System.Globalization;
using System.Text.Json;
using Totoro.Core.Modules.Anime;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class AnixartMetadataProvider(
    AnixartSession session) : IAnimeMetadataProvider
{
    public Guid Id => AnixartModule.Id;
    public string Name => nameof(AnimeId.Anixart);

    public async Task<AnimeModel> GetAnimeAsync(long id)
    {
        using var document = await session.GetPublicAsync(
            $"release/{id}?details=true&extended_mode=true");

        var root = document.RootElement;

        if (!root.TryGetProperty("release", out var release))
            throw new InvalidOperationException("Anixart response does not contain a release.");

        return MapRelease(release);
    }

    public async Task<List<AnimeModel>> SearchAnimeAsync(string term)
    {
        if (string.IsNullOrWhiteSpace(term))
            return [];

        using var document = await session.PostPublicAsync(
            "search/releases/0",
            new { query = term },
            apiVersion: 2);

        var root = document.RootElement;

        if (root.TryGetProperty("releases", out var releases))
            return MapReleases(releases);

        if (root.TryGetProperty("content", out var content))
            return MapReleases(content);

        return [];
    }

    public Task<List<AnimeModel>> SearchAnimeAsync(AdvancedSearchRequest request)
    {
        return SearchAnimeAsync(request.Title ?? "");
    }

    public Task<List<EpisodeInfo>> GetEpisodesAsync(AnimeModel anime)
        => Task.FromResult(new List<EpisodeInfo>());

    public Task<List<CharacterModel>> GetCharactersAsync(long animeId)
        => Task.FromResult(new List<CharacterModel>());

    public Task<List<ReviewModel>> GetReviewsAsync(long animeId)
        => Task.FromResult(new List<ReviewModel>());

    public Task<List<string>> GetGenresAsync()
        => Task.FromResult(new List<string>());

    public Task<List<AnimeModel>> GetPopularAnimeAsync(CancellationToken ct)
        => Task.FromResult(new List<AnimeModel>());

    public Task<List<AnimeModel>> GetUpcomingAnimeAsync(CancellationToken ct)
        => Task.FromResult(new List<AnimeModel>());

    public Task<List<AnimeModel>> GetAiringTodayAsync(CancellationToken ct)
        => Task.FromResult(new List<AnimeModel>());

    public Task<List<AnimeModel>> GetSeasonAnimeAsync(Season season, CancellationToken ct)
        => Task.FromResult(new List<AnimeModel>());

    public Task<List<AnimeModel>> GetRelationsAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken ct)
        => Task.FromResult(new List<AnimeModel>());

    private static List<AnimeModel> MapReleases(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            return [];

        return element.EnumerateArray()
            .Select(MapRelease)
            .ToList();
    }

    private static AnimeModel MapRelease(JsonElement release)
    {
        var id = GetLong(release, "id");
        var titleRu = GetString(release, "title_ru");
        var titleOriginal = GetString(release, "title_original");
        var titleAlt = GetString(release, "title_alt");

        var totalEpisodes = GetInt(release, "episodes_total");
        var airedEpisodes = GetInt(release, "episodes_released");

        var grade = GetDouble(release, "grade");

        var genres = GetString(release, "genres")
            .Split(',', StringSplitOptions.RemoveEmptyEntries |
                        StringSplitOptions.TrimEntries);

        var status = totalEpisodes > 0 && airedEpisodes >= totalEpisodes
            ? AiringStatus.FinishedAiring
            : airedEpisodes > 0
                ? AiringStatus.CurrentlyAiring
                : AiringStatus.NotYetAired;

        return new AnimeModel
        {
            Id = id,
            ExternalIds = new AnimeId
            {
                Anixart = id
            },
            ServiceId = AnixartModule.Id,
            ServiceName = "Anixart",

            Title = string.IsNullOrWhiteSpace(titleRu)
                ? titleOriginal
                : titleRu,

            EngTitle = titleAlt,
            RomajiTitle = titleOriginal,

            Image = GetString(release, "image"),
            Description = GetString(release, "description"),

            TotalEpisodes = totalEpisodes > 0 ? totalEpisodes : null,
            AiredEpisodes = airedEpisodes,

            MeanScore = grade > 0
                ? (float)(grade * 20)
                : null,

            Popularity = GetInt(release, "favorites_count"),
            AiringStatus = status,
            Genres = genres,
            AlternateTitles = new[] { titleOriginal, titleAlt }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToArray()
        };
    }

    private static string GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    private static long GetLong(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.TryGetInt64(out var result)
            ? result
            : 0;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.TryGetInt32(out var result)
            ? result
            : 0;
    }

    private static double GetDouble(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return 0;

        if (value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out var result))
            return result;

        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out result))
            return result;

        return 0;
    }
}
