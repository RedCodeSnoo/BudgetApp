using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Desktop.Views;

namespace BudgetApp.Desktop.Dialogs;

/// <summary>
/// Ouvre les fenêtres modales de confirmation et de message, centrées sur la fenêtre principale.
/// Chaque méthode attend la réponse de l'utilisateur ; fermer la fenêtre autrement que par « Confirmer » donne <c>false</c>
/// et ne doit déclencher aucune action. Les ViewModels reçoivent ces méthodes sous forme de fonctions : aucune interface.
/// </summary>
public sealed class DialogService
{
    private readonly Window _owner;

    public DialogService(Window owner)
    {
        _owner = owner;
    }

    /// <summary>
    /// Demande une confirmation (archivage, réactivation…). <paramref name="confirmIsDefault"/> décide si la touche Entrée confirme
    /// ou annule ; <paramref name="isDestructive"/> présente le bouton de confirmation en rouge.
    /// </summary>
    public Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "Annuler",
        bool confirmIsDefault = true,
        bool isDestructive = false)
    {
        var window = new ConfirmationWindow();
        window.DataContext = new ConfirmationViewModel(title, message, confirmLabel, cancelLabel, confirmIsDefault, isDestructive, result => window.Close(result));
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Affiche un message avec un seul bouton « OK » (par exemple une erreur de stockage : rien n'a été modifié).</summary>
    public Task ShowMessageAsync(string title, string message, string okLabel = "OK")
    {
        var window = new ConfirmationWindow();
        window.DataContext = new ConfirmationViewModel(title, message, okLabel, null, true, false, result => window.Close(result));
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>
    /// Confirmation renforcée de la suppression d'un compte : le bouton « Supprimer » n'est actif que lorsque
    /// la saisie correspond au nom du compte. Entrée, Échap et la croix annulent.
    /// </summary>
    public Task<bool> ConfirmAccountDeletionAsync(string title, string message, string accountName, string confirmLabel = "Supprimer", string cancelLabel = "Annuler")
    {
        var window = new DeletionConfirmationWindow();
        window.DataContext = new DeletionConfirmationViewModel(title, message, accountName, confirmLabel, cancelLabel, result => window.Close(result));
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>
    /// Ouvre le formulaire de création ou de modification d'un compte. Renvoie <c>true</c> si quelque chose a été enregistré
    /// (la page relit alors les comptes), <c>false</c> si l'utilisateur annule ou ferme la fenêtre.
    /// </summary>
    public Task<bool> ShowAccountFormAsync(AccountFormViewModel form)
    {
        var window = new AccountFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>
    /// Ouvre le formulaire de création ou de modification d'une catégorie. Renvoie <c>true</c> si quelque chose a été enregistré,
    /// <c>false</c> si l'utilisateur annule ou ferme la fenêtre.
    /// </summary>
    public Task<bool> ShowCategoryFormAsync(CategoryFormViewModel form)
    {
        var window = new CategoryFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>
    /// Ouvre le formulaire de création ou de modification d'une dépense ou d'un revenu. Renvoie <c>true</c> si quelque chose a été enregistré,
    /// <c>false</c> si l'utilisateur annule ou ferme la fenêtre.
    /// </summary>
    public Task<bool> ShowOperationFormAsync(OperationFormViewModel form)
    {
        var window = new OperationFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Demande où écrire un fichier (fenêtre système « Enregistrer sous ») ; <c>null</c> si l'utilisateur annule.</summary>
    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string typeName, string pattern)
    {
        var file = await _owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = pattern.TrimStart('*', '.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [pattern] }],
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>Demande quel fichier lire (fenêtre système « Ouvrir ») ; <c>null</c> si l'utilisateur annule.</summary>
    public async Task<string?> PickOpenFileAsync(string title, string typeName, string pattern)
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = [pattern] }, FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>Demande quel relevé bancaire importer (CSV, OFX ou QIF) ; <c>null</c> si l'utilisateur annule.</summary>
    public async Task<string?> PickStatementFileAsync()
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer un relevé bancaire",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Relevé bancaire (CSV, OFX, QIF)") { Patterns = ["*.csv", "*.txt", "*.ofx", "*.qif"] }, FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public Task<bool> ShowStatementImportAsync(StatementImportViewModel import)
    {
        var window = new StatementImportWindow { DataContext = import };
        import.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    public Task<bool> ShowReconciliationAsync(ReconciliationViewModel reconciliation)
    {
        var window = new ReconciliationWindow { DataContext = reconciliation };
        reconciliation.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    public Task<bool> ShowSavingsGoalFormAsync(SavingsGoalFormViewModel form)
    {
        var window = new SavingsGoalFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Ouvre le formulaire du budget d'une catégorie. Renvoie <c>true</c> si quelque chose a été enregistré.</summary>
    public Task<bool> ShowBudgetFormAsync(BudgetFormViewModel form)
    {
        var window = new BudgetFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Ouvre le formulaire d'une enveloppe. Renvoie <c>true</c> si quelque chose a été enregistré.</summary>
    public Task<bool> ShowEnvelopeFormAsync(EnvelopeFormViewModel form)
    {
        var window = new EnvelopeFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Ouvre la fenêtre d'une contribution ou d'un retrait d'enveloppe. Renvoie <c>true</c> si quelque chose a été enregistré.</summary>
    public Task<bool> ShowEnvelopeMovementAsync(EnvelopeMovementViewModel form)
    {
        var window = new EnvelopeMovementWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>Ouvre le formulaire d'une opération récurrente. Renvoie <c>true</c> si quelque chose a été enregistré.</summary>
    public Task<bool> ShowSeriesFormAsync(SeriesFormViewModel form)
    {
        var window = new SeriesFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }

    /// <summary>
    /// Ouvre la fenêtre de création ou de renommage d'un type de compte. Renvoie <c>true</c> si quelque chose a été enregistré,
    /// <c>false</c> si l'utilisateur annule ou ferme la fenêtre.
    /// </summary>
    public Task<bool> ShowTypeFormAsync(TypeFormViewModel form)
    {
        var window = new TypeFormWindow { DataContext = form };
        form.CloseRequested += result => window.Close(result);
        return window.ShowDialog<bool>(_owner);
    }
}
