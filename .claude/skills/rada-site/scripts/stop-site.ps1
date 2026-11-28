# Stops the API, the site and the MCP server started from bin/ (dotnet Rada.Api.dll / Rada.Web.dll / Rada.Mcp.dll) and
# any Rada.Api / Rada.Web / Rada.Mcp executables, so that a build can overwrite their binaries. Leaves Rada.Pipeline and everything else alone.
#   powershell -NoProfile -File .claude/skills/rada-site/scripts/stop-site.ps1

$stopped = @()
Get-CimInstance Win32_Process |
    Where-Object {
        ($_.Name -eq 'dotnet.exe' -and $_.CommandLine -match 'Rada\.(Api|Web|Mcp)\.dll') -or
        ($_.Name -in @('Rada.Api.exe', 'Rada.Web.exe', 'Rada.Mcp.exe'))
    } |
    ForEach-Object {
        try {
            Stop-Process -Id $_.ProcessId -Force -Confirm:$false -ErrorAction Stop
            $stopped += "$($_.ProcessId) $($_.Name)"
        } catch {}
    }

if ($stopped.Count -eq 0) { "nothing to stop" } else { "stopped: " + ($stopped -join ', ') }
