<#
.SYNOPSIS
    Désinstalle BudgetApp (programme et raccourcis) sans jamais supprimer les données personnelles.

.DESCRIPTION
    Supprime le dossier du programme (s'il contient bien BudgetApp.exe et aucune donnée) et les raccourcis « BudgetApp » du menu Démarrer et
    du bureau. Les données (%LOCALAPPDATA%\BudgetApp : base, copies de sécurité, réglages) sont conservées ; leur emplacement est rappelé.

.EXAMPLE
    .\scripts\uninstall.ps1
#>
param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA "Programs\BudgetApp"),
    [string]$StartMenuFolder = [Environment]::GetFolderPath("Programs"),
    [string]$DesktopFolder = [Environment]::GetFolderPath("Desktop")
)

$ErrorActionPreference = "Stop"
$target = [IO.Path]::GetFullPath($Destination)
$dataFolder = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA "BudgetApp"))

if (Test-Path $target) {
    if (-not (Test-Path (Join-Path $target "BudgetApp.exe"))) {
        throw "$target ne contient pas BudgetApp.exe : rien n'est supprimé."
    }
    if ($target.TrimEnd('\') -ieq $dataFolder.TrimEnd('\') -or (Get-ChildItem -Path $target -Recurse -Include *.db, *.budgetapp -ErrorAction SilentlyContinue)) {
        throw "$target contient des données : rien n'est supprimé."
    }
    Remove-Item -Path $target -Recurse -Force
}

foreach ($folder in @($StartMenuFolder, $DesktopFolder)) {
    $link = Join-Path $folder "BudgetApp.lnk"
    if (Test-Path $link) {
        Remove-Item -Path $link -Force
    }
}

Write-Host "BudgetApp est désinstallé. Vos données sont conservées dans $dataFolder."
