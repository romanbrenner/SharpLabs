param(
    [ValidateRange(1, 2147483647)]
    [int]$Days,
    [switch]$NoBuild,
    [string]$NatsUrl
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$servers = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()

function Start-LabServer([string]$Project, [string]$Url, [string[]]$Options) {
    $arguments = @("src/$Project/bin/Release/net10.0/$Project.dll", '--urls', $Url) + $Options
    $process = Start-Process -FilePath dotnet -ArgumentList $arguments -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru
    $servers.Add($process)
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if (!$NoBuild) {
        dotnet build SharpLabs.sln -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }

    $config = Get-Content -LiteralPath 'src/Lab05.Student/bin/Release/net10.0/appsettings.json' -Raw | ConvertFrom-Json
    $teachers = $config.Teachers.PSObject.Properties
    $urls = @($config.HistoryUrl) + @($teachers.Value)
    $listeners = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    foreach ($url in $urls) {
        if ($listeners.Port -contains ([uri]$url).Port) { throw "Port already in use for $url" }
    }

    $lab = 'Lab05'
    $queueArgs = @()
    if ($NatsUrl) {
        $lab = 'Lab06'
        $queueArgs = @('--NatsUrl', $NatsUrl)
    }

    Start-LabServer "$lab.History" $config.HistoryUrl $queueArgs
    foreach ($teacher in $teachers) {
        $options = @('--Subject', $teacher.Name, '--HistoryUrl', $config.HistoryUrl) + $queueArgs
        Start-LabServer "$lab.Teacher" $teacher.Value $options
    }

    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    foreach ($url in $urls) {
        while ($true) {
            if ($servers.HasExited -contains $true) { throw 'A server exited during startup.' }
            try {
                $subject = Invoke-RestMethod -Uri "$url/health" -TimeoutSec 1
                if ($url -eq $config.HistoryUrl) { Write-Host "History  $url" }
                else { Write-Host "Teacher  $url  $subject" }
                break
            }
            catch {
                if ([DateTime]::UtcNow -gt $deadline) { throw "Server not ready at $url" }
                Start-Sleep -Milliseconds 150
            }
        }
    }

    $studentArgs = @()
    if ($Days) { $studentArgs = @('--days', $Days) }
    if ($NatsUrl) { $studentArgs += '--wait-history' }
    dotnet src/Lab05.Student/bin/Release/net10.0/Lab05.Student.dll @studentArgs
    if ($LASTEXITCODE -ne 0) { throw 'Student failed.' }
}
finally {
    foreach ($server in $servers) {
        if (!$server.HasExited) { Stop-Process -InputObject $server -ErrorAction SilentlyContinue }
        $server.Dispose()
    }
    Pop-Location
}
