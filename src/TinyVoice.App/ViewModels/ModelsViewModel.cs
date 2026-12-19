using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public enum ModelFilterKind
{
    All,
    Installed,
    Available,
    Multilingual,
    System
}

public sealed partial class ModelItemViewModel : ObservableObject
{
    public ModelCatalogEntry Entry { get; }
    private readonly ModelsViewModel _owner;

    public string Id => Entry.Id;
    public string DisplayName => Entry.DisplayName;
    public string Description => Entry.Description;
    public string ArchitectureBadge => Entry.ArchitectureBadge;
    public string DownloadSizeLabel => Entry.DownloadSizeLabel;
    public string LanguagesLabel => Entry.LanguageNames.Length == 0
        ? (Entry.IsRequired ? "Required shared component" : "Optional enhancement")
        : string.Join(", ", Entry.LanguageNames);
    public bool IsRequired => Entry.IsRequired;
    public bool IsSpeechModel => Entry.Kind == ModelArtifactKind.SpeechModel;
    public bool IsMultilingual => Entry.IsMultilingual;
    public bool IsSystemComponent => Entry.Kind != ModelArtifactKind.SpeechModel;

    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private string _progressLabel = string.Empty;
    [ObservableProperty] private string _installedSizeLabel = string.Empty;
    [ObservableProperty] private string _statusNotice = string.Empty;

    public bool CanActivate => IsSpeechModel && IsInstalled && !IsActive && !IsDownloading;
    public bool CanDownload => !IsInstalled && !IsDownloading;
    public bool CanDelete => IsInstalled && !IsDownloading;

    public ModelItemViewModel(ModelCatalogEntry entry, ModelsViewModel owner)
    {
        Entry = entry;
        _owner = owner;
    }

    partial void OnIsInstalledChanged(bool value) => NotifyFlags();
    partial void OnIsActiveChanged(bool value) => NotifyFlags();
    partial void OnIsDownloadingChanged(bool value) => NotifyFlags();

    private void NotifyFlags()
    {
        OnPropertyChanged(nameof(CanActivate));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanDelete));
    }

    [RelayCommand]
    private Task DownloadAsync() => _owner.DownloadModelAsync(this);

    [RelayCommand]
    private void CancelDownload() => _owner.CancelDownload(this);

    [RelayCommand]
    private Task ActivateAsync() => _owner.ActivateModelAsync(this);

    [RelayCommand]
    private Task VerifyAsync() => _owner.VerifyModelAsync(this);

    [RelayCommand]
    private Task DeleteAsync() => _owner.DeleteModelAsync(this);
}

