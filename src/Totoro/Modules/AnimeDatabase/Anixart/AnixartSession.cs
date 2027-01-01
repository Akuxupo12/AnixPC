
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Totoro.Core.Settings;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class AnixartSession(
    IModuleSettings<Settings> settings,
    IHttpClientFactory httpClients,
    ILogger<AnixartSession> logger)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    private HttpClient Client => httpClients.CreateClient("anixart-client");

    public bool IsSignedIn => !string.IsNullOrWhiteSpace(settings.Value.Token);

    public long? ProfileId => settings.Value.ProfileId;

    public string? Login => settings.Value.Login;

    public async Task<bool> SignInWithVkAsync(
        string vkAccessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(vkAccessToken))
            return false;

        await _lock.WaitAsync(cancellationToken);

        try
        {
            using var client = Client;

            using var content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("vkAccessToken", vkAccessToken)
            ]);

            using var response = await client.PostAsync(
                "auth/vk",
                content,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Anixart VK sign-in returned HTTP {StatusCode}",
                    (int)response.StatusCode);

                return false;
            }

            using var document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);

            var root = document.RootElement;

            if (!root.TryGetProperty("code", out var code))
                return false;

            var resultCode = code.GetInt32();

            if (resultCode == 3)
            {
                logger.LogInformation(
                    "VK account is not registered in Anixart.");
                return false;
            }

            if (resultCode != 0)
            {
                logger.LogWarning(
                    "Anixart VK sign-in failed with API code {Code}",
                    resultCode);
                return false;
            }

            var profile = root.GetProperty("profile");
            var profileToken = root.GetProperty("profileToken");

            var token = profileToken.GetProperty("token").GetString();
            var profileId = profile.GetProperty("id").GetInt64();
            var login = profile.GetProperty("login").GetString();

            if (string.IsNullOrWhiteSpace(token))
                return false;

            settings.Value.Token = token;
            settings.Value.ProfileId = profileId;
            settings.Value.Login = login;
            settings.Save();

            logger.LogInformation(
                "Successfully signed in to Anixart as {Login}",
                login);

            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Anixart sign-in failed");
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SignOutAsync()
    {
        await _lock.WaitAsync();

        try
        {
            settings.Value.Token = null;
            settings.Value.ProfileId = null;
            settings.Value.Login = null;
            settings.Save();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<JsonDocument> GetAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        if (!IsSignedIn)
            throw new InvalidOperationException("Anixart account is not signed in.");

        using var client = Client;

        var separator = endpoint.Contains('?') ? '&' : '?';
        var url = $"{endpoint}{separator}token={Uri.EscapeDataString(settings.Value.Token!)}";

        using var response = await client.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonDocument.Parse(json);
    }

    public async Task<JsonDocument> GetPublicAsync(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        using var client = Client;

        var url = endpoint;

        if (IsSignedIn)
        {
            var separator = url.Contains('?') ? '&' : '?';
            url += $"{separator}token={Uri.EscapeDataString(settings.Value.Token!)}";
        }

        using var response = await client.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
    }

    public async Task<JsonDocument> PostPublicAsync(
        string endpoint,
        object body,
        int? apiVersion = null,
        CancellationToken cancellationToken = default)
    {
        using var client = Client;

        var url = endpoint;

        if (IsSignedIn)
        {
            var separator = url.Contains('?') ? '&' : '?';
            url += $"{separator}token={Uri.EscapeDataString(settings.Value.Token!)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = System.Net.Http.Json.JsonContent.Create(body)
        };

        if (apiVersion.HasValue)
            request.Headers.Add("API-Version", $"v{apiVersion.Value}");

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
    }
}
