using System.Reflection;

namespace TinyVoice.Core.Services;

/// <summary>
/// Reads the application version from assembly metadata configured in Directory.Build.props,
/// keeping a single source of truth across UI, tray, diagnostics, and HTTP headers.
/// </summary>
public static class AppVersionInfo
{
    public static string Current { get; } = ReadVersion();
    public static string Display => $"v{Current}";

    private static string ReadVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AppVersionInfo).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIndex = info.IndexOf('+');
            return plusIndex >= 0 ? info[..plusIndex] : info;
        }

        var asmVersion = assembly.GetName().Version;
        if (asmVersion is not null)
        {
            return $"{asmVersion.Major}.{asmVersion.Minor}.{Math.Max(0, asmVersion.Build)}";
        }

        return "1.0.0";
    }
}
