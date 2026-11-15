<#
.SYNOPSIS
    Publie BudgetApp pour Windows 64 bits, sans aucune installation préalable de .NET chez l'utilisateur.

.DESCRIPTION
    Produit une version « autonome » (le runtime .NET est inclus) dans un seul fichier BudgetApp.exe, dans le dossier
    artifacts\BudgetApp-win-x64 (ignoré par Git). Ce dossier peut être copié tel quel, ou installé avec install.ps1.
    Aucune donnée personnelle n'est lue ni écrite : les données restent dans %LOCALAPPDATA%\BudgetApp.

.EXAMPLE
    .\scripts\publish.ps1
#>
param(
    [string]$Output = (Join-Path $PSScriptRoot "..\artifacts\BudgetApp-win-x64"),
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "..\BudgetApp.Desktop\BudgetApp.Desktop.csproj"

dotnet publish $project `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    --output $Output
if ($LASTEXITCODE -ne 0) {
    throw "La publication a échoué (code $LASTEXITCODE)."
}

# Les fichiers de symboles des bibliothèques natives (plus de 100 Mo) ne servent pas à l'utilisateur.
Get-ChildItem -Path $Output -Filter *.pdb | Remove-Item -Force

$exe = Join-Path $Output "BudgetApp.exe"
if (-not (Test-Path $exe)) {
    throw "BudgetApp.exe est introuvable dans $Output."
}

Write-Host "BudgetApp publié : $exe"
