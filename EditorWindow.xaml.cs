using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Sticky.Services;

namespace Sticky;

public partial class EditorWindow : Window
{
    private readonly Func<string, SaveResult> _saveNote;
    private string _savedText;
    private bool _skipClosePrompt;
    private bool _isClosed;

    public EditorWindow(string initialText, Func<string, SaveResult> saveNote, string? initialError = null)
    {
        _savedText = initialText ?? string.Empty;
        _saveNote = saveNote;

        InitializeComponent();

        Icon = AppIconHelper.CreateWindowIcon();
        EditorTextBox.Text = _savedText;
        EditorTextBox.CaretIndex = EditorTextBox.Text.Length;

        if (!string.IsNullOrWhiteSpace(initialError))
        {
            ShowError(initialError);
        }

        PreviewKeyDown += EditorWindow_PreviewKeyDown;
        Closing += EditorWindow_Closing;
        Closed += (_, _) => _isClosed = true;
        Loaded += (_, _) => EditorTextBox.Focus();
    }

    public bool HasUnsavedChanges =>
        !string.Equals(EditorTextBox.Text, _savedText, StringComparison.Ordinal);

    public void RefreshSavedTextIfClean(string latestSavedText)
    {
        if (!HasUnsavedChanges)
        {
            _savedText = latestSavedText ?? string.Empty;
            EditorTextBox.Text = _savedText;
            EditorTextBox.CaretIndex = EditorTextBox.Text.Length;
        }
    }

    public void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    public void ClearError()
    {
        ErrorTextBlock.Text = string.Empty;
        ErrorBanner.Visibility = Visibility.Collapsed;
    }

    public bool ConfirmCanExit()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        if (IsMinimized())
        {
            WindowState = WindowState.Normal;
        }

        Activate();

        var choice = System.Windows.MessageBox.Show(
            this,
            "You have unsaved changes. Do you want to save before closing?\n\nYes = Save\nNo = Discard\nCancel = Keep Editing",
            "Sticky — Unsaved Changes",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        return choice switch
        {
            MessageBoxResult.Yes => TrySave(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    public void ForceCloseForExit()
    {
        _skipClosePrompt = true;
        Close();
    }

    public bool RequestCloseForExit()
    {
        if (IsMinimized())
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Close();
        return _isClosed;
    }

    private bool IsMinimized() => WindowState == WindowState.Minimized;

    private bool TrySave()
    {
        ClearError();
        var draft = EditorTextBox.Text;
        var result = _saveNote(draft);
        if (!result.Success)
        {
            ShowError(result.ErrorMessage ?? "Failed to save note.");
            return false;
        }

        _savedText = draft;
        return true;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (TrySave())
        {
            _skipClosePrompt = true;
            Close();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _skipClosePrompt = true;
        Close();
    }

    private void EditorWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            if (TrySave())
            {
                _skipClosePrompt = true;
                Close();
            }
        }
    }

    private void EditorWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_skipClosePrompt || !HasUnsavedChanges)
        {
            return;
        }

        var choice = System.Windows.MessageBox.Show(
            this,
            "You have unsaved changes. Do you want to save before closing?\n\nYes = Save\nNo = Discard\nCancel = Keep Editing",
            "Sticky — Unsaved Changes",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        switch (choice)
        {
            case MessageBoxResult.Yes:
                if (!TrySave())
                {
                    e.Cancel = true;
                }
                break;

            case MessageBoxResult.No:
                break;

            case MessageBoxResult.Cancel:
            default:
                e.Cancel = true;
                break;
        }
    }
}
