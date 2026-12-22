using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using NWSLauncher.Models;
using NWSLauncher.Services;

namespace NWSLauncher;

public partial class MainWindow : Window
{
    private readonly LauncherOptions _options;
    private readonly StateStore _stateStore;
    private readonly PromoService _promoService;
    private readonly DispatcherTimer _gameTimer;
    private readonly LauncherState _state;

    private string _installDir = "";
    private string _installedVersion = "";
    private readonly string _feedPath;
    private UpdateFeed? _feed;
    private PromoCatalog _promoCatalog = new();
    private PromoWallet _promoWallet = new();
    private string? _lastFeedError;

    private bool _isCheckingUpdates;
    private bool _isDeleting;
    private bool _isInstalling;
    private string _installStatusMessage = "";
    private bool _gameRunning;
    private bool _launchPending;
    private DateTime _launchStartedUtc;
    private Action? _dialogPrimaryAction;

    public MainWindow(LauncherOptions options)
    {
        _options = options;
        InitializeComponent();
        Foreground = Res("TextMainBrush");

        var stateDirectory = options.StateDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NWSLauncher");
        _stateStore = new StateStore(stateDirectory);
        _state = _stateStore.Load();
        _promoService = new PromoService(stateDirectory);
        _promoCatalog = _promoService.LoadCachedCatalog();
        _promoWallet = _promoService.LoadWallet();

        _feedPath = options.Feed ?? UpdateService.DefaultFeedUrl;

        if (!string.IsNullOrWhiteSpace(options.InstallDir))
        {
            _installDir = Path.GetFullPath(options.InstallDir);
        }
        else if (!string.IsNullOrWhiteSpace(_state.InstallDir) && InstallService.LooksLikeInstall(_state.InstallDir))
        {
            _installDir = Path.GetFullPath(_state.InstallDir);
        }
        else if (!_state.Initialized)
        {
            _installDir = InstallService.DetectInstallDir();
        }

        if (options.InstallDir == null && (!_state.Initialized
            || !string.Equals(_state.InstallDir, _installDir, StringComparison.OrdinalIgnoreCase)))
        {
            _state.InstallDir = _installDir;
            _state.Initialized = true;
            _stateStore.Save(_state);
        }

        var resolvedFeed = UpdateService.ResolveSource(_feedPath);
        FeedSourceText.Text = "ИСТОЧНИК ОБНОВЛЕНИЙ: " +
            (options.Feed == null && string.Equals(_feedPath, UpdateService.DefaultFeedUrl, StringComparison.OrdinalIgnoreCase)
                ? "GITHUB / NWS-LAUNCHER" :
             IsWebUrl(resolvedFeed) ? "СЕТЕВАЯ ЛЕНТА" :
             string.Equals(_feedPath, UpdateService.DefaultFeedPath, StringComparison.OrdinalIgnoreCase)
                 ? "DATA / UPDATES.JSON"
                 : Path.GetFileName(resolvedFeed));
        FeedSourceText.ToolTip = resolvedFeed;

        _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _gameTimer.Tick += (_, _) => PollGameState();

        NavHome.IsChecked = true;
        RefreshInstallUi();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _gameTimer.Start();
        PollGameState();

        var error = await FetchFeedAsync();
        if (error != null)
        {
            SetUpdateStatus("НЕ УДАЛОСЬ ЗАГРУЗИТЬ ЛЕНТУ ОБНОВЛЕНИЙ", "NeonRedBrush", error);
        }
        else if (_state.LastUpdateCheck != null)
        {
            // Keep the remembered time visible without pretending a new check ran.
            var remembered = _state.LastUpdateCheck.Value.ToLocalTime().ToString("dd.MM в HH:mm");
            SetUpdateStatus("НАЖМИТЕ «ПРОВЕРИТЬ НАЛИЧИЕ ОБНОВЛЕНИЙ»\nПРОШЛАЯ ПРОВЕРКА: " + remembered, "TextSecondaryBrush");
        }
        await RefreshPromoCatalogAsync();
        RefreshPromoUi();
    }

    protected override void OnClosed(EventArgs e)
    {
        _gameTimer.Stop();
        base.OnClosed(e);
    }

