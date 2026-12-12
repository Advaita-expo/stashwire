using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskSort;

public partial class MainWindow : Window
{
    private readonly DeskStore store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskSort"));
    private List<NameRule> rules = [];
    private List<PreviewRow> rows = [];
    private Plan? plan;
    private SortMode mode = SortMode.Category;
    private bool ready;
    private bool busy;
    private bool updatingSelection;

    public MainWindow()
    {
        InitializeComponent();
        SourcePath.Text = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        ready = true;
        try
        {
            rules = store.ReadRules();
            ShowRules();
            ReloadHistory();
        }
        catch (Exception error) when (IsDeskError(error))
        {
            ShowRules();
            SetStatus($"Stashwire could not load its saved data. {error.Message}", warning: true);
        }
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (!ready)
            return;
        OrganizePage.Visibility = sender == OrganizeNav ? Visibility.Visible : Visibility.Collapsed;
        RulesPage.Visibility = sender == RulesNav ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = sender == HistoryNav ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to organize", Multiselect = false };
        if (Directory.Exists(SourcePath.Text))
            dialog.InitialDirectory = SourcePath.Text;

        if (dialog.ShowDialog(this) == true)
            SourcePath.Text = dialog.FolderName;
    }

    private void AddToStartMenu(object sender, RoutedEventArgs e)
    {
        try
        {
            string programsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            StartMenuShortcut.Save(programsFolder, Environment.ProcessPath);
            SetStatus("Start menu shortcut saved. Search Windows for Stashwire to open it.");
        }
        catch (Exception error) when (Organizer.IsFileError(error) || error is COMException)
        {
            SetStatus($"Could not add Stashwire to Start. {error.Message}", warning: true);
        }
    }

