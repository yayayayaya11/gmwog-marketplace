[CmdletBinding()]
param([switch]$SetupAdmin)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dotnet = (Get-Command dotnet).Source
$url = 'http://127.0.0.1:5134'
$api = $null
$variables = @('ASPNETCORE_URLS', 'GMWOG_API_URL', 'GMWOG_ADMIN_LOGIN', 'GMWOG_ADMIN_PASSWORD')
$previous = @{}
foreach ($variable in $variables) {
    $previous[$variable] = [Environment]::GetEnvironmentVariable($variable, 'Process')
}

try {
    & $dotnet build (Join-Path $root 'GMWOG.slnx') -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    if ($SetupAdmin) {
        $login = (Read-Host 'Administrator login').Trim()
        if ($login -cnotmatch '^[A-Za-z0-9_.-]{3,32}$') { throw 'Invalid administrator login.' }
        $password = Read-Host 'Administrator password (8-128 characters)' -AsSecureString
        if ($password.Length -lt 8 -or $password.Length -gt 128) { throw 'Invalid password length.' }
        $env:GMWOG_ADMIN_LOGIN = $login
        $env:GMWOG_ADMIN_PASSWORD = [Net.NetworkCredential]::new('', $password).Password
    }

    $probe = [Net.Sockets.TcpClient]::new()
    try {
        try { $probe.Connect('127.0.0.1', 5134) } catch [Net.Sockets.SocketException] {}
        if ($probe.Connected) { throw 'Port 5134 is in use. Close the other process or run the API and WPF separately.' }
    } finally { $probe.Dispose() }

    $env:ASPNETCORE_URLS = $url
    $env:GMWOG_API_URL = "$url/"
    $apiDll = Join-Path $root 'src/Gmwog.Api/bin/Debug/net10.0/Gmwog.Api.dll'
    $wpfDll = Join-Path $root 'src/Gmwog.Wpf/bin/Debug/net10.0-windows/Gmwog.Wpf.dll'
    $api = Start-Process -FilePath $dotnet -ArgumentList ('"' + $apiDll + '"') -WorkingDirectory $root -WindowStyle Hidden -PassThru

    foreach ($variable in @('GMWOG_ADMIN_LOGIN', 'GMWOG_ADMIN_PASSWORD')) {
        [Environment]::SetEnvironmentVariable($variable, $null, 'Process')
    }

    $ready = $false
    for ($attempt = 0; $attempt -lt 30 -and !$api.HasExited; $attempt++) {
        try {
            $result = Invoke-RestMethod "$url/health" -TimeoutSec 2
            if ($result.status -eq 'ok') { $ready = $true; break }
        } catch { Start-Sleep -Milliseconds 250 }
    }
    if (!$ready) { throw 'API did not start. Run the server in a separate console to see its messages.' }

    $client = Start-Process -FilePath $dotnet -ArgumentList ('"' + $wpfDll + '"') -WorkingDirectory $root -PassThru -WindowStyle Normal
    Wait-Process -Id $client.Id -ErrorAction SilentlyContinue
    if ($client.ExitCode -ne 0) { throw "WPF exited with code $($client.ExitCode)." }
} finally {
    if ($api -and !$api.HasExited) { Stop-Process -Id $api.Id }
    foreach ($variable in $variables) {
        [Environment]::SetEnvironmentVariable($variable, $previous[$variable], 'Process')
    }
}
