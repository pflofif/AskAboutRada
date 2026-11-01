using System.Runtime.InteropServices;

namespace Rada.Pipeline.Analysis;

/// <summary>
/// Keeps Windows from going to sleep during a long run of the model: after sleep the Ollama runner hangs (the GPU is
/// empty and requests get no answer). Each call resets the idle timer once, so it works from whatever thread an await
/// resumes on. Elsewhere it does nothing.
/// </summary>
internal static partial class KeepAwake
{
    private const uint SystemRequired = 0x00000001;

    public static void Ping()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = SetThreadExecutionState(SystemRequired);
        }
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SetThreadExecutionState(uint flags);
}
