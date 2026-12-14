using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PackWhisper.Capture.Npcap;
using PackWhisper.Core.Branding;
using PackWhisper.Deployment;
using PackWhisper.Installer.Setup;
using PackWhisper.Installer.Windows;
using static PackWhisper.Installer.Setup.InstallerText;

namespace PackWhisper.Installer.UI;

/// <summary>
/// The setup wizard (section 15). Steps: welcome, license + privacy, setup type, components,
/// location, options, Npcap, summary, progress, finish. An existing installation opens the
/// maintenance page instead (update / repair / modify / uninstall).
/// </summary>
public sealed class WizardWindow : Window
{
    private static readonly string[] StepKeys = ["welcome", "license", "type", "components", "location", "options", "npcap", "summary", "progress", "finish"];

    private readonly SetupContext _ctx;
    private readonly string[] _args;
    private readonly StackPanel _steps = new() { Margin = new Thickness(0, 24, 0, 0) };
    private readonly ContentControl _page = new();
    private readonly TextBlock _title = new() { FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 0, 0, 4) };
    private readonly Button _back = new() { MinWidth = 96, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _next = new() { MinWidth = 96, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
    private readonly Button _cancel = new() { MinWidth = 96, Padding = new Thickness(12, 5, 12, 5) };
    private Action? _onBack;
    private Action? _onNext;
    private Action _onCancel;
    private CancellationTokenSource? _running;
    private bool _launchOnClose;

    public WizardWindow(SetupContext ctx, string[] args)
    {
        _ctx = ctx;
        _args = args;
        _onCancel = Close;
        Width = 860;
        Height = 600;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = Logo();
        _back.Click += (_, _) => _onBack?.Invoke();
        _next.Click += (_, _) => _onNext?.Invoke();
        _cancel.Click += (_, _) => _onCancel();
        Content = BuildChrome();
        Closing += (_, e) =>
        {
            if (_running is { IsCancellationRequested: false })
            {
                e.Cancel = true;
                CancelRunning();
            }
        };
        Closed += (_, _) =>
        {
            if (_launchOnClose) TryLaunch();
        };
    }

    // ----- chrome ---------------------------------------------------------------------------

    private UIElement BuildChrome()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        root.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new StackPanel { Background = Ui.Sidebar };
        var sideBorder = new Border { Background = Ui.Sidebar, Padding = new Thickness(20), Child = side };
        side.Children.Add(new Image { Source = Logo(), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Left });
        side.Children.Add(new TextBlock { Text = AppInfo.ProductName, Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        side.Children.Add(new TextBlock { Text = AppInfo.DisplayVersion, Foreground = Ui.SidebarText, FontSize = 12 });
        side.Children.Add(_steps);
        Grid.SetColumn(sideBorder, 0);
        root.Children.Add(sideBorder);

        var main = new DockPanel { Margin = new Thickness(28, 22, 28, 18) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_back);
        buttons.Children.Add(_next);
        buttons.Children.Add(_cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        main.Children.Add(buttons);
        DockPanel.SetDock(_title, Dock.Top);
        main.Children.Add(_title);
        main.Children.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) });
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        return root;
    }

    private static BitmapImage Logo() => new(new Uri("pack://application:,,,/logo-256.png"));

    private void Show(string step, UIElement content, Action? back, Action? next, string? nextText = null, bool nextEnabled = true)
    {
        Title = T("title");
        _title.Text = T("steps." + step);
        _page.Content = content;
        _onBack = back;
        _onNext = next;
        _back.Content = T("back");
        _back.Visibility = back is null ? Visibility.Hidden : Visibility.Visible;
        _next.Content = nextText ?? T("next");
        _next.Visibility = next is null ? Visibility.Hidden : Visibility.Visible;
        _next.IsEnabled = nextEnabled;
        _cancel.Content = step == "finish" ? T("close") : T("cancel");
        _onCancel = Close;
        RenderSteps(step);
    }

    private void RenderSteps(string current)
    {
        _steps.Children.Clear();
        var keys = current is "maintenance" or "uninstall" ? new[] { current, "summary", "progress", "finish" } : StepKeys;
        var reached = true;
        foreach (var key in keys)
        {
            var isCurrent = key == current;
            _steps.Children.Add(new TextBlock
            {
                Text = (isCurrent ? "▸ " : reached ? "✓ " : "   ") + T("steps." + key),
                Foreground = isCurrent ? Brushes.White : Ui.SidebarText,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = reached || isCurrent ? 1 : 0.55,
                Margin = new Thickness(0, 4, 0, 4),
            });
            if (isCurrent) reached = false;
        }
    }

    private void SetNextEnabled(bool enabled) => _next.IsEnabled = enabled;

    // ----- 1. welcome -----------------------------------------------------------------------

    public async void Start(string? resumeAt)
    {
        if (resumeAt is not null)
        {
            InstallerText.Language = _ctx.State.Language;
            await _ctx.LoadManifestAsync(CancellationToken.None);
            if (_ctx.Manifest is null)
            {
                ShowWelcome();
                return;
            }

            _ctx.DetectExisting();
            Navigate(resumeAt);
            return;
        }

        ShowWelcome();
    }

    private void Navigate(string page)
    {
        switch (page)
        {
            case "options": ShowOptions(); break;
            case "summary": ShowSummary(); break;
            case "uninstall": ShowUninstall(); break;
            case "maintenance": ShowMaintenance(); break;
            default: ShowWelcome(); break;
        }
    }

    private async void ShowWelcome()
    {
        var status = Ui.Text(T("welcome.checking"), Ui.Muted);
        var actions = Ui.Row();
        var language = new ComboBox { Width = 160, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var lang in new[] { "tr", "en" }) language.Items.Add(new ComboBoxItem { Content = lang == "tr" ? "Türkçe" : "English", Tag = lang });
        language.SelectedIndex = InstallerText.Language == "en" ? 1 : 0;
        language.SelectionChanged += (_, _) =>
        {
            InstallerText.Language = (string)((ComboBoxItem)language.SelectedItem).Tag;
            _ctx.State.Language = InstallerText.Language;
            ShowWelcome();
        };

        var content = Ui.Stack(
            new Image { Source = Logo(), Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) },
            Ui.Heading(T("welcome.heading")),
            Ui.Text(T("welcome.body")),
            Ui.Text(T("welcome.version", ("version", AppInfo.DisplayVersion)), Ui.Muted),
            Ui.Text(T("welcome.language"), bottom: 2),
            language,
            status,
            actions);
        Show("welcome", content, null, AfterWelcome, nextEnabled: _ctx.Manifest is not null);

        if (_ctx.Manifest is null)
        {
            await _ctx.LoadManifestAsync(CancellationToken.None);
            _ctx.DetectExisting();
        }

        if (_title.Text != T("steps.welcome")) return; // user moved on
        actions.Children.Clear();
        if (_ctx.Manifest is null)
        {
            status.Text = T("welcome.offline") + (_ctx.ManifestError is null ? "" : "\n" + T("welcome.manifestError", ("error", _ctx.ManifestError)));
            status.Foreground = Ui.Error;
            actions.Children.Add(Ui.Button(T("welcome.offlinePage"), () => WindowsIntegration.OpenUrl(SetupContext.ReleasesPage)));
            actions.Children.Add(Ui.Button(T("retry"), ShowWelcome));
            SetNextEnabled(false);
            return;
        }

        if (_ctx.InstallerUpdateAvailable)
        {
            status.Text = T("welcome.selfUpdate", ("version", _ctx.Manifest.Installer.Version));
            status.Foreground = Ui.Accent;
            async void StartSelfUpdate()
            {
                status.Text = T("welcome.selfUpdating");
                status.Foreground = Ui.Accent;
                actions.Children.Clear();
                SetNextEnabled(false);
                try
                {
                    if (await _ctx.SelfUpdateAsync(_args, CancellationToken.None)) { Close(); return; }
                }
                catch (Exception ex)
                {
                    _ctx.Log.Write("Self-update failed: " + ex.Message);
                    status.Text = T("welcome.manifestError", ("error", ex.Message));
                    status.Foreground = Ui.Error;
                }

                // Could not replace itself: keep working with this version and let the user retry.
                actions.Children.Add(Ui.Button(T("maintenance.update"), StartSelfUpdate, primary: true));
                SetNextEnabled(true);
            }

            // The newer setup program is fetched at once, so an old Setup.exe never installs with outdated wizard pages.
            StartSelfUpdate();
            return;
        }
        else
        {
            status.Text = _ctx.Offline is not null ? T("welcome.offlineFound") : "";
            status.Foreground = Ui.Ok;
        }

        SetNextEnabled(true);
    }

    private void AfterWelcome()
    {
        if (_ctx.Existing is not null && _ctx.ExistingState is not null) ShowMaintenance();
        else ShowLicense();
    }

    // ----- 2. license + privacy -------------------------------------------------------------

    private void ShowLicense()
    {
        var license = Document("LICENSE") ?? T("license.missing");
        var notices = Document("THIRD_PARTY_NOTICES.md") ?? "";
        var accept = Ui.Check(T("license.accept"), _ctx.State.LicenseAccepted, v =>
        {
            _ctx.State.LicenseAccepted = v;
            SetNextEnabled(v);
        });
        var content = Ui.Stack(
            Ui.Heading(T("license.heading")),
            Ui.Document(license, 120),
            Ui.Text(T("license.privacyHeading"), bottom: 2),
            Ui.Text(T("license.privacy"), Ui.Muted, 12),
            new Expander { Header = T("license.thirdParty"), Content = Ui.Document(notices, 160), Margin = new Thickness(0, 0, 0, 10) },
            accept);
        Show("license", content, ShowWelcome, ShowSetupType, nextEnabled: _ctx.State.LicenseAccepted);
    }

    // ----- 3. setup type --------------------------------------------------------------------

    private void ShowSetupType()
    {
        var manifest = _ctx.Manifest!;
        void Pick(SetupType type)
        {
            _ctx.State.SetupType = type;
            if (type != SetupType.Custom) _ctx.State.Selection = SetupPlanner.Select(manifest, type).ToHashSet(StringComparer.OrdinalIgnoreCase);
            else if (_ctx.State.Selection.Count == 0) _ctx.State.Selection = SetupPlanner.Select(manifest, SetupType.Recommended).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        Pick(_ctx.State.SetupType);
        var content = Ui.Stack(
            Ui.Heading(T("type.heading")),
            Ui.Radio("type", T("type.full"), T("type.fullDesc"), _ctx.State.SetupType == SetupType.Full, () => Pick(SetupType.Full)),
            Ui.Radio("type", T("type.recommended"), T("type.recommendedDesc"), _ctx.State.SetupType == SetupType.Recommended, () => Pick(SetupType.Recommended)),
            Ui.Radio("type", T("type.custom"), T("type.customDesc"), _ctx.State.SetupType == SetupType.Custom, () => Pick(SetupType.Custom)));
        Show("type", content, ShowLicense, () => ShowComponents(ShowSetupType, ShowLocation));
    }

    // ----- 4. components --------------------------------------------------------------------

    private void ShowComponents(Action back, Action next)
    {
        var manifest = _ctx.Manifest!;
        var totals = Ui.Text("", Ui.Accent);
        var eta = Ui.Text("", Ui.Muted);
        void Refresh()
        {
            var t = SetupPlanner.Totals(manifest, _ctx.State.Selection, _ctx.MeasuredBytesPerSecond, _ctx.ExistingState);
            totals.Text = T("components.totals", ("download", FormatSize(t.DownloadBytes)), ("installed", FormatSize(t.InstalledBytes)));
            eta.Text = _ctx.Offline is not null ? T("components.offline")
                : t.EstimatedDownload is { } e ? T("components.eta", ("eta", FormatDuration(e))) : T("components.etaUnknown");
        }

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        void Cell(UIElement element, int row, int column)
        {
            if (element is FrameworkElement fe) fe.Margin = new Thickness(column == 0 ? 0 : 16, 4, 0, 4);
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        grid.RowDefinitions.Add(new RowDefinition());
        string[] headers = [T("components.name"), T("components.version"), T("components.download"), T("components.installed")];
        for (var i = 0; i < headers.Length; i++) Cell(new TextBlock { Text = headers[i], FontWeight = FontWeights.SemiBold }, 0, i);

        var row = 1;
        foreach (var c in manifest.Components)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            var name = c.Name.For(InstallerText.Language) + (c.Required ? $" ({T("components.required")})" : "");
            var label = Ui.Stack(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (c.Description is not null) label.Children.Add(Ui.Text(c.Description.For(InstallerText.Language), Ui.Muted, 12, 0));
            var id = c.Id;
            var box = new CheckBox
            {
                Content = label, IsChecked = c.Required || _ctx.State.Selection.Contains(c.Id), IsEnabled = !c.Required,
                VerticalContentAlignment = VerticalAlignment.Top,
            };
            box.Checked += (_, _) => Toggle(id, true);
            box.Unchecked += (_, _) => Toggle(id, false);
            Cell(box, row, 0);
            Cell(new TextBlock { Text = c.Version }, row, 1);
            Cell(new TextBlock { Text = FormatSize(c.SizeBytes) }, row, 2);
            Cell(new TextBlock { Text = FormatSize(c.InstalledSizeBytes) }, row, 3);
            row++;
        }

        void Toggle(string id, bool on)
        {
            _ctx.State.Selection = SetupPlanner.Toggle(manifest, _ctx.State.Selection, id, on).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (_ctx.State.Mode == WizardMode.Install) _ctx.State.SetupType = SetupType.Custom;
            Refresh();
        }

        Refresh();
        Show("components", Ui.Stack(Ui.Heading(T("components.heading")), grid, totals, eta), back, next);
    }

    // ----- 5. location ----------------------------------------------------------------------

    private void ShowLocation()
    {
        var state = _ctx.State;
        if (string.IsNullOrEmpty(state.InstallDirectory)) state.InstallDirectory = SetupPlanner.DefaultInstallDirectory(state.AllUsers, AppInfo.ProductName);
        var folder = new TextBox { Text = state.InstallDirectory, Width = 420, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var space = Ui.Text("", Ui.Muted);
        var error = Ui.Text("", Ui.Error);
        var totals = SetupPlanner.Totals(_ctx.Manifest!, state.Selection, null);

        bool Validate()
        {
            error.Text = "";
            string full;
            try
            {
                full = Path.GetFullPath(folder.Text.Trim());
                if (!Path.IsPathRooted(folder.Text.Trim())) throw new ArgumentException();
            }
            catch (Exception)
            {
                error.Text = T("location.invalid");
                space.Text = "";
                return false;
            }

            state.InstallDirectory = full;
            var free = new DriveInfo(Path.GetPathRoot(full)!) is { IsReady: true } drive ? drive.AvailableFreeSpace : 0;
            space.Text = T("location.free", ("free", FormatSize(free))) + " · " + T("location.required", ("required", FormatSize(totals.InstalledBytes + totals.DownloadBytes)));
            if (!SetupPlanner.HasEnoughSpace(free, totals))
            {
                error.Text = T("location.notEnough");
                return false;
            }

            return true;
        }

        folder.TextChanged += (_, _) => SetNextEnabled(Validate());
        void Scope(bool allUsers)
        {
            var wasDefault = string.Equals(folder.Text, SetupPlanner.DefaultInstallDirectory(!allUsers, AppInfo.ProductName), StringComparison.OrdinalIgnoreCase);
            state.AllUsers = allUsers;
            if (wasDefault) folder.Text = SetupPlanner.DefaultInstallDirectory(allUsers, AppInfo.ProductName);
        }

        var browse = Ui.Button(T("browse"), () =>
        {
            // .NET Framework's WPF has no folder picker: use the Windows Forms one.
            using var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Directory.Exists(folder.Text) ? folder.Text : "", ShowNewFolderButton = true };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                var picked = dialog.SelectedPath;
                // Installing straight into e.g. "D:\Apps" would mix files: add the product folder.
                folder.Text = Path.GetFileName(picked).Equals(AppInfo.ProductName, StringComparison.OrdinalIgnoreCase) ? picked : Path.Combine(picked, AppInfo.ProductName);
            }
        });

        var content = Ui.Stack(
            Ui.Heading(T("location.heading")),
            Ui.Radio("scope", T("location.justMe"), null, !state.AllUsers, () => Scope(false)),
            Ui.Radio("scope", T("location.allUsers"), null, state.AllUsers, () => Scope(true)),
            Ui.Text(T("location.folder"), bottom: 2),
            Ui.Row(folder, browse),
            space,
            error);
        Show("location", content, () => ShowComponents(ShowSetupType, ShowLocation), () =>
        {
            if (!Validate()) return;
            var needsAdmin = (state.AllUsers || !SetupContext.CanWrite(state.InstallDirectory)) && !WindowsIntegration.IsElevated();
            if (!needsAdmin)
            {
                ShowOptions();
                return;
            }

            // UAC only when needed: relaunch elevated and continue on the options page.
            error.Text = T("location.elevating");
            state.ResumeAtPage = "options";
            var path = state.Save();
            if (SetupContext.Relaunch(["--state", path], elevate: true)) Application.Current.Shutdown();
            else error.Text = T("location.elevationDenied");
        });
        SetNextEnabled(Validate());
    }

    // ----- 6. options -----------------------------------------------------------------------

    private void ShowOptions()
    {
        var s = _ctx.State;
        var cli = s.Selection.Contains(ComponentIds.Cli);
        var content = Ui.Stack(
            Ui.Heading(T("options.heading")),
            Ui.Check(T("options.desktop"), s.DesktopShortcut, v => s.DesktopShortcut = v),
            Ui.Check(T("options.startMenu"), s.StartMenuShortcut, v => s.StartMenuShortcut = v),
            Ui.Check(T("options.associations"), s.FileAssociations, v => s.FileAssociations = v),
            Ui.Check(T("options.path"), s.AddToPath && cli, v => s.AddToPath = v, enabled: cli),
            Ui.Check(T("options.launch"), s.LaunchAfterInstall, v => s.LaunchAfterInstall = v),
            Ui.Check(T("options.autoUpdate"), s.AutoUpdateCheck, v => s.AutoUpdateCheck = v));
        Show("options", content, s.Mode == WizardMode.Install ? ShowLocation : ShowMaintenance, ShowNpcap);
    }

    // ----- 7. Npcap -------------------------------------------------------------------------

    private void ShowNpcap()
    {
        var status = Ui.Text("");
        void Check()
        {
            NpcapStatus result;
            try
            {
                result = NpcapDetector.Detect();
            }
            catch (Exception ex)
            {
                _ctx.Log.Write("Npcap check failed: " + ex.Message);
                status.Text = T("npcap.notInstalled");
                status.Foreground = Ui.Error;
                return;
            }

            var version = result.InstalledVersion?.ToString() ?? "?";
            (status.Text, status.Foreground) = result.State switch
            {
                NpcapState.Ready => (T("npcap.ready", ("version", version)), Ui.Ok),
                NpcapState.AdminRequired => (T("npcap.adminOnly"), Ui.Accent),
                NpcapState.VersionTooOld => (T("npcap.tooOld", ("version", version), ("min", result.MinimumVersion.ToString())), Ui.Error),
                NpcapState.LoadFailed => (T("npcap.loadFailed"), Ui.Error),
                _ => (T("npcap.notInstalled"), Ui.Error),
            };
            _ctx.State.NpcapSkipped = !result.CanCapture && result.State != NpcapState.AdminRequired;
            _ctx.Log.Write("Npcap: " + result.State);
        }

        Check();
        Button? downloadButton = null;
        var busy = false;

        // Downloads the current installer from npcap.com and starts it like any other setup program, so Npcap
        // shows its own licence and options. Nothing is installed silently.
        async void DownloadAndRun()
        {
            if (busy) return;
            busy = true;
            if (downloadButton is not null) downloadButton.IsEnabled = false;
            string? file = null;
            try
            {
                status.Foreground = Ui.Accent;
                status.Text = T("npcap.finding");
                // Older .NET Framework defaults can lack TLS 1.2, and npcap.com may refuse clients without a browser-style agent.
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                using var http = ManifestClient.CreateHttpClient(TimeSpan.FromMinutes(5));
                http.DefaultRequestHeaders.UserAgent.Clear();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) PackWhisper-Setup");
                http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/octet-stream,*/*");
                (Version Version, string Url)? latest = null;
                foreach (var pageUrl in NpcapDownload.Pages)
                {
                    try
                    {
                        latest = NpcapDownload.FindLatest(await http.GetStringAsync(pageUrl));
                    }
                    catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is TaskCanceledException)
                    {
                        _ctx.Log.Write($"Npcap page {pageUrl} failed: {ex.Message}");
                    }

                    if (latest is not null) break;
                }

                if (latest is null || !NpcapDownload.IsAllowedUrl(latest.Value.Url)) throw new InvalidOperationException("no installer link");

                var dir = Path.Combine(Path.GetTempPath(), "PackWhisper-setup");
                Directory.CreateDirectory(dir);
                file = Path.Combine(dir, "npcap-" + latest.Value.Version + ".exe");
                _ctx.Log.Write("Downloading " + latest.Value.Url);
                using (var response = await http.GetAsync(latest.Value.Url, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();
                    var total = response.Content.Headers.ContentLength ?? 0;
                    using var input = await response.Content.ReadAsStreamAsync();
                    using var output = File.Create(file);
                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        await output.WriteAsync(buffer, 0, read);
                        done += read;
                        status.Text = T("npcap.downloading", ("done", (done / 1024 / 1024.0).ToString("0.0")), ("total", total > 0 ? (total / 1024 / 1024.0).ToString("0.0") : "?"));
                    }
                }

                status.Text = T("npcap.running");
                var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
                if (process is not null) await System.Threading.Tasks.Task.Run(() => process.WaitForExit());
                Check();
            }
            catch (Exception ex)
            {
                _ctx.Log.Write("Npcap download failed: " + ex);
                status.Foreground = Ui.Error;
                status.Text = T("npcap.downloadFailed", ("reason", ex.Message));
            }
            finally
            {
                busy = false;
                if (downloadButton is not null) downloadButton.IsEnabled = true;
                try { if (file is not null && File.Exists(file)) File.Delete(file); } catch (IOException) { /* still in use: the temp folder cleanup removes it */ }
            }
        }

        downloadButton = Ui.Button(T("npcap.download"), DownloadAndRun, primary: true);
        var content = Ui.Stack(
            Ui.Heading(T("npcap.heading")),
            Ui.Text(T("npcap.explain")),
            status,
            Ui.Row(
                downloadButton,
                Ui.Button(T("npcap.open"), () => WindowsIntegration.OpenUrl(NpcapStatus.DownloadPage)),
                Ui.Button(T("npcap.recheck"), Check),
                Ui.Button(T("npcap.skip"), () =>
                {
                    _ctx.State.NpcapSkipped = true;
                    ShowSummary();
                })),
            Ui.Text(T("npcap.hint"), Ui.Muted, 12));
        Show("npcap", content, ShowOptions, ShowSummary);
    }

    // ----- 8. summary -----------------------------------------------------------------------

    private void ShowSummary()
    {
        var s = _ctx.State;
        var manifest = _ctx.Manifest!;
        var totals = SetupPlanner.Totals(manifest, s.Selection, _ctx.MeasuredBytesPerSecond, s.Mode == WizardMode.Repair ? null : _ctx.ExistingState);
        var names = manifest.Components.Where(c => s.Selection.Contains(c.Id)).Select(c => c.Name.For(InstallerText.Language));
        var options = new List<string>();
        if (s.DesktopShortcut) options.Add(T("options.desktop"));
        if (s.StartMenuShortcut) options.Add(T("options.startMenu"));
        if (s.FileAssociations) options.Add(T("options.associations"));
        if (s.AddToPath && s.Selection.Contains(ComponentIds.Cli)) options.Add(T("options.path"));
        if (s.AutoUpdateCheck) options.Add(T("options.autoUpdate"));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var row = 0;
        void Line(string label, string value)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            var l = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 16, 4) };
            var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(l, row);
            Grid.SetRow(v, row);
            Grid.SetColumn(v, 1);
            grid.Children.Add(l);
            grid.Children.Add(v);
            row++;
        }

        if (s.Mode == WizardMode.Install) Line(T("summary.type"), T("type." + s.SetupType.ToString().ToLowerInvariant()));
        else Line(T("steps.maintenance"), T("maintenance." + s.Mode.ToString().ToLowerInvariant()));
        Line(T("summary.components"), string.Join(", ", names));
        Line(T("summary.location"), s.InstallDirectory);
        Line(T("summary.scope"), s.AllUsers ? T("summary.allUsers") : T("summary.justMe"));
        Line(T("summary.options"), options.Count == 0 ? T("summary.none") : string.Join("\n", options));
        Line(T("summary.download"), FormatSize(totals.DownloadBytes) + (totals.EstimatedDownload is { } e ? $" (~{FormatDuration(e)})" : ""));
        Line(T("summary.installed"), FormatSize(totals.InstalledBytes));
        if (s.NpcapSkipped) Line(T("summary.npcap"), T("summary.npcapSkipped"));

        Show("summary", Ui.Stack(Ui.Heading(T("summary.heading")), grid), ShowNpcap, ShowProgress,
            nextText: s.Mode == WizardMode.Install ? T("install") : T("maintenance." + s.Mode.ToString().ToLowerInvariant()));
    }

    // ----- 9. progress ----------------------------------------------------------------------

    private async void ShowProgress()
    {
        var manifest = _ctx.Manifest!;
        var overall = new ProgressBar { Height = 18, Maximum = 1, Margin = new Thickness(0, 4, 0, 4) };
        var bytes = Ui.Text("", Ui.Muted, 12, 2);
        var times = Ui.Text("", Ui.Muted, 12, 2);
        var operation = Ui.Text("");
        var log = Ui.Document("", 140);
        var perComponent = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
        var rows = new Dictionary<string, (ProgressBar Bar, TextBlock Status)>(StringComparer.OrdinalIgnoreCase);
        var (install, _) = InstallEngine.Plan(manifest, _ctx.State, _ctx.ExistingState);
        foreach (var c in install)
        {
            var bar = new ProgressBar { Height = 8, Maximum = 1, Width = 200, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var status = new TextBlock { Text = T("progress.waiting"), Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var name = new TextBlock { Text = c.Name.For(InstallerText.Language), Width = 170 };
            line.Children.Add(name);
            line.Children.Add(bar);
            line.Children.Add(status);
            perComponent.Children.Add(line);
            rows[c.Id] = (bar, status);
        }

        var content = Ui.Stack(
            Ui.Heading(T("progress.heading")),
            Ui.Text(T("progress.overall"), bottom: 0),
            overall,
            bytes,
            times,
            operation,
            perComponent,
            new Expander { Header = T("progress.showLog"), Content = log });
        Show("progress", content, null, null);
        _onCancel = CancelRunning;

        var engine = new InstallEngine(manifest, _ctx.Offline, _ctx.Log);
        var lastUi = DateTime.MinValue;
        var started = DateTime.UtcNow;
        engine.Overall += p => Post(() =>
        {
            overall.Value = p.Fraction;
            bytes.Text = T("progress.bytes", ("done", FormatSize(p.BytesDone)), ("total", FormatSize(p.BytesTotal)), ("speed", FormatSize((long)p.BytesPerSecond)));
            times.Text = T("progress.elapsed", ("elapsed", FormatDuration(p.Elapsed))) + " · " + T("progress.eta", ("eta", FormatDuration(p.Remaining)));
        }, ref lastUi);
        engine.Component += c => Dispatcher.BeginInvoke(() =>
        {
            if (!rows.TryGetValue(c.Id, out var r)) return;
            r.Bar.Value = c.Fraction;
            r.Status.Text = c.Status;
        });
        engine.Operation += o => Dispatcher.BeginInvoke(() => operation.Text = T("progress.current", ("operation", o)));
        void OnLog(string line) => Dispatcher.BeginInvoke(() =>
        {
            log.AppendText(line + Environment.NewLine);
            log.ScrollToEnd();
        });
        _ctx.Log.Line += OnLog;

        _running = new CancellationTokenSource();
        var token = _running.Token;
        var outcome = await Task.Run(() => engine.RunAsync(_ctx.State, _ctx.ExistingState, token));
        _ctx.Log.Line -= OnLog;
        _running = null;
        if (outcome.Kind == OutcomeKind.Succeeded) _ctx.SaveOptions();
        ShowFinish(outcome, DateTime.UtcNow - started);
    }

    /// <summary>Progress events can arrive hundreds of times a second; the UI is refreshed at most 10×/s.</summary>
    private void Post(Action update, ref DateTime last)
    {
        var now = DateTime.UtcNow;
        if ((now - last).TotalMilliseconds < 100) return;
        last = now;
        Dispatcher.BeginInvoke(update, DispatcherPriority.Background);
    }

    private void CancelRunning()
    {
        if (_running is null) return;
        if (MessageBox.Show(this, T("progress.cancelConfirm"), T("title"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _ctx.Log.Write(T("progress.rollingBack"));
        _running.Cancel();
    }

    // ----- 10. finish -----------------------------------------------------------------------

    private void ShowFinish(InstallOutcome outcome, TimeSpan elapsed)
    {
        var s = _ctx.State;
        var content = new StackPanel();
        switch (outcome.Kind)
        {
            case OutcomeKind.Succeeded:
                content.Children.Add(Ui.Heading(T("finish.heading")));
                content.Children.Add(Ui.Text(T("finish.time", ("time", FormatDuration(elapsed)))));
                content.Children.Add(Ui.Text(T("finish.size", ("size", FormatSize(outcome.InstalledBytes)))));
                content.Children.Add(Ui.Text(T("finish.location", ("path", s.InstallDirectory))));
                content.Children.Add(Ui.Row(Ui.Button(T("finish.openFolder"), () => WindowsIntegration.OpenFolder(s.InstallDirectory))));
                _launchOnClose = s.LaunchAfterInstall;
                content.Children.Add(Ui.Check(T("finish.launch"), _launchOnClose, v => _launchOnClose = v));
                if (s.NpcapSkipped) content.Children.Add(Ui.Text(T("npcap.explain"), Ui.Muted, 12));
                break;
            case OutcomeKind.Cancelled:
                content.Children.Add(Ui.Heading(T("finish.failed")));
                content.Children.Add(Ui.Text(T("finish.cancelled")));
                break;
            default:
                content.Children.Add(Ui.Heading(T("finish.failed")));
                content.Children.Add(Ui.Text(T("finish.reason", ("error", outcome.Error ?? T("errors.generic"))), Ui.Error));
                content.Children.Add(Ui.Text(T("finish.log", ("path", _ctx.Log.Path)), Ui.Muted, 12));
                content.Children.Add(Ui.Row(Ui.Button(T("finish.openFolder"), () => WindowsIntegration.OpenFolder(Path.GetDirectoryName(_ctx.Log.Path)!))));
                break;
        }

        Show("finish", content, null, null);
        _cancel.IsDefault = true;
    }

    private void TryLaunch()
    {
        try
        {
            WindowsIntegration.LaunchApp(_ctx.State.InstallDirectory);
        }
        catch (Exception ex)
        {
            _ctx.Log.Write("Launch failed: " + ex.Message);
        }
    }

    // ----- maintenance + uninstall ----------------------------------------------------------

    private void ShowMaintenance()
    {
        var existing = _ctx.Existing!;
        var manifest = _ctx.Manifest!;
        _ctx.LoadSavedOptions();
        var installedVersion = _ctx.ExistingState?.AppVersion ?? existing.Version ?? "?";
        var canUpdate = SemVersion.TryParse(installedVersion, out var current) && SemVersion.TryParse(manifest.App.Version, out var latest) && latest > current;
        var mode = canUpdate ? WizardMode.Update : WizardMode.Repair;
        var content = Ui.Stack(
            Ui.Heading(T("maintenance.heading")),
            Ui.Text(T("maintenance.installed", ("version", installedVersion), ("path", existing.Directory)), Ui.Muted),
            Ui.Radio("maint", T("maintenance.update"), canUpdate ? T("maintenance.updateDesc", ("version", manifest.App.Version)) : T("maintenance.upToDate"),
                canUpdate, () => mode = WizardMode.Update, enabled: canUpdate),
            Ui.Radio("maint", T("maintenance.repair"), T("maintenance.repairDesc"), !canUpdate, () => mode = WizardMode.Repair),
            Ui.Radio("maint", T("maintenance.modify"), T("maintenance.modifyDesc"), false, () => mode = WizardMode.Modify),
            Ui.Radio("maint", T("maintenance.uninstall"), T("maintenance.uninstallDesc"), false, () => mode = WizardMode.Uninstall));
        Show("maintenance", content, ShowWelcome, () =>
        {
            _ctx.State.Mode = mode;
            _ctx.LoadSavedOptions();
            switch (mode)
            {
                case WizardMode.Update:
                    // keep what is installed, plus any component that became required
                    _ctx.State.Selection.UnionWith(manifest.Components.Where(c => c.Required).Select(c => c.Id));
                    _ctx.State.Selection.IntersectWith(manifest.Components.Select(c => c.Id));
                    ElevateIfNeeded("summary", ShowSummary);
                    break;
                case WizardMode.Repair:
                    _ctx.State.Selection.IntersectWith(manifest.Components.Select(c => c.Id));
                    ElevateIfNeeded("summary", ShowSummary);
                    break;
                case WizardMode.Modify:
                    ShowComponents(ShowMaintenance, () => ElevateIfNeeded("options", ShowOptions));
                    break;
                default:
                    ShowUninstall();
                    break;
            }
        });
    }

    private void ElevateIfNeeded(string resumeAt, Action continueHere)
    {
        if (!(_ctx.State.AllUsers || !SetupContext.CanWrite(_ctx.State.InstallDirectory)) || WindowsIntegration.IsElevated())
        {
            continueHere();
            return;
        }

        _ctx.State.ResumeAtPage = resumeAt;
        if (SetupContext.Relaunch(["--state", _ctx.State.Save()], elevate: true)) Application.Current.Shutdown();
        else MessageBox.Show(this, T("location.elevationDenied"), T("title"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowUninstall()
    {
        var existing = _ctx.Existing;
        if (existing is null)
        {
            Show("uninstall", Ui.Stack(Ui.Heading(T("finish.uninstalled"))), null, null);
            return;
        }

        var dataPath = AppPaths.Detect(existing.Directory).DataDirectory;
        var content = Ui.Stack(
            Ui.Heading(T("uninstall.heading")),
            Ui.Text(existing.Directory, Ui.Muted),
            Ui.Check(T("uninstall.deleteData", ("path", dataPath)), _ctx.State.DeleteUserData, v => _ctx.State.DeleteUserData = v),
            Ui.Text(T("uninstall.npcapNote"), Ui.Muted, 12));
        Show("uninstall", content, _ctx.Manifest is null ? null : ShowMaintenance, async () =>
        {
            if (existing.AllUsers && !WindowsIntegration.IsElevated())
            {
                _ctx.State.ResumeAtPage = "uninstall";
                _ctx.State.Mode = WizardMode.Uninstall;
                if (SetupContext.Relaunch(["--uninstall", "--state", _ctx.State.Save()], elevate: true)) Application.Current.Shutdown();
                return;
            }

            SetNextEnabled(false);
            var started = DateTime.UtcNow;
            var deleteData = _ctx.State.DeleteUserData;
            try
            {
                await Task.Run(() => InstallEngine.Uninstall(existing.Directory, existing.AllUsers, deleteData, _ctx.Log));
                App.ScheduleInstallerCleanup(existing.Directory);
                Show("finish", Ui.Stack(
                    Ui.Heading(T("finish.uninstalled")),
                    Ui.Text(T("finish.time", ("time", FormatDuration(DateTime.UtcNow - started)))),
                    Ui.Text(T("finish.npcapKept"), Ui.Muted)), null, null);
            }
            catch (Exception ex)
            {
                _ctx.Log.Write("Uninstall failed: " + ex);
                ShowFinish(new InstallOutcome(OutcomeKind.Failed, DateTime.UtcNow - started, 0, ex.Message), DateTime.UtcNow - started);
            }
        }, nextText: T("uninstall.button"));
    }
}
