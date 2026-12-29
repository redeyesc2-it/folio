#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the unsigned x64 Microsoft Store package (.msixupload) for Folio Scan Studio.

.DESCRIPTION
    The checked-in src\Folio.App\Package.appxmanifest carries local placeholder
    identity values. This script writes a temporary copy of that manifest with the
    identity supplied on the command line (or in FOLIO_STORE_* environment
    variables), builds the single-project MSIX in StoreUpload mode, copies the
    resulting .msixupload to the output folder and validates what is inside it.

    Store packages are signed by Microsoft when published, so the package is
    intentionally left unsigned here (AppxPackageSigningEnabled=false).

    Partner Center values to pass:
      -IdentityName           Package/Identity/Name
      -Publisher              Package/Identity/Publisher (CN=...)
      -PublisherDisplayName   Package/Properties/PublisherDisplayName

.EXAMPLE
    pwsh scripts\build-store.ps1 -IdentityName "12345Publisher.FolioScanStudio" `
        -Publisher "CN=01234567-89ab-cdef-0123-456789abcdef" `
        -PublisherDisplayName "Your Publisher Name"

.EXAMPLE
    # Local verification build with placeholder identity (not submittable):
    pwsh scripts\build-store.ps1 -OutputDir artifacts\store
#>
[CmdletBinding()]
param(
    [string]$IdentityName = "",
    [string]$Publisher = "",
    [string]$PublisherDisplayName = "",
    [string]$Version = "",
    [string]$OutputDir = "",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $repoRoot "src\Folio.App\Folio.App.csproj"
$manifestTemplate = Join-Path $repoRoot "src\Folio.App\Package.appxmanifest"

if (-not (Test-Path $project)) { throw "Project not found: $project" }
if (-not (Test-Path $manifestTemplate)) { throw "Manifest not found: $manifestTemplate" }

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\store"
} elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $repoRoot $OutputDir
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)

# Fall back to environment variables so CI can inject repository variables.
if ([string]::IsNullOrWhiteSpace($IdentityName)) { $IdentityName = $env:FOLIO_STORE_IDENTITY_NAME }
if ([string]::IsNullOrWhiteSpace($Publisher)) { $Publisher = $env:FOLIO_STORE_PUBLISHER }
if ([string]::IsNullOrWhiteSpace($PublisherDisplayName)) { $PublisherDisplayName = $env:FOLIO_STORE_PUBLISHER_DISPLAY_NAME }
$IdentityName = "$IdentityName".Trim()
$Publisher = "$Publisher".Trim()
$PublisherDisplayName = "$PublisherDisplayName".Trim()

$hasIdentity = -not [string]::IsNullOrWhiteSpace($IdentityName)
$hasPublisher = -not [string]::IsNullOrWhiteSpace($Publisher)
$hasDisplayName = -not [string]::IsNullOrWhiteSpace($PublisherDisplayName)
$hasAnyIdentity = $hasIdentity -or $hasPublisher -or $hasDisplayName

if ($hasAnyIdentity -and -not ($hasIdentity -and $hasPublisher -and $hasDisplayName)) {
    throw "Provide -IdentityName, -Publisher and -PublisherDisplayName together (or set all three FOLIO_STORE_* environment variables)."
}

$placeholder = $false
if (-not $hasAnyIdentity) {
    $placeholder = $true
    $IdentityName = "Folio.FolioScanStudio"
    $Publisher = "CN=Folio"
    $PublisherDisplayName = "Folio"
}

# Version: default to the app project's <Version>, normalize to four parts with a
# zero revision (Microsoft Store requires the fourth part to be 0).
if ([string]::IsNullOrWhiteSpace($Version)) {
    $csprojText = Get-Content $project -Raw -Encoding UTF8
    $versionMatch = [regex]::Match($csprojText, "<Version>\s*([^<\s]+)\s*</Version>")
    if (-not $versionMatch.Success) { throw "Could not read <Version> from $project" }
    $Version = $versionMatch.Groups[1].Value
}

