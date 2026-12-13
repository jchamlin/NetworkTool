# Build a framework-dependent, single-file Windows x64 executable.
[CmdletBinding()]
param([switch]$Test, [string]$SdkArchive)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$version = '10.0.405'
$hash = '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282'
$tools = Join-Path $PSScriptRoot '.tools'
$folder = Join-Path $tools "sdk-$version"
$dotnet = Join-Path $folder 'dotnet.exe'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $tools 'home'
$env:NUGET_PACKAGES=Join-Path $tools 'packages'
Push-Location $PSScriptRoot
try {
    if (!(Test-Path -LiteralPath $dotnet)) {
        $available=Get-Command dotnet.exe -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($available -and ((& $available.Source --list-sdks) -match '^10\.')) {
            $dotnet=$available.Source
        } else {
            New-Item -ItemType Directory -Force -Path $tools | Out-Null
            if (!$SdkArchive) {
                $SdkArchive=Join-Path $tools "dotnet-$version.zip"
                if (!(Test-Path -LiteralPath $SdkArchive)) {
                    Write-Host "Downloading the Microsoft .NET $version SDK into .tools ..."
                    Invoke-WebRequest -UseBasicParsing -Uri "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x64.zip" -OutFile $SdkArchive
                }
            }
            if ((Get-FileHash -LiteralPath $SdkArchive -Algorithm SHA512).Hash -ne $hash) {
                throw 'The SDK archive did not match the expected SHA-512 hash.'
            }
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $SdkArchive).Path, $folder)
        }
    }
    & $dotnet build NetworkTool.sln -c Release -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if ($Test) {
        & '.\tests\NetworkTool.Tests\bin\Release\net10.0-windows\win-x64\NetworkTool.Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Test failure.' }
    }
    & $dotnet publish '.\src\NetworkTool\Network Tool.csproj' -c Release -p:UseSharedCompilation=false -p:DebugType=none -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false --self-contained false -o '.\artifacts\publish'
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed. Close any running copy before rebuilding.' }
    Write-Host "Ready: $PSScriptRoot\artifacts\publish\Network Tool.exe"
} finally { Pop-Location }
