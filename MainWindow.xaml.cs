using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LimpaApp.Models;
using LimpaApp.Services;

namespace LimpaApp;

public partial class MainWindow : Window
{
    private readonly List<AppInfo> _all = new();
    private readonly ObservableCollection<AppInfo> _view = new();
    private int _sortMode;
    private int _enrichGen;
    private bool _loading = true;
    private bool _busy;
    private bool _updating;
    private DateTime _busyStart;
    private DispatcherTimer? _elapsed;
    private AppInfo? _currentApp;
    private List<LeftoverItem> _currentLeftovers = new();
    private string _lastQuarantine = "";
    private TempScanResult? _tempScan;
    private bool _tempDone;
    private DriverLibrary? _drvLib;
    private DriverScanResult? _drvScan;
    private List<DriverUpdateItem> _drvItems = new();
    private bool _drvInit;
    private CancellationTokenSource? _drvDlCancel;
    private bool _drvDlActive;
    private bool _drvDlDeleteOnCancel;
    private bool _drvDlPreexistingEmpty = true;
    private string _drvDlFolder = "";
    private bool _drvDlHiddenInTray;
    private bool _trayHintShown;
    private UpdateInfo? _pendingUpdate;
    private bool _checkingUpdate;
    private bool _updatePromptVisible;
    private string? _updateError;
    private string? _updateBalloonFor;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private System.Windows.Forms.NotifyIcon? _tray;
    private System.Windows.Forms.ContextMenuStrip? _trayMenu;

    private const string BusyNoteUninstall = "Não feche o LimpaApp enquanto o desinstalador do programa estiver em execução. A limpeza usa quarentena: arquivos e registro removidos podem ser restaurados.";

    public MainWindow()
    {
        InitializeComponent();
        Loc.ApplyTo(this);
        LstApps.ItemsSource = _view;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowStyle(this);
        StateChanged += (_, _) =>
        {
            BtnMax.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            if (WindowState == WindowState.Minimized && _drvDlActive && !_drvDlHiddenInTray) MinimizeToTray();
        };
        Loaded += (_, _) =>
        {
            _ = InitAsync();
            _ = CheckForUpdatesAsync();
            // Manifesto pequeno: conferir a cada 30 segundos é leve e a
            // atualização aparece quase na hora, mesmo já aberto.
            var updTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            updTimer.Tick += (_, _) =>
            {
                if (_updating) return;
                if (_pendingUpdate != null && !_busy && !_drvDlHiddenInTray && !_updatePromptVisible)
                    ShowUpdatePrompt();
                else
                    _ = CheckForUpdatesAsync();
            };
            updTimer.Start();
        };
        Activated += (_, _) =>
        {
            if (DateTime.UtcNow - _lastUpdateCheck > TimeSpan.FromSeconds(10))
                _ = CheckForUpdatesAsync();
        };
        NetworkChange.NetworkAvailabilityChanged += (_, e) =>
        {
            if (e.IsAvailable)
                Dispatcher.BeginInvoke(new Action(() => _ = CheckForUpdatesAsync()));
        };
        _ = Task.Run(DriverService.CleanTempLeftovers);
    }

