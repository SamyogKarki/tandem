# Builds Tandem for the Microsoft Store: artifacts\store\Tandem-<version>.msix, to upload in Partner Center.
#
#   tools\make-store-package.ps1             with the name and publisher from store\identity.json
#   tools\make-store-package.ps1 -Register   also installs it on this PC as is (needs Developer Mode), to try it;
#                                            remove with: Get-AppxPackage *Tandem* | Remove-AppxPackage
#
# store\identity.json holds what Partner Center shows under Product identity. Until there is an
# account, a test identity is used; such a package can't be uploaded.
[CmdletBinding()]
param(
    [switch] $Register,
    [string] $Dotnet = $(if (Get-Command dotnet -ErrorAction SilentlyContinue) { 'dotnet' } else { 'C:\dev\dotnet\dotnet.exe' })
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$app = Join-Path $root 'windows\Tandem.App'
$project = Join-Path $app 'Tandem.App.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$layout = Join-Path $root 'artifacts\store\layout'
$package = Join-Path $root "artifacts\store\Tandem-$version.msix"

$identity = [ordered]@{ IdentityName = 'SamyogKarki.Tandem.Test'; Publisher = 'CN=Samyog Karki'; PublisherDisplayName = 'Samyog Karki'; DisplayName = 'Tandem' }
$file = Join-Path $root 'store\identity.json'
$isTest = -not (Test-Path $file)
if (-not $isTest) { (Get-Content $file -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $identity[$_.Name] = $_.Value } }
Write-Host "== Tandem $version for the Store as $($identity.IdentityName)$(if ($isTest) { ' (test identity)' })"

& (Join-Path $PSScriptRoot 'build-companion.ps1')
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
& $Dotnet publish $project -c Release -r win-x64 -p:Platform=x64 --self-contained -o $layout -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# In a package, Windows looks for the compiled XAML under this name.
Copy-Item (Join-Path $layout 'Tandem.pri') (Join-Path $layout 'resources.pri')
Remove-Item (Join-Path $layout 'Calls\AppxManifest.xml') # the Store package has its own identity
Get-ChildItem $layout -Recurse -Filter *.pdb | Remove-Item
New-Item -ItemType Directory -Force (Join-Path $layout 'Store\Images') | Out-Null
Copy-Item (Join-Path $app 'Store\Images\*.png') (Join-Path $layout 'Store\Images')

$manifest = [IO.File]::ReadAllText((Join-Path $app 'Store\AppxManifest.xml')).Replace('{Version}', "$version.0") # the Store wants x.y.z.0
foreach ($key in $identity.Keys) { $manifest = $manifest.Replace("{$key}", [Security.SecurityElement]::Escape($identity[$key])) }
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding($false)))

$makeappx = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools\*\bin\*\x64\makeappx.exe" | Sort-Object FullName | Select-Object -Last 1
$output = & $makeappx.FullName pack /o /d $layout /p $package
if ($LASTEXITCODE -ne 0) { throw "makeappx failed: $($output | Select-Object -Last 8 | Out-String)" }
Write-Host ("Built {0} ({1:N1} MB)" -f $package, ((Get-Item $package).Length / 1MB))

if ($Register) {
    Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml') -ForceApplicationShutdown
    Write-Host "Registered $((Get-AppxPackage $identity.IdentityName).PackageFullName)"
}