$versionText = $Version.Trim()
if ($versionText.StartsWith("v", [System.StringComparison]::OrdinalIgnoreCase)) {
    $versionText = $versionText.Substring(1)
}
$versionParts = @($versionText.Split('.'))
if ($versionParts.Count -eq 3) {
    $versionParts += "0"
}
if ($versionParts.Count -ne 4 -or ($versionParts | Where-Object { $_ -notmatch '^\d+$' }).Count -gt 0) {
    throw "Version '$Version' must be 3 or 4 numeric parts (for example 1.0.1 or 1.0.1.0)."
}
$numbers = @($versionParts | ForEach-Object { [int]$_ })
if ($numbers[0] -lt 1 -or $numbers[0] -gt 65535 -or
    $numbers[1] -gt 65535 -or $numbers[2] -gt 65535 -or $numbers[3] -gt 65535) {
    throw "Version '$Version' has a part outside the valid range 0-65535."
}
if ($numbers[3] -ne 0) {
    throw "Version '$Version' must have 0 as its fourth part for a Microsoft Store package."
}
$msixVersion = ($numbers -join '.')
$displayVersion = "$($numbers[0]).$($numbers[1]).$($numbers[2])"

$dotnet = $null
$dotnetCandidates = New-Object System.Collections.Generic.List[string]
$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -ne $dotnetCommand -and -not [string]::IsNullOrWhiteSpace($dotnetCommand.Source)) {
    $dotnetCandidates.Add($dotnetCommand.Source)
}
$localDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if ((Test-Path $localDotnet) -and -not ($dotnetCandidates -contains $localDotnet)) {
    $dotnetCandidates.Add($localDotnet)
}
foreach ($candidate in $dotnetCandidates) {
    try {
        $sdkList = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and $null -ne $sdkList -and @($sdkList).Count -gt 0) {
            $dotnet = $candidate
            break
        }
    } catch {
        # Try the next candidate.
    }
}
if ([string]::IsNullOrWhiteSpace($dotnet)) {
    throw "The .NET 8 SDK was not found. Install it or add a dotnet installation with an SDK to PATH."
}

$workDir = Join-Path $OutputDir ".work"
if (Test-Path $workDir) { Remove-Item $workDir -Recurse -Force }
New-Item -ItemType Directory -Force $workDir | Out-Null
$manifestPath = Join-Path $workDir "Package.appxmanifest"

