using System.ComponentModel;
using System.Runtime.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Totoro.Core.Extensions;
using Totoro.Core.Modules;
using Totoro.Core.Modules.Anime;
using Totoro.Core.Settings;
using Totoro.Core.Modules.Streaming;

namespace Totoro.Modules.AnimeDatabase.Anixart;

internal class AnixartModule : IModule<Settings>
{
    public static Guid Id { get; } = new("7a14c9d2-8e61-4c3b-a520-6d3e9f1b7428");

    public Descriptor Descriptor { get; } = new()
    {
        Id = Id,
        Name = "Anixart",
        Description = "Anixart anime catalog and tracking.",
        DataFolder = "Anixart"
    };

    public void ConfigureServices(IServiceCollection services)
    {
	services.AddTransient<AnixartAnimeProvider>();
	services.AddKeyedTransient<IAnimeProvider, AnixartAnimeProvider>(Descriptor.Id);
        services.AddTransient(_ => Descriptor);
        services.AddModuleSettings(this);

        services.AddHttpClient("kodik-client", client =>
        {
            client.BaseAddress = new Uri("https://kodikplayer.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36");
        });
        services.AddHttpClient("vk-id-client", client =>
        {
            client.BaseAddress = new Uri("https://id.vk.ru/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddHttpClient("anixart-client", client =>
        {
            client.BaseAddress = new Uri("https://api-s.anixsekai.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "AnixartApp/10.5-26101718 (Android 9; SDK 28; x86_64; ROG ASUS AI2201_B; ru)");
        });

        services.AddSingleton<AnixartSession>();
        services.AddSingleton<VkOAuthCallback>();
        services.AddSingleton<AnixartLocalList>();

        services.AddTransient<AnixartMetadataProvider>();
        services.AddKeyedTransient<IAnimeTracker, AnixartTracker>(Descriptor.Id);
        services.AddKeyedTransient<IAnimeMetadataProvider, AnixartMetadataProvider>(Descriptor.Id);

        services.AddTransient<IAccount, AnixartAccount>();
    }
}

public sealed class Settings : DataContainerConfig
{
    [IgnoreDataMember]
    public string? Token { get; set; }

    public long? ProfileId { get; set; }

    public string? Login { get; set; }
}
