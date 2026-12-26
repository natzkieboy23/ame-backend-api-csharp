using System.Reflection;

namespace AmeSync.Ui;

/// <summary>
/// "1.0.0 (build 50)" for the window title and Settings. The build number is stamped at build time as
/// InformationalVersion "1.0.0+build.50" (see Directory.Build.targets: the git commit count).
/// </summary>
public static class AppVersion
{
    public static string Current =>
        Format((Assembly.GetEntryAssembly() ?? typeof(AppVersion).Assembly)
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public static string Format(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational)) return "dev";
        var plus = informational.IndexOf('+');
        if (plus < 0) return informational;
        var version = informational[..plus];
        var meta = informational[(plus + 1)..].Split('.');
        return meta.Length >= 2 && meta[0] == "build" ? $"{version} (build {meta[1]})" : version;
    }
}