try {
    # Write a generated manifest with the requested identity; keep the template untouched.
    [xml]$manifest = Get-Content $manifestTemplate -Raw -Encoding UTF8
    $ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $ns.AddNamespace("f", "http://schemas.microsoft.com/appx/manifest/foundation/windows10")
    $identityNode = $manifest.SelectSingleNode("/f:Package/f:Identity", $ns)
    if ($null -eq $identityNode) { throw "Identity element not found in $manifestTemplate" }
    $identityNode.SetAttribute("Name", $IdentityName)
    $identityNode.SetAttribute("Publisher", $Publisher)
    $identityNode.SetAttribute("Version", $msixVersion)
    $publisherDisplayNode = $manifest.SelectSingleNode("/f:Package/f:Properties/f:PublisherDisplayName", $ns)
    if ($null -eq $publisherDisplayNode) { throw "PublisherDisplayName element not found in $manifestTemplate" }
    $publisherDisplayNode.InnerText = $PublisherDisplayName

    $writerSettings = New-Object System.Xml.XmlWriterSettings
    $writerSettings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $writerSettings.Indent = $true
    $writer = [System.Xml.XmlWriter]::Create($manifestPath, $writerSettings)
    try {
        $manifest.Save($writer)
    } finally {
        $writer.Close()
    }

    $pkgDir = Join-Path $workDir "pkg"
    New-Item -ItemType Directory -Force $pkgDir | Out-Null
    $pkgDirForMsbuild = (($pkgDir -replace '\\', '/') + '/')

    Write-Host "Building Microsoft Store package (x64, $msixVersion)..."
    $buildArgs = @(
        "build", $project,
        "-t:Rebuild",
        "-c", $Configuration,
        "-p:Platform=x64",
        "-p:EnableMsixTooling=true",
        "-p:WindowsPackageType=MSIX",
        "-p:GenerateAppxPackageOnBuild=true",
        "-p:UapAppxPackageBuildMode=StoreUpload",
        "-p:AppxBundle=Never",
        "-p:AppxSymbolPackageEnabled=false",
        "-p:AppxPackageSigningEnabled=false",
        "-p:Version=$displayVersion",
        "-p:AssemblyVersion=$msixVersion",
        "-p:FileVersion=$msixVersion",
        "-p:StoreManifest=$manifestPath",
        "-p:AppxPackageDir=$pkgDirForMsbuild",
        "--nologo",
        "-v", "minimal"
    )
    & $dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }

    $upload = Get-ChildItem $pkgDir -Filter "*.msixupload" -File -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $upload) {
        throw "The build succeeded but no .msixupload file was found under $pkgDir."
    }

    New-Item -ItemType Directory -Force $OutputDir | Out-Null
    $finalPath = Join-Path $OutputDir "Folio-$displayVersion-x64.msixupload"
    Copy-Item $upload.FullName $finalPath -Force

    # Validate the Store upload container, its manifest identity and required payload.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $uploadZip = [System.IO.Compression.ZipFile]::OpenRead($finalPath)
    try {
        $msixEntry = $uploadZip.Entries | Where-Object { $_.FullName -like "*.msix" } | Select-Object -First 1
        if ($null -eq $msixEntry) { throw "The .msixupload does not contain an .msix package." }

        $memory = New-Object System.IO.MemoryStream
        $entryStream = $msixEntry.Open()
        try {
            $entryStream.CopyTo($memory)
        } finally {
            $entryStream.Dispose()
        }
        $memory.Position = 0

        $innerZip = New-Object System.IO.Compression.ZipArchive($memory, [System.IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            $manifestEntry = $innerZip.GetEntry("AppxManifest.xml")
            if ($null -eq $manifestEntry) { throw "AppxManifest.xml is missing from the .msix package." }
            $reader = New-Object System.IO.StreamReader($manifestEntry.Open(), [System.Text.Encoding]::UTF8)
            try {
                $builtManifestText = $reader.ReadToEnd()
            } finally {
                $reader.Dispose()
            }

            [xml]$builtManifest = $builtManifestText
            $builtNs = New-Object System.Xml.XmlNamespaceManager($builtManifest.NameTable)
            $builtNs.AddNamespace("f", "http://schemas.microsoft.com/appx/manifest/foundation/windows10")
            $builtIdentity = $builtManifest.SelectSingleNode("/f:Package/f:Identity", $builtNs)
            $builtPublisher = $builtManifest.SelectSingleNode("/f:Package/f:Properties/f:PublisherDisplayName", $builtNs)
            if ($null -eq $builtIdentity -or $null -eq $builtPublisher) {
                throw "The generated AppxManifest.xml is missing Identity or PublisherDisplayName."
            }
            if ($builtIdentity.GetAttribute("Name") -ne $IdentityName -or
                $builtIdentity.GetAttribute("Publisher") -ne $Publisher -or
                $builtIdentity.GetAttribute("Version") -ne $msixVersion -or
                $builtPublisher.InnerText -ne $PublisherDisplayName) {
                throw "The package manifest identity does not match the requested identity (a stale cached manifest may have been used)."
            }

            $requiredEntries = @(
                "AppxManifest.xml",
                "Folio.exe",
                "resources.pri",
                "Assets/Store/StoreLogo.png",
                "Assets/Store/Square150x150Logo.png",
                "Assets/Store/Square44x44Logo.png",
                "Assets/Store/Wide310x150Logo.png",
                "Assets/Store/SmallTile.png",
                "Assets/Store/Square310x310Logo.png",
                "Assets/Store/SplashScreen.png"
            )
            foreach ($required in $requiredEntries) {
                if ($null -eq $innerZip.GetEntry($required)) {
                    throw "Required package entry is missing: $required"
                }
            }
        } finally {
            $innerZip.Dispose()
            $memory.Dispose()
        }
    } finally {
        $uploadZip.Dispose()
    }

    $sizeMb = [math]::Round((Get-Item $finalPath).Length / 1MB, 2)
    Write-Host ""
    Write-Host "Store package: $finalPath ($sizeMb MB)"
    Write-Host "Identity:      Name=$IdentityName; Publisher=$Publisher; PublisherDisplayName=$PublisherDisplayName; Version=$msixVersion"
    if ($placeholder) {
        Write-Host ""
        Write-Host "NOTE: Local placeholder identity was used. This package is for build verification only and cannot be submitted to Partner Center." -ForegroundColor Yellow
        Write-Host "      Re-run this script with -IdentityName, -Publisher and -PublisherDisplayName (or set FOLIO_STORE_IDENTITY_NAME," -ForegroundColor Yellow
        Write-Host "      FOLIO_STORE_PUBLISHER and FOLIO_STORE_PUBLISHER_DISPLAY_NAME) using the exact values from Partner Center." -ForegroundColor Yellow
    } else {
        Write-Host ""
        Write-Host "Ready for Partner Center: upload this .msixupload on the Packages page. Microsoft Store signs the package during submission."
    }
} finally {
    if (Test-Path $workDir) {
        Remove-Item $workDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
