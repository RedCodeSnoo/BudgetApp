<#
.SYNOPSIS
    Installe BudgetApp pour l'utilisateur courant (sans droits d'administrateur) et crée un raccourci dans le menu Démarrer.

.DESCRIPTION
    Copie la version publiée (publish.ps1) dans %LOCALAPPDATA%\Programs\BudgetApp, puis crée le raccourci « BudgetApp » dans le menu
    Démarrer (et sur le bureau avec -DesktopShortcut). Une mise à jour remplace seulement les fichiers du programme : les données
    personnelles, dans %LOCALAPPDATA%\BudgetApp, ne sont jamais touchées. Le script refuse d'installer dans le dossier des données.

.EXAMPLE
    .\scripts\install.ps1
    .\scripts\install.ps1 -DesktopShortcut
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot "..\artifacts\BudgetApp-win-x64"),
    [string]$Destination = (Join-Path $env:LOCALAPPDATA "Programs\BudgetApp"),
    [string]$StartMenuFolder = [Environment]::GetFolderPath("Programs"),
    [switch]$DesktopShortcut,
    [string]$DesktopFolder = [Environment]::GetFolderPath("Desktop")
)

$ErrorActionPreference = "Stop"

$sourceExe = Join-Path $Source "BudgetApp.exe"
if (-not (Test-Path $sourceExe)) {
    throw "BudgetApp.exe est introuvable dans $Source. Lancez d'abord scripts\publish.ps1."
}

# Garde-fou : le programme ne s'installe jamais dans le dossier des données, ni dans un dossier qui contient une base.
$dataFolder = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA "BudgetApp"))
$target = [IO.Path]::GetFullPath($Destination)
if ($target.TrimEnd('\') -ieq $dataFolder.TrimEnd('\')) {
    throw "Le dossier d'installation ne peut pas être le dossier des données ($dataFolder)."
}
if ((Test-Path $target) -and (Get-ChildItem -Path $target -Recurse -Include *.db, *.budgetapp -ErrorAction SilentlyContinue)) {
    throw "Le dossier $target contient des données (fichiers .db ou .budgetapp) : installation refusée."
}

New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -Path (Join-Path $Source "*") -Destination $target -Recurse -Force

$shell = New-Object -ComObject WScript.Shell
function New-BudgetAppShortcut([string]$folder) {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $link = $shell.CreateShortcut((Join-Path $folder "BudgetApp.lnk"))
    $link.TargetPath = Join-Path $target "BudgetApp.exe"
    $link.WorkingDirectory = $target
    $link.Description = "BudgetApp — budget personnel"
    $link.Save()
}

New-BudgetAppShortcut $StartMenuFolder
if ($DesktopShortcut) {
    New-BudgetAppShortcut $DesktopFolder
}

Write-Host "BudgetApp est installé dans $target."
Write-Host "Vos données sont (et restent) dans $dataFolder."
