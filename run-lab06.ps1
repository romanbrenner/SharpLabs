param(
    [ValidateRange(1, 2147483647)]
    [int]$Days,
    [switch]$NoBuild,
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$server = $null
$previousTestUrl = $env:SHARPLABS_NATS_URL
Push-Location -LiteralPath $PSScriptRoot
try {
    $folder = 'src/Lab06.Queue/bin'
    $package = 'nats-server-v2.15.3-windows-amd64'
    $binary = "$folder/$package/nats-server.exe"
    if (!(Test-Path -LiteralPath $binary)) {
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        $zip = "$folder/$package.zip"
        $url = "https://github.com/nats-io/nats-server/releases/download/v2.15.3/$package.zip"
        Write-Host "Downloading $package from GitHub..."
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zip
        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne
            'b202c46689a56b17e88939b6c53a25294021b000b9c7225209bcb1bbda347bad') {
            throw 'Unexpected NATS archive checksum.'
        }
        Expand-Archive -LiteralPath $zip -DestinationPath $folder -Force
    }
    if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne
        '9eb7baebf9e77837a1b5da965d5f0930a3e3be07f78a999daa255e0f6e2117fb') {
        throw 'Unexpected NATS executable checksum.'
    }

    $network = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties()
    if ($network.GetActiveTcpListeners().Port -contains 4222) { throw 'Port 4222 already in use.' }
    $server = Start-Process -FilePath $binary -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru `
        -ArgumentList @('-js', '-a', '127.0.0.1', '-p', '4222', '-sd', "$folder/store")
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ($network.GetActiveTcpListeners().Port -notcontains 4222) {
        if ($server.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw 'NATS startup failed.' }
        Start-Sleep -Milliseconds 100
    }

    $natsUrl = 'nats://127.0.0.1:4222'
    Write-Host "JetStream  $natsUrl"
    if ($Test) {
        $env:SHARPLABS_NATS_URL = $natsUrl
        dotnet test tests/Lab06.Tests -c Release
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    else {
        & .\run-lab05.ps1 -NatsUrl $natsUrl @PSBoundParameters
    }
}
finally {
    $env:SHARPLABS_NATS_URL = $previousTestUrl
    if ($server) {
        if (!$server.HasExited) { Stop-Process -InputObject $server -ErrorAction SilentlyContinue }
        $server.Dispose()
    }
    Pop-Location
}