public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly IModelRepository _repository;
    private readonly DictationCoordinator _coordinator;
    private readonly Dictionary<string, CancellationTokenSource> _activeDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ModelItemViewModel> _allItems = [];

    public ObservableCollection<ModelItemViewModel> SystemComponents { get; } = [];
    public ObservableCollection<ModelItemViewModel> FilteredSpeechModels { get; } = [];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private ModelFilterKind _selectedFilter = ModelFilterKind.All;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private string _statusBanner = string.Empty;
    [ObservableProperty] private string _modelsFolderDisplay = string.Empty;
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private string _diskUsageLabel = "0 MB used";

    public ModelsViewModel(IModelRepository repository, DictationCoordinator coordinator)
    {
        _repository = repository;
        _coordinator = coordinator;
        ModelsFolderDisplay = _repository.ModelsDirectory;
        RebuildCatalog();
    }

    public void RebuildCatalog()
    {
        var installed = _repository.GetInstalledModels();
        var activeId = _coordinator.LoadedModel?.ModelId ?? _coordinator.Settings.ActiveModelId;
        ModelsFolderDisplay = _repository.ModelsDirectory;

        var existingDownloading = _allItems.Where(i => i.IsDownloading).ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);
        _allItems.Clear();

        long totalDiskBytes = 0;
        var speechInstalled = 0;

        foreach (var entry in _repository.GetCatalog())
        {
            var vm = existingDownloading.TryGetValue(entry.Id, out var activeVm)
                ? activeVm
                : new ModelItemViewModel(entry, this);

            if (installed.TryGetValue(entry.Id, out var info))
            {
                vm.IsInstalled = true;
                vm.InstalledSizeLabel = $"{info.FileSizeBytes / (1024.0 * 1024.0):F1} MB on disk";
                totalDiskBytes += info.FileSizeBytes;
                if (entry.Kind == ModelArtifactKind.SpeechModel) speechInstalled++;
            }
            else
            {
                vm.IsInstalled = false;
                vm.InstalledSizeLabel = string.Empty;
            }

            vm.IsActive = entry.Kind == ModelArtifactKind.SpeechModel
                          && string.Equals(entry.Id, activeId, StringComparison.OrdinalIgnoreCase)
                          && vm.IsInstalled;
            _allItems.Add(vm);
        }

        InstalledCount = speechInstalled;
        DiskUsageLabel = $"{totalDiskBytes / (1024.0 * 1024.0):F1} MB used";
        ApplyFilters();
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilters();
    partial void OnSelectedFilterChanged(ModelFilterKind value) => ApplyFilters();

    public void ApplyFilters()
    {
        SystemComponents.Clear();
        FilteredSpeechModels.Clear();

        var q = SearchQuery.Trim();
        foreach (var item in _allItems)
        {
            if (item.IsSystemComponent)
            {
                if (SelectedFilter is ModelFilterKind.All or ModelFilterKind.System or ModelFilterKind.Installed)
                {
                    if (SelectedFilter != ModelFilterKind.Installed || item.IsInstalled)
                    {
                        SystemComponents.Add(item);
                    }
                }
                continue;
            }

            if (SelectedFilter == ModelFilterKind.System)
            {
                continue;
            }

            if (SelectedFilter == ModelFilterKind.Installed && !item.IsInstalled) continue;
            if (SelectedFilter == ModelFilterKind.Available && item.IsInstalled) continue;
            if (SelectedFilter == ModelFilterKind.Multilingual && !item.IsMultilingual) continue;

            if (!string.IsNullOrEmpty(q))
            {
                var matches = item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || item.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || item.LanguagesLabel.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || item.ArchitectureBadge.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!matches) continue;
            }

            FilteredSpeechModels.Add(item);
        }
    }

    [RelayCommand]
    private void SetFilter(string filterName)
    {
        if (Enum.TryParse<ModelFilterKind>(filterName, ignoreCase: true, out var parsed))
        {
            SelectedFilter = parsed;
        }
    }

    [RelayCommand]
    private async Task RefreshFromHuggingFaceAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        StatusBanner = "Checking Hugging Face for updated TinyASR packs…";
        try
        {
            var list = await _repository.RefreshCatalogFromRemoteAsync();
            RebuildCatalog();
            StatusBanner = $"Catalog updated — {list.Count(e => e.Kind == ModelArtifactKind.SpeechModel)} language packs available.";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Could not refresh catalog: {ex.Message}";
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void OpenModelsFolder()
    {
        Directory.CreateDirectory(_repository.ModelsDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _repository.ModelsDirectory,
            UseShellExecute = true
        });
    }

    public async Task DownloadModelAsync(ModelItemViewModel item)
    {
        if (item.IsDownloading || _activeDownloads.ContainsKey(item.Id)) return;

        var cts = new CancellationTokenSource();
        _activeDownloads[item.Id] = cts;
        item.IsDownloading = true;
        item.ProgressValue = 0;
        item.ProgressLabel = "Starting…";
        item.StatusNotice = string.Empty;

        try
        {
            // Ensure required Silero VAD is installed automatically before activating a speech model.
            if (item.IsSpeechModel && !_repository.IsInstalled(LanguageCatalog.VadModelId))
            {
                var vadEntry = _repository.GetCatalog().FirstOrDefault(e => e.Id == LanguageCatalog.VadModelId);
                if (vadEntry is not null)
                {
                    item.ProgressLabel = "Installing required Silero VAD…";
                    var vadVm = _allItems.FirstOrDefault(x => x.Id == LanguageCatalog.VadModelId);
                    if (vadVm is not null) vadVm.IsDownloading = true;
                    try
                    {
                        await _repository.DownloadAndInstallAsync(vadEntry, new Progress<ModelDownloadProgress>(p =>
                        {
                            System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                            {
                                item.ProgressLabel = $"Silero VAD: {p.Stage} ({p.Percent}%)";
                                item.ProgressValue = p.Fraction * 100.0;
                                if (vadVm is not null)
                                {
                                    vadVm.ProgressValue = p.Fraction * 100.0;
                                    vadVm.ProgressLabel = $"{p.Stage} ({p.Percent}%)";
                                }
                            });
                        }), cts.Token);
                    }
                    finally
                    {
                        if (vadVm is not null)
                        {
                            vadVm.IsDownloading = false;
                            vadVm.ProgressValue = 0;
                            vadVm.ProgressLabel = string.Empty;
                        }
                    }
                }
            }

            var progress = new Progress<ModelDownloadProgress>(p =>
            {
                System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    item.ProgressValue = p.Fraction * 100.0;
                    if (p.TotalBytes is > 0 && p.BytesPerSecond > 0)
                    {
                        var recvMb = p.BytesReceived / (1024.0 * 1024.0);
                        var totalMb = p.TotalBytes.Value / (1024.0 * 1024.0);
                        var speedMb = p.BytesPerSecond / (1024.0 * 1024.0);
                        item.ProgressLabel = $"{p.Stage} {recvMb:F1} / {totalMb:F1} MB ({speedMb:F1} MB/s)";
                    }
                    else
                    {
                        item.ProgressLabel = p.Stage;
                    }
                });
            });

            await _repository.DownloadAndInstallAsync(item.Entry, progress, cts.Token);
            item.IsDownloading = false;
            item.ProgressLabel = string.Empty;
            item.StatusNotice = "Installed and verified.";
            RebuildCatalog();

            // Automatically activate if no speech model is currently loaded.
            if (item.IsSpeechModel && _coordinator.LoadedModel is null)
            {
                StatusBanner = $"Activating {item.DisplayName}…";
                await _coordinator.LoadModelAsync(item.Id);
                RebuildCatalog();
                StatusBanner = $"{item.DisplayName} is ready for offline voice typing!";
            }
            else if (item.Id is LanguageCatalog.TinyParModelId or LanguageCatalog.TinyLidModelId
                     && _coordinator.LoadedModel is not null)
            {
                // Reload active model so TinyPar/TinyLID activates immediately.
                await _coordinator.LoadModelAsync(_coordinator.LoadedModel.ModelId);
                RebuildCatalog();
                StatusBanner = $"{item.DisplayName} enabled for active model.";
            }
            else
            {
                StatusBanner = $"Installed {item.DisplayName}.";
            }
        }
        catch (OperationCanceledException)
        {
            item.StatusNotice = "Download cancelled.";
            StatusBanner = $"Cancelled download of {item.DisplayName}.";
        }
        catch (Exception ex)
        {
            item.StatusNotice = $"Failed: {ex.Message}";
            StatusBanner = $"Failed to download {item.DisplayName}: {ex.Message}";
        }
        finally
        {
            _activeDownloads.Remove(item.Id);
            item.IsDownloading = false;
            item.ProgressValue = 0;
            item.ProgressLabel = string.Empty;
        }
    }

    public void CancelDownload(ModelItemViewModel item)
    {
        if (_activeDownloads.TryGetValue(item.Id, out var cts))
        {
            cts.Cancel();
        }
    }

    public async Task ActivateModelAsync(ModelItemViewModel item)
    {
        if (!item.IsInstalled || !item.IsSpeechModel) return;
        StatusBanner = $"Loading {item.DisplayName}…";
        var ok = await _coordinator.LoadModelAsync(item.Id);
        RebuildCatalog();
        StatusBanner = ok
            ? $"Active model switched to {item.DisplayName}."
            : _coordinator.LastError ?? $"Failed to load {item.DisplayName}.";
    }

    public async Task VerifyModelAsync(ModelItemViewModel item)
    {
        item.StatusNotice = "Verifying integrity…";
        var ok = await _repository.VerifyInstalledAsync(item.Id);
        item.StatusNotice = ok ? "SHA-256 check passed." : "Integrity check failed — re-download recommended.";
    }

    public async Task DeleteModelAsync(ModelItemViewModel item)
    {
        if (item.IsActive)
        {
            StatusBanner = "Switch to another model before deleting the active model.";
            return;
        }

        if (item.Id == LanguageCatalog.VadModelId && InstalledCount > 0)
        {
            StatusBanner = "Silero VAD is required by installed speech models. Delete speech models first.";
            return;
        }

        _repository.DeleteInstalled(item.Id);
        item.StatusNotice = string.Empty;
        RebuildCatalog();
        StatusBanner = $"Removed {item.DisplayName} from disk.";

        if (item.Id is LanguageCatalog.TinyParModelId or LanguageCatalog.TinyLidModelId
            && _coordinator.LoadedModel is not null)
        {
            await _coordinator.LoadModelAsync(_coordinator.LoadedModel.ModelId);
        }
    }
}
