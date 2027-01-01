using CommunityToolkit.Mvvm.ComponentModel;
using Totoro.Core.Dialogs;
using Totoro.Core.Modules.Streaming;
using Totoro.Modules.AnimeDatabase.Anixart;

namespace Totoro.ViewModels;

public sealed record AnixartWatchRequest(
    IAnimeProvider Provider,
    ProviderShow Show,
    int EpisodeNumber);

public sealed record AnixartWatchSelection(
    ProviderEpisode Episode,
    VideoServer Server);

public sealed record AnixartEpisodeChoice(ProviderEpisode Episode)
{
    public string Label => $"Episode {Episode.Number}";
    public override string ToString() => Label;
}

public sealed partial class AnixartWatchDialogViewModel
    : DialogViewModel<AnixartWatchSelection>
{
    private readonly AnixartAnimeProvider _provider;
    private readonly AnixartWatchRequest _request;

    public AnixartWatchDialogViewModel(AnixartWatchRequest request)
    {
        _request = request;
        _provider = request.Provider as AnixartAnimeProvider
            ?? throw new ArgumentException("Expected Anixart provider.", nameof(request));

        Title = $"Watch {_request.Show.Title}";
        PrimaryButtonText = "Watch";
        CanConfirm = false;
    }

    [ObservableProperty]
    public partial IReadOnlyList<AnixartDubber> Dubbers { get; private set; } = [];

    [ObservableProperty]
    public partial AnixartDubber? SelectedDubber { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AnixartSource> Sources { get; private set; } = [];

    [ObservableProperty]
    public partial AnixartSource? SelectedSource { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AnixartEpisodeChoice> Episodes { get; private set; } = [];

    [ObservableProperty]
    public partial AnixartEpisodeChoice? SelectedEpisode { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    private VideoServer? _selectedServer;

    public override async Task LoadAsync()
    {
        IsLoading = true;
        Message = "";

        try
        {
            Dubbers = await _provider.GetDubbersAsync(
                _request.Show.Id, CancellationToken.None);

            Message = Dubbers.Count == 0
                ? "No available voiceovers."
                : "Choose a voiceover.";
        }
        catch (Exception ex)
        {
            Message = $"Couldn't load voiceovers: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedDubberChanged(AnixartDubber? value)
    {
        Sources = [];
        SelectedSource = null;
        Episodes = [];
        SelectedEpisode = null;
        _selectedServer = null;
        CanConfirm = false;

        if (value is not null)
            _ = LoadSourcesAsync(value);
    }

    private async Task LoadSourcesAsync(AnixartDubber dubber)
    {
        IsLoading = true;
        Message = "";

        try
        {
            var result = await _provider.GetSourcesAsync(
                _request.Show.Id, dubber.Id, CancellationToken.None);

            if (SelectedDubber != dubber)
                return;

            Sources = result;
            Message = result.Count == 0
                ? "No sources for this voiceover."
                : "Choose a source.";
        }
        catch (Exception ex)
        {
            Message = $"Couldn't load sources: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedSourceChanged(AnixartSource? value)
    {
        Episodes = [];
        SelectedEpisode = null;
        _selectedServer = null;
        CanConfirm = false;

        if (value is not null && SelectedDubber is { } dubber)
            _ = LoadEpisodesAsync(dubber, value);
    }

    private async Task LoadEpisodesAsync(
        AnixartDubber dubber, AnixartSource source)
    {
        IsLoading = true;
        Message = "";

        try
        {
            var episodes = await _provider.GetEpisodesAsync(
                _request.Show.Id, dubber.Id, source.Id, CancellationToken.None);

            if (SelectedDubber != dubber || SelectedSource != source)
                return;

            Episodes = episodes.Select(x => new AnixartEpisodeChoice(x)).ToList();
            SelectedEpisode = Episodes.FirstOrDefault(
                x => (int)x.Episode.Number == _request.EpisodeNumber);

            Message = Episodes.Count == 0
                ? "No episodes in this source."
                : SelectedEpisode is null
                    ? $"Episode {_request.EpisodeNumber} is unavailable in this source."
                    : "";
        }
        catch (Exception ex)
        {
            Message = $"Couldn't load episodes: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedEpisodeChanged(AnixartEpisodeChoice? value)
    {
        _selectedServer = null;
        CanConfirm = false;

        if (value is not null)
            _ = LoadServerAsync(value);
    }

    private async Task LoadServerAsync(AnixartEpisodeChoice choice)
    {
        IsLoading = true;
        Message = "";

        try
        {
            var servers = await _provider.GetServersAsync(
                choice.Episode, CancellationToken.None);

            if (SelectedEpisode != choice)
                return;

            _selectedServer = servers.FirstOrDefault();
            CanConfirm = _selectedServer is not null;

            if (!CanConfirm)
                Message = "No playable video found for this episode.";
        }
        catch (Exception ex)
        {
            Message = $"Couldn't get the video: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public override Task<bool> ConfirmAsync()
    {
        if (SelectedEpisode is not { } episode ||
            _selectedServer is not { } server)
            return Task.FromResult(false);

        Result = new AnixartWatchSelection(episode.Episode, server);
        return Task.FromResult(true);
    }
}
