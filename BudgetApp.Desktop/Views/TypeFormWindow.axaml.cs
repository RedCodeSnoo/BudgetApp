using Avalonia.Controls;

namespace BudgetApp.Desktop.Views;

public partial class TypeFormWindow : Window
{
    public TypeFormWindow()
    {
        InitializeComponent();

        // Le curseur est dans le champ dès l'ouverture, le nom actuel étant sélectionné pour être remplacé d'une frappe.
        Opened += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }
}
