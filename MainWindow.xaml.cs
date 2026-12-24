using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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

    private const string BusyNoteUninstall = "Não feche o LimpaApp enquanto o desinstalador do programa estiver em execução. A limpeza usa quarentena: arquivos e registro removidos podem ser restaurados.";

    public MainWindow()
    {
        InitializeComponent();
        LstApps.ItemsSource = _view;
        SourceInitialized += (_, _) => NativeMethods.ApplyWindowStyle(this);
        StateChanged += (_, _) => BtnMax.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        Loaded += async (_, _) => await InitAsync();
        _ = Task.Run(DriverService.CleanTempLeftovers);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (BusyCard.Visibility == Visibility.Visible) { e.Cancel = true; return; }
        base.OnClosing(e);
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
            SubTitle.Text = "Não foi possível carregar a lista de programas.";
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
        LstEmpty.Text = _loading ? "Carregando programas instalados…" : "Nenhum programa encontrado.";
        LstEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateStats();
    }

    private void UpdateStats()
    {
        if (_loading) return;
        long total = _all.Sum(a => a.SizeBytes);
        int known = _all.Count(a => a.SizeBytes > 0);
        SubTitle.Text = $"{_all.Count} {(_all.Count == 1 ? "programa instalado" : "programas instalados")}  ·  {Fmt.Bytes(total)} nos tamanhos conhecidos";
        FooterStats.Text = $"Tudo pronto  ·  {_all.Count} programas  ·  {known} com tamanho conhecido";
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
        meta.Add(string.IsNullOrWhiteSpace(app.Publisher) ? "Fabricante não informado" : app.Publisher.Trim());
        if (!string.IsNullOrWhiteSpace(app.Version)) meta.Add("Versão " + app.Version.Trim());
        DMeta.Text = string.Join("  ·  ", meta);
        DScope.Text = app.ScopeText + (app.IsMsi ? "  ·  Instalador MSI" : "");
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

    private void BtnMin_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMax_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (BusyCard.Visibility == Visibility.Visible) return;
        Close();
    }

    // ================= Overlays =================

    private void ShowOverlay(FrameworkElement? card)
    {
        BusyCard.Visibility = Visibility.Collapsed;
        ReviewCard.Visibility = Visibility.Collapsed;
        DoneCard.Visibility = Visibility.Collapsed;
        TempCard.Visibility = Visibility.Collapsed;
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
        ShowOverlay(null);
        _busy = false;
        UpdateDrvSelection();
    }

    private void SetBusyStatus(string s) => BusyStatus.Text = s;

    private void StartElapsed()
    {
        _busyStart = DateTime.Now;
        BusyElapsed.Text = "Tempo: 00:00";
        if (_elapsed == null)
        {
            _elapsed = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _elapsed.Tick += (_, _) =>
            {
                var t = DateTime.Now - _busyStart;
                BusyElapsed.Text = $"Tempo: {(int)t.TotalMinutes:00}:{t.Seconds:00}";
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
        BusyNote.Text = BusyNoteUninstall;
        BusyTitle.Text = (deep ? "Removendo " : "Desinstalando ") + app.Name;
        SetBusyStatus(deep ? "Preparando a limpeza profunda..." : "Iniciando o desinstalador...");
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

                SetBusyStatus("Encerrando processos relacionados...");
                int killed = await Task.Run(() => UninstallService.KillRelatedProcesses(app));
                Logger.Log($"processos encerrados: {killed}");

                SetBusyStatus("Executando o desinstalador do programa (modo silencioso)...");
                int exit = await UninstallService.RunUninstallerAsync(app, silent: true, s => Logger.Log("desinstalador: " + s));
                Logger.Log($"desinstalador (silencioso) finalizou com codigo {exit}");
                await Task.Delay(1500);

                SetBusyStatus("Procurando sobras (arquivos, registro, serviços, tarefas e temporários)...");
                var leftovers = await Task.Run(() => LeftoverScanner.Scan(app));
                await ReloadListAsync();
                StopElapsed();

                if (leftovers.Count == 0) ShowDone(app, null);
                else ShowReview(app, leftovers);
            }
            else
            {
                SetBusyStatus("Aguardando o desinstalador do programa...");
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
            ShowDone(app, null, "Ocorreu um erro durante o processo: " + ex.Message);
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
        ReviewTitle.Text = "Revisar sobras de " + app.Name;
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
        ReviewSummary.Text = $"{sel} de {_currentLeftovers.Count} selecionados  ·  {Fmt.Bytes(bytes)}";
        BtnReviewApply.IsEnabled = sel > 0;
        BtnReviewApply.Content = sel > 0 ? $"Remover selecionados ({sel})" : "Remover selecionados";
        ReviewFooterInfo.Text = sel == 0
            ? "Nada selecionado — nenhum item será removido."
            : "Os itens selecionados vão para a quarentena (arquivos) ou são exportados antes da exclusão (registro, serviços e tarefas).";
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
        BusyNote.Text = BusyNoteUninstall;
        BusyTitle.Text = "Limpando sobras";
        SetBusyStatus("Removendo itens selecionados...");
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
            ShowDone(app, null, "Ocorreu um erro durante a limpeza: " + ex.Message);
        }
    }

    // ================= Concluido =================

    private void ConfigureDoneDefaults()
    {
        DoneLbl1.Text = "itens removidos";
        DoneLbl2.Text = "espaço liberado";
        DoneLbl3.Text = "não removidos";
        DoneCol2.Visibility = Visibility.Visible;
        DoneCol3.Visibility = Visibility.Visible;
        DoneFailed.Foreground = (Brush)FindResource("Warn");
        BtnDoneOpenQ.Content = "Abrir quarentena";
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
            DoneTitle.Text = "Algo não saiu como esperado";
            DoneSubtitle.Text = error;
            DoneStatsPanel.Visibility = Visibility.Collapsed;
            DoneQuarantine.Visibility = Visibility.Collapsed;
            BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        }
        else if (res == null)
        {
            DoneTitle.Text = "Desinstalação concluída";
            DoneSubtitle.Text = $"{app.Name} foi desinstalado. Nenhuma sobra relacionada foi encontrada.";
            DoneStatsPanel.Visibility = Visibility.Collapsed;
            DoneQuarantine.Visibility = Visibility.Collapsed;
            BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        }
        else
        {
            DoneTitle.Text = "Tudo limpo!";
            DoneSubtitle.Text = $"{app.Name} foi desinstalado e as sobras selecionadas foram tratadas.";
            DoneStatsPanel.Visibility = Visibility.Visible;
            DoneRemoved.Text = res.Removed.ToString();
            DoneFreed.Text = Fmt.Bytes(res.FreedBytes);
            DoneFailed.Text = res.Failed.ToString();
            DoneQuarantine.Visibility = Visibility.Visible;
            DoneQuarantine.Text = "Quarentena: " + res.QuarantineDir + (res.Failed > 0 ? $"\n{res.Failed} item(ns) não puderam ser removidos. Detalhes em C:\\ProgramData\\LimpaApp\\logs" : "");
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
        TempStatus.Text = "Analisando arquivos temporários e Lixeira...";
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
        BtnTempClean.Content = "Limpar agora";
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
                TempSummaryLeft.Text = $"{scan.Entries.Count} itens  ·  {dirs} pastas e {files} arquivos";
                TempSummaryRight.Text = Fmt.Bytes(scan.TotalBytes);
            }
            TempBinBox.Visibility = Visibility.Visible;
            ChkBin.IsEnabled = hasBin;
            ChkBin.IsChecked = hasBin;
            TempBinInfo.Text = hasBin
                ? $"{scan.RecycleBinItems} {(scan.RecycleBinItems == 1 ? "item" : "itens")}  ·  {Fmt.Bytes(scan.RecycleBinBytes)}"
                : "A Lixeira já está vazia";
            if (!hasTemp && !hasBin)
            {
                TempStatus.Text = "Nada para limpar — as pastas temporárias e a Lixeira já estão vazias.";
                BtnTempCancel.Visibility = Visibility.Collapsed;
                BtnTempClean.Content = "Concluir";
                BtnTempClean.IsEnabled = true;
                _tempDone = true;
                return;
            }
            TempStatus.Text = hasTemp && hasBin
                ? "Foram encontrados arquivos temporários e itens na Lixeira que podem ser removidos:"
                : hasTemp
                    ? "Foram encontrados arquivos e pastas temporários que podem ser removidos com segurança:"
                    : "A Lixeira contém itens que serão apagados em definitivo:";
            BtnTempClean.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Logger.Log("temp scan: " + ex.Message);
            TempStatus.Text = "Não foi possível analisar os arquivos temporários: " + ex.Message;
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = "Concluir";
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
        TempStatus.Text = "Limpando...";
        try
        {
            var prog = new Progress<string>(s => TempStatus.Text = s);
            var res = await TempCleaner.CleanAsync(_tempScan.Entries, doBin, prog);
            _tempDone = true;
            TempStatus.Text = "Limpeza concluída.";
            ChkBin.Visibility = Visibility.Collapsed;
            TempBinBox.Visibility = doBin ? Visibility.Visible : Visibility.Collapsed;
            if (doBin)
            {
                TempBinInfo.Text = res.RecycleBinEmptied
                    ? $"Lixeira esvaziada  ·  {res.RecycleBinItems} {(res.RecycleBinItems == 1 ? "item" : "itens")}  ·  {Fmt.Bytes(res.RecycleBinBytes)}"
                    : "Não foi possível esvaziar a Lixeira (itens em uso ou permissão negada)";
            }
            if (_tempScan.Entries.Count > 0)
            {
                long tempFreed = res.FreedBytes - (res.RecycleBinEmptied ? res.RecycleBinBytes : 0);
                TempSummaryBox.Visibility = Visibility.Visible;
                TempSummaryLeft.Text = $"{res.Deleted} itens temporários removidos" + (res.Skipped > 0 ? $"  ·  {res.Skipped} em uso ignorados" : "");
                TempSummaryRight.Text = Fmt.Bytes(tempFreed) + " liberados";
            }
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = "Concluir";
            BtnTempClean.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Logger.Log("temp clean: " + ex.Message);
            TempStatus.Text = "Erro ao limpar: " + ex.Message;
            BtnTempCancel.Visibility = Visibility.Collapsed;
            BtnTempClean.Content = "Concluir";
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
            DrvLibInfo.Text = "Não foi possível procurar a biblioteca de drivers: " + ex.Message;
        }
    }

    private void UpdateDrvSubTitle()
    {
        if (_drvLib == null) DrvSubTitle.Text = "Biblioteca offline não encontrada  ·  use “Baixar biblioteca completa…” ou “Baixar da internet”";
        else DrvSubTitle.Text = $"{_drvLib.PackCount} pacotes offline na biblioteca  ·  verifique e instale drivers sem baixar nada";
    }

    private void ApplyLibrary(DriverLibrary? lib)
    {
        _drvLib = lib;
        DrvCats.Children.Clear();
        if (lib == null)
        {
            DrvLibInfo.Text = "Nenhuma biblioteca de drivers offline encontrada. Escolha a pasta que contém o SDI e a pasta drivers (ex.: DRIVERS OFFLINE) — use “Baixar biblioteca completa…” para guardar todos os drivers numa pasta sua, ou “Baixar da internet” para procurar os drivers no Windows Update.";
            DrvLibPath.Text = "";
            BtnDrvScan.IsEnabled = false;
        }
        else
        {
            DriverService.SaveLibrary(lib.Root);
            DrvLibInfo.Text = $"{lib.PackCount} {(lib.PackCount == 1 ? "pacote de drivers" : "pacotes de drivers")}  ·  {Fmt.Bytes(lib.TotalBytes)}";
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
            FooterStats.Text = "Drivers  ·  biblioteca offline não encontrada";
            return;
        }
        string extra = _drvScan == null
            ? "verificação ainda não realizada"
            : _drvItems.Count == 0
                ? "nenhum driver pendente"
                : $"{_drvItems.Count} {(_drvItems.Count == 1 ? "item pendente" : "itens pendentes")}";
        FooterStats.Text = $"Drivers  ·  biblioteca com {_drvLib.PackCount} pacotes ({Fmt.Bytes(_drvLib.TotalBytes)})  ·  {extra}";
    }

    private async void BtnDrvPick_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha a pasta da biblioteca offline (contém SDI_x64_R*.exe e a pasta drivers)" };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        DrvLibInfo.Text = "Verificando a pasta escolhida…";
        var lib = await Task.Run(() => DriverService.InspectOrFind(folder));
        if (lib == null)
        {
            UpdateDrvSubTitle();
            if (_drvLib != null)
            {
                ApplyLibrary(_drvLib);
                DrvLibInfo.Text = "A pasta escolhida não contém uma biblioteca do SDI (SDI_x64_R*.exe + pasta drivers com pacotes DP_*.7z). Mantendo a biblioteca anterior.";
                DrvLibPath.Text = _drvLib.Root;
            }
            else
            {
                DrvLibInfo.Text = "A pasta escolhida não contém uma biblioteca do SDI (SDI_x64_R*.exe + pasta drivers com pacotes DP_*.7z).";
            }
            return;
        }
        if (_drvLib == null || !string.Equals(_drvLib.Root, lib.Root, StringComparison.OrdinalIgnoreCase))
        {
            _drvScan = null;
            UnhookDrvItems();
            _drvItems = new List<DriverUpdateItem>();
            DrvList.ItemsSource = null;
            DrvScanInfo.Text = "Biblioteca alterada. Clique em Verificar drivers para analisar este computador.";
            UpdateDrvSelection();
            UpdateDrvEmpty();
        }
        ApplyLibrary(lib);
    }

    private async void BtnDrvDownloadAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha uma pasta vazia (ou uma biblioteca existente) para guardar os drivers" };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        var confirm = MessageBox.Show(this,
            "Baixar a biblioteca completa de drivers do SDI?\n\n" +
            "• São cerca de 50 GB de pacotes de drivers (todos os que o SDI oferece).\n" +
            "• O download é feito pelo torrent oficial do SDI, em segundo plano.\n" +
            "• Pode levar horas, dependendo da sua internet.\n" +
            "• Destino: " + folder + "\n\n" +
            "Depois de baixada, use “Verificar drivers” nessa pasta para instalar offline, mesmo sem internet. Deseja continuar?",
            "Baixar biblioteca completa", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        _busy = true;
        _drvDlCancel = new CancellationTokenSource();
        ShowOverlay(BusyCard);
        BtnBusyCancel.Visibility = Visibility.Visible;
        BtnBusyCancel.Content = "Cancelar download";
        BusyTitle.Text = "Baixando biblioteca de drivers";
        BusyNote.Text = "O SDI está baixando os pacotes em segundo plano para a pasta escolhida. Não feche o LimpaApp. Se cancelar, os pacotes parciais baixados são apagados.";
        SetBusyStatus("Preparando o download...");
        StartElapsed();
        try
        {
            var prog = new Progress<DriverDownloadProgress>(p => SetBusyStatus(p.Status));
            var res = await DriverService.DownloadLibraryAsync(folder, _drvLib?.Root, prog, _drvDlCancel.Token);
            StopElapsed();
            _busy = false;
            BtnBusyCancel.Visibility = Visibility.Collapsed;
            if (res.Canceled)
            {
                ShowDoneInfo("Download cancelado", "O download da biblioteca foi interrompido e os pacotes parciais foram apagados. Nenhum driver foi instalado ou alterado neste computador.");
                return;
            }
            if (!res.Ok)
            {
                ShowDoneInfo("Não foi possível baixar a biblioteca", res.Error);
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
                        DrvScanInfo.Text = "Biblioteca alterada. Clique em Verificar drivers para analisar este computador.";
                        UpdateDrvSelection();
                        UpdateDrvEmpty();
                    }
                    ApplyLibrary(lib);
                }
            }
            if (res.NothingToDo)
            {
                ShowDoneInfo("Biblioteca já atualizada", $"Todos os pacotes disponíveis já estão na pasta {res.Folder} ({res.LibraryPacks} pacotes, {Fmt.Bytes(res.LibraryBytes)}). Nada foi baixado.");
                return;
            }
            ConfigureDoneDefaults();
            DoneTitle.Text = "Biblioteca de drivers guardada!";
            DoneSubtitle.Text = "Os pacotes de drivers foram baixados e guardados para instalação offline.";
            DoneStatsPanel.Visibility = Visibility.Visible;
            DoneRemoved.Text = res.PacksAdded.ToString();
            DoneLbl1.Text = res.PacksAdded == 1 ? "pacote baixado" : "pacotes baixados";
            DoneFreed.Text = Fmt.Bytes(res.DownloadedBytes);
            DoneLbl2.Text = "baixados da internet";
            DoneFailed.Foreground = (Brush)FindResource("Accent");
            DoneFailed.Text = res.LibraryPacks.ToString();
            DoneLbl3.Text = res.LibraryPacks == 1 ? "pacote na biblioteca" : "pacotes na biblioteca";
            DoneQuarantine.Visibility = Visibility.Visible;
            DoneQuarantine.Text = "Pasta: " + res.Folder + $"  ·  biblioteca com {Fmt.Bytes(res.LibraryBytes)}"
                + (res.PacksRemoved > 0 ? $"\n{res.PacksRemoved} pacote(s) antigo(s) foram substituídos por versões mais novas." : "")
                + "\nPara instalar offline neste ou em outros PCs, use “Verificar drivers” com esta biblioteca.";
            BtnDoneOpenQ.Visibility = Visibility.Visible;
            BtnDoneOpenQ.Content = "Abrir pasta";
            _lastQuarantine = res.Folder;
            ShowOverlay(DoneCard);
        }
        catch (Exception ex)
        {
            Logger.Log("drivers download: " + ex);
            StopElapsed();
            _busy = false;
            BtnBusyCancel.Visibility = Visibility.Collapsed;
            ShowDoneInfo("Algo não saiu como esperado", "Ocorreu um erro ao baixar a biblioteca: " + ex.Message);
        }
        finally
        {
            _drvDlCancel?.Dispose();
            _drvDlCancel = null;
        }
    }

    private void BtnBusyCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_drvDlCancel == null) return;
        SetBusyStatus("Cancelando o download e apagando os pacotes parciais...");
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
            DrvDevInfo.Text = "Verificando dispositivos…";
            DrvDevOk.Visibility = Visibility.Collapsed;
            var info = await Task.Run(() => DriverService.GetDevices());
            DrvProblems.ItemsSource = info.Problems;
            int prob = info.Problems.Count;
            if (info.Error.Length > 0)
            {
                DrvDevInfo.Text = "Não foi possível verificar os dispositivos (" + info.Error + ").";
                return;
            }
            DrvDevInfo.Text = $"{info.TotalDevices} {(info.TotalDevices == 1 ? "dispositivo encontrado" : "dispositivos encontrados")} no Windows" + (prob > 0 ? $"  ·  {prob} com problema" : "");
            DrvDevOk.Visibility = prob == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Logger.Log("drivers devices: " + ex.Message);
            DrvDevInfo.Text = "Não foi possível verificar os dispositivos: " + ex.Message;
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
        BusyTitle.Text = "Verificando drivers";
        BusyNote.Text = "A análise usa o SDI em modo silencioso sobre a sua biblioteca offline. Nada é baixado da internet nem instalado nesta etapa.";
        SetBusyStatus("Preparando a análise...");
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
            DrvScanInfo.Text = "A verificação falhou: " + res.Error + ". Detalhes em C:\\ProgramData\\LimpaApp\\logs.";
        }
        else if (_drvItems.Count == 0)
        {
            DrvScanInfo.Text = $"Análise concluída: {res.Devices} dispositivos verificados e nenhum driver pendente — tudo atualizado.";
        }
        else
        {
            DrvScanInfo.Text = $"Análise concluída: {res.Devices} dispositivos verificados  ·  {_drvItems.Count} {(_drvItems.Count == 1 ? "item pode ser instalado" : "itens podem ser instalados")}";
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
            ? "Clique em “Verificar drivers” para analisar os drivers deste computador usando a biblioteca offline.\n\nNada é baixado da internet: os pacotes já estão na sua biblioteca. Se faltar algum driver, use “Baixar da internet”."
            : _drvScan.Error.Length > 0
                ? "Não foi possível concluir a verificação. Tente novamente."
                : "Nenhum driver pendente — todos os dispositivos estão atualizados.";
    }

    private void UpdateDrvSelection()
    {
        int sel = _drvItems.Count(i => i.Selected);
        DrvSelLinks.Visibility = _drvItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnDrvInstall.IsEnabled = sel > 0 && !_busy;
        BtnDrvInstall.Content = sel > 0 ? $"Instalar selecionados ({sel})" : "Instalar selecionados";
        DrvSelInfo.Text = _drvItems.Count == 0 ? "" : $"{sel} de {_drvItems.Count} selecionados  ·  drivers da biblioteca offline";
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
        BusyTitle.Text = selected.Count == 1 ? "Instalando 1 driver" : $"Instalando {selected.Count} drivers";
        BusyNote.Text = "Cada driver é extraído do pacote offline e instalado com o pnputil do Windows. Ao final, os temporários são apagados; os pacotes .7z usados só são apagados quando a biblioteca foi baixada pelo LimpaApp. Não feche o LimpaApp durante o processo.";
        SetBusyStatus("Preparando a instalação...");
        StartElapsed();
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var res = await DriverService.InstallAsync(lib, selected, prog);
            SetBusyStatus("Verificando novamente...");
            var scan = await DriverService.ScanUpdatesAsync(lib, null);
            DriverCleanupResult? cleanup = null;
            if (res.Installed > 0)
            {
                SetBusyStatus("Limpando temporários e registros da instalação...");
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
            ShowDoneInfo("Algo não saiu como esperado", "Ocorreu um erro durante a instalação: " + ex.Message);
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
        DoneTitle.Text = okAll ? "Drivers atualizados!" : res.Installed > 0 ? "Instalação concluída com falhas" : "Não foi possível instalar";
        DoneSubtitle.Text = okAll
            ? $"{res.Installed} {(res.Installed == 1 ? "driver foi instalado" : "drivers foram instalados")} a partir da biblioteca offline."
            : $"{res.Installed} {((res.Installed == 1) ? "instalado" : "instalados")}  ·  {res.Failed} com falha.";
        DoneStatsPanel.Visibility = Visibility.Visible;
        DoneRemoved.Text = res.Installed.ToString();
        DoneLbl1.Text = res.Installed == 1 ? "instalado" : "instalados";
        DoneFreed.Text = scan.Error.Length == 0 ? scan.Items.Count.ToString() : "—";
        DoneLbl2.Text = scan.Items.Count == 1 ? "ainda pendente" : "ainda pendentes";
        DoneFailed.Text = res.Failed.ToString();
        DoneLbl3.Text = res.Failed == 1 ? "falha" : "falhas";
        string note = "";
        if (res.Failures.Count > 0)
        {
            note = "Falhas: " + string.Join("; ", res.Failures.Take(3)) + (res.Failures.Count > 3 ? "…" : "") + "\n";
        }
        if (cleanup != null)
        {
            if (cleanup.PacksRemoved > 0)
            {
                note += $"{cleanup.PacksRemoved} {(cleanup.PacksRemoved == 1 ? "pacote .7z usado foi removido" : "pacotes .7z usados foram removidos")} da biblioteca ({Fmt.Bytes(cleanup.PacksBytes)}).\n";
            }
            if (cleanup.PacksKept > 0)
            {
                note += $"{cleanup.PacksKept} {(cleanup.PacksKept == 1 ? "pacote .7z usado foi mantido" : "pacotes .7z usados foram mantidos")} na biblioteca para uso offline ({Fmt.Bytes(cleanup.PacksKeptBytes)}).\n";
            }
            int left = res.InstalledPacks.Count - cleanup.PacksRemoved - cleanup.PacksKept;
            if (left > 0)
            {
                note += $"{left} {(left == 1 ? "pacote da biblioteca não pôde ser apagado" : "pacotes da biblioteca não puderam ser apagados")}{(cleanup.PacksError.Length > 0 ? " (" + cleanup.PacksError + ")" : "")}.\n";
            }
            note += $"Temporários, índices e registros da instalação foram apagados ({Fmt.Bytes(cleanup.ProgramDataBytes)}).\n";
            note += "Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente.";
        }
        else
        {
            note += "Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente. Detalhes em C:\\ProgramData\\LimpaApp\\logs";
        }
        DoneQuarantine.Visibility = Visibility.Visible;
        DoneQuarantine.Text = note;
        BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        ShowOverlay(DoneCard);
    }

    private async void BtnDrvFromFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha a pasta com os drivers — ela será apagada após a instalação" };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = "Instalando drivers da pasta";
        BusyNote.Text = "O Windows analisa todas as INF da pasta e subpastas e instala os drivers compatíveis com os dispositivos deste PC. Se tudo der certo, a pasta usada é apagada no final.";
        SetBusyStatus("Instalando drivers da pasta (pode demorar)...");
        StartElapsed();
        try
        {
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var (ok, msg, infs) = await DriverService.InstallFolderAsync(folder, prog);
            DriverCleanupResult cleanup = new();
            if (ok)
            {
                SetBusyStatus("Apagando pacotes usados e registros temporários...");
                cleanup = await DriverService.CleanupAfterFolderInstallAsync(folder, _drvLib?.Root ?? DriverService.LoadSavedLibrary()?.Root);
            }
            StopElapsed();
            _busy = false;
            if (ok)
            {
                string note = msg;
                if (cleanup.FolderRemoved && cleanup.FolderFiles > 0)
                    note += $"\nPacotes usados apagados: {cleanup.FolderFiles} {(cleanup.FolderFiles == 1 ? "arquivo" : "arquivos")} ({Fmt.Bytes(cleanup.FolderBytes)}) — pasta {cleanup.Folder} removida.";
                else if (cleanup.FolderRemoved)
                    note += "\nA pasta de drivers não tinha mais arquivos.";
                else if (cleanup.FolderError.Length > 0)
                    note += "\nA pasta não foi apagada: " + cleanup.FolderError + ".";
                if (cleanup.TempLeftovers > 0 || cleanup.ProgramDataBytes > 0)
                    note += $"\nTemporários, índices e registros da instalação foram apagados ({Fmt.Bytes(cleanup.ProgramDataBytes)}).";
                ConfigureDoneDefaults();
                DoneTitle.Text = "Pasta processada";
                DoneSubtitle.Text = cleanup.FolderRemoved
                    ? "O Windows instalou os drivers compatíveis e os pacotes usados foram apagados."
                    : "O Windows instalou os drivers compatíveis encontrados na pasta.";
                DoneStatsPanel.Visibility = Visibility.Visible;
                DoneCol2.Visibility = Visibility.Collapsed;
                DoneCol3.Visibility = Visibility.Collapsed;
                DoneRemoved.Text = infs.ToString();
                DoneLbl1.Text = infs == 1 ? "arquivo INF processado" : "arquivos INF processados";
                DoneQuarantine.Visibility = Visibility.Visible;
                DoneQuarantine.Text = note;
                BtnDoneOpenQ.Visibility = Visibility.Collapsed;
                ShowOverlay(DoneCard);
                _ = LoadDevicesAsync();
            }
            else
            {
                ShowDoneInfo("Não foi possível instalar", msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers folder: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo("Algo não saiu como esperado", "Ocorreu um erro durante a instalação: " + ex.Message);
        }
    }

    // ================= Drivers: online (Windows Update) =================

    private async void BtnDrvOnline_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = "Buscando drivers na internet";
        BusyNote.Text = "O LimpaApp consulta o Windows Update (Microsoft) e baixa somente os drivers que faltam para os dispositivos deste computador. Nada é baixado de sites de terceiros.";
        SetBusyStatus("Procurando drivers no Windows Update...");
        StartElapsed();
        try
        {
            var search = await DriverService.SearchOnlineDriversAsync();
            if (search.Error.Length > 0)
            {
                StopElapsed();
                _busy = false;
                ShowDoneInfo("Não foi possível buscar drivers online", search.Error);
                return;
            }
            if (search.Items.Count == 0)
            {
                SetBusyStatus("Apagando arquivos temporários...");
                var cleanup = await Task.Run(() => DriverService.CleanupAfterOnlineInstall());
                StopElapsed();
                _busy = false;
                ShowDoneInfo("Nenhum driver pendente", "O Windows Update não tem drivers novos para este computador — os principais já estão instalados. Arquivos temporários apagados: " + Fmt.Bytes(cleanup.DownloadCacheBytes + cleanup.ProgramDataBytes) + ".");
                return;
            }
            BusyTitle.Text = search.Items.Count == 1 ? "Baixando 1 driver do Windows Update" : $"Baixando {search.Items.Count} drivers do Windows Update";
            BusyNote.Text = "Os drivers são baixados dos servidores da Microsoft e instalados pelo Windows. Ao final, o LimpaApp apaga os arquivos temporários do download e da instalação.";
            SetBusyStatus("Baixando e instalando os drivers...");
            var prog = new Progress<string>(s => SetBusyStatus(s));
            var res = await DriverService.InstallOnlineDriversAsync(prog);
            if (res.Installed > 0 || res.Failed > 0)
            {
                SetBusyStatus("Apagando arquivos temporários...");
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
                SetBusyStatus("Apagando arquivos temporários...");
                await Task.Run(() => DriverService.CleanupAfterOnlineInstall());
                StopElapsed();
                _busy = false;
                ShowDoneInfo("Não foi possível baixar os drivers", res.Error.Length > 0 ? res.Error : "O Windows Update não concluiu o download dos drivers.");
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers online: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo("Algo não saiu como esperado", "Ocorreu um erro na busca online: " + ex.Message);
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
        DoneTitle.Text = okAll ? "Drivers online instalados!" : res.Installed > 0 ? "Instalação online concluída com falhas" : "Não foi possível instalar os drivers online";
        DoneSubtitle.Text = $"{res.Installed} {(res.Installed == 1 ? "driver baixado da internet e instalado" : "drivers baixados da internet e instalados")}" + (res.Failed > 0 ? $"  ·  {res.Failed} com falha." : ".");
        DoneStatsPanel.Visibility = Visibility.Visible;
        DoneRemoved.Text = res.Installed.ToString();
        DoneLbl1.Text = res.Installed == 1 ? "instalado" : "instalados";
        DoneFreed.Text = Fmt.Bytes(cleanup.DownloadCacheBytes + cleanup.ProgramDataBytes);
        DoneLbl2.Text = "temporários apagados";
        DoneCol3.Visibility = Visibility.Collapsed;
        string note = "";
        if (res.Titles.Count > 0)
            note += "Instalados: " + string.Join("; ", res.Titles.Take(3)) + (res.Titles.Count > 3 ? "…" : "") + "\n";
        if (res.Failures.Count > 0)
            note += "Falhas: " + string.Join("; ", res.Failures.Take(3)) + (res.Failures.Count > 3 ? "…" : "") + "\n";
        note += $"Arquivos temporários do download apagados ({Fmt.Bytes(cleanup.DownloadCacheBytes)}) e registros da execução removidos ({Fmt.Bytes(cleanup.ProgramDataBytes)}).\n";
        note += res.RebootRequired
            ? "Reinicie o computador para concluir a instalação dos drivers."
            : "Se algum dispositivo continuar com problema, reinicie o computador e verifique novamente.";
        DoneQuarantine.Visibility = Visibility.Visible;
        DoneQuarantine.Text = note;
        BtnDoneOpenQ.Visibility = Visibility.Collapsed;
        ShowOverlay(DoneCard);
    }

    private async void BtnDrvExport_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha a pasta de destino do backup de drivers" };
        if (dlg.ShowDialog(this) != true) return;
        string folder = dlg.FolderName;
        _busy = true;
        ShowOverlay(BusyCard);
        BusyTitle.Text = "Exportando drivers do Windows";
        BusyNote.Text = "O pnputil exporta para a pasta escolhida todos os pacotes de driver instalados neste PC (INF, SYS, CAT e DLL).";
        SetBusyStatus("Exportando drivers...");
        StartElapsed();
        try
        {
            var (ok, count, msg) = await DriverService.ExportDriversAsync(folder, null);
            StopElapsed();
            _busy = false;
            if (ok)
            {
                ConfigureDoneDefaults();
                DoneTitle.Text = "Backup de drivers concluído";
                DoneSubtitle.Text = "Guarde esta pasta: em uma formatação, use “Instalar drivers de uma pasta” ou aponte o Windows para ela.";
                DoneStatsPanel.Visibility = Visibility.Visible;
                DoneCol2.Visibility = Visibility.Collapsed;
                DoneCol3.Visibility = Visibility.Collapsed;
                DoneRemoved.Text = count.ToString();
                DoneLbl1.Text = count == 1 ? "pacote exportado" : "pacotes exportados";
                DoneQuarantine.Visibility = Visibility.Visible;
                DoneQuarantine.Text = "Destino: " + folder;
                BtnDoneOpenQ.Visibility = Visibility.Visible;
                BtnDoneOpenQ.Content = "Abrir pasta";
                _lastQuarantine = folder;
                ShowOverlay(DoneCard);
            }
            else
            {
                ShowDoneInfo("Não foi possível exportar", msg);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("drivers export: " + ex);
            StopElapsed();
            _busy = false;
            ShowDoneInfo("Algo não saiu como esperado", "Ocorreu um erro durante a exportação: " + ex.Message);
        }
    }
}