    protected override void OnClosed(EventArgs e)
    {
        DisposeTray();
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Sem botão Depois: com atualização esperando ou instalando, a
        // janela não fecha por cima dela.
        if (_updating || _updatePromptVisible) { e.Cancel = true; return; }
        if (BusyCard.Visibility == Visibility.Visible) { e.Cancel = true; return; }
        base.OnClosing(e);
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_checkingUpdate || _updating) return;
        _checkingUpdate = true;
        _lastUpdateCheck = DateTime.UtcNow;
        try
        {
            var upd = await UpdateService.CheckAsync();
            if (upd == null) return;
            bool isNew = _pendingUpdate == null
                || UpdateService.VersionText(_pendingUpdate.Version) != UpdateService.VersionText(upd.Version);
            _pendingUpdate = upd;
            if (isNew) _updateError = null;
            if (_drvDlHiddenInTray)
            {
                // Na bandeja, o aviso é pela bandeja; clicar abre a tela
                // de atualizar. Não interrompe o download de drivers.
                string ver = UpdateService.VersionText(upd.Version);
                if (_tray != null && _updateBalloonFor != ver)
                {
                    _updateBalloonFor = ver;
                    try
                    {
                        _tray.ShowBalloonTip(8000,
                            Loc.T("Atualização disponível"),
                            Loc.F("LimpaApp {0} chegou. Clique aqui para atualizar.", ver),
                            System.Windows.Forms.ToolTipIcon.Info);
                    }
                    catch { }
                }
                return;
            }
            if (!_busy && !_updatePromptVisible) ShowUpdatePrompt();
        }
        catch (Exception ex)
        {
            Logger.Log("atualizacao: " + ex.Message);
        }
        finally
        {
            _checkingUpdate = false;
        }
    }

    private void ShowUpdatePrompt()
    {
        if (_pendingUpdate == null || _updating) return;
        var upd = _pendingUpdate;
        string ver = UpdateService.VersionText(upd.Version);
        UpdateTitle.Text = Loc.T("Atualização disponível");
        UpdateVersionText.Text = Loc.F(
            "Versão {0} → {1} · baixa só os arquivos novos ou alterados (até {2}), confere tamanho e SHA-256, instala e reabre sozinho.",
            UpdateService.CurrentVersionText, ver, Fmt.Bytes(upd.TotalSize));
        var notes = upd.Notes.Count > 0
            ? upd.Notes
            : new List<string>
            {
                Loc.T("Correções e melhorias desta versão."),
                Loc.T("Atualização reconhecida sozinha, sem botão Depois.")
            };
        UpdateNotesText.Text = string.Join("\n", notes.Select((note, i) =>
            $"{i + 1}. {StripNotePrefix(note)}"));
        string? error = _updateError;
        if (error == null && UpdateService.LastApplyFailed(ver))
            error = Loc.T("A tentativa anterior não conseguiu copiar os arquivos. Toque em Tentar de novo.");
        UpdateErrorText.Text = error ?? "";
        UpdateErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        BtnUpdateNow.Content = Loc.T(error == null ? "Atualizar agora" : "Tentar de novo");
        UpdateNoteText.Text = Loc.T("O LimpaApp fecha, instala e reabre sozinho já atualizado.");
        _busy = true;
        _updatePromptVisible = true;
        ShowOverlay(UpdateCard);
        BtnUpdateNow.Focus();
    }

    private static string StripNotePrefix(string note)
    {
        string t = note.Trim();
        if (t.StartsWith("- ") || t.StartsWith("* ")) t = t[2..].Trim();
        int i = 0;
        while (i < t.Length && char.IsDigit(t[i])) i++;
        if (i > 0 && i + 1 < t.Length && (t[i] == '.' || t[i] == ')') && t[i + 1] == ' ')
            t = t[(i + 2)..].Trim();
        return t;
    }

    private async void BtnUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null || _updating) return;
        var upd = _pendingUpdate;
        string ver = UpdateService.VersionText(upd.Version);
        _updating = true;
        _busy = true;
        _updatePromptVisible = false;
        _updateError = null;
        ShowOverlay(BusyCard);
        BusyTitle.Text = Loc.T("Atualizando o LimpaApp");
        BusyNote.Text = Loc.T("O LimpaApp reinicia sozinho após a atualização. Não feche o programa.");
        SetBusyStatus(Loc.T("Verificando atualização..."));
        StartElapsed();
        try
        {
            var prog = new Progress<(long Done, long Total)>(p =>
                SetBusyStatus(p.Total > 0
                    ? Loc.F("Baixando a atualização {0}… {1} de {2}", ver, Fmt.Bytes(p.Done), Fmt.Bytes(p.Total))
                    : Loc.F("Baixando a atualização {0}…", ver)));
            string staging = await UpdateService.DownloadAsync(upd, prog);
            SetBusyStatus(Loc.T("Instalando a atualização e reiniciando..."));
            await Task.Delay(400);
            UpdateService.LaunchUpdater(staging, ver);
            await Task.Delay(500);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Logger.Log("atualizacao: " + ex.Message);
            _updating = false;
            _updateError = Loc.F("Não foi possível atualizar: {0}", ex.Message);
            StopElapsed();
            ShowUpdatePrompt();
        }
    }

    // ================= Inicializacao / lista =================

    private async Task InitAsync()
    {
        Logger.StartSession("listar");
        try
        {
            var list = await Task.Run(() => ProgramScanner.Scan());
            _all.Clear();
            _all.AddRange(list);
            _loading = false;
            ApplyFilter();
            _ = EnrichAsync();
        }
        catch (Exception ex)
        {
            Logger.Log("erro ao listar: " + ex);
            _loading = false;
            SubTitle.Text = Loc.T("Não foi possível carregar a lista de programas.");
        }
    }

    private void ApplyFilter()
    {
        string q = TextUtil.Norm(TxtSearch.Text ?? "");
        IEnumerable<AppInfo> f = _all;
        if (q.Length > 0)
            f = _all.Where(a => TextUtil.Norm(a.Name).Contains(q) || TextUtil.Norm(a.Publisher).Contains(q));
        IEnumerable<AppInfo> sorted = _sortMode switch
        {
            1 => f.OrderByDescending(a => a.SizeBytes).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => f.OrderByDescending(a => a.InstallDate ?? "").ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => f.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        var keep = LstApps.SelectedItem as AppInfo;
        _view.Clear();
        foreach (var a in sorted) _view.Add(a);
        if (keep != null && _view.Contains(keep)) LstApps.SelectedItem = keep;
        LstEmpty.Text = _loading ? Loc.T("Carregando programas instalados…") : Loc.T("Nenhum programa encontrado.");
        LstEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateStats();
    }

    private void UpdateStats()
    {
        if (_loading) return;
        long total = _all.Sum(a => a.SizeBytes);
        int known = _all.Count(a => a.SizeBytes > 0);
        SubTitle.Text = _all.Count == 1
            ? Loc.F("{0} programa instalado  ·  {1} nos tamanhos conhecidos", _all.Count, Fmt.Bytes(total))
            : Loc.F("{0} programas instalados  ·  {1} nos tamanhos conhecidos", _all.Count, Fmt.Bytes(total));
        FooterStats.Text = Loc.F("Tudo pronto  ·  {0} programas  ·  {1} com tamanho conhecido", _all.Count, known);
        UpdateDrvFooter();
    }

    private async Task EnrichAsync()
    {
        int gen = ++_enrichGen;
        var apps = _all.ToList();
        foreach (var a in apps)
        {
            if (gen != _enrichGen) return;
            string iconPath = a.DisplayIcon;
            long size = a.SizeBytes;
            string loc = a.InstallLocation;
            var (img, sz) = await Task.Run(() =>
            {
                ImageSource? ic = null;
                if (a.IconImage == null && !string.IsNullOrWhiteSpace(iconPath)) ic = IconLoader.Load(iconPath);
                long s = 0;
                if (size == 0 && !string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc) && !LeftoverScanner.IsProtectedDir(loc))
                {
                    try { s = ProgramScanner.ComputeFolderSize(loc); } catch { }
                }
                return (ic, s);
            });
            if (gen != _enrichGen) return;
            if (img != null) a.IconImage = img;
            if (sz > 0) a.SizeBytes = sz;
            if (img != null || sz > 0)
            {
                if (ReferenceEquals(LstApps.SelectedItem, a)) ShowDetail(a);
                UpdateStats();
            }
        }
        if (gen == _enrichGen && _sortMode == 1) ApplyFilter();
    }

    private async Task ReloadListAsync()
    {
        try
        {
            var list = await Task.Run(() => ProgramScanner.Scan());
            _all.Clear();
            _all.AddRange(list);
            ApplyFilter();
            _ = EnrichAsync();
        }
        catch (Exception ex) { Logger.Log("recarregar lista: " + ex.Message); }
    }

    // ================= Busca / ordenacao =================

    private void TxtSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(TxtSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    private void TxtSearch_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            TxtSearch.Text = "";
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _view.Count > 0)
        {
            LstApps.Focus();
            if (LstApps.SelectedIndex < 0) LstApps.SelectedIndex = 0;
            e.Handled = true;
        }
    }

    private void Sort_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _sortMode = ReferenceEquals(sender, RbSize) ? 1 : ReferenceEquals(sender, RbDate) ? 2 : 0;
        ApplyFilter();
    }

    // ================= Detalhes =================

    private void LstApps_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ShowDetail(LstApps.SelectedItem as AppInfo);
    }

    private void ShowDetail(AppInfo? app)
    {
        if (app == null)
        {
            DetailEmpty.Visibility = Visibility.Visible;
            DetailContent.Visibility = Visibility.Collapsed;
            return;
        }
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailContent.Visibility = Visibility.Visible;
        DName.Text = app.Name;
        var meta = new List<string>(2);
        meta.Add(string.IsNullOrWhiteSpace(app.Publisher) ? Loc.T("Fabricante não informado") : app.Publisher.Trim());
        if (!string.IsNullOrWhiteSpace(app.Version)) meta.Add(Loc.T("Versão") + " " + app.Version.Trim());
        DMeta.Text = string.Join("  ·  ", meta);
        DScope.Text = app.ScopeText + (app.IsMsi ? "  ·  " + Loc.T("Instalador MSI") : "");
        DVersion.Text = string.IsNullOrWhiteSpace(app.Version) ? "—" : app.Version;
        DSize.Text = app.SizeText;
        DDate.Text = app.InstallDateText;
        bool hasLocText = !string.IsNullOrWhiteSpace(app.InstallLocation);
        DLocation.Text = hasLocText ? app.InstallLocation : "—";
        DLocation.ToolTip = hasLocText ? app.InstallLocation : null;
        DRegistry.Text = app.KeyPathDisplay;
        DTile.Background = app.TileBrush;
        DInitials.Text = app.Initials;
        DInitials.Foreground = app.TileInk;
        DIcon.Source = app.IconImage;
        bool hasIcon = app.IconImage != null;
        DTile.Visibility = hasIcon ? Visibility.Collapsed : Visibility.Visible;
        DIcon.Visibility = hasIcon ? Visibility.Visible : Visibility.Collapsed;
        BtnDeep.IsEnabled = true;
        BtnSimple.IsEnabled = app.CanUninstall;
        BtnNoUninstall.Visibility = app.CanUninstall ? Visibility.Collapsed : Visibility.Visible;
        BtnOpenFolder.Visibility = hasLocText && Directory.Exists(app.InstallLocation) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (LstApps.SelectedItem is AppInfo app && !string.IsNullOrWhiteSpace(app.InstallLocation)) OpenFolder(app.InstallLocation);
    }

    // ================= Janela =================

    private void BtnMin_Click(object sender, RoutedEventArgs e)
    {
        if (_drvDlActive) { MinimizeToTray(); return; }
        WindowState = WindowState.Minimized;
    }

    private void BtnMax_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (_drvDlActive) { MinimizeToTray(); return; }
        if (_updating || _updatePromptVisible) return;
        if (BusyCard.Visibility == Visibility.Visible) return;
        Close();
    }

    private void MinimizeToTray()
    {
        if (_drvDlHiddenInTray) return;
        _drvDlHiddenInTray = true;
        try
        {
            if (_tray == null)
            {
                var menu = new System.Windows.Forms.ContextMenuStrip();
                var open = new System.Windows.Forms.ToolStripMenuItem(Loc.T("Abrir o LimpaApp"));
                open.Click += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
                menu.Items.Add(open);
                _trayMenu = menu;
                _tray = new System.Windows.Forms.NotifyIcon { ContextMenuStrip = menu, Visible = false };
                try
                {
                    string? exe = Environment.ProcessPath;
                    var ic = exe != null ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : null;
                    _tray.Icon = ic ?? System.Drawing.SystemIcons.Application;
                }
                catch { _tray.Icon = System.Drawing.SystemIcons.Application; }
                _tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
                _tray.BalloonTipClicked += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));
            }
            _tray.Text = Loc.T("LimpaApp - baixando biblioteca de drivers");
            _tray.Visible = true;
        }
        catch (Exception ex) { Logger.Log("bandeja: " + ex.Message); }
        WindowState = WindowState.Minimized;
        Hide();
        if (!_trayHintShown && _tray != null)
        {
            _trayHintShown = true;
            try
            {
                _tray.ShowBalloonTip(4000, Loc.T("Download em andamento"),
                    Loc.T("O LimpaApp continua baixando a biblioteca de drivers em segundo plano. Clique no ícone para reabrir."),
                    System.Windows.Forms.ToolTipIcon.Info);
            }
            catch { }
        }
    }

    private void RestoreFromTray()
    {
        _drvDlHiddenInTray = false;
        try { if (_tray != null) _tray.Visible = false; } catch { }
        Show();
        WindowState = WindowState.Normal;
        Activate();
        try { Topmost = true; Topmost = false; } catch { }
        if (_pendingUpdate != null && !_busy && !_updating) ShowUpdatePrompt();
        else _ = CheckForUpdatesAsync();
    }

    private void DisposeTray()
    {
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        _tray = null;
        try { _trayMenu?.Dispose(); } catch { }
        _trayMenu = null;
        _drvDlHiddenInTray = false;
    }

    // ================= Overlays =================

    private void ShowOverlay(FrameworkElement? card)
    {
        BusyCard.Visibility = Visibility.Collapsed;
        UpdateCard.Visibility = Visibility.Collapsed;
        ReviewCard.Visibility = Visibility.Collapsed;
        DoneCard.Visibility = Visibility.Collapsed;
        TempCard.Visibility = Visibility.Collapsed;
        BtnBusyTray.Visibility = Visibility.Collapsed;
        BtnBusyCancel.Visibility = Visibility.Collapsed;
        BtnBusyCancel.IsEnabled = true;
        if (card == null)
        {
            OverlayRoot.Visibility = Visibility.Collapsed;
            return;
        }
        card.Visibility = Visibility.Visible;
        OverlayRoot.Visibility = Visibility.Visible;
    }

    private void CloseOverlay()
    {
        _busy = false;
        _updatePromptVisible = false;
        // Terminou o que estava ocupando: a atualização que chegou
        // esperando aparece agora, sem precisar fechar e abrir.
        if (_pendingUpdate != null && !_updating && !_drvDlHiddenInTray)
        {
            ShowUpdatePrompt();
            UpdateDrvSelection();
            return;
        }
        ShowOverlay(null);
        UpdateDrvSelection();
    }

    private void SetBusyStatus(string s) => BusyStatus.Text = s;

    private void StartElapsed()
    {
        _busyStart = DateTime.Now;
        BusyElapsed.Text = Loc.T("Tempo: 00:00");
        if (_elapsed == null)
        {
            _elapsed = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _elapsed.Tick += (_, _) =>
            {
                var t = DateTime.Now - _busyStart;
                BusyElapsed.Text = Loc.F("Tempo: {0}:{1}", ((int)t.TotalMinutes).ToString("00"), t.Seconds.ToString("00"));
            };
        }
        _elapsed.Start();
    }

    private void StopElapsed() => _elapsed?.Stop();

    // ================= Desinstalacao =================

    private async void BtnDeep_Click(object sender, RoutedEventArgs e) => await RunUninstallAsync(deep: true);

    private async void BtnSimple_Click(object sender, RoutedEventArgs e) => await RunUninstallAsync(deep: false);

    private async Task RunUninstallAsync(bool deep)
    {
        if (_busy) return;
        if (LstApps.SelectedItem is not AppInfo app) return;
        _busy = true;
        _currentApp = app;
        ShowOverlay(BusyCard);
        BusyNote.Text = Loc.T(BusyNoteUninstall);
        BusyTitle.Text = deep ? Loc.F("Removendo {0}", app.Name) : Loc.F("Desinstalando {0}", app.Name);
        SetBusyStatus(Loc.T(deep ? "Preparando a limpeza profunda..." : "Iniciando o desinstalador..."));
        StartElapsed();
        try
        {
            if (deep)
            {
                await Task.Run(() =>
                {
                    try
                    {
                        Logger.StartSession("limpeza-profunda");
                        Logger.Log($"app: {app.Name} | {app.Publisher} | {app.Version} | {app.KeyPathDisplay}");
                        Logger.Log("criando ponto de restauracao do sistema (pode demorar)...");
                        var (ex, outp) = ShellUtil.Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"Checkpoint-Computer -Description 'LimpaApp' -RestorePointType 'MODIFY_SETTINGS'\"", 90000);
                        Logger.Log($"ponto de restauracao exit={ex} {outp}");
                    }
                    catch (Exception ex) { Logger.Log("ponto de restauracao: " + ex.Message); }
                });

                SetBusyStatus(Loc.T("Encerrando processos relacionados..."));
                int killed = await Task.Run(() => UninstallService.KillRelatedProcesses(app));
                Logger.Log($"processos encerrados: {killed}");

                SetBusyStatus(Loc.T("Executando o desinstalador do programa (modo silencioso)..."));
                int exit = await UninstallService.RunUninstallerAsync(app, silent: true, s => Logger.Log("desinstalador: " + s));
                Logger.Log($"desinstalador (silencioso) finalizou com codigo {exit}");
                await Task.Delay(1500);

                SetBusyStatus(Loc.T("Procurando sobras (arquivos, registro, serviços, tarefas e temporários)..."));
                var leftovers = await Task.Run(() => LeftoverScanner.Scan(app));
                await ReloadListAsync();
                StopElapsed();

                if (leftovers.Count == 0) ShowDone(app, null);
                else ShowReview(app, leftovers);
            }
            else
            {
                SetBusyStatus(Loc.T("Aguardando o desinstalador do programa..."));
                int exit = await UninstallService.RunUninstallerAsync(app, silent: false, s => Logger.Log("desinstalador: " + s));
                Logger.Log($"desinstalador finalizou com codigo {exit}");
                await Task.Delay(600);
                await ReloadListAsync();
                StopElapsed();
                ShowDone(app, null);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("erro no fluxo: " + ex);
            StopElapsed();
            ShowDone(app, null, Loc.F("Ocorreu um erro durante o processo: {0}", ex.Message));
        }
    }

    // ================= Revisao de sobras =================

    private void OnLeftoverChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LeftoverItem.Selected)) UpdateReviewSummary();
    }

    private void UnhookReview()
    {
        foreach (var it in _currentLeftovers) it.PropertyChanged -= OnLeftoverChanged;
    }

    private void ShowReview(AppInfo app, List<LeftoverItem> leftovers)
    {
        UnhookReview();
        _currentLeftovers = leftovers;
        foreach (var it in leftovers) it.PropertyChanged += OnLeftoverChanged;
        ReviewTitle.Text = Loc.F("Revisar sobras de {0}", app.Name);
        var view = new ListCollectionView(leftovers);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LeftoverItem.Category)));
        ReviewList.ItemsSource = view;
        UpdateReviewSummary();
        ShowOverlay(ReviewCard);
    }

    private void UpdateReviewSummary()
    {
        int sel = _currentLeftovers.Count(i => i.Selected);
        long bytes = _currentLeftovers.Where(i => i.Selected).Sum(i => Math.Max(0, i.SizeBytes));
        ReviewSummary.Text = Loc.F("{0} de {1} selecionados  ·  {2}", sel, _currentLeftovers.Count, Fmt.Bytes(bytes));
        BtnReviewApply.IsEnabled = sel > 0;
        BtnReviewApply.Content = sel > 0 ? Loc.F("Remover selecionados ({0})", sel) : Loc.T("Remover selecionados");
        ReviewFooterInfo.Text = sel == 0
            ? Loc.T("Nada selecionado — nenhum item será removido.")
            : Loc.T("Os itens selecionados vão para a quarentena (arquivos) ou são exportados antes da exclusão (registro, serviços e tarefas).");
    }

    private void BtnReviewAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var it in _currentLeftovers) it.Selected = true;
    }

    private void BtnReviewNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var it in _currentLeftovers) it.Selected = false;
    }

    private void BtnReviewCancel_Click(object sender, RoutedEventArgs e)
    {
        Logger.Log("limpeza de sobras cancelada pelo usuario");
        UnhookReview();
        _currentApp = null;
        CloseOverlay();
    }

    private async void BtnReviewApply_Click(object sender, RoutedEventArgs e)
    {
        if (_currentApp is not AppInfo app) return;
        var selected = _currentLeftovers.Where(i => i.Selected).ToList();
        if (selected.Count == 0) return;
        UnhookReview();
        ShowOverlay(BusyCard);
        BusyNote.Text = Loc.T(BusyNoteUninstall);
        BusyTitle.Text = Loc.T("Limpando sobras");
        SetBusyStatus(Loc.T("Removendo itens selecionados..."));
        StartElapsed();
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var res = await CleanExecutor.ExecuteAsync(selected, app, prog);
            StopElapsed();
            ShowDone(app, res);
        }
        catch (Exception ex)
        {
            Logger.Log("erro na limpeza: " + ex);
            StopElapsed();
            ShowDone(app, null, Loc.F("Ocorreu um erro durante a limpeza: {0}", ex.Message));
        }
    }

    // ================= Concluido =================

    private void ConfigureDoneDefaults()
    {
        DoneLbl1.Text = Loc.T("itens removidos");
        DoneLbl2.Text = Loc.T("espaço liberado");
        DoneLbl3.Text = Loc.T("não removidos");
        DoneCol2.Visibility = Visibility.Visible;
        DoneCol3.Visibility = Visibility.Visible;
        DoneFailed.Foreground = (Brush)FindResource("Warn");
        BtnDoneOpenQ.Content = Loc.T("Abrir quarentena");
    }

    private void ShowDoneInfo(string title, string subtitle)
    {
        ConfigureDoneDefaults();
        DoneTitle.Text = title;
        DoneSubtitle.Text = subtitle;
        DoneStatsPanel.Visibility = Visibility.Collapsed;
        DoneQuarantine.Visibility = Visibility.Collapsed;
        BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        ShowOverlay(DoneCard);
    }

    private void ShowDone(AppInfo app, CleanResult? res, string? error = null)
    {
        ConfigureDoneDefaults();
        if (error != null)
        {
            DoneTitle.Text = Loc.T("Algo não saiu como esperado");
            DoneSubtitle.Text = error;
            DoneStatsPanel.Visibility = Visibility.Collapsed;
            DoneQuarantine.Visibility = Visibility.Collapsed;
            BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        }
        else if (res == null)
        {
            DoneTitle.Text = Loc.T("Desinstalação concluída");
            DoneSubtitle.Text = Loc.F("{0} foi desinstalado. Nenhuma sobra relacionada foi encontrada.", app.Name);
            DoneStatsPanel.Visibility = Visibility.Collapsed;
            DoneQuarantine.Visibility = Visibility.Collapsed;
            BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        }
        else
        {
            DoneTitle.Text = res.Failed > 0 ? Loc.T("Limpeza concluída, mas sobrou item") : Loc.T("Tudo limpo!");
            DoneSubtitle.Text = res.Failed > 0
                ? Loc.F("{0} foi desinstalado, mas {1} item(ns) não puderam ser removidos:", app.Name, res.Failed)
                  + "\n" + string.Join("\n", res.Errors.Take(5).Select(e => "• " + e))
                  + (res.Errors.Count > 5 ? Loc.F("\n… e mais {0}. Detalhes no log.", res.Errors.Count - 5) : "")
                : Loc.F("{0} foi desinstalado e as sobras selecionadas foram tratadas.", app.Name);
            DoneStatsPanel.Visibility = Visibility.Visible;
            DoneRemoved.Text = res.Removed.ToString();
            DoneFreed.Text = Fmt.Bytes(res.FreedBytes);
            DoneFailed.Text = res.Failed.ToString();
            DoneQuarantine.Visibility = Visibility.Visible;
            DoneQuarantine.Text = Loc.F("Quarentena: {0}", res.QuarantineDir) + (res.Failed > 0 ? Loc.F("\n{0} item(ns) não puderam ser removidos. Detalhes em C:\\ProgramData\\LimpaApp\\logs", res.Failed) : "");
            BtnDoneOpenQ.Visibility = Visibility.Visible;
            _lastQuarantine = res.QuarantineDir;
        }
        ShowOverlay(DoneCard);
    }

    private void BtnDoneOk_Click(object sender, RoutedEventArgs e)
    {
        _currentApp = null;
        CloseOverlay();
    }

    private void BtnDoneOpenQ_Click(object sender, RoutedEventArgs e) => OpenFolder(_lastQuarantine);

    private void BtnQuarantine_Click(object sender, RoutedEventArgs e) => OpenFolder(Logger.QuarantineDir);

    private static void OpenFolder(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Log("abrir pasta: " + ex.Message); }
    }

    // ================= Temporarios =================

    private async void BtnTemp_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        _tempScan = null;
        _tempDone = false;
        ShowOverlay(TempCard);
        TempStatus.Text = Loc.T("Analisando arquivos temporários e Lixeira...");
        TempSummaryBox.Visibility = Visibility.Collapsed;
        TempSummaryLeft.Text = "";
        TempSummaryRight.Text = "";
        TempBinBox.Visibility = Visibility.Collapsed;
        TempBinInfo.Text = "";
        ChkBin.Visibility = Visibility.Visible;
        ChkBin.IsChecked = true;
        ChkBin.IsEnabled = false;
        BtnTempCancel.Visibility = Visibility.Visible;
        BtnTempCancel.IsEnabled = true;
        BtnTempClean.Content = Loc.T("Limpar agora");
        BtnTempClean.IsEnabled = false;
        try
        {
            var scan = await Task.Run(() => TempCleaner.Scan());
            _tempScan = scan;
            bool hasTemp = scan.Entries.Count > 0;
            bool hasBin = scan.RecycleBinItems > 0 || scan.RecycleBinBytes > 0;
            if (hasTemp)
            {
                TempSummaryBox.Visibility = Visibility.Visible;
                int dirs = scan.Entries.Count(x => x.IsDir);
                int files = scan.Entries.Count - dirs;
                TempSummaryLeft.Text = Loc.F("{0} itens  ·  {1} pastas e {2} arquivos", scan.Entries.Count, dirs, files);
                TempSummaryRight.Text = Fmt.Bytes(scan.TotalBytes);
            }
            TempBinBox.Visibility = Visibility.Visible;
            ChkBin.IsEnabled = hasBin;
            ChkBin.IsChecked = hasBin;
            TempBinInfo.Text = hasBin
                ? (scan.RecycleBinItems == 1 ? Loc.F("{0} item  ·  {1}", scan.RecycleBinItems, Fmt.Bytes(scan.RecycleBinBytes)) : Loc.F("{0} itens  ·  {1}", scan.RecycleBinItems, Fmt.Bytes(scan.RecycleBinBytes)))
                : Loc.T("A Lixeira já está vazia");
            if (!hasTemp && !hasBin)
            {
                TempStatus.Text = Loc.T("Nada para limpar — as pastas temporárias e a Lixeira já estão vazias.");
                BtnTempCancel.Visibility = Visibility.Collapsed;
                BtnTempClean.Content = Loc.T("Concluir");
                BtnTempClean.IsEnabled = true;
                _tempDone = true;
                return;
            }
            TempStatus.Text = hasTemp && hasBin
                ? Loc.T("Foram encontrados arquivos temporários e itens na Lixeira que podem ser removidos:")
                : hasTemp
                    ? Loc.T("Foram encontrados arquivos e pastas temporários que podem ser removidos com segurança:")
                    : Loc.T("A Lixeira contém itens que serão apagados em definitivo:");
            BtnTempClean.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Logger.Log("temp scan: " + ex.Message);
            TempStatus.Text = Loc.F("Não foi possível analisar os arquivos temporários: {0}", ex.Message);
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = Loc.T("Concluir");
            BtnTempClean.IsEnabled = true;
            _tempDone = true;
        }
    }

    private async void BtnTempClean_Click(object sender, RoutedEventArgs e)
    {
        if (_tempDone || _tempScan == null)
        {
            CloseOverlay();
            return;
        }
        BtnTempClean.IsEnabled = false;
        BtnTempCancel.IsEnabled = false;
        ChkBin.IsEnabled = false;
        bool doBin = ChkBin.IsChecked == true && _tempScan.RecycleBinItems + _tempScan.RecycleBinBytes > 0;
        TempStatus.Text = Loc.T("Limpando...");
        try
        {
            var prog = new Progress<string>(s => TempStatus.Text = s);
            var res = await TempCleaner.CleanAsync(_tempScan.Entries, doBin, prog);
            _tempDone = true;
            TempStatus.Text = Loc.T("Limpeza concluída.");
            ChkBin.Visibility = Visibility.Collapsed;
            TempBinBox.Visibility = doBin ? Visibility.Visible : Visibility.Collapsed;
            if (doBin)
            {
                TempBinInfo.Text = res.RecycleBinEmptied
                    ? Loc.T("Lixeira esvaziada") + "  ·  " + (res.RecycleBinItems == 1 ? Loc.F("{0} item", res.RecycleBinItems) : Loc.F("{0} itens", res.RecycleBinItems)) + "  ·  " + Fmt.Bytes(res.RecycleBinBytes)
                    : Loc.T("Não foi possível esvaziar a Lixeira (itens em uso ou permissão negada)");
            }
            if (_tempScan.Entries.Count > 0)
            {
                long tempFreed = res.FreedBytes - (res.RecycleBinEmptied ? res.RecycleBinBytes : 0);
                TempSummaryBox.Visibility = Visibility.Visible;
                TempSummaryLeft.Text = Loc.F("{0} itens temporários removidos", res.Deleted) + (res.Skipped > 0 ? Loc.F("  ·  {0} em uso ignorados", res.Skipped) : "");
                TempSummaryRight.Text = Loc.F("{0} liberados", Fmt.Bytes(tempFreed));
            }
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = Loc.T("Concluir");
            BtnTempClean.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Logger.Log("temp clean: " + ex.Message);
            TempStatus.Text = Loc.F("Erro ao limpar: {0}", ex.Message);
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = Loc.T("Concluir");
            BtnTempClean.IsEnabled = true;
            _tempDone = true;
        }
    }

    private void BtnTempCancel_Click(object sender, RoutedEventArgs e) => CloseOverlay();

    // ================= Drivers: abas =================

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        bool drv = ReferenceEquals(sender, TabDrivers);
        PageApps.Visibility = drv ? Visibility.Collapsed : Visibility.Visible;
        PageDrivers.Visibility = drv ? Visibility.Visible : Visibility.Collapsed;
        FooterAppsButtons.Visibility = drv ? Visibility.Collapsed : Visibility.Visible;
        FooterDrvButtons.Visibility = drv ? Visibility.Visible : Visibility.Collapsed;
        if (drv)
        {
            UpdateDrvFooter();
            if (!_drvInit) { _drvInit = true; _ = InitDriversAsync(); }
        }
        else UpdateStats();
    }

    // ================= Drivers: biblioteca =================

    private async Task InitDriversAsync()
    {
        Logger.StartSession("drivers");
        try
        {
            var lib = await Task.Run(() => { DriverService.CleanTempLeftovers(); return DriverService.DetectLibrary(); });
            ApplyLibrary(lib);
            await LoadDevicesAsync();
        }
        catch (Exception ex)
        {
            Logger.Log("drivers init: " + ex);
            DrvLibInfo.Text = Loc.F("Não foi possível procurar a biblioteca de drivers: {0}", ex.Message);
        }
    }

    private void UpdateDrvSubTitle()
    {
        if (_drvLib == null) DrvSubTitle.Text = Loc.T("Biblioteca offline não encontrada  ·  use “Baixar biblioteca completa…” ou “Baixar da internet”");
        else DrvSubTitle.Text = Loc.F("{0} pacotes offline na biblioteca  ·  verifique e instale drivers sem baixar nada", _drvLib.PackCount);
    }

    private void ApplyLibrary(DriverLibrary? lib)
    {
        _drvLib = lib;
        DrvCats.Children.Clear();
        if (lib == null)
        {
            DrvLibInfo.Text = Loc.T("Nenhuma biblioteca de drivers offline encontrada. Escolha a pasta que contém o SDI e a pasta drivers (ex.: DRIVERS OFFLINE) — use “Baixar biblioteca completa…” para guardar todos os drivers numa pasta sua, ou “Baixar da internet” para procurar os drivers no Windows Update.");
            DrvLibPath.Text = "";
            BtnDrvScan.IsEnabled = false;
        }
        else
        {
            DriverService.SaveLibrary(lib.Root);
            DrvLibInfo.Text = lib.PackCount == 1
                ? Loc.F("{0} pacote de drivers  ·  {1}", lib.PackCount, Fmt.Bytes(lib.TotalBytes))
                : Loc.F("{0} pacotes de drivers  ·  {1}", lib.PackCount, Fmt.Bytes(lib.TotalBytes));
            DrvLibPath.Text = lib.Root;
            var bg = (Brush)FindResource("Surface2");
            var fg = (Brush)FindResource("Text2");
            foreach (var c in DriverService.SummarizeCategories(lib))
            {
                DrvCats.Children.Add(new Border
                {
                    Background = bg,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 4, 9, 5),
                    Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = $"{c.Label}: {c.Tooltip}",
                    Child = new TextBlock { Text = $"{c.Label} · {c.Count}", FontSize = 11.5, Foreground = fg }
                });
            }
            BtnDrvScan.IsEnabled = true;
        }
        UpdateDrvSubTitle();
        UpdateDrvFooter();
    }

    private void UpdateDrvFooter()
    {
        if (TabDrivers.IsChecked != true) return;
        if (_drvLib == null)
        {
            FooterStats.Text = Loc.T("Drivers  ·  biblioteca offline não encontrada");
            return;
        }
        string extra = _drvScan == null
            ? Loc.T("verificação ainda não realizada")
            : _drvItems.Count == 0
                ? Loc.T("nenhum driver pendente")
                : (_drvItems.Count == 1 ? Loc.F("{0} item pendente", _drvItems.Count) : Loc.F("{0} itens pendentes", _drvItems.Count));
        FooterStats.Text = Loc.F("Drivers  ·  biblioteca com {0} pacotes ({1})  ·  {2}", _drvLib.PackCount, Fmt.Bytes(_drvLib.TotalBytes), extra);
    }

    private async void BtnDrvPick_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Escolha a pasta da biblioteca offline (contém SDI_x64_R*.exe e a pasta drivers)") };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        DrvLibInfo.Text = Loc.T("Verificando a pasta escolhida…");
        var lib = await Task.Run(() => DriverService.InspectOrFind(folder));
        if (lib == null)
        {
            UpdateDrvSubTitle();
            if (_drvLib != null)
            {
                ApplyLibrary(_drvLib);
                DrvLibInfo.Text = Loc.T("A pasta escolhida não contém uma biblioteca do SDI (SDI_x64_R*.exe + pasta drivers com pacotes DP_*.7z). Mantendo a biblioteca anterior.");
                DrvLibPath.Text = _drvLib.Root;
            }
            else
            {
                DrvLibInfo.Text = Loc.T("A pasta escolhida não contém uma biblioteca do SDI (SDI_x64_R*.exe + pasta drivers com pacotes DP_*.7z).");
            }
            return;
        }
        if (_drvLib == null || !string.Equals(_drvLib.Root, lib.Root, StringComparison.OrdinalIgnoreCase))
        {
            _drvScan = null;
            UnhookDrvItems();
            _drvItems = new List<DriverUpdateItem>();
            DrvList.ItemsSource = null;
            DrvScanInfo.Text = Loc.T("Biblioteca alterada. Clique em Verificar drivers para analisar este computador.");
            UpdateDrvSelection();
            UpdateDrvEmpty();
        }
        ApplyLibrary(lib);
    }

    private async void BtnDrvDownloadAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Escolha uma pasta vazia (ou uma biblioteca existente) para guardar os drivers") };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        string dest = folder.TrimEnd('\\');
        bool preexistingEmpty = true;
        try { preexistingEmpty = !Directory.Exists(dest) || !Directory.EnumerateFileSystemEntries(dest).Any(); }
        catch { preexistingEmpty = false; }
        long partial = await Task.Run(() => DriverService.PartialDownloadBytes(dest));
        string confirmText = Loc.F("Baixar a biblioteca completa de drivers do SDI?\n\n" +
            "• São cerca de 50 GB de pacotes de drivers (todos os que o SDI oferece).\n" +
            "• O download é feito pelo torrent oficial do SDI, em segundo plano; você pode minimizar o LimpaApp para a bandeja que ele continua baixando.\n" +
            "• Pode levar horas, dependendo da sua internet.\n" +
            "• Destino: {0}\n\n" +
            "Depois de baixada, use “Verificar drivers” nessa pasta para instalar offline, mesmo sem internet. Deseja continuar?", folder);
        if (partial > 0)
            confirmText = Loc.F("Será retomado o download já iniciado nesta pasta ({0} já baixados).", Fmt.Bytes(partial)) + "\n\n" + confirmText;
        var confirm = MessageBox.Show(this, confirmText, Loc.T("Baixar biblioteca completa"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        _busy = true;
        _drvDlActive = true;
        _drvDlFolder = dest;
        _drvDlPreexistingEmpty = preexistingEmpty;
        _drvDlDeleteOnCancel = false;
        _trayHintShown = false;
        _drvDlCancel = new CancellationTokenSource();
        ShowOverlay(BusyCard);
        BtnBusyTray.Visibility = Visibility.Visible;
        BtnBusyCancel.Visibility = Visibility.Visible;
        BtnBusyTray.Content = Loc.T("Minimizar para a bandeja");
        BtnBusyCancel.Content = Loc.T("Cancelar download");
        BusyTitle.Text = Loc.T("Baixando biblioteca de drivers");
        BusyNote.Text = Loc.T("O SDI está baixando os pacotes em segundo plano para a pasta escolhida. Use “Minimizar para a bandeja”: o download continua em segundo plano e a janela volta sozinha ao terminar. Se cancelar, você escolhe se a pasta é apagada ou mantida para retomar depois.");
        SetBusyStatus(partial > 0
            ? Loc.F("Retomando download anterior… {0} já baixados", Fmt.Bytes(partial))
            : Loc.T("Preparando o download..."));
        StartElapsed();
        try
        {
            var prog = new Progress<DriverDownloadProgress>(p => SetBusyStatus(p.Status));
            var res = await DriverService.DownloadLibraryAsync(folder, _drvLib?.Root, prog, _drvDlCancel.Token);
            StopElapsed();
            _busy = false;
            _drvDlActive = false;
            BtnBusyTray.Visibility = Visibility.Collapsed;
            BtnBusyCancel.Visibility = Visibility.Collapsed;
            if (_drvDlHiddenInTray) RestoreFromTray();
            if (res.Canceled)
            {
                if (_drvDlDeleteOnCancel && _drvDlPreexistingEmpty)
                {
                    bool deleted = await Task.Run(() => DriverService.DeleteDownloadFolder(res.Folder));
                    Logger.Log($"download cancelado: excluir pasta={res.Folder} ok={deleted}");
                    if (deleted)
                        ShowDoneInfo(Loc.T("Download cancelado"), Loc.F("O download foi interrompido e a pasta {0} foi excluída. Nenhum driver foi instalado ou alterado neste computador.", res.Folder));
                    else
                        ShowDoneInfo(Loc.T("Download cancelado"), Loc.F("O download foi interrompido, mas não foi possível excluir a pasta {0}. Os pacotes parciais foram mantidos para retomar depois.", res.Folder));
                }
                else
                {
                    long kept = res.PartialBytes > 0 ? res.PartialBytes : await Task.Run(() => DriverService.PartialDownloadBytes(res.Folder));
                    if (kept > 0)
                        ShowDoneInfo(Loc.T("Download cancelado"), Loc.F("O download foi interrompido. Os pacotes parciais foram mantidos em {0} ({1} baixados). Para retomar, use “Baixar biblioteca completa…” e escolha a mesma pasta.", res.Folder, Fmt.Bytes(kept)));
                    else
                        ShowDoneInfo(Loc.T("Download cancelado"), Loc.F("O download foi interrompido. Nada foi apagado da pasta {0}. Para continuar, use “Baixar biblioteca completa…” e escolha a mesma pasta.", res.Folder));
                }
                return;
            }
            if (!res.Ok)
            {
                string err = res.Error;
                long kept = res.PartialBytes > 0 ? res.PartialBytes : await Task.Run(() => DriverService.PartialDownloadBytes(res.Folder));
                if (kept > 0)
                    err += "\n\n" + Loc.F("Os pacotes parciais foram mantidos na pasta ({0} baixados). Para retomar, use “Baixar biblioteca completa…” e escolha a mesma pasta.", Fmt.Bytes(kept));
                ShowDoneInfo(Loc.T("Não foi possível baixar a biblioteca"), err);
                return;
            }
            if (res.LibraryPacks > 0)
            {
                var lib = await Task.Run(() => DriverService.InspectLibrary(res.Folder));
                if (lib != null)
                {
                    if (_drvLib == null || !string.Equals(_drvLib.Root, lib.Root, StringComparison.OrdinalIgnoreCase))
                    {
                        _drvScan = null;
                        UnhookDrvItems();
                        _drvItems = new List<DriverUpdateItem>();
                        DrvList.ItemsSource = null;
                        DrvScanInfo.Text = Loc.T("Biblioteca alterada. Clique em Verificar drivers para analisar este computador.");
                        UpdateDrvSelection();
                        UpdateDrvEmpty();
                    }
                    ApplyLibrary(lib);
                }
            }
            if (res.NothingToDo)
            {
                ShowDoneInfo(Loc.T("Biblioteca já atualizada"), Loc.F("Todos os pacotes disponíveis já estão na pasta {0} ({1} pacotes, {2}). Nada foi baixado.", res.Folder, res.LibraryPacks, Fmt.Bytes(res.LibraryBytes)));
                return;
            }
            ConfigureDoneDefaults();
            DoneTitle.Text = Loc.T("Biblioteca de drivers guardada!");
            DoneSubtitle.Text = Loc.T("Os pacotes de drivers foram baixados e guardados para instalação offline.");
            DoneStatsPanel.Visibility = Visibility.Visible;
            DoneRemoved.Text = res.PacksAdded.ToString();
            DoneLbl1.Text = res.PacksAdded == 1 ? Loc.T("pacote baixado") : Loc.T("pacotes baixados");
            DoneFreed.Text = Fmt.Bytes(res.DownloadedBytes);
            DoneLbl2.Text = Loc.T("baixados da internet");
            DoneFailed.Foreground = (Brush)FindResource("Accent");
            DoneFailed.Text = res.LibraryPacks.ToString();
            DoneLbl3.Text = res.LibraryPacks == 1 ? Loc.T("pacote na biblioteca") : Loc.T("pacotes na biblioteca");
            DoneQuarantine.Visibility = Visibility.Visible;
            DoneQuarantine.Text = Loc.F("Pasta: {0}", res.Folder) + Loc.F("  ·  biblioteca com {0}", Fmt.Bytes(res.LibraryBytes))
                + (res.PacksRemoved > 0 ? "\n" + Loc.F("{0} pacote(s) antigo(s) foram substituídos por versões mais novas.", res.PacksRemoved) : "")
                + "\n" + Loc.T("Para instalar offline neste ou em outros PCs, use “Verificar drivers” com esta biblioteca.");
            BtnDoneOpenQ.Visibility = Visibility.Visible;
            BtnDoneOpenQ.Content = Loc.T("Abrir pasta");
            _lastQuarantine = res.Folder;
            ShowOverlay(DoneCard);
        }
        catch (Exception ex)
        {
            Logger.Log("drivers download: " + ex);
            StopElapsed();
            _busy = false;
            BtnBusyTray.Visibility = Visibility.Collapsed;
            BtnBusyCancel.Visibility = Visibility.Collapsed;
            ShowDoneInfo(Loc.T("Algo não saiu como esperado"), Loc.F("Ocorreu um erro ao baixar a biblioteca: {0}", ex.Message));
        }
        finally
        {
            _drvDlActive = false;
            if (_drvDlHiddenInTray) RestoreFromTray();
            DisposeTray();
            _drvDlCancel?.Dispose();
            _drvDlCancel = null;
        }
    }

    private void BtnBusyTray_Click(object sender, RoutedEventArgs e)
    {
        if (_drvDlActive) MinimizeToTray();
    }

    private void BtnBusyCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_drvDlCancel == null) return;
        if (!_drvDlActive) { _drvDlCancel.Cancel(); return; }
        bool delete = false;
        if (_drvDlPreexistingEmpty)
        {
            var r = MessageBox.Show(this,
                Loc.F("Deseja cancelar o download da biblioteca de drivers?\n\n• Sim: cancelar e excluir a pasta {0}.\n• Não: cancelar e manter a pasta com os pacotes parciais para retomar o download depois.\n• Cancelar: continuar baixando.", _drvDlFolder),
                Loc.T("Cancelar download"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel || r == MessageBoxResult.None) return;
            delete = r == MessageBoxResult.Yes;
        }
        else
        {
            var r = MessageBox.Show(this,
                Loc.T("Deseja cancelar o download da biblioteca de drivers?\n\nOs pacotes parciais serão mantidos na pasta para retomar o download depois. A biblioteca existente não será alterada.\n\nSim: cancelar o download.\nNão: continuar baixando."),
                Loc.T("Cancelar download"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
        }
        _drvDlDeleteOnCancel = delete;
        SetBusyStatus(delete
            ? Loc.T("Cancelando o download e excluindo a pasta...")
            : Loc.T("Cancelando o download e mantendo os pacotes parciais..."));
        BtnBusyCancel.IsEnabled = false;
        _drvDlCancel.Cancel();
    }

    private void BtnDrvOpenLib_Click(object sender, RoutedEventArgs e)
    {
        if (_drvLib != null) OpenFolder(_drvLib.Root);
    }

    // ================= Drivers: dispositivos =================

    private async Task LoadDevicesAsync()
    {
        try
        {
            DrvDevInfo.Text = Loc.T("Verificando dispositivos…");
            DrvDevOk.Visibility = Visibility.Collapsed;
            var info = await Task.Run(() => DriverService.GetDevices());
            DrvProblems.ItemsSource = info.Problems;
            int prob = info.Problems.Count;
            if (info.Error.Length > 0)
            {
                DrvDevInfo.Text = Loc.F("Não foi possível verificar os dispositivos ({0}).", info.Error);
                return;
            }
            DrvDevInfo.Text = (info.TotalDevices == 1 ? Loc.F("{0} dispositivo encontrado no Windows", info.TotalDevices) : Loc.F("{0} dispositivos encontrados no Windows", info.TotalDevices)) + (prob > 0 ? Loc.F("  ·  {0} com problema", prob) : "");
            DrvDevOk.Visibility = prob == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Logger.Log("drivers devices: " + ex.Message);
            DrvDevInfo.Text = Loc.F("Não foi possível verificar os dispositivos: {0}", ex.Message);
        }
    }

    private async void BtnDrvDevRefresh_Click(object sender, RoutedEventArgs e) => await LoadDevicesAsync();

    // ================= Drivers: analise =================

    private async void BtnDrvScan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _drvLib == null) return;
        var lib = _drvLib;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = Loc.T("Verificando drivers");
        BusyNote.Text = Loc.T("A análise usa o SDI em modo silencioso sobre a sua biblioteca offline. Nada é baixado da internet nem instalado nesta etapa.");
        SetBusyStatus(Loc.T("Preparando a análise..."));
        StartElapsed();
        DriverScanResult res;
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            res = await DriverService.ScanUpdatesAsync(lib, prog);
        }
        catch (Exception ex)
        {
            Logger.Log("drivers scan: " + ex);
            res = new DriverScanResult { Error = ex.Message };
        }
        StopElapsed();
        ShowScanResult(res);
        CloseOverlay();
        _ = LoadDevicesAsync();
    }

    private void UnhookDrvItems()
    {
        foreach (var it in _drvItems) it.PropertyChanged -= OnDrvItemChanged;
    }

    private void OnDrvItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DriverUpdateItem.Selected)) UpdateDrvSelection();
    }

    private void ShowScanResult(DriverScanResult res)
    {
        UnhookDrvItems();
        _drvScan = res;
        _drvItems = res.Items.ToList();
        foreach (var it in _drvItems) it.PropertyChanged += OnDrvItemChanged;
        DrvList.ItemsSource = _drvItems;
        if (res.Error.Length > 0)
        {
            DrvScanInfo.Text = Loc.F("A verificação falhou: {0}. Detalhes em C:\\ProgramData\\LimpaApp\\logs.", res.Error);
        }
        else if (_drvItems.Count == 0)
        {
            DrvScanInfo.Text = Loc.F("Análise concluída: {0} dispositivos verificados e nenhum driver pendente — tudo atualizado.", res.Devices);
        }
        else
        {
            DrvScanInfo.Text = _drvItems.Count == 1
                ? Loc.F("Análise concluída: {0} dispositivos verificados  ·  {1} item pode ser instalado", res.Devices, _drvItems.Count)
                : Loc.F("Análise concluída: {0} dispositivos verificados  ·  {1} itens podem ser instalados", res.Devices, _drvItems.Count);
        }
        UpdateDrvSelection();
        UpdateDrvEmpty();
        UpdateDrvFooter();
    }

    private void UpdateDrvEmpty()
    {
        DrvListEmpty.Visibility = _drvItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_drvItems.Count > 0) return;
        DrvListEmpty.Text = _drvScan == null
            ? Loc.T("Clique em “Verificar drivers” para analisar os drivers deste computador usando a biblioteca offline. Nada é baixado da internet: os pacotes já estão na sua biblioteca. Se faltar algum driver, use “Baixar da internet”.")
            : _drvScan.Error.Length > 0
                ? Loc.T("Não foi possível concluir a verificação. Tente novamente.")
                : Loc.T("Nenhum driver pendente — todos os dispositivos estão atualizados.");
    }

    private void UpdateDrvSelection()
    {
        int sel = _drvItems.Count(i => i.Selected);
        DrvSelLinks.Visibility = _drvItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnDrvInstall.IsEnabled = sel > 0 && !_busy;
        BtnDrvInstall.Content = sel > 0 ? Loc.F("Instalar selecionados ({0})", sel) : Loc.T("Instalar selecionados");
        DrvSelInfo.Text = _drvItems.Count == 0 ? "" : Loc.F("{0} de {1} selecionados  ·  drivers da biblioteca offline", sel, _drvItems.Count);
    }

    private void BtnDrvAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var it in _drvItems) it.Selected = true;
    }

    private void BtnDrvNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var it in _drvItems) it.Selected = false;
    }

    // ================= Drivers: instalacao =================

    private async void BtnDrvInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _drvLib == null) return;
        var selected = _drvItems.Where(i => i.Selected).ToList();
        if (selected.Count == 0) return;
        var lib = _drvLib;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = selected.Count == 1 ? Loc.T("Instalando 1 driver") : Loc.F("Instalando {0} drivers", selected.Count);
        BusyNote.Text = Loc.T("Cada driver é extraído do pacote offline e instalado com o pnputil do Windows. Ao final, os temporários são apagados; os pacotes .7z usados só são apagados quando a biblioteca foi baixada pelo LimpaApp. Não feche o LimpaApp durante o processo.");
        SetBusyStatus(Loc.T("Preparando a instalação..."));
        StartElapsed();
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var res = await DriverService.InstallAsync(lib, selected, prog);
            SetBusyStatus(Loc.T("Verificando novamente..."));
            var scan = await DriverService.ScanUpdatesAsync(lib, null);
            DriverCleanupResult? cleanup = null;
            if (res.Installed > 0)
            {
                SetBusyStatus(Loc.T("Limpando temporários e registros da instalação..."));
                cleanup = await Task.Run(() => DriverService.CleanupAfterLibraryInstall(lib, res));
                if (cleanup.PacksRemoved > 0)
                {
                    var lib2 = await Task.Run(() => DriverService.InspectLibrary(lib.Root));
                    ApplyLibrary(lib2);
                }
            }
            StopElapsed();
            if (scan.Error.Length == 0) ShowScanResult(scan);
            _busy = false;
            ShowDoneDriversInstall(res, scan, cleanup);
        }
        catch (Exception ex)
        {
            Logger.Log("drivers install: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo(Loc.T("Algo não saiu como esperado"), Loc.F("Ocorreu um erro durante a instalação: {0}", ex.Message));
        }
        finally
        {
            _ = LoadDevicesAsync();
        }
    }

    private void ShowDoneDriversInstall(DriverInstallResult res, DriverScanResult scan, DriverCleanupResult? cleanup)
    {
        ConfigureDoneDefaults();
        bool okAll = res.Failed == 0 && res.Installed > 0;
        DoneTitle.Text = okAll ? Loc.T("Drivers atualizados!") : res.Installed > 0 ? Loc.T("Instalação concluída com falhas") : Loc.T("Não foi possível instalar");
        DoneSubtitle.Text = okAll
            ? (res.Installed == 1 ? Loc.F("{0} driver foi instalado a partir da biblioteca offline.", res.Installed) : Loc.F("{0} drivers foram instalados a partir da biblioteca offline.", res.Installed))
            : (res.Installed == 1 ? Loc.F("{0} instalado  ·  {1} com falha.", res.Installed, res.Failed) : Loc.F("{0} instalados  ·  {1} com falha.", res.Installed, res.Failed));
        DoneStatsPanel.Visibility = Visibility.Visible;
        DoneRemoved.Text = res.Installed.ToString();
        DoneLbl1.Text = res.Installed == 1 ? Loc.T("instalado") : Loc.T("instalados");
        DoneFreed.Text = scan.Error.Length == 0 ? scan.Items.Count.ToString() : "—";
        DoneLbl2.Text = scan.Items.Count == 1 ? Loc.T("ainda pendente") : Loc.T("ainda pendentes");
        DoneFailed.Text = res.Failed.ToString();
        DoneLbl3.Text = res.Failed == 1 ? Loc.T("falha") : Loc.T("falhas");
        string note = "";
        if (res.Failures.Count > 0)
        {
            note = Loc.T("Falhas:") + " " + string.Join("; ", res.Failures.Take(3)) + (res.Failures.Count > 3 ? "…" : "") + "\n";
        }
        if (cleanup != null)
        {
            if (cleanup.PacksRemoved > 0)
            {
                note += (cleanup.PacksRemoved == 1
                    ? Loc.F("{0} pacote .7z usado foi removido da biblioteca ({1}).", cleanup.PacksRemoved, Fmt.Bytes(cleanup.PacksBytes))
                    : Loc.F("{0} pacotes .7z usados foram removidos da biblioteca ({1}).", cleanup.PacksRemoved, Fmt.Bytes(cleanup.PacksBytes))) + "\n";
            }
            if (cleanup.PacksKept > 0)
            {
                note += (cleanup.PacksKept == 1
                    ? Loc.F("{0} pacote .7z usado foi mantido na biblioteca para uso offline ({1}).", cleanup.PacksKept, Fmt.Bytes(cleanup.PacksKeptBytes))
                    : Loc.F("{0} pacotes .7z usados foram mantidos na biblioteca para uso offline ({1}).", cleanup.PacksKept, Fmt.Bytes(cleanup.PacksKeptBytes))) + "\n";
            }
            int left = res.InstalledPacks.Count - cleanup.PacksRemoved - cleanup.PacksKept;
            if (left > 0)
            {
                note += (left == 1
                    ? Loc.F("{0} pacote da biblioteca não pôde ser apagado{1}.", left, cleanup.PacksError.Length > 0 ? " (" + cleanup.PacksError + ")" : "")
                    : Loc.F("{0} pacotes da biblioteca não puderam ser apagados{1}.", left, cleanup.PacksError.Length > 0 ? " (" + cleanup.PacksError + ")" : "")) + "\n";
            }
            note += Loc.F("Temporários, índices e registros da instalação foram apagados ({0}).", Fmt.Bytes(cleanup.ProgramDataBytes)) + "\n";
            note += Loc.T("Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente.");
        }
        else
        {
            note += Loc.T("Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente.") + " " + Loc.T("Detalhes em C:\\ProgramData\\LimpaApp\\logs");
        }
        DoneQuarantine.Visibility = Visibility.Visible;
        DoneQuarantine.Text = note;
        BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        ShowOverlay(DoneCard);
    }

    private async void BtnDrvFromFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Escolha a pasta com os drivers — ela será apagada após a instalação") };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = Loc.T("Instalando drivers da pasta");
        BusyNote.Text = Loc.T("O Windows analisa todas as INF da pasta e subpastas e instala os drivers compatíveis com os dispositivos deste PC. Se tudo der certo, a pasta usada é apagada no final.");
        SetBusyStatus(Loc.T("Instalando drivers da pasta (pode demorar)..."));
        StartElapsed();
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var (ok, msg, infs) = await DriverService.InstallFolderAsync(folder, prog);
            DriverCleanupResult cleanup = new();
            if (ok)
            {
                SetBusyStatus(Loc.T("Apagando pacotes usados e registros temporários..."));
                cleanup = await DriverService.CleanupAfterFolderInstallAsync(folder, _drvLib?.Root ?? DriverService.LoadSavedLibrary()?.Root);
            }
            StopElapsed();
            _busy = false;
            if (ok)
            {
                string note = msg;
                if (cleanup.FolderRemoved && cleanup.FolderFiles > 0)
                    note += "\n" + (cleanup.FolderFiles == 1
                        ? Loc.F("Pacotes usados apagados: {0} arquivo ({1}) — pasta {2} removida.", cleanup.FolderFiles, Fmt.Bytes(cleanup.FolderBytes), cleanup.Folder)
                        : Loc.F("Pacotes usados apagados: {0} arquivos ({1}) — pasta {2} removida.", cleanup.FolderFiles, Fmt.Bytes(cleanup.FolderBytes), cleanup.Folder));
                else if (cleanup.FolderRemoved)
                    note += "\n" + Loc.T("A pasta de drivers não tinha mais arquivos.");
                else if (cleanup.FolderError.Length > 0)
                    note += "\n" + Loc.F("A pasta não foi apagada: {0}.", cleanup.FolderError);
                if (cleanup.TempLeftovers > 0 || cleanup.ProgramDataBytes > 0)
                    note += "\n" + Loc.F("Temporários, índices e registros da instalação foram apagados ({0}).", Fmt.Bytes(cleanup.ProgramDataBytes));
                ConfigureDoneDefaults();
                DoneTitle.Text = Loc.T("Pasta processada");
                DoneSubtitle.Text = cleanup.FolderRemoved
                    ? Loc.T("O Windows instalou os drivers compatíveis e os pacotes usados foram apagados.")
                    : Loc.T("O Windows instalou os drivers compatíveis encontrados na pasta.");
                DoneStatsPanel.Visibility = Visibility.Visible;
                DoneCol2.Visibility = Visibility.Collapsed;
                DoneCol3.Visibility = Visibility.Collapsed;
                DoneRemoved.Text = infs.ToString();
                DoneLbl1.Text = infs == 1 ? Loc.T("arquivo INF processado") : Loc.T("arquivos INF processados");
                DoneQuarantine.Visibility = Visibility.Visible;
                DoneQuarantine.Text = note;
                BtnDoneOpenQ.Visibility = Visibility.Collapsed;
                ShowOverlay(DoneCard);
                _ = LoadDevicesAsync();
            }
            else
            {
                ShowDoneInfo(Loc.T("Não foi possível instalar"), msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers folder: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo(Loc.T("Algo não saiu como esperado"), Loc.F("Ocorreu um erro durante a instalação: {0}", ex.Message));
        }
    }

    // ================= Drivers: online (Windows Update) =================

    private async void BtnDrvOnline_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = Loc.T("Buscando drivers na internet");
        BusyNote.Text = Loc.T("O LimpaApp consulta o Windows Update (Microsoft) e baixa somente os drivers que faltam para os dispositivos deste computador. Nada é baixado de sites de terceiros.");
        SetBusyStatus(Loc.T("Procurando drivers no Windows Update..."));
        StartElapsed();
        try
        {
            var search = await DriverService.SearchOnlineDriversAsync();
            if (search.Error.Length > 0)
            {
                StopElapsed();
                _busy = false;
                ShowDoneInfo(Loc.T("Não foi possível buscar drivers online"), search.Error);
                return;
            }
            if (search.Items.Count == 0)
            {
                SetBusyStatus(Loc.T("Apagando arquivos temporários..."));
                var cleanup = await Task.Run(() => DriverService.CleanupAfterOnlineInstall());
                StopElapsed();
                _busy = false;
                ShowDoneInfo(Loc.T("Nenhum driver pendente"), Loc.F("O Windows Update não tem drivers novos para este computador — os principais já estão instalados. Arquivos temporários apagados: {0}.", Fmt.Bytes(cleanup.DownloadCacheBytes + cleanup.ProgramDataBytes)));
                return;
            }
            BusyTitle.Text = search.Items.Count == 1 ? Loc.T("Baixando 1 driver do Windows Update") : Loc.F("Baixando {0} drivers do Windows Update", search.Items.Count);
            BusyNote.Text = Loc.T("Os drivers são baixados dos servidores da Microsoft e instalados pelo Windows. Ao final, o LimpaApp apaga os arquivos temporários do download e da instalação.");
            SetBusyStatus(Loc.T("Baixando e instalando os drivers..."));
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var res = await DriverService.InstallOnlineDriversAsync(prog);
            if (res.Installed > 0 || res.Failed > 0)
            {
                SetBusyStatus(Loc.T("Apagando arquivos temporários..."));
                var cleanup = await Task.Run(() => DriverService.CleanupAfterOnlineInstall());
                if (_drvLib != null)
                {
                    var scan = await DriverService.ScanUpdatesAsync(_drvLib, null);
                    if (scan.Error.Length == 0) ShowScanResult(scan);
                }
                StopElapsed();
                _busy = false;
                ShowDoneOnline(res, cleanup);
            }
            else
            {
                SetBusyStatus(Loc.T("Apagando arquivos temporários..."));
                await Task.Run(() => DriverService.CleanupAfterOnlineInstall());
                StopElapsed();
                _busy = false;
                ShowDoneInfo(Loc.T("Não foi possível baixar os drivers"), res.Error.Length > 0 ? res.Error : Loc.T("O Windows Update não concluiu o download dos drivers."));
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers online: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo(Loc.T("Algo não saiu como esperado"), Loc.F("Ocorreu um erro na busca online: {0}", ex.Message));
        }
        finally
        {
            _ = LoadDevicesAsync();
        }
    }

    private void ShowDoneOnline(OnlineDriverInstallResult res, DriverCleanupResult cleanup)
    {
        ConfigureDoneDefaults();
        bool okAll = res.Failed == 0 && res.Installed > 0;
        DoneTitle.Text = okAll ? Loc.T("Drivers online instalados!") : res.Installed > 0 ? Loc.T("Instalação online concluída com falhas") : Loc.T("Não foi possível instalar os drivers online");
        DoneSubtitle.Text = (res.Installed == 1 ? Loc.F("{0} driver baixado da internet e instalado", res.Installed) : Loc.F("{0} drivers baixados da internet e instalados", res.Installed)) + (res.Failed > 0 ? Loc.F("  ·  {0} com falha.", res.Failed) : ".");
        DoneStatsPanel.Visibility = Visibility.Visible;
        DoneRemoved.Text = res.Installed.ToString();
        DoneLbl1.Text = res.Installed == 1 ? Loc.T("instalado") : Loc.T("instalados");
        DoneFreed.Text = Fmt.Bytes(cleanup.DownloadCacheBytes + cleanup.ProgramDataBytes);
        DoneLbl2.Text = Loc.T("temporários apagados");
        DoneCol3.Visibility = Visibility.Collapsed;
        string note = "";
        if (res.Titles.Count > 0)
            note += Loc.T("Instalados:") + " " + string.Join("; ", res.Titles.Take(3)) + (res.Titles.Count > 3 ? "…" : "") + "\n";
        if (res.Failures.Count > 0)
            note += Loc.T("Falhas:") + " " + string.Join("; ", res.Failures.Take(3)) + (res.Failures.Count > 3 ? "…" : "") + "\n";
        note += Loc.F("Arquivos temporários do download apagados ({0}) e registros da execução removidos ({1}).", Fmt.Bytes(cleanup.DownloadCacheBytes), Fmt.Bytes(cleanup.ProgramDataBytes)) + "\n";
        note += res.RebootRequired
            ? Loc.T("Reinicie o computador para concluir a instalação dos drivers.")
            : Loc.T("Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente.");
        DoneQuarantine.Visibility = Visibility.Visible;
        DoneQuarantine.Text = note;
        BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        ShowOverlay(DoneCard);
    }

    private async void BtnDrvExport_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Escolha a pasta de destino do backup de drivers") };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = Loc.T("Exportando drivers do Windows");
        BusyNote.Text = Loc.T("O pnputil exporta para a pasta escolhida todos os pacotes de driver instalados neste PC (INF, SYS, CAT e DLL).");
        SetBusyStatus(Loc.T("Exportando drivers..."));
        StartElapsed();
        try
        {
            var (ok, count, msg) = await DriverService.ExportDriversAsync(folder, null);
            StopElapsed();
            _busy = false;
            if (ok)
            {
                ConfigureDoneDefaults();
                DoneTitle.Text = Loc.T("Backup de drivers concluído");
                DoneSubtitle.Text = Loc.T("Guarde esta pasta: em uma formatação, use “Instalar drivers de uma pasta” ou aponte o Windows para ela.");
                DoneStatsPanel.Visibility = Visibility.Visible;
                DoneCol2.Visibility = Visibility.Collapsed;
                DoneCol3.Visibility = Visibility.Collapsed;
                DoneRemoved.Text = count.ToString();
                DoneLbl1.Text = count == 1 ? Loc.T("pacote exportado") : Loc.T("pacotes exportados");
                DoneQuarantine.Visibility = Visibility.Visible;
                DoneQuarantine.Text = Loc.F("Destino: {0}", folder);
                BtnDoneOpenQ.Visibility = Visibility.Visible;
                BtnDoneOpenQ.Content = Loc.T("Abrir pasta");
                _lastQuarantine = folder;
                ShowOverlay(DoneCard);
            }
            else
            {
                ShowDoneInfo(Loc.T("Não foi possível exportar"), msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers export: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo(Loc.T("Algo não saiu como esperado"), Loc.F("Ocorreu um erro durante a exportação: {0}", ex.Message));
        }
    }
}
