[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$Package,
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
Push-Location (Resolve-Path "$PSScriptRoot/..")
try {
    foreach ($tool in 'dotnet', 'swiftc', 'git') {
        Get-Command $tool -ErrorAction Stop | Out-Null
    }
    if (-not [string]::IsNullOrWhiteSpace($Version)) {
        $version = $Version.Trim() -replace '^[vV]', ''
    }
    else {
        [xml]$project = Get-Content 'GitX.Windows/App/GitX.Windows.csproj'
        $version = ($project.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
    }
    if ([string]::IsNullOrWhiteSpace($version)) { throw 'Missing <Version> in GitX.Windows.csproj' }
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid version '$version'. Expected SemVer format x.y.z." }

    $out = Join-Path $PWD ".build/publish/win-x64/$Configuration"
    if ($Package -and (Test-Path $out)) {
        Remove-Item -Path $out -Recurse -Force
    }
    dotnet publish GitX.Windows/App/GitX.Windows.csproj -c $Configuration -r win-x64 --self-contained true -p:Platform=x64 -p:PublishTrimmed=false -p:PublishSingleFile=false "-p:Version=$version" "-p:AssemblyVersion=$version.0" "-p:FileVersion=$version.0" -o $out
    if ($LASTEXITCODE -ne 0) { throw 'WinUI build failed' }

    $bridgeDir = Join-Path $out 'bridge'
    $bridge = Join-Path $bridgeDir 'GitXBridge.exe'
    $required = @(
        (Join-Path $out 'GitX.exe'),
        $bridge,
        (Join-Path $out 'resources.pri'),
        (Join-Path $out 'Microsoft.UI.Xaml.dll'),
        (Join-Path $out 'Assets/GitX.ico')
    )
    foreach ($item in $required) {
        if (!(Test-Path $item)) {
            Write-Host '--- Existing .pri / .xbf files in publish output ---'
            Get-ChildItem -Path $out -Recurse -Include '*.pri', '*.xbf' -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_.FullName }
            throw "Missing required publish output: $item"
        }
    }
    dotnet run --project GitX.Windows/Tests -c $Configuration -- $bridge
    if ($LASTEXITCODE -ne 0) { throw 'GitX integration tests failed' }

    if ($Package) {
        $swiftRuntime = ($env:PATH -split [IO.Path]::PathSeparator |
            Where-Object { $_ -and (Test-Path (Join-Path $_.Trim('"') 'swiftCore.dll')) } |
            Select-Object -First 1)
        if ($swiftRuntime) {
            $swiftRuntime = $swiftRuntime.Trim('"')
            Write-Host "Bundling Swift runtime DLLs into isolated bridge directory: $swiftRuntime -> $bridgeDir"
            Copy-Item -Path (Join-Path $swiftRuntime '*.dll') -Destination $bridgeDir -Force
            dotnet run --project GitX.Windows/Tests -c $Configuration -- $bridge
            if ($LASTEXITCODE -ne 0) { throw 'GitX integration tests failed with bundled Swift runtime' }
        }
        else {
            Write-Warning 'swiftCore.dll was not found on PATH; installer may require Swift runtime on clean machines.'
        }

        Write-Host 'Running Windows startup smoke test...'
        $crashLog = Join-Path $env:LOCALAPPDATA 'GitX/crash.log'
        if (Test-Path $crashLog) { Remove-Item -Path $crashLog -Force }
        $prevNoDialog = $env:GITX_NO_ERROR_DIALOG
        $env:GITX_NO_ERROR_DIALOG = '1'
        $proc = $null
        try {
            $proc = Start-Process -FilePath (Join-Path $out 'GitX.exe') -WorkingDirectory $out -PassThru
            Start-Sleep -Seconds 4
            if ($proc.HasExited) {
                $exitCode = $proc.ExitCode
                $hexCode = '0x{0:X8}' -f ([uint32]([int64]$exitCode -band 0xFFFFFFFFL))
                Write-Host "::error::GitX.exe exited prematurely with exit code $exitCode ($hexCode)"
                if (Test-Path $crashLog) {
                    Write-Host '--- crash.log ---'
                    Get-Content -Path $crashLog
                }
                try {
                    Write-Host '--- Application Event Log ---'
                    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2 } -MaxEvents 20 -ErrorAction SilentlyContinue |
                        Where-Object { $_.Message -match 'GitX' } |
                        Select-Object -First 5 |
                        Format-List TimeCreated, ProviderName, Id, Message | Out-String | Write-Host
                }
                catch { }
                throw "Startup smoke test failed (exit code $hexCode)"
            }
            Write-Host "Startup smoke test passed (PID $($proc.Id) stayed alive for 4s)."
        }
        finally {
            $env:GITX_NO_ERROR_DIALOG = $prevNoDialog
            if ($proc -and -not $proc.HasExited) {
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                Wait-Process -Id $proc.Id -Timeout 5 -ErrorAction SilentlyContinue
            }
        }

        $isccCommand = Get-Command iscc -ErrorAction SilentlyContinue
        $iscc = if ($isccCommand) { $isccCommand.Source } else { $null }
        if (-not $iscc) {
            $candidate = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
            if (Test-Path $candidate) { $iscc = $candidate }
        }
        if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found. Please install Inno Setup 6 first.' }

        $dist = Join-Path $PWD '.build/dist'
        New-Item -ItemType Directory -Force -Path $dist | Out-Null
        & $iscc "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$dist" 'GitX.Windows/installer.iss'
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup packaging failed' }

        $installerName = "GitX-v$version-Windows-x64.exe"
        $installer = Join-Path $dist $installerName
        if (!(Test-Path $installer)) { throw "Missing installer: $installer" }
        $hash = (Get-FileHash -Path $installer -Algorithm SHA256).Hash.ToLowerInvariant()
        Set-Content -Path "$installer.sha256" -Value "$hash  $installerName" -NoNewline -Encoding ascii
        Write-Host "Installer: $installer"
        Write-Host "SHA-256:   $hash"
    }
    else {
        Write-Host "Development build: $out/GitX.exe"
    }
}
finally { Pop-Location }
