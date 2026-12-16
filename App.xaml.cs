using System.Drawing;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Win32;
using Sticky.Services;

namespace Sticky;

public partial class App : System.Windows.Application
{
    private const string StartupSetting = "start-with-windows";

    private sealed class Note(StorageService storage, NoteLoadResult saved)
    {
        public StorageService Storage { get; } = storage;
        public NoteLoadResult Saved { get; set; } = saved;
        public NoteWindow? Window { get; set; }
    }

    private readonly List<Note> _notes = [];
    private readonly Dictionary<Note, EditorWindow> _editors = [];
    private readonly StartupService _startup = new();
    private StorageService _storage = null!;
    private Note? _newDraft;
    private Note? _lastEdited;
    private bool _isolated;
    private bool _exiting;

    private NotifyIcon? _notifyIcon;
    private ToolStripMenuItem? _editMenu;
    private ToolStripMenuItem? _startupMenuItem;
    private Icon? _trayIcon;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _registeredWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _storage = new StorageService();
        _isolated = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STICKY_DATA_DIR"));
        bool startedAtSignIn = e.Args.Contains(StartupService.StartupArgument, StringComparer.OrdinalIgnoreCase);

        if (!AcquireSingleInstance(!startedAtSignIn))
        {
            Shutdown();
            return;
        }

