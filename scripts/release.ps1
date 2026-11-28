<#
.SYNOPSIS
    Publie une nouvelle version de BudgetApp sur GitHub, que l'application installée trouvera toute seule.

.DESCRIPTION
    1. Lit le numéro de version dans BudgetApp.Desktop\BudgetApp.Desktop.csproj (balise <Version>).
    2. Vérifie que tout est commité et que cette version n'a pas déjà été publiée.
    3. Lance les tests, puis publish.ps1 (un seul fichier BudgetApp.exe autonome).
    4. Calcule l'empreinte SHA-256 de BudgetApp.exe (BudgetApp.exe.sha256) : l'application la vérifie avant d'installer.
    5. Envoie la branche main, crée l'étiquette vX.Y.Z et la version GitHub avec les deux fichiers.

    Avant de lancer ce script : augmenter <Version> dans le .csproj, noter les changements dans CHANGELOG.md, commiter.
    Il faut l'outil « gh » connecté à votre compte GitHub (gh auth login) et BudgetApp fermé (les tests recompilent l'application).

.EXAMPLE
    .\scripts\release.ps1 -Notes "Nouveau calendrier et corrections"

.EXAMPLE
    .\scripts\release.ps1 -NotesFile .\notes-1.1.0.md
#>
param(
    [string]$Notes = "",
    [string]$NotesFile = ""
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$csproj = Join-Path $root "BudgetApp.Desktop\BudgetApp.Desktop.csproj"

[xml]$xml = Get-Content -LiteralPath $csproj -Raw
$version = @($xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version -or $version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Numéro de version introuvable ou invalide dans $csproj (attendu : <Version>1.2.3</Version>)."
}
$tag = "v$version"
Write-Host "Publication de BudgetApp $version ($tag)"

Push-Location $root
try {
    if (git status --porcelain) {
        throw "Des modifications ne sont pas commitées : commitez-les avant de publier."
    }
    git fetch --tags --quiet origin
    if (git tag --list $tag) {
        throw "La version $tag existe déjà : augmentez <Version> dans BudgetApp.Desktop.csproj."
    }

    dotnet test (Join-Path $root "BudgetApp.sln") --nologo
    if ($LASTEXITCODE -ne 0) { throw "Les tests ont échoué : rien n'est publié." }

    & (Join-Path $PSScriptRoot "publish.ps1")
    $exe = Join-Path $root "artifacts\BudgetApp-win-x64\BudgetApp.exe"
    $sha = "$exe.sha256"
    $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText($sha, "$hash  BudgetApp.exe`n")
    Write-Host "Empreinte SHA-256 : $hash"

    git push origin main
    if ($LASTEXITCODE -ne 0) { throw "L'envoi de la branche main a échoué." }
    git tag -a $tag -m "BudgetApp $version"
    git push origin $tag
    if ($LASTEXITCODE -ne 0) { throw "L'envoi de l'étiquette $tag a échoué." }

    $arguments = @("release", "create", $tag, $exe, $sha, "--title", "BudgetApp $version")
    if ($NotesFile) { $arguments += @("--notes-file", $NotesFile) }
    elseif ($Notes) { $arguments += @("--notes", $Notes) }
    else { $arguments += @("--notes", "BudgetApp $version") }
    gh @arguments
    if ($LASTEXITCODE -ne 0) { throw "La création de la version GitHub a échoué (l'étiquette $tag est déjà envoyée)." }

    Write-Host "BudgetApp $version est publiée : les applications installées la proposeront au prochain démarrage."
}
finally {
    Pop-Location
}
