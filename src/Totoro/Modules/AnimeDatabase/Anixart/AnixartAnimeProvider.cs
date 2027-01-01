
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net.Http;
using Totoro.Core.Modules.Anime;
using Totoro.Core.Modules.Streaming;

namespace Totoro.Modules.AnimeDatabase.Anixart;

public sealed record AnixartDubber(long Id, string Name, int EpisodesCount, bool Pinned);
public sealed record AnixartSource(long Id, string Name, int EpisodesCount);

internal sealed class AnixartAnimeProvider(
    AnixartSession session, IHttpClientFactory httpClientFactory) : IAnimeProvider
{
    public Guid Id => AnixartModule.Id;
    public string Name => "Anixart";

    public async Task<List<ProviderShow>> SearchAsync(
        string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        using var document = await session.PostPublicAsync(
            "search/releases/0",
            new { query },
            apiVersion: 2,
            cancellationToken: ct);

        var root = document.RootElement;
        var releases = GetArray(root, "releases");

        if (releases.ValueKind != JsonValueKind.Array)
            releases = GetArray(root, "content");

        if (releases.ValueKind != JsonValueKind.Array)
            return [];

        var result = new List<ProviderShow>();

        foreach (var release in releases.EnumerateArray())
        {
            var id = GetLong(release, "id");
            if (id <= 0)
                continue;

            var title = GetString(release, "title_ru");
            if (string.IsNullOrWhiteSpace(title))
                title = GetString(release, "title_original");
            if (string.IsNullOrWhiteSpace(title))
                title = GetString(release, "title_alt");
            if (string.IsNullOrWhiteSpace(title))
                title = $"Anixart #{id}";

            result.Add(new ProviderShow(
                id.ToString(CultureInfo.InvariantCulture),
                title)
            {
                Image = GetString(release, "image"),
                Ids = new AnimeId { Anixart = id }
            });
        }

        return result;
    }

    public async Task<List<AnixartDubber>> GetDubbersAsync(
        string showId, CancellationToken ct)
    {
        if (!long.TryParse(showId, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var releaseId))
            return [];

        using var document = await session.GetPublicAsync(
            $"episode/{releaseId}", ct);

        var types = GetArray(document.RootElement, "types");
        if (types.ValueKind != JsonValueKind.Array)
            return [];

        return types.EnumerateArray()
            .Select(x => new AnixartDubber(
                GetLong(x, "id"),
                GetString(x, "name"),
                GetInt(x, "episodes_count"),
                GetBool(x, "pinned")))
            .Where(x => x.Id > 0 && x.EpisodesCount > 0)
            .OrderByDescending(x => x.Pinned)
            .ToList();
    }

    public async Task<List<AnixartSource>> GetSourcesAsync(
        string showId, long dubberId, CancellationToken ct)
    {
        if (!long.TryParse(showId, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var releaseId) ||
            dubberId <= 0)
            return [];

        using var document = await session.GetPublicAsync(
            $"episode/{releaseId}/{dubberId}", ct);

        var sources = GetArray(document.RootElement, "sources");
        if (sources.ValueKind != JsonValueKind.Array)
            return [];

        return sources.EnumerateArray()
            .Select(x => new AnixartSource(
                GetLong(x, "id"),
                GetString(x, "name"),
                GetInt(x, "episodes_count")))
            .Where(x => x.Id > 0 && x.EpisodesCount > 0)
            .ToList();
    }

    // Compatibility with IAnimeProvider. The Anixart screen will use
    // the explicit dubber/source overload below instead.
    public async Task<List<ProviderEpisode>> GetEpisodesAsync(
        string showId, CancellationToken ct)
    {
        var dubbers = await GetDubbersAsync(showId, ct);
        if (dubbers.Count == 0)
            return [];

        var sources = await GetSourcesAsync(showId, dubbers[0].Id, ct);
        if (sources.Count == 0)
            return [];

        return await GetEpisodesAsync(showId, dubbers[0].Id, sources[0].Id, ct);
    }

    public async Task<List<ProviderEpisode>> GetEpisodesAsync(
        string showId, long dubberId, long sourceId, CancellationToken ct)
    {
        if (!long.TryParse(showId, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var releaseId) ||
            dubberId <= 0 || sourceId <= 0)
            return [];

        using var document = await session.GetPublicAsync(
            $"episode/{releaseId}/{dubberId}/{sourceId}", ct);

        var episodes = GetArray(document.RootElement, "episodes");
        if (episodes.ValueKind != JsonValueKind.Array)
            return [];

        var result = new List<ProviderEpisode>();

        foreach (var item in episodes.EnumerateArray())
        {
            var position = GetLong(item, "position");

            result.Add(new ProviderEpisode(
                showId,
                $"{sourceId}:{position}",
                position + 1));
        }

        return result.OrderBy(x => x.Number).ToList();
    }

    public async Task<List<VideoServer>> GetServersAsync(
        ProviderEpisode episode, CancellationToken ct)
    {
        if (!long.TryParse(episode.ShowId, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var releaseId))
            return [];

        var parts = episode.Id.Split(':', 2);

        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var sourceId) ||
            !long.TryParse(parts[1], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var position))
            return [];

        using var document = await session.GetPublicAsync(
            $"episode/target/{releaseId}/{sourceId}/{position}?download=false",
            ct);

        var root = document.RootElement;

        if (!root.TryGetProperty("episode", out var target))
            return [];

        var url = GetString(target, "url");

        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp &&
             uri.Scheme != Uri.UriSchemeHttps))
            return [];

        if (GetBool(target, "iframe"))
        {
            if (uri.Host.Equals("kodikplayer.com", StringComparison.OrdinalIgnoreCase) ||
                uri.Host.EndsWith(".kodikplayer.com", StringComparison.OrdinalIgnoreCase))
                return await GetKodikServersAsync(uri, ct);

            return [];
        }

        return [new VideoServer("Anixart", uri)];
    }
    private async Task<List<VideoServer>> GetKodikServersAsync(
        Uri iframeUri, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient("kodik-client");

        var pageUri = new UriBuilder(iframeUri) { Query = string.Empty }.Uri;
        using var pageResponse = await client.GetAsync(pageUri, ct);
        if (!pageResponse.IsSuccessStatusCode)
{
    var body = await pageResponse.Content.ReadAsStringAsync(ct);
    throw new HttpRequestException(
        $"Kodik iframe HTTP {(int)pageResponse.StatusCode}: {body[..Math.Min(body.Length, 3000)]}");
}

        var html = await pageResponse.Content.ReadAsStringAsync(ct);

        static string Extract(string pattern, string text)
        {
            var match = Regex.Match(text, pattern, RegexOptions.Singleline);
            return match.Success ? match.Groups[1].Value : "";
        }

        var hash = Extract(@"\w+\.hash\s*=\s*'([^']*)'", html);
        var id = Extract(@"\w+\.id\s*=\s*'([^']*)'", html);
        var type = Extract(@"\w+\.type\s*=\s*'([^']*)'", html);
        var paramsText = Extract(@"var\s+urlParams\s*=\s*'(.*?)';", html);

        if (string.IsNullOrWhiteSpace(hash) ||
            string.IsNullOrWhiteSpace(id) ||
            string.IsNullOrWhiteSpace(type) ||
            string.IsNullOrWhiteSpace(paramsText))
            return [];

        using var paramsDocument = JsonDocument.Parse(paramsText);
        var query = new List<string>();

        foreach (var property in paramsDocument.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or
                JsonValueKind.Null or JsonValueKind.Undefined)
                continue;

            var value = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? ""
                : property.Value.ToString();

            query.Add(
                $"{Uri.EscapeDataString(property.Name)}={Uri.EscapeDataString(value)}");
        }

        query.Add($"type={Uri.EscapeDataString(type)}");
        query.Add($"hash={Uri.EscapeDataString(hash)}");
        query.Add($"id={Uri.EscapeDataString(id)}");

        var ftorUri = new Uri(
            iframeUri.GetLeftPart(UriPartial.Authority) +
            "/ftor?" + string.Join("&", query));

        using var ftorRequest = new HttpRequestMessage(HttpMethod.Get, ftorUri);
        ftorRequest.Headers.Referrer = null;

        using var ftorResponse = await client.SendAsync(ftorRequest, ct);
        if (!ftorResponse.IsSuccessStatusCode)
{
    var body = await ftorResponse.Content.ReadAsStringAsync(ct);
    throw new HttpRequestException(
        $"Kodik ftor HTTP {(int)ftorResponse.StatusCode}: {body[..Math.Min(body.Length, 3000)]}");
}

        using var responseDocument = JsonDocument.Parse(
            await ftorResponse.Content.ReadAsStringAsync(ct));

        if (!responseDocument.RootElement.TryGetProperty("links", out var links) ||
            links.ValueKind != JsonValueKind.Object)
            return [];

        var result = new List<(int Quality, VideoServer Server)>();

        foreach (var quality in links.EnumerateObject()
                     .OrderByDescending(x =>
                         int.TryParse(x.Name, out var q) ? q : 0))
        {
            if (quality.Value.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var source in quality.Value.EnumerateArray())
            {
                var encodedUrl = GetString(source, "src");
                if (string.IsNullOrWhiteSpace(encodedUrl))
                    continue;

                var directUrl = encodedUrl.Trim();

                if (!directUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !directUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                    !directUrl.StartsWith("//", StringComparison.Ordinal) &&
                    !directUrl.StartsWith("/", StringComparison.Ordinal))
                {
                    try
                    {
                        var chars = directUrl.ToCharArray();

                        for (var i = 0; i < chars.Length; i++)
                        {
                            if (chars[i] is >= 'a' and <= 'z')
                                chars[i] = (char)('a' + (chars[i] - 'a' + 18) % 26);
                            else if (chars[i] is >= 'A' and <= 'Z')
                                chars[i] = (char)('A' + (chars[i] - 'A' + 18) % 26);
                        }

                        directUrl = System.Text.Encoding.UTF8.GetString(
                            Convert.FromBase64String(new string(chars).PadRight(new string(chars).Length + (4 - new string(chars).Length % 4) % 4, '=')));
                    }
                    catch (FormatException)
                    {
                        continue;
                    }
                }

                if (!Uri.TryCreate(iframeUri, directUrl, out var mediaUri) ||
                    (mediaUri.Scheme != Uri.UriSchemeHttp &&
                     mediaUri.Scheme != Uri.UriSchemeHttps))
                    continue;

                var qualityNumber = int.TryParse(quality.Name, out var parsedQuality)
                    ? parsedQuality
                    : 0;

                var server = new VideoServer(
                    $"Kodik {quality.Name}",
                    mediaUri)
                {
                    Headers = new Dictionary<string, string>
                    {
                        ["Referer"] = iframeUri.GetLeftPart(UriPartial.Authority) + "/"
                    }
                };

                result.Add((qualityNumber, server));
            }
        }

        return result
            .OrderByDescending(x => x.Quality)
            .Select(x => x.Server)
            .ToList();
    }
    private static JsonElement GetArray(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Array
            ? value
            : default;
    }

    private static string GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    private static long GetLong(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.TryGetInt64(out var result)
            ? result
            : 0;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.TryGetInt32(out var result)
            ? result
            : 0;
    }

    private static bool GetBool(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.True;
    }
}
