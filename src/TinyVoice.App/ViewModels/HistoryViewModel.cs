using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly IHistoryStore _historyStore;
    private readonly ITextInjector _textInjector;
    private List<DictationHistoryEntry> _all = [];

    public ObservableCollection<HistoryRowViewModel> FilteredEntries { get; } = [];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isEmpty = true;

    public HistoryViewModel(IHistoryStore historyStore, ITextInjector textInjector)
    {
        _historyStore = historyStore;
        _textInjector = textInjector;
        Reload();
    }

    public void Reload()
    {
        _all = [.. _historyStore.Load()];
        ApplyFilter();
    }

    public void NotifyEntryAdded(DictationHistoryEntry entry)
    {
        _all.Insert(0, entry);
        ApplyFilter();
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        FilteredEntries.Clear();
        var q = SearchQuery.Trim();
        foreach (var entry in _all)
        {
            if (!string.IsNullOrEmpty(q)
                && !entry.Text.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !entry.LanguageCode.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !(entry.TargetAppTitle?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }
            FilteredEntries.Add(new HistoryRowViewModel(entry, this));
        }
        IsEmpty = FilteredEntries.Count == 0;
    }

    public void CopyEntry(DictationHistoryEntry entry)
    {
        _textInjector.CopyToClipboard(entry.Text);
        StatusMessage = "Copied dictation to clipboard.";
    }

    public void DeleteEntry(DictationHistoryEntry entry)
    {
        _historyStore.Delete(entry.Id);
        _all.RemoveAll(x => x.Id == entry.Id);
        ApplyFilter();
        StatusMessage = "Deleted history entry.";
    }

    [RelayCommand]
    private void ClearAll()
    {
        _historyStore.Clear();
        _all.Clear();
        ApplyFilter();
        StatusMessage = "History cleared.";
    }
}

public sealed partial class HistoryRowViewModel : ObservableObject
{
    public DictationHistoryEntry Entry { get; }
    private readonly HistoryViewModel _owner;

    public string Text => Entry.Text;
    public string TimestampLabel => Entry.TimestampUtc.LocalDateTime.ToString("g");
    public string LanguageLabel => string.IsNullOrWhiteSpace(Entry.LanguageCode) ? "—" : Entry.LanguageCode.ToUpperInvariant();
    public string DurationLabel => $"{Entry.DurationSeconds:F1}s";
    public string TargetAppLabel => string.IsNullOrWhiteSpace(Entry.TargetAppTitle) ? "Scratchpad" : Entry.TargetAppTitle!;
    public bool IsRightToLeft => TextFormatter.IsRightToLeft(Entry.Text);

    public HistoryRowViewModel(DictationHistoryEntry entry, HistoryViewModel owner)
    {
        Entry = entry;
        _owner = owner;
    }

    [RelayCommand]
    private void Copy() => _owner.CopyEntry(Entry);

    [RelayCommand]
    private void Delete() => _owner.DeleteEntry(Entry);
}
