using System.Windows;

namespace DeskSort;

public partial class RuleEditor : Window
{
    public NameRule? Rule { get; private set; }

    public RuleEditor(NameRule? rule)
    {
        InitializeComponent();
        if (rule is not null)
        {
            EditorTitle.Text = "Edit filename rule";
            MatchType.SelectedIndex = (int)rule.Match;
            Pattern.Text = rule.Pattern;
            Folder.Text = rule.Folder;
        }
        Loaded += (_, _) => Pattern.Focus();
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        var pattern = Pattern.Text.Trim();
        var folder = Folder.Text.Trim();
        if (pattern.Length == 0 || !Organizer.ValidFolderName(folder))
        {
            Validation.Text = pattern.Length == 0 ? "Enter the text to match in filenames."
                : "Enter a valid Windows folder name, such as Invoices. Use one folder name without slashes.";
            Validation.Visibility = Visibility.Visible;
            if (pattern.Length == 0)
                Pattern.Focus();
            else
                Folder.Focus();
            return;
        }
        Rule = new NameRule(pattern, (MatchMode)MatchType.SelectedIndex, folder);
        DialogResult = true;
    }
}
