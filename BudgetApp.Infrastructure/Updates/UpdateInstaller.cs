using System.Diagnostics;

namespace BudgetApp.Infrastructure.Updates;

/// <summary>
/// Remplace l'exécutable installé par la nouvelle version téléchargée (et vérifiée), puis relance l'application. Le remplacement est fait par un
/// petit script PowerShell qui attend la fermeture de l'application : un programme ne peut pas écraser son propre fichier pendant qu'il tourne.
/// L'ancien exécutable est gardé à côté (« .old »). Les données de l'utilisateur (%LOCALAPPDATA%\BudgetApp) ne sont jamais touchées.
/// </summary>
public static class UpdateInstaller
{
    /// <summary>
    /// Vrai seulement pour l'application publiée en un seul fichier BudgetApp.exe (installée par install.ps1 ou copiée) : pendant le développement
    /// (« dotnet run »), on propose seulement d'ouvrir la page de téléchargement.
    /// </summary>
    public static bool CanInstallInPlace =>
        string.IsNullOrEmpty(typeof(UpdateInstaller).Assembly.Location)
        && Environment.ProcessPath is { } path
        && string.Equals(Path.GetFileName(path), "BudgetApp.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Le script de remplacement (exposé pour les tests).</summary>
    public const string Script = """
        param([string]$Source, [string]$Target, [int]$ProcessId)
        $ErrorActionPreference = 'Stop'
        try { Wait-Process -Id $ProcessId -Timeout 120 -ErrorAction SilentlyContinue } catch { }
        $done = $false
        for ($i = 0; $i -lt 40 -and -not $done; $i++) {
            try {
                Copy-Item -LiteralPath $Target -Destination "$Target.old" -Force
                Copy-Item -LiteralPath $Source -Destination $Target -Force
                $done = $true
            } catch { Start-Sleep -Milliseconds 500 }
        }
        Start-Process -FilePath $Target
        """;

    /// <summary>Lance le remplacement ; l'appelant doit ensuite fermer l'application.</summary>
    public static void Start(string downloadedExe, string installedExe, int processId)
    {
        var folder = Path.GetDirectoryName(downloadedExe) ?? Path.GetTempPath();
        var script = Path.Combine(folder, "installer-la-mise-a-jour.ps1");
        File.WriteAllText(script, Script);
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                     "-Source", downloadedExe, "-Target", installedExe, "-ProcessId", processId.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);
        Process.Start(start);
    }
}
