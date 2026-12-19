using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Diagnostics;
using System.IO;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public sealed partial class AboutViewModel : ObservableObject
{
    public string AppVersion => AppVersionInfo.Current;
    public string DotNetRuntime => Environment.Version.ToString();
    public string EngineName { get; }
    public string NativeApiStatus { get; }
    public string DataDirectory => AppPaths.DataDirectory;
    public string ModelsDirectory { get; }

    public AboutViewModel(ISpeechEngine engine, IModelRepository repository)
    {
        EngineName = engine.EngineName;
        NativeApiStatus = engine.IsNativeLibraryAvailable
            ? $"Connected (tinyasr.dll · C ABI v{engine.ApiVersion})"
            : "Missing tinyasr.dll — run native/build-native.ps1";
        ModelsDirectory = repository.ModelsDirectory;
    }

    [RelayCommand]
    private void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
        Process.Start(new ProcessStartInfo { FileName = DataDirectory, UseShellExecute = true });
    }
}
