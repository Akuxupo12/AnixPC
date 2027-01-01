using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Totoro.Core.Dialogs;
using Totoro.Core.Modules;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal sealed class AnixartAccount(
    AnixartSession session,
    VkOAuthCallback callback,
    IHttpClientFactory httpClients,
    IDialogService dialogs,
    ILogger<AnixartAccount> logger) : IAccount
{
    private const string VkClientId = "54701760";
    private const string VkSdkVersion = "2.7.2";
    private const string RedirectScheme = "vk54701760";

    public Guid Id => AnixartModule.Id;
    public string Name => "Anixart";
    public bool IsSignedIn => session.IsSignedIn;

    public async Task<AccountUser?> GetUserAsync()
    {
        if (!IsSignedIn)
            return null;

        try
        {
            using var response = await session.GetAsync("profile");
            var root = response.RootElement;

            if (!root.TryGetProperty("profile", out var profile))
                return null;

            var name = profile.TryGetProperty("login", out var login)
                ? login.GetString()
                : session.Login;

            var avatar = profile.TryGetProperty("avatar", out var avatarElement)
                ? avatarElement.GetString()
                : null;

            return string.IsNullOrWhiteSpace(name)
                ? null
                : new AccountUser(name, avatar);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't fetch the Anixart user");
            return null;
        }
    }

    public async Task<bool> SignInAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var cancellationToken = timeout.Token;

        try
        {
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(128));
            var challenge = Base64Url(
                SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

            var state = Base64Url(RandomNumberGenerator.GetBytes(32));
            var sessionId = Guid.NewGuid().ToString();

            var redirectUri = BuildRedirectUri();
            var statsInfo = Base64Json(new
            {
                flow_source = "from_custom_auth",
                session_id = sessionId
            });
            var oauthParams = Base64Json(new { scope = "email" });

            var authorizeUrl = new Uri(
                "https://id.vk.ru/authorize?" +
                $"client_id={VkClientId}" +
                "&response_type=code" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                "&code_challenge_method=s256" +
                $"&code_challenge={Uri.EscapeDataString(challenge)}" +
                $"&state={Uri.EscapeDataString(state)}" +
                "&prompt=" +
                $"&stats_info={Uri.EscapeDataString(statsInfo)}" +
                "&sdk_type=vkid" +
                $"&v={VkSdkVersion}" +
                "&scope=email");

            var callbackTask = callback.WaitAsync(cancellationToken);

            Process.Start(new ProcessStartInfo
            {
                FileName = authorizeUrl.AbsoluteUri,
                UseShellExecute = true
            });

            var callbackUri = await callbackTask;

            if (!callbackUri.Scheme.Equals(
                    RedirectScheme, StringComparison.OrdinalIgnoreCase))
                return false;

            var parameters = ParseCallback(callbackUri);

            if (!parameters.TryGetValue("state", out var returnedState) ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(state),
                    Encoding.UTF8.GetBytes(returnedState)))
            {
                logger.LogWarning("VK OAuth state validation failed.");
                return false;
            }

            if (parameters.TryGetValue("error", out var error))
            {
                logger.LogWarning("VK OAuth returned error: {Error}", error);
                return false;
            }

            if (!parameters.TryGetValue("code", out var code) ||
                string.IsNullOrWhiteSpace(code))
            {
                logger.LogWarning("VK OAuth callback did not contain an authorization code.");
                return false;
            }

            var deviceId = parameters.TryGetValue("device_id", out var returnedDeviceId)
                ? returnedDeviceId
                : Guid.NewGuid().ToString();

            var accessToken = await ExchangeCodeAsync(
                code,
                verifier,
                deviceId,
                state,
                redirectUri,
                cancellationToken);

            if (string.IsNullOrWhiteSpace(accessToken))
                return false;

            return await session.SignInWithVkAsync(
                accessToken,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("VK OAuth sign-in was cancelled or timed out.");
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "VK OAuth sign-in failed.");
            return false;
        }
    }

    private async Task<string?> ExchangeCodeAsync(
        string code,
        string verifier,
        string deviceId,
        string state,
        string redirectUri,
        CancellationToken cancellationToken)
    {
        using var client = httpClients.CreateClient("vk-id-client");

        using var content = new FormUrlEncodedContent(
        [
            new("grant_type", "authorization_code"),
            new("code", code),
            new("code_verifier", verifier),
            new("client_id", VkClientId),
            new("device_id", deviceId),
            new("redirect_uri", redirectUri),
            new("state", state)
        ]);

        using var response = await client.PostAsync(
            "oauth2/auth",
            content,
            cancellationToken);

        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "VK token exchange returned HTTP {StatusCode}: {Response}",
                (int)response.StatusCode,
                json);
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.TryGetProperty("access_token", out var token))
            return token.GetString();

        if (root.TryGetProperty("accessToken", out token))
            return token.GetString();

        logger.LogWarning("VK token exchange response did not contain an access token.");
        return null;
    }

    private static string BuildRedirectUri()
    {
        var oauthParams = Base64Json(new { scope = "email" });

        return $"{RedirectScheme}://vk.ru/blank.html?oauth2_params={Uri.EscapeDataString(oauthParams)}";
    }

    private static Dictionary<string, string> ParseCallback(Uri uri)
    {
        var result = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase);

        ParseParameters(uri.Query, result);
        ParseParameters(uri.Fragment, result);

        if (result.TryGetValue("payload", out var payload))
        {
            try
            {
                using var document = JsonDocument.Parse(payload);

                foreach (var property in document.RootElement.EnumerateObject())
                    result[property.Name] = property.Value.ToString();
            }
            catch (JsonException)
            {
            }
        }

        return result;
    }

    private static void ParseParameters(
        string source,
        Dictionary<string, string> result)
    {
        foreach (var part in source.TrimStart('?', '#')
                     .Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            var key = separator < 0 ? part : part[..separator];
            var value = separator < 0 ? "" : part[(separator + 1)..];

            result[Uri.UnescapeDataString(key.Replace("+", " "))] =
                Uri.UnescapeDataString(value.Replace("+", " "));
        }
    }

    private static string Base64Json(object value)
    {
        return Convert.ToBase64String(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
    }

    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    public Task SignOutAsync() => session.SignOutAsync();
}
