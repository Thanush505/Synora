param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^v\d+\.\d+\.\d+$')]
    [string]$ReleaseTag,

    [string]$Repository = "Thanush505/Synora",
    [string]$PackageName = "Synora.Desktop",
    [string]$Publisher = "CN=SynoraDev",
    [string]$Architecture = "x64",
    [string]$OutputPath = "installer/Synora.appinstaller"
)

$ErrorActionPreference = 'Stop'

$stableAppInstallerUri = "https://github.com/$Repository/releases/latest/download/Synora.appinstaller"
$packageUri = "https://github.com/$Repository/releases/download/$ReleaseTag/Synora_${Version}_${Architecture}.msix"

$xmlContent = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2018"
    Version="$Version"
    Uri="$stableAppInstallerUri">

    <MainPackage
        Name="$PackageName"
        Publisher="$Publisher"
        Version="$Version"
        ProcessorArchitecture="$Architecture"
        Uri="$packageUri" />

    <UpdateSettings>
        <OnLaunch HoursBetweenUpdateChecks="12" ShowPrompt="true" UpdateBlocksActivation="false" />
        <AutomaticBackgroundTask />
    </UpdateSettings>

</AppInstaller>
"@

$parentDir = Split-Path -Path $OutputPath -Parent
if (-not [string]::IsNullOrWhiteSpace($parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}

Set-Content -Path $OutputPath -Value $xmlContent -Encoding UTF8

# Validate XML well-formedness and required schema attributes
[xml]$parsed = Get-Content -Path $OutputPath -Raw
if ($parsed.AppInstaller.Version -ne $Version -or $parsed.AppInstaller.MainPackage.Name -ne $PackageName) {
    throw "Generated AppInstaller manifest failed self-validation."
}

Write-Host "Generated validated AppInstaller manifest at '$OutputPath' (Version=$Version, Tag=$ReleaseTag)."