    private void SourceChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready)
            return;
        SetStatus("");
        ClearPreview();
    }

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!ready || sender is not RadioButton { Tag: string name })
            return;
        mode = Enum.Parse<SortMode>(name);
        RuleShortcut.Visibility = mode == SortMode.Name ? Visibility.Visible : Visibility.Collapsed;
        SetStatus("");
        ClearPreview();
    }

    private void OpenRules(object sender, RoutedEventArgs e) => RulesNav.IsChecked = true;

    private async void Preview(object sender, RoutedEventArgs e) => await PreviewAsync();

    private async void SourceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await PreviewAsync();
    }

    private async Task PreviewAsync()
    {
        if (busy)
            return;
        var path = SourcePath.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            SetStatus("Choose a source folder to preview.", warning: true);
            return;
        }
        if (mode == SortMode.Name && rules.Count == 0)
        {
            ClearPreview();
            EmptyTitle.Text = "Add a filename rule";
            EmptyText.Text = "Choose a matching phrase and a destination in Filename rules.";
            SetStatus("Add at least one rule to preview by filename.", warning: true);
            return;
        }

        var chosenMode = mode;
        var chosenRules = rules.ToArray();
        SetBusy(true, "Scanning the source folder…");
        try
        {
            var result = await Task.Run(() => Organizer.Scan(path, chosenMode, chosenRules));
            plan = result;
            rows = result.Moves.Select(change => new PreviewRow(change, UpdateSelection)).ToList();
            PreviewGrid.ItemsSource = rows;
            PreviewGrid.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            EmptyPreview.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PreviewBadge.Text = rows.Count == 0 ? "Preview complete" : "Ready to review";
            EmptyTitle.Text = "No matching files";
            EmptyText.Text = "Try a different sorting method or choose another folder.";

            var skipped = new List<string>();
            if (plan.Protected > 0) skipped.Add($"{plan.Protected} protected");
            if (plan.Unmatched > 0) skipped.Add($"{plan.Unmatched} without a matching rule");
            if (plan.Unavailable > 0) skipped.Add($"{plan.Unavailable} unavailable");
            SkippedLabel.Text = string.Join("  ·  ", skipped);
            SkippedLabel.Visibility = skipped.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            SetStatus($"{CountLabel(rows.Count, "file")} ready to review.", warning: result.Unavailable > 0);
        }
        catch (Exception error) when (IsDeskError(error))
        {
            ClearPreview();
            SetStatus($"Could not scan the folder. {error.Message}", warning: true);
        }
        finally
        {
            SetBusy(false);
            UpdateSelection();
        }
    }

    private void ClearPreview()
    {
        plan = null;
        rows = [];
        PreviewGrid.ItemsSource = null;
        PreviewGrid.Visibility = Visibility.Collapsed;
        EmptyPreview.Visibility = Visibility.Visible;
        EmptyTitle.Text = "Ready to preview";
        EmptyText.Text = "Preview files to see their proposed folders.";
        PreviewBadge.Text = "Awaiting preview";
        SkippedLabel.Visibility = Visibility.Collapsed;
        UpdateSelection();
    }

    private void SelectAll(object sender, RoutedEventArgs e)
    {
        var include = rows.Any(row => !row.Included);
        updatingSelection = true;
        foreach (var row in rows)
            row.Included = include;
        updatingSelection = false;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (updatingSelection || !ready)
            return;
        var selected = rows.Where(row => row.Included).ToArray();
        var groups = selected.GroupBy(row => row.Folder, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new DestinationRow(group.Key, group.Count())).ToArray();
        SelectedLabel.Text = $"{CountLabel(selected.Length, "file")} selected";
        ApplyButton.Content = selected.Length == 0 ? "Organize files" : $"Organize {CountLabel(selected.Length, "file")}";
        ApplyButton.IsEnabled = selected.Length > 0 && !busy;
        PreviewGrid.Tag = selected.Length == 0 ? false : selected.Length == rows.Count ? true : (bool?)null;
        FilesMetric.Text = plan is null ? "—" : selected.Length.ToString();
        FoldersMetric.Text = plan is null ? "—" : groups.Length.ToString();
        Destinations.ItemsSource = groups;
        Destinations.Visibility = groups.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DestinationHint.Visibility = groups.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        DestinationHint.Text = plan is null ? "Selected destination folders will appear here after a preview."
            : "Select files in the preview to see their destination folders.";
    }

    private async void ApplyMoves(object sender, RoutedEventArgs e)
    {
        if (busy || plan is null)
            return;
        var root = plan.Root;
        var changes = rows.Where(row => row.Included).Select(row => row.Change).ToArray();
        if (changes.Length == 0)
            return;

        var chosenMode = mode;
        SetBusy(true, $"Organizing {CountLabel(changes.Length, "file")}…");
        try
        {
            var batch = await Task.Run(() => store.Apply(root, chosenMode, changes));
            ClearPreview();
            ReloadHistory(batch.Id);
            HistoryNav.IsChecked = true;
            var failures = changes.Length - batch.MovedCount;
            SetStatus(failures == 0 ? $"{CountLabel(batch.MovedCount, "file")} organized. You can undo this run here."
                : $"{batch.MovedCount} moved, {failures} could not be moved. Select a file in Activity for details.", failures > 0);
        }
        catch (Exception error) when (IsDeskError(error))
        {
            ClearPreview();
            TryShowLatestRun();
            SetStatus($"The run stopped. Check Activity for recorded moves. {error.Message}", warning: true);
        }
        finally
        {
            SetBusy(false);
            UpdateSelection();
        }
    }

    private void ShowRules(int selection = -1)
    {
        RulesGrid.ItemsSource = rules;
        RulesGrid.SelectedIndex = selection;
        EmptyRules.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshRuleButtons();
    }

    private void RuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ready)
            RefreshRuleButtons();
    }

    private void RefreshRuleButtons()
    {
        var index = RulesGrid.SelectedIndex;
        EditRuleButton.IsEnabled = RemoveRuleButton.IsEnabled = index >= 0;
        UpButton.IsEnabled = index > 0;
        DownButton.IsEnabled = index >= 0 && index < rules.Count - 1;
    }

    private void NewRule(object sender, RoutedEventArgs e) => ShowRuleDialog(-1);

    private void EditRule(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedIndex >= 0)
            ShowRuleDialog(RulesGrid.SelectedIndex);
    }

    private void EditRuleFromRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject visual && ItemsControl.ContainerFromElement(RulesGrid, visual) is DataGridRow
            && RulesGrid.SelectedIndex >= 0)
            ShowRuleDialog(RulesGrid.SelectedIndex);
    }

    private void ShowRuleDialog(int index)
    {
        var editor = new RuleEditor(index < 0 ? null : rules[index]) { Owner = this };
        if (editor.ShowDialog() != true || editor.Rule is null)
            return;
        List<NameRule> changed = [..rules];
        if (index < 0)
        {
            index = changed.Count;
            changed.Add(editor.Rule);
        }
        else
            changed[index] = editor.Rule;
        SaveRules(changed, index, "Rule saved.");
    }

    private void RemoveRule(object sender, RoutedEventArgs e)
    {
        var index = RulesGrid.SelectedIndex;
        if (index < 0)
            return;
        List<NameRule> changed = [..rules];
        changed.RemoveAt(index);
        SaveRules(changed, Math.Min(index, changed.Count - 1), "Rule removed.");
    }

    private void MoveRuleUp(object sender, RoutedEventArgs e) => ShiftRule(-1);
    private void MoveRuleDown(object sender, RoutedEventArgs e) => ShiftRule(1);

    private void ShiftRule(int offset)
    {
        var index = RulesGrid.SelectedIndex;
        var target = index + offset;
        if (index < 0 || target < 0 || target >= rules.Count)
            return;
        List<NameRule> changed = [..rules];
        (changed[index], changed[target]) = (changed[target], changed[index]);
        SaveRules(changed, target, "Rule order saved.");
    }

    private void SaveRules(List<NameRule> changed, int selection, string status)
    {
        try
        {
            store.SaveRules(changed);
            rules = changed;
            ShowRules(selection);
            if (mode == SortMode.Name)
                ClearPreview();
            SetStatus(status);
        }
        catch (Exception error) when (IsDeskError(error))
        {
            SetStatus($"Could not save the rules. {error.Message}", warning: true);
        }
    }

    private void ReloadHistory(Guid? selected = null)
    {
        var history = store.ReadHistory();
        HistoryList.ItemsSource = history;
        HistoryList.SelectedItem = history.Find(batch => batch.Id == selected) ?? history.FirstOrDefault();
    }

    private void TryShowLatestRun()
    {
        try { ReloadHistory(); }
        catch (Exception error) when (IsDeskError(error)) { HistoryList.ItemsSource = null; }
        HistoryNav.IsChecked = true;
    }

    private void HistorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready)
            return;
        var batch = HistoryList.SelectedItem as Batch;
        EmptyHistory.Visibility = batch is null ? Visibility.Visible : Visibility.Collapsed;
        RunDetails.Visibility = batch is null ? Visibility.Collapsed : Visibility.Visible;
        if (batch is null)
            return;

        RunTitle.Text = batch.WhenLabel;
        RunFolder.Text = batch.Root;
        HistoryGrid.ItemsSource = batch.Moves.Select((move, index) => MakeHistoryRow(move, batch.Events.GetValueOrDefault(index))).ToArray();
        UndoButton.IsEnabled = batch.MovedCount > 0;
        HistoryGrid.SelectedIndex = -1;
        UpdateRunNote();
    }

    private void HistoryFileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ready)
            UpdateRunNote();
    }

    private void UpdateRunNote()
    {
        if (HistoryGrid.SelectedItem is HistoryRow { Detail: not null } row)
        {
            RunNote.Text = row.Detail;
            return;
        }
        RunNote.Text = HistoryList.SelectedItem is Batch { ReviewCount: > 0 } batch
            ? $"{CountLabel(batch.ReviewCount, "file")} need manual review after an interruption."
            : "Undo restores files moved in this run.";
    }

    private static HistoryRow MakeHistoryRow(FileMove move, MoveEvent? entry)
    {
        var state = entry?.State ?? MoveState.Planned;
        var label = state switch
        {
            MoveState.Moved => "Moved",
            MoveState.Restored => "Restored",
            MoveState.UndoBlocked => "Undo blocked",
            MoveState.Failed => "Move failed",
            MoveState.Moving or MoveState.Restoring => "Review needed",
            _ => "Pending"
        };
        var detail = state is MoveState.Moving or MoveState.Restoring
            ? $"An interrupted operation needs a manual check. Compare {move.Source} with {move.Destination}."
            : entry?.Detail;
        return new HistoryRow(move.Name, move.TargetLabel, label, detail);
    }

    private async void UndoRun(object sender, RoutedEventArgs e)
    {
        if (busy || HistoryList.SelectedItem is not Batch batch || batch.MovedCount == 0)
            return;
        var previouslyRestored = batch.RestoredCount;
        SetBusy(true, "Restoring files to their original locations…");
        try
        {
            await Task.Run(() => store.Undo(batch));
            var restored = batch.RestoredCount - previouslyRestored;
            var blocked = batch.MovedCount;
            ClearPreview();
            ReloadHistory(batch.Id);
            SetStatus(blocked == 0 ? $"{CountLabel(restored, "file")} restored."
                : $"{restored} restored, {blocked} blocked. Select a file in Activity for details.", blocked > 0);
        }
        catch (Exception error) when (IsDeskError(error))
        {
            ClearPreview();
            TryShowLatestRun();
            SetStatus($"The restore stopped. Check Activity for recorded changes. {error.Message}", warning: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (busy)
            e.Cancel = true;
    }

    private void SetBusy(bool value, string? message = null)
    {
        busy = value;
        Pages.IsEnabled = NavPanel.IsEnabled = !value;
        BusyIndicator.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            SetStatus(message);
    }

    private void SetStatus(string message, bool warning = false)
    {
        Status.Text = message;
        Status.Foreground = (Brush)FindResource(warning ? "Alert" : "Muted");
    }

    private static string CountLabel(int count, string item) => count == 1 ? $"1 {item}" : $"{count} {item}s";
    private static bool IsDeskError(Exception error) => Organizer.IsFileError(error) || error is JsonException;
}

public sealed class PreviewRow(FileMove change, Action onSelectionChanged) : INotifyPropertyChanged
{
    private bool included = true;
    public event PropertyChangedEventHandler? PropertyChanged;
    public FileMove Change { get; } = change;
    public string Name => Change.Name;
    public string Folder => Change.Folder;
    public string TargetLabel => Change.TargetLabel;
    public string SizeLabel => Change.SizeLabel;
    public long Size => Change.Stamp.Size;

    public bool Included
    {
        get => included;
        set
        {
            if (included == value)
                return;
            included = value;
            Notify();
            onSelectionChanged();
        }
    }

    private void Notify([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public sealed record DestinationRow(string Folder, int Count);
public sealed record HistoryRow(string Name, string Destination, string State, string? Detail);
