using System.Diagnostics;
using System.Reflection;

namespace Rada.Pipeline;

public static class PipelineInfo
{
    /// <summary>Informational version of the build; the SDK appends the git commit, e.g. <c>1.0.0+3f2a…</c>.</summary>
    public static string Version { get; } =
        typeof(PipelineInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";

    /// <summary>Spans for pipeline stages; the source name matches the application name that ServiceDefaults traces.</summary>
    public static ActivitySource ActivitySource { get; } = new("Rada.Pipeline");
}