    private static bool IsWebUrl(string source)
    {
        return Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    private void SaveState()
    {
        _state.Initialized = true;
        if (_options.InstallDir == null)
        {
            _state.InstallDir = _installDir;
        }
        _stateStore.Save(_state);
    }

    private void SetUpdateStatus(string text, string brushKey, string? tooltip = null)
    {
        UpdateStatusText.Text = text;
        UpdateStatusText.Foreground = Res(brushKey);
        UpdateStatusText.ToolTip = tooltip;
    }

    private void RefreshInstallUi()
    {
        bool valid = InstallService.LooksLikeInstall(_installDir);
        _installedVersion = valid ? InstallService.ReadInstalledVersion(_installDir) : "";
        var latestRelease = GetLatestRelease();
        bool updateAvailable = valid
            && latestRelease != null
            && !string.IsNullOrWhiteSpace(_installedVersion)
            && UpdateService.CompareVersions(latestRelease.Version, _installedVersion) > 0;

        if (valid)
        {
            InstallPathText.Text = _installDir;
            InstallPathText.ToolTip = _installDir;
            InstallPathText.Foreground = Res("TextMainBrush");
            VersionBadgeText.Text = "ВЕРСИЯ  " +
                (string.IsNullOrWhiteSpace(_installedVersion) ? "НЕ ОПРЕДЕЛЕНА" : _installedVersion.ToUpperInvariant());
            VersionBadgeText.Foreground = Res("NeonBlueBrush");
        }
        else
        {
            InstallPathText.Text = string.IsNullOrWhiteSpace(_installDir) ? "ИГРА НЕ НАЙДЕНА" : _installDir;
            InstallPathText.ToolTip = _installDir;
            InstallPathText.Foreground = Res("TextSecondaryBrush");
            VersionBadgeText.Text = "ВЕРСИЯ НЕ ОПРЕДЕЛЕНА";
            VersionBadgeText.Foreground = Res("NeonRedBrush");
        }

        string status;
        string statusBrush;
        if (_isInstalling)
        {
            status = string.IsNullOrWhiteSpace(_installStatusMessage) ? "УСТАНОВКА ИГРЫ..." : _installStatusMessage;
            statusBrush = "NeonBlueBrush";
        }
        else if (_isDeleting)
        {
            status = "УДАЛЕНИЕ УСТАНОВКИ...";
            statusBrush = "NeonAmberBrush";
        }
        else if (_launchPending)
        {
            status = "ЗАПУСК ИГРЫ...";
            statusBrush = "NeonBlueBrush";
        }
        else if (_gameRunning)
        {
            status = "ИГРА ЗАПУЩЕНА";
            statusBrush = "NeonGreenBrush";
        }
        else if (valid)
        {
            status = "ИГРА ГОТОВА К ЗАПУСКУ";
            statusBrush = "NeonGreenBrush";
        }
        else
        {
            status = "УСТАНОВКА НЕ НАЙДЕНА";
            statusBrush = "NeonRedBrush";
        }

        InstallStatusText.Text = status;
        InstallStatusText.Foreground = Res(statusBrush);
        InstallStatusDot.Fill = Res(statusBrush);

        PlayButton.IsEnabled = valid && !_gameRunning && !_launchPending && !_isDeleting && !_isInstalling;
        PlayLabel.Text = _launchPending ? "ЗАПУСК..." : _gameRunning ? "ИГРА ЗАПУЩЕНА" : "ИГРАТЬ";
        PlayIcon.Text = _gameRunning ? "\uE73E" : "\uE768";
        bool busy = _isDeleting || _isInstalling;
        DeleteButton.IsEnabled = valid && !_gameRunning && !_launchPending && !busy;
        ChooseFolderButton.IsEnabled = !busy;
        CheckUpdatesButton.IsEnabled = !_isCheckingUpdates && !busy;
        InstallButton.IsEnabled = !busy && !_gameRunning && !_launchPending;
        InstallLabel.Text = _isInstalling
            ? "УСТАНОВКА..."
            : !valid
                ? "УСТАНОВИТЬ ИГРУ"
                : updateAvailable
                    ? "ОБНОВИТЬ ИГРУ"
                    : "ПЕРЕУСТАНОВИТЬ ИГРУ";

        if (_feed != null)
        {
            BuildReleaseCards();
        }
    }

    private ReleaseInfo? GetLatestRelease()
    {
        if (_feed == null)
        {
            return null;
        }
        return _feed.Releases.FirstOrDefault(r =>
                   string.Equals(r.Version, _feed.Latest, StringComparison.OrdinalIgnoreCase))
               ?? _feed.Releases.FirstOrDefault();
    }

    private void SetInstallDirectory(string path)
    {
        _installDir = Path.GetFullPath(path);
        RefreshInstallUi();
        SaveState();
        SetUpdateStatus("ПАПКА УСТАНОВКИ ИЗМЕНЕНА\nПРОВЕРЬТЕ НАЛИЧИЕ ОБНОВЛЕНИЙ", "TextSecondaryBrush");
    }

    private async Task PollGameStateAsync()
    {
        if (_isDeleting || _isInstalling)
        {
            return;
        }

        bool running = GameLauncherService.IsGameRunning();
        bool changed = running != _gameRunning;
        _gameRunning = running;

        if (_gameRunning && _launchPending)
        {
            _launchPending = false;
            changed = true;
        }
        else if (_launchPending && (DateTime.UtcNow - _launchStartedUtc).TotalSeconds > 26)
        {
            _launchPending = false;
            changed = true;
            RefreshInstallUi();
            ShowMessage("НЕ УДАЛОСЬ ПОДТВЕРДИТЬ ЗАПУСК",
                "Процесс игры не появился за отведённое время. Проверьте Start_Game.bat и путь к Unreal Engine 5.9.");
            return;
        }

        if (changed)
        {
            RefreshInstallUi();
        }
    }

    private async void PollGameState()
    {
        await PollGameStateAsync();
    }

    private async void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (!InstallService.LooksLikeInstall(_installDir))
        {
            ShowMessage("ИГРА НЕ НАЙДЕНА", "Выберите папку установки с файлом NWS.uproject.");
            return;
        }
        if (_gameRunning) return;

        try
        {
            _launchPending = true;
            _launchStartedUtc = DateTime.UtcNow;
            RefreshInstallUi();
            GameLauncherService.Launch(_installDir);
        }
        catch (Exception ex)
        {
            _launchPending = false;
            RefreshInstallUi();
            ShowMessage("НЕ УДАЛОСЬ ЗАПУСТИТЬ ИГРУ", ex.Message);
        }
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCheckingUpdates) return;