        InitializeTray();
        LoadNotes();
        SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
        if (!_isolated && !startedAtSignIn)
        {
            EnsureStartupRegistration();
        }
    }

    private void LoadNotes()
    {
        LoadNote(_storage, allowEmpty: true);
        try
        {
            foreach (var storage in _storage.GetAdditionalNotes())
            {
                LoadNote(storage, allowEmpty: false);
            }
        }
        catch (Exception ex)
        {
            NotifyError($"Could not list sticky notes: {ex.Message}");
        }
    }

    private void LoadNote(StorageService storage, bool allowEmpty)
    {
        if (storage.IsArchived) return;

        var saved = storage.LoadNote();
        if (saved.FileMissing && !allowEmpty) return;

        var note = new Note(storage, saved);
        ShowNote(note);
        _notes.Add(note);
        NotifyError(saved.ErrorMessage);
    }

    private void ShowNote(Note note)
    {
        var window = new NoteWindow(
            placement => SavePlacement(note, placement),
            () => OpenEditor(note),
            () => RemoveNote(note));
        note.Window = window;
        window.SetNoteText(note.Saved.Text);
        var placementResult = note.Storage.LoadPlacement();
        if (placementResult.Placement is { } saved)
        {
            window.RestorePlacement(saved);
        }
        else
        {
            window.FitToScreen(GetOccupiedPlacements(note));
            NotifyError(placementResult.ErrorMessage);
        }
        window.Show();
    }

    private bool AcquireSingleInstance(bool activatePrimary)
    {
        // Keep the previous lowercase hash so that a running older version still owns its files.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(_storage.DataDirectory.ToLowerInvariant()));
        var suffix = Convert.ToHexString(hash, 0, 8);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\Sticky_Activate_{suffix}");
        var mutex = new Mutex(true, $@"Local\Sticky_Mutex_{suffix}", out bool createdNew);
        if (!createdNew)
        {
            if (activatePrimary) _activateEvent.Set();
            mutex.Dispose();
            return false;
        }

        _instanceMutex = mutex;
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(_activateEvent,
            (_, _) => Dispatcher.BeginInvoke(OpenLastEditor), null, -1, false);
        return true;
    }

    private void InitializeTray()
    {
        _trayIcon = AppIconHelper.CreateTrayIcon();
        var menu = new ContextMenuStrip();
        var addItem = new ToolStripMenuItem("New Note");
        addItem.Click += (_, _) => OpenNewEditor();
        _editMenu = new ToolStripMenuItem("Edit Note");
        _startupMenuItem = new ToolStripMenuItem("Start with Windows") { Enabled = !_isolated };
        _startupMenuItem.Click += (_, _) => ToggleStartup();
        var exit = new ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitApplication();

        menu.Items.AddRange([addItem, _editMenu, new ToolStripSeparator(),
            _startupMenuItem, new ToolStripSeparator(), exit]);
        menu.Opening += (_, _) => RefreshTrayMenu();
        _notifyIcon = new NotifyIcon { Icon = _trayIcon, Text = "Sticky", ContextMenuStrip = menu, Visible = true };
        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenLastEditor();
        };
    }

    private void RefreshTrayMenu()
    {
        var edit = _editMenu!;
        while (edit.DropDownItems.Count > 0)
        {
            var item = edit.DropDownItems[0];
            edit.DropDownItems.RemoveAt(0);
            item.Dispose();
        }

        edit.Enabled = _notes.Count > 0;
        for (int i = 0; i < _notes.Count; i++)
        {
            var note = _notes[i];
            var line = note.Saved.Text.Split(['\r', '\n'], 2)[0].Trim();
            var elements = StringInfo.ParseCombiningCharacters(line);
            if (elements.Length > 38) line = line[..elements[38]] + "…";
            if (line.Length == 0) line = "Empty note";
            var item = new ToolStripMenuItem($"{i + 1}. {line.Replace("&", "&&")}");
            item.Click += (_, _) => OpenEditor(note);
            edit.DropDownItems.Add(item);
        }

        _startupMenuItem!.Checked = !_isolated && _startup.GetState().IsEnabled;
    }

    private void EnsureStartupRegistration()
    {
        try
        {
            var state = _startup.GetState();
            if (state.ErrorMessage is not null)
            {
                NotifyError(state.ErrorMessage);
                return;
            }

            bool enabled = _storage.ReadSetting(StartupSetting) != "false";
            if ((enabled && !state.IsEnabled) || (!enabled && state.HasRegistration))
            {
                state = _startup.SetEnabled(enabled);
            }
            NotifyError(state.ErrorMessage);
        }
        catch (Exception ex)
        {
            NotifyError($"Could not configure Windows startup: {ex.Message}");
        }
    }

    private void ToggleStartup()
    {
        var current = _startup.GetState();
        if (current.ErrorMessage is not null)
        {
            NotifyError(current.ErrorMessage);
            return;
        }

        bool enabled = !current.IsEnabled;
        var result = _storage.SaveSetting(StartupSetting, enabled ? "true" : "false");
        if (!result.Success)
        {
            NotifyError(result.ErrorMessage);
            return;
        }

        var state = _startup.SetEnabled(enabled);
        _startupMenuItem!.Checked = state.IsEnabled;
        NotifyError(state.ErrorMessage);
    }

    private void OpenLastEditor()
    {
        if (_exiting) return;
        if ((_lastEdited ?? _notes.FirstOrDefault()) is { } note) OpenEditor(note);
        else OpenNewEditor();
    }

    private void OpenNewEditor()
    {
        if (_exiting) return;
        _newDraft ??= new Note(_storage.CreateNoteStorage(), new NoteLoadResult("", true, null));
        OpenEditor(_newDraft);
    }

    private void OpenEditor(Note note)
    {
        if (_exiting) return;
        if (_editors.TryGetValue(note, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        int number = _notes.IndexOf(note) + 1;
        var editor = new EditorWindow(note.Saved.Text, text => SaveNote(note, text), note.Saved.ErrorMessage)
        {
            Title = number == 0 ? "Sticky — New Note" : $"Sticky — Edit Note {number}"
        };
        _editors.Add(note, editor);
        if (number > 0) _lastEdited = note;
        editor.Closed += (_, _) =>
        {
            _editors.Remove(note);
            if (_newDraft == note) _newDraft = null;
        };
        editor.Show();
        editor.Activate();
    }

    private SaveResult SaveNote(Note note, string text)
    {
        var result = note.Storage.SaveNote(text);
        if (!result.Success) return result;

        note.Saved = new NoteLoadResult(text, false, null);
        if (note.Window is null)
        {
            ShowNote(note);
            _notes.Add(note);
        }
        else
        {
            note.Window.SetNoteText(text);
            note.Window.FitToScreen(GetOccupiedPlacements(note));
        }
        _lastEdited = note;
        SavePlacement(note, note.Window!.GetCurrentPlacement());
        return result;
    }

    private IReadOnlyCollection<NotePlacement> GetOccupiedPlacements(Note exclude) =>
        _notes.Where(n => n != exclude && n.Window is not null)
              .Select(n => n.Window!.GetCurrentPlacement())
              .ToArray();

    private void RemoveNote(Note note)
    {
        if (_exiting) return;
        if (System.Windows.MessageBox.Show(note.Window!, "Remove this note from the desktop?",
                "Sticky — Remove Note", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        if (_editors.TryGetValue(note, out var editor) && !editor.RequestCloseForExit()) return;

        var result = note.Storage.Archive();
        if (!result.Success)
        {
            NotifyError(result.ErrorMessage);
            return;
        }
        _notes.Remove(note);
        if (_lastEdited == note) _lastEdited = null;
        note.Window!.ForceClose();
    }

    private void SavePlacement(Note note, NotePlacement placement) =>
        NotifyError(note.Storage.SavePlacement(placement).ErrorMessage);

    private void NotifyError(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            _notifyIcon?.ShowBalloonTip(5000, "Sticky", message, ToolTipIcon.Warning);
        }
    }

    private void DisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (_exiting) return;
            foreach (var note in _notes)
            {
                note.Window!.FitToScreen(GetOccupiedPlacements(note));
                SavePlacement(note, note.Window.GetCurrentPlacement());
            }
        });

    private void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        var openEditors = _editors.Values.ToArray();
        foreach (var editor in openEditors)
        {
            if (!editor.ConfirmCanExit())
            {
                _exiting = false;
                return;
            }
        }

        foreach (var editor in openEditors)
        {
            editor.ForceCloseForExit();
        }

        foreach (var note in _notes)
        {
            SavePlacement(note, note.Window!.GetCurrentPlacement());
            note.Window.ForceClose();
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
        }
        _trayIcon?.Dispose();
        _registeredWait?.Unregister(null);
        _activateEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
