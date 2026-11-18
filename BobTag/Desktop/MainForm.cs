using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BobTag.Desktop;

internal static class DesktopHost
{
    /// <summary>Shows the app at <paramref name="appUrl"/> in a desktop window; returns when the window closes.</summary>
    public static void Run(Uri appUrl)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(appUrl));
    }
}

/// <summary>The desktop window: a WebView2 browser control showing the locally hosted app.</summary>
public sealed class MainForm : Form
{
    private const string AppName = "BobTag";
    private const string RuntimeDownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    private readonly Uri _appUrl;
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill };

    /// <summary>The open BobTag window, so dialogs can be shown on top of it. Null in browser mode.</summary>
    public static MainForm? Current { get; private set; }

    public MainForm(Uri appUrl)
    {
        _appUrl = appUrl;
        Current = this;
        FormClosed += (_, _) => Current = null;

        Text = AppName;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1280, 860);
        MinimumSize = new Size(800, 600);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        Controls.Add(_webView);
        Load += async (_, _) => await InitialiseAsync();
    }

    private async Task InitialiseAsync()
    {
        try
        {
            // Keep WebView2's browser data in %LOCALAPPDATA%\BobTag, not in a folder next to the exe.
            var dataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
            await _webView.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowErrorAndClose(
                "BobTag needs the Microsoft Edge WebView2 Runtime, which is normally part of Windows 10 and 11.\n\n" +
                $"You can download it from {RuntimeDownloadUrl}\n\nThen start BobTag again.");
            return;
        }
        catch (Exception ex)
        {
            ShowErrorAndClose($"BobTag could not start its window.\n\n{ex.Message}");
            return;
        }

        var core = _webView.CoreWebView2;
#if DEBUG
        core.Settings.AreDevToolsEnabled = true;
#else
        core.Settings.AreDevToolsEnabled = false;
#endif
        core.Settings.IsStatusBarEnabled = false;

        core.DocumentTitleChanged += (_, _) =>
            Text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? AppName : core.DocumentTitle;

        // Stay on the app; open anything else (e.g. web links) in the user's normal browser.
        core.NavigationStarting += (_, e) =>
        {
            if (!IsAppUrl(e.Uri))
            {
                e.Cancel = true;
                OpenInBrowser(e.Uri);
            }
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsAppUrl(e.Uri))
                core.Navigate(e.Uri);
            else
                OpenInBrowser(e.Uri);
        };

        core.Navigate(_appUrl.AbsoluteUri);
    }

    private bool IsAppUrl(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u)
        && u.Scheme == _appUrl.Scheme && u.Host == _appUrl.Host && u.Port == _appUrl.Port;

    private static void OpenInBrowser(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    private void ShowErrorAndClose(string message)
    {
        MessageBox.Show(this, message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
    }
}