        _isCheckingUpdates = true;
        CheckUpdatesLabel.Text = "ПРОВЕРЯЕМ...";
        RefreshInstallUi();
        SetUpdateStatus("ПРОВЕРЯЕМ ОБНОВЛЕНИЯ...", "NeonBlueBrush");

        try
        {
            var error = await FetchFeedAsync();
            if (error != null)
            {
                SetUpdateStatus("НЕ УДАЛОСЬ ПРОВЕРИТЬ ОБНОВЛЕНИЯ", "NeonRedBrush", error);
                ShowMessage("ЛЕНТА ОБНОВЛЕНИЙ НЕДОСТУПНА",
                    "Не удалось прочитать ленту обновлений.\n\n" + error);
                return;
            }

            var feed = _feed!;
            string installed = _installedVersion;
            string status;
            string brushKey;
            string? tip = null;

            if (!InstallService.LooksLikeInstall(_installDir))
            {
                status = $"ДОСТУПНА ВЕРСИЯ {feed.Latest}\nУСТАНОВКА НЕ НАЙДЕНА";
                brushKey = "NeonAmberBrush";
            }
            else if (string.IsNullOrWhiteSpace(installed))
            {
                status = $"ПОСЛЕДНЯЯ ВЕРСИЯ {feed.Latest}\nВЕРСИЯ УСТАНОВКИ НЕ ОПРЕДЕЛЕНА";
                brushKey = "NeonAmberBrush";
                tip = "В папке установки нет nws-install.json с версией игры.";
            }
            else
            {
                int compare = UpdateService.CompareVersions(feed.Latest, installed);
                if (compare > 0)
                {
                    status = $"ДОСТУПНО ОБНОВЛЕНИЕ {feed.Latest}\nУСТАНОВЛЕНА ВЕРСИЯ {installed}";
                    brushKey = "NeonBlueBrush";
                }
                else if (compare == 0)
                {
                    status = $"УСТАНОВЛЕНА АКТУАЛЬНАЯ ВЕРСИЯ {installed}\nПРОВЕРЕНО В {DateTime.Now:HH:mm}";
                    brushKey = "NeonGreenBrush";
                }
                else
                {
                    status = $"УСТАНОВЛЕННАЯ ВЕРСИЯ {installed} НОВЕЕ ЛЕНТЫ {feed.Latest}";
                    brushKey = "NeonAmberBrush";
                }
            }

            SetUpdateStatus(status, brushKey, tip);
            _state.LastUpdateCheck = DateTimeOffset.Now;
            _state.LatestSeen = feed.Latest;
            SaveState();
        }
        finally
        {
            _isCheckingUpdates = false;
            CheckUpdatesLabel.Text = "ПРОВЕРИТЬ НАЛИЧИЕ ОБНОВЛЕНИЙ";
            RefreshInstallUi();
        }
    }

    private async Task<string?> FetchFeedAsync()
    {
        var sources = _options.Feed != null
            ? new[] { _feedPath }
            : new[] { _feedPath, UpdateService.DefaultFeedPath };
        Exception? lastError = null;
        foreach (var source in sources)
        {
            try
            {
                var feed = await UpdateService.LoadAsync(source);
                _feed = feed;
                _lastFeedError = null;
                LatestVersionText.Text = feed.Latest;
                var latest = feed.Releases.FirstOrDefault(r =>
                    string.Equals(r.Version, feed.Latest, StringComparison.OrdinalIgnoreCase));
                if (latest != null && !string.IsNullOrWhiteSpace(latest.Date))
                {
                    LatestVersionText.Text += "  ·  " + latest.Date;
                }
                FeedSourceText.ToolTip = UpdateService.ResolveSource(source);
                if (source == UpdateService.DefaultFeedPath && _options.Feed == null)
                {
                    FeedSourceText.Text = "ИСТОЧНИК ОБНОВЛЕНИЙ: ЛОКАЛЬНЫЙ РЕЗЕРВ";
                }
                BuildReleaseCards();
                return null;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }
        _lastFeedError = lastError?.Message ?? "Не удалось прочитать ленту обновлений.";
        return _lastFeedError;
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isInstalling || _isDeleting || _gameRunning || _launchPending)
        {
            return;
        }

        if (_feed == null)
        {
            var error = await FetchFeedAsync();
            if (error != null)
            {
                ShowMessage("ЛЕНТА ОБНОВЛЕНИЙ НЕДОСТУПНА", "Не удалось получить данные о сборке.\n\n" + error);
                return;
            }
        }

        var release = GetLatestRelease();
        if (release == null || string.IsNullOrWhiteSpace(release.DownloadUrl))
        {
            ShowMessage("НЕТ ДАННЫХ ДЛЯ УСТАНОВКИ",
                "В ленте обновлений нет ссылки downloadUrl на архив игры. Проверьте ленту или повторите позже.");
            return;
        }

        string target = _installDir;
        bool existing = InstallService.LooksLikeInstall(target);
        if (!existing)
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Выберите папку для установки NWS",
                InitialDirectory = Directory.Exists(_installDir)
                    ? _installDir
                    : (Directory.Exists(Path.GetDirectoryName(AppContext.BaseDirectory))
                        ? Path.GetDirectoryName(AppContext.BaseDirectory)!
                        : "")
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            target = Path.GetFullPath(dialog.FolderName);
            existing = InstallService.LooksLikeInstall(target);
            if (!existing && Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                ShowMessage("ПАПКА НЕ ПУСТА",
                    "Для установки игры выберите пустую папку. Если игра уже установлена, укажите её папку через «Выбрать папку установки».");
                return;
            }
        }

        string existingVersion = existing ? InstallService.ReadInstalledVersion(target) : "";
        bool newer = existing && !string.IsNullOrWhiteSpace(existingVersion)
            && UpdateService.CompareVersions(release.Version, existingVersion) > 0;
        string title = newer ? "ОБНОВИТЬ ИГРУ?" : existing ? "ПЕРЕУСТАНОВИТЬ ИГРУ?" : "УСТАНОВИТЬ ИГРУ?";
        string action = newer ? "ОБНОВИТЬ" : existing ? "ПЕРЕУСТАНОВИТЬ" : "УСТАНОВИТЬ";
        string sizeText = release.SizeBytes is > 0
            ? $"\nРазмер загрузки: {release.SizeBytes.Value / 1048576.0:0.0} МБ."
            : "";
        string message = existing
            ? $"Версия: {release.Version}\nПапка: {target}\n\n" +
              "Файлы игры будут обновлены. Сохранения в папке Saved останутся на месте." + sizeText
            : $"Будет скачана и установлена версия {release.Version}.\nПапка: {target}" + sizeText;
        ShowConfirm(title, message, action,
            async () => await InstallOrUpdateAsync(release, target, existing));
    }

    private async Task InstallOrUpdateAsync(ReleaseInfo release, string targetDir, bool updatingExisting)
    {
        if (_isInstalling)
        {
            return;
        }

        _isInstalling = true;
        _installStatusMessage = "ПОДГОТОВКА УСТАНОВКИ...";
        RefreshInstallUi();
        SetUpdateStatus($"УСТАНОВКА NWS {release.Version}\nПОДГОТОВКА...", "NeonBlueBrush");

        string tempRoot = Path.Combine(Path.GetTempPath(), "NWSLauncher", Guid.NewGuid().ToString("N"));
        string staging = Path.Combine(tempRoot, "staging");
        string downloads = Path.Combine(tempRoot, "downloads");
        try
        {
            Directory.CreateDirectory(downloads);
            string fileName = release.FileName ?? "";
            if (string.IsNullOrWhiteSpace(fileName))
            {
                try
                {
                    fileName = Path.GetFileName(new Uri(release.DownloadUrl!).AbsolutePath);
                }
                catch
                {
                    fileName = "NWS-Game.zip";
                }
            }
            fileName = Path.GetFileName(fileName);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = "NWS-Game.zip";
            }
            string zipPath = Path.Combine(downloads, fileName);

            IProgress<InstallProgress> progress = new Progress<InstallProgress>(p =>
            {
                _installStatusMessage = p.Stage;
                InstallStatusText.Text = p.Stage;
                InstallStatusText.Foreground = Res("NeonBlueBrush");
                InstallStatusDot.Fill = Res("NeonBlueBrush");
                UpdateStatusText.Text = $"УСТАНОВКА NWS {release.Version}\n{p.Stage}";
                UpdateStatusText.Foreground = Res("NeonBlueBrush");
                UpdateStatusText.ToolTip = null;
            });

            await PackageInstallerService.DownloadAsync(release.DownloadUrl!, zipPath, progress);
            progress.Report(new InstallProgress("ПРОВЕРКА АРХИВА..."));
            if (!string.IsNullOrWhiteSpace(release.Sha256))
            {
                string actual = await Task.Run(() => PackageInstallerService.ComputeSha256(zipPath));
                if (!string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Контрольная сумма скачанного архива не совпадает. Установка отменена.");
                }
            }

            progress.Report(new InstallProgress("РАСПАКОВКА АРХИВА..."));
            await Task.Run(() => PackageInstallerService.ExtractToStaging(zipPath, staging));
            string packageRoot = PackageInstallerService.ResolvePackageRoot(staging);
            progress.Report(new InstallProgress(updatingExisting ? "ОБНОВЛЕНИЕ ФАЙЛОВ..." : "УСТАНОВКА ФАЙЛОВ..."));
            await Task.Run(() => PackageInstallerService.InstallFromPackage(packageRoot, targetDir));
            if (!InstallService.LooksLikeInstall(targetDir))
            {
                throw new InvalidDataException("После установки в папке не найден NWS.uproject.");
            }

            _installDir = Path.GetFullPath(targetDir);
            _installedVersion = InstallService.ReadInstalledVersion(_installDir);
            SaveState();
            RefreshInstallUi();
            SetUpdateStatus($"NWS {_installedVersion} {(updatingExisting ? "ОБНОВЛЕНА" : "УСТАНОВЛЕНА")}\nГОТОВО К ЗАПУСКУ",
                "NeonGreenBrush");
            ShowMessage(updatingExisting ? "ИГРА ОБНОВЛЕНА" : "ИГРА УСТАНОВЛЕНА",
                $"Установлена версия {_installedVersion}.\n\nПапка: {_installDir}\n\nТеперь можно нажать «Играть».");
        }
        catch (Exception ex)
        {
            SetUpdateStatus("ОШИБКА УСТАНОВКИ", "NeonRedBrush", ex.Message);
            ShowMessage("НЕ УДАЛОСЬ УСТАНОВИТЬ ИГРУ", ex.Message);
        }
        finally
        {
            _isInstalling = false;
            _installStatusMessage = "";
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, true);
                }
            }
            catch
            {
            }
            RefreshInstallUi();
        }
    }

    private void BuildReleaseCards()
    {
        if (NewsList == null || _feed == null)
        {
            return;
        }

        NewsList.Children.Clear();

        for (int index = 0; index < _feed.Releases.Count; index++)
        {
            var release = _feed.Releases[index];
            bool isLatest = string.Equals(release.Version, _feed.Latest, StringComparison.OrdinalIgnoreCase)
                || index == 0;
            bool isInstalled = !string.IsNullOrWhiteSpace(_installedVersion)
                && string.Equals(release.Version, _installedVersion, StringComparison.OrdinalIgnoreCase);
            NewsList.Children.Add(CreateReleaseCard(release, isLatest, isInstalled));
        }
    }

    private Border CreateReleaseCard(ReleaseInfo release, bool isLatest, bool isInstalled)
    {
        var outer = new Border
        {
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 0, 0, 12),
            Padding = new Thickness(1.3),
            BorderThickness = new Thickness(0),
            BorderBrush = isLatest ? Res("NeonGradientBrush") : new SolidColorBrush(Color.FromRgb(35, 45, 89)),
            Background = isLatest ? Res("NeonGradientBrush") : new SolidColorBrush(Color.FromRgb(35, 45, 89))
        };

        if (isLatest)
        {
            outer.Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(28, 112, 255),
                BlurRadius = 26,
                ShadowDepth = 0,
                Opacity = 0.22
            };
        }

        var inner = new Border
        {
            CornerRadius = new CornerRadius(12.7),
            Background = new SolidColorBrush(Color.FromRgb(9, 12, 32)),
            Padding = new Thickness(20, 16, 20, 17),
            Child = new StackPanel()
        };
        outer.Child = inner;
        var panel = (StackPanel)inner.Child;

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var versionPill = new Border
        {
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromRgb(17, 22, 52)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(48, 68, 128)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 4, 10, 4),
            Child = new TextBlock
            {
                Text = release.Version,
                FontFamily = new FontFamily("Bahnschrift"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Res("NeonBlueBrush")
            }
        };
        top.Children.Add(versionPill);

        var dateText = new TextBlock
        {
            Text = "ОТ " + release.Date,
            FontFamily = new FontFamily("Bahnschrift"),
            FontSize = 10.5,
            Foreground = Res("TextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        Grid.SetColumn(dateText, 1);
        top.Children.Add(dateText);

        string? badge = isLatest
            ? (isInstalled ? "АКТУАЛЬНАЯ ВЕРСИЯ" : "ДОСТУПНО")
            : (isInstalled ? "УСТАНОВЛЕНО" : null);
        if (badge != null)
        {
            var badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = isLatest ? Res("NeonGradientBrush") : new SolidColorBrush(Color.FromRgb(24, 44, 88)),
                Padding = new Thickness(11, 4, 11, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badge,
                    FontFamily = new FontFamily("Bahnschrift"),
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White
                }
            };
            Grid.SetColumn(badgeBorder, 2);
            top.Children.Add(badgeBorder);
        }
        panel.Children.Add(top);

        panel.Children.Add(new TextBlock
        {
            Text = release.Title,
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            Foreground = Res("TextMainBrush"),
            Margin = new Thickness(0, 10, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });

        panel.Children.Add(new TextBlock
        {
            Text = release.Summary,
            FontSize = 12.5,
            Foreground = Res("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
            Margin = new Thickness(0, 4, 0, 0)
        });

        panel.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromRgb(30, 42, 81)),
            Margin = new Thickness(0, 12, 0, 7)
        });

        panel.Children.Add(new TextBlock
        {
            Text = "ЧТО НОВОГО",
            FontFamily = new FontFamily("Bahnschrift"),
            FontSize = 9,
            FontWeight = FontWeights.Bold,
            Foreground = Res("TextMutedBrush"),
            Margin = new Thickness(0, 0, 0, 2)
        });

        for (int i = 0; i < release.Changes.Count; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = i % 2 == 0 ? Res("NeonRedBrush") : Res("NeonBlueBrush"),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 0, 0)
            };
            row.Children.Add(dot);
            var changeText = new TextBlock
            {
                Text = release.Changes[i],
                FontSize = 12,
                Foreground = Res("TextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };
            Grid.SetColumn(changeText, 1);
            row.Children.Add(changeText);
            panel.Children.Add(row);
        }

        return outer;
    }

    private void NavHome_Checked(object sender, RoutedEventArgs e)
    {
        if (HomePage == null) return;
        ShowPage(true);
    }

    private void NavUpdates_Checked(object sender, RoutedEventArgs e)
    {
        if (HomePage == null) return;
        ShowPage(false);
    }

    private void NavPromo_Checked(object sender, RoutedEventArgs e)
    {
        if (PromoPage == null) return;
        ShowPromoPage();
    }

    private void ShowPage(bool home)
    {
        HomePage.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        UpdatesPage.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        if (PromoPage != null)
        {
            PromoPage.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowPromoPage()
    {
        HomePage.Visibility = Visibility.Collapsed;
        UpdatesPage.Visibility = Visibility.Collapsed;
        PromoPage.Visibility = Visibility.Visible;
        _promoWallet = _promoService.LoadWallet();
        RefreshPromoUi();
    }

    private async Task RefreshPromoCatalogAsync()
    {
        try
        {
            var (catalog, fromNetwork) = await _promoService.RefreshCatalogAsync();
            if (catalog.Codes.Count > 0)
            {
                _promoCatalog = catalog;
            }
            if (!fromNetwork)
            {
                _promoCatalog = _promoService.LoadCachedCatalog();
            }
        }
        catch
        {
            _promoCatalog = _promoService.LoadCachedCatalog();
        }
    }

    private void RefreshPromoUi()
    {
        if (PromoSummaryText == null || PromoHistoryList == null)
        {
            return;
        }
        _promoWallet ??= new PromoWallet();
        _promoWallet.Redeemed ??= new List<PromoRedemption>();
        PromoSummaryText.Text = $"АКТИВИРОВАНО: {_promoWallet.Redeemed.Count}  ·  БАЛЛОВ: {_promoWallet.Points}";
        PromoHistoryList.Children.Clear();
        if (_promoWallet.Redeemed.Count == 0)
        {
            PromoHistoryList.Children.Add(new TextBlock
            {
                Text = "Пока ни один промокод не активирован. Введите код выше.",
                Foreground = Res("TextMutedBrush"),
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0)
            });
            return;
        }

        foreach (var item in _promoWallet.Redeemed.OrderByDescending(r => r.RedeemedAt))
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromRgb(9, 12, 32)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(35, 45, 89)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var panel = new StackPanel();
            var titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Title) ? item.Code : item.Title,
                Foreground = Res("TextMainBrush"),
                FontFamily = new FontFamily("Bahnschrift"),
                FontWeight = FontWeights.Bold,
                FontSize = 13
            };
            var points = new TextBlock
            {
                Text = "+" + item.Points + " БАЛЛОВ",
                Foreground = Res("NeonGreenBrush"),
                FontFamily = new FontFamily("Bahnschrift"),
                FontWeight = FontWeights.Bold,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(points, 1);
            titleRow.Children.Add(title);
            titleRow.Children.Add(points);
            panel.Children.Add(titleRow);
            panel.Children.Add(new TextBlock
            {
                Text = item.Code + "  ·  " + item.RedeemedAt.ToLocalTime().ToString("dd.MM.yyyy в HH:mm"),
                Foreground = Res("TextMutedBrush"),
                FontSize = 10.5,
                Margin = new Thickness(0, 4, 0, 0)
            });
            row.Child = panel;
            PromoHistoryList.Children.Add(row);
        }
    }

    private void RedeemPromoButton_Click(object sender, RoutedEventArgs e)
    {
        RedeemPromoCode();
    }

    private void PromoCodeBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            RedeemPromoCode();
            e.Handled = true;
        }
    }

    private void RedeemPromoCode()
    {
        var input = PromoCodeBox.Text ?? "";
        _promoWallet = _promoService.LoadWallet();
        var catalog = _promoCatalog.Codes.Count > 0 ? _promoCatalog : _promoService.LoadCachedCatalog();
        var result = _promoService.Redeem(catalog, input);
        PromoStatusText.Text = result.Message;
        PromoStatusText.Foreground = Res(result.Success ? "NeonGreenBrush" : "NeonRedBrush");
        if (result.Success)
        {
            PromoCodeBox.Text = "";
            _promoWallet = _promoService.LoadWallet();
        }
        RefreshPromoUi();
    }

    private void ChooseFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выберите папку установки NWS",
            InitialDirectory = Directory.Exists(_installDir)
                ? _installDir
                : Path.GetDirectoryName(AppContext.BaseDirectory) ?? ""
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var chosen = dialog.FolderName;
        if (!InstallService.LooksLikeInstall(chosen))
        {
            ShowMessage("ПАПКА НЕ ПОДХОДИТ",
                "В выбранной папке не найден файл NWS.uproject.\n\nВыберите папку с установленной игрой Night with Sarmat.");
            return;
        }
        SetInstallDirectory(chosen);
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!InstallService.LooksLikeInstall(_installDir))
        {
            ShowMessage("ИГРА НЕ НАЙДЕНА", "Установка уже отсутствует или папка не выбрана.");
            return;
        }
        if (GameLauncherService.IsGameRunning())
        {
            ShowMessage("ИГРА ЗАПУЩЕНА", "Закройте игру перед удалением.");
            return;
        }
        if (!InstallService.IsSafeToRecycle(_installDir, AppContext.BaseDirectory))
        {
            ShowMessage("УДАЛЕНИЕ ЗАБЛОКИРОВАНО",
                "Эту папку нельзя удалить из лаунчера: она содержит сам лаунчер или не похожа на установку NWS.");
            return;
        }

        var path = _installDir;
        ShowConfirm("УДАЛИТЬ ИГРУ?",
            "Установка:\n" + path +
            "\n\nПапка игры будет перемещена в корзину Windows. При необходимости её можно восстановить из корзины.",
            "УДАЛИТЬ", async () => await DeleteInstallAsync());
    }

    private async Task DeleteInstallAsync()
    {
        if (_isDeleting) return;
        _isDeleting = true;
        RefreshInstallUi();
        try
        {
            bool ok = await InstallService.RecycleDirectoryAsync(_installDir);
            if (!ok || Directory.Exists(_installDir))
            {
                ShowMessage("НЕ УДАЛОСЬ УДАЛИТЬ",
                    "Windows не переместила папку в корзину. Проверьте, что игра закрыта, а папка доступна для записи.\n\n" + _installDir);
                return;
            }

            _installDir = "";
            _gameRunning = false;
            _launchPending = false;
            SaveState();
            RefreshInstallUi();
            SetUpdateStatus("УСТАНОВКА УДАЛЕНА\nВЫБЕРИТЕ ПАПКУ ДЛЯ НОВОЙ УСТАНОВКИ", "NeonAmberBrush");
            ShowMessage("ИГРА УДАЛЕНА",
                "Установка перемещена в корзину Windows.\n\nСпасибо, что играли в NWS.");
        }
        catch (Exception ex)
        {
            ShowMessage("НЕ УДАЛОСЬ УДАЛИТЬ", ex.Message);
        }
        finally
        {
            _isDeleting = false;
            RefreshInstallUi();
        }
    }

    private void ShowConfirm(string title, string message, string okLabel, Action primaryAction)
    {
        _dialogPrimaryAction = primaryAction;
        DialogTitleText.Text = title;
        DialogMessageText.Text = message;
        DialogOkButton.Content = okLabel;
        DialogCancelButton.Visibility = Visibility.Visible;
        DialogOverlay.Visibility = Visibility.Visible;
    }

    private void ShowMessage(string title, string message)
    {
        _dialogPrimaryAction = null;
        DialogTitleText.Text = title;
        DialogMessageText.Text = message;
        DialogOkButton.Content = "ПОНЯТНО";
        DialogCancelButton.Visibility = Visibility.Collapsed;
        DialogOverlay.Visibility = Visibility.Visible;
    }

    private void CloseDialog()
    {
        DialogOverlay.Visibility = Visibility.Collapsed;
    }

    private void DialogCancelButton_Click(object sender, RoutedEventArgs e)
    {
        _dialogPrimaryAction = null;
        CloseDialog();
    }

    private void DialogOkButton_Click(object sender, RoutedEventArgs e)
    {
        var action = _dialogPrimaryAction;
        _dialogPrimaryAction = null;
        CloseDialog();
        action?.Invoke();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
