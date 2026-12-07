using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using PackWhisper.Core.Branding;
using Serilog;

namespace PackWhisper.Desktop;

/// <summary>
/// Hosts the web UI in WebView2. Navigation is locked to the local server's origin:
/// any other link opens in the default browser instead of inside the app.
/// </summary>
public partial class MainWindow : Window
{
    private Uri? _launchUri;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"{AppInfo.ProductName} {AppInfo.DisplayVersion}";
        SplashTitle.Text = AppInfo.ProductName;
        SplashText.Text = App.T("desktop.starting");
    }

    public void SetSplashText(string text) => SplashText.Text = text;

    public async Task ShowUiAsync(Uri launchUri, bool openInBrowser)
    {
        _launchUri = launchUri;
        if (openInBrowser)
        {
            ShowBrowserFallback(message: null);
            OpenInBrowser();
            return;
        }

        try
        {
            var userData = Path.Combine(App.Paths.DataDirectory, "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            await WebView.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            Log.Warning(ex, "WebView2 runtime missing, falling back to the browser");
            ShowBrowserFallback(App.T("desktop.webviewMissing"));
            OpenInBrowser();
            return;
        }

        var core = WebView.CoreWebView2;
        var origin = new Uri(launchUri.GetLeftPart(UriPartial.Authority));
        core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
        core.Settings.IsZoomControlEnabled = true;
        core.NavigationStarting += (_, args) =>
        {
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var target) && target.GetLeftPart(UriPartial.Authority) == origin.GetLeftPart(UriPartial.Authority))
            {
                return;
            }

            args.Cancel = true;
            OpenExternal(args.Uri);
        };
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            OpenExternal(args.Uri);
        };
        core.DocumentTitleChanged += (_, _) => Title = core.DocumentTitle;

        WebView.Visibility = Visibility.Visible;
        Splash.Visibility = Visibility.Collapsed;
        WebView.Source = launchUri;
    }

    private void ShowBrowserFallback(string? message)
    {
        Splash.Visibility = Visibility.Visible;
        WebView.Visibility = Visibility.Collapsed;
        SplashText.Text = message ?? _launchUri?.GetLeftPart(UriPartial.Authority) ?? string.Empty;
        OpenBrowserButton.Content = App.Language == "en" ? "Open in browser" : "Tarayıcıda aç";
        OpenBrowserButton.Visibility = Visibility.Visible;
    }

    private void OnOpenBrowserClick(object sender, RoutedEventArgs e) => OpenInBrowser();

    private void OpenInBrowser()
    {
        if (_launchUri is not null) OpenExternal(_launchUri.AbsoluteUri);
    }

    private static void OpenExternal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not open the browser");
        }
    }
}
