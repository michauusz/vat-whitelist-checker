# Builds the archive for a release: one program for Windows that does not need .NET, with the licences.
# Example: ./build/package.ps1 -Version 0.1.0
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [string] $OutputFolder = "$PSScriptRoot/../artifacts"
)

$ErrorActionPreference = 'Stop'
$runtime = 'win-x64'
$name = "vat-whitelist-$Version-$runtime"
$folder = Join-Path $OutputFolder $name

if (Test-Path $folder) { throw "The folder $folder already exists. Delete it first, so that old files do not get into the release." }

dotnet publish "$PSScriptRoot/../src/VatWhitelist.App" --configuration Release --runtime $runtime --self-contained `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Version=$Version --output $folder
if ($LASTEXITCODE -ne 0) { throw 'The build has failed.' }

$published = @(Get-ChildItem $folder)
if ($published.Count -ne 1) { throw "Expected one file, but there are: $($published.Name -join ', ')" }

Copy-Item "$PSScriptRoot/../LICENSE" (Join-Path $folder 'LICENSE.txt')
Copy-Item "$PSScriptRoot/../THIRD-PARTY-NOTICES.txt" $folder

# The runtime is a part of the program, so its licences have to come with it. They are taken from the exact version that was used.
$packages = (dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
$assets = Get-Content "$PSScriptRoot/../src/VatWhitelist.App/obj/project.assets.json" -Raw | ConvertFrom-Json
foreach ($pack in "Microsoft.NETCore.App.Runtime.$runtime", "Microsoft.AspNetCore.App.Runtime.$runtime") {
    $range = ($assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object name -eq $pack).version
    $version = ($range -replace '[\[\]\s]', '').Split(',')[0]
    $target = New-Item -ItemType Directory -Force (Join-Path $folder "dotnet/$pack")
    $notices = @(Get-ChildItem (Join-Path $packages "$($pack.ToLowerInvariant())/$version") -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)\.txt$')
    if ($notices.Count -ne 2) { throw "The licences of $pack $version were not found." }
    $notices | Copy-Item -Destination $target
}

$archive = Join-Path $OutputFolder "$name.zip"
Compress-Archive -Path "$folder/*" -DestinationPath $archive -Force
$hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content "$archive.sha256" "$hash  $name.zip" -Encoding ascii
Write-Host "$archive ($([math]::Round((Get-Item $archive).Length / 1MB)) MB)"
