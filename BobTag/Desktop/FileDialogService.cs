using System.Drawing;
using System.Windows.Forms;

namespace BobTag.Desktop;

/// <summary>
/// Shows Windows file/folder dialogs so BobTag knows where the user's files are (the browser's own picker hides
/// file locations). In desktop mode the dialogs belong to the BobTag window; in browser mode (development) they
/// appear on top of everything.
/// </summary>
public class FileDialogService
{
    private readonly object _lock = new();
    private string? _lastFolder;

    /// <summary>Lets the user choose one or more MP3s. Returns their paths, or null if cancelled.</summary>
    public IReadOnlyList<string>? ChooseMp3Files() => Show(owner =>
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose the MP3 files",
            Filter = "MP3 files (*.mp3)|*.mp3",
            Multiselect = true,
            InitialDirectory = StartFolder(),
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK || dialog.FileNames.Length == 0)
            return null;

        Remember(Path.GetDirectoryName(dialog.FileNames[0]));
        return (IReadOnlyList<string>)dialog.FileNames;
    });

    /// <summary>Lets the user choose a folder. Returns its path, or null if cancelled.</summary>
    public string? ChooseFolder() => Show(owner =>
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the album folder",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = StartFolder(),
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return null;

        Remember(dialog.SelectedPath);
        return dialog.SelectedPath;
    });

    private string StartFolder()
    {
        lock (_lock)
            return _lastFolder is not null && Directory.Exists(_lastFolder)
                ? _lastFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
    }

    private void Remember(string? folder)
    {
        lock (_lock)
            _lastFolder = folder;
    }

    private static T? Show<T>(Func<IWin32Window, T?> show) where T : class
    {
        // Desktop mode: show on the BobTag window's UI thread, owned by the window.
        if (MainForm.Current is { IsDisposed: false } window)
            return window.Invoke(() => show(window));

        // Browser mode: no window of our own, so use a temporary STA thread and an invisible topmost owner
        // so the dialog appears in front of the browser.
        T? result = null;
        var thread = new Thread(() =>
        {
            Application.EnableVisualStyles();
            using var owner = new Form
            {
                TopMost = true,
                ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(1, 1),
            };
            owner.Show();
            owner.Activate();
            result = show(owner);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }
}
