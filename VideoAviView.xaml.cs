using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OrgaLanceur.Services;

namespace OrgaLanceur;

public sealed class VideoItem : INotifyPropertyChanged
{
    private string _status = "⏳ En attente";
    private Brush _statusBg = new SolidColorBrush(Color.FromArgb(170, 27, 36, 52));
    private Brush _statusBorder = new SolidColorBrush(Color.FromArgb(140, 72, 92, 128));
    private Brush _statusFg = new SolidColorBrush(Color.FromRgb(198, 210, 230));

    public string Path { get; init; } = "";
    public string? OutputPath { get; set; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Format => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

    public string Size
    {
        get
        {
            try
            {
                var n = new FileInfo(Path).Length;
                return n >= 1_000_000_000 ? $"{n / 1_000_000_000d:0.0} Go" : $"{n / 1_000_000d:0.0} Mo";
            }
            catch { return "—"; }
        }
    }

    public string Status
    {
        get => _status;
        private set { _status = value; OnPropertyChanged(); }
    }

    public Brush StatusBg
    {
        get => _statusBg;
        private set { _statusBg = value; OnPropertyChanged(); }
    }

    public Brush StatusBorder
    {
        get => _statusBorder;
        private set { _statusBorder = value; OnPropertyChanged(); }
    }

    public Brush StatusFg
    {
        get => _statusFg;
        private set { _statusFg = value; OnPropertyChanged(); }
    }

    public void SetState(string text, string bgHex, string borderHex, string fgHex)
    {
        Status = text;
        StatusBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
        StatusBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex));
        StatusFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
    }

    public void ResetToPending() => SetState("⏳ En attente", "#AA1B2434", "#8C485C80", "#C6D2E6");
    public void SetRunning(string label) => SetState(label, "#B8241F45", "#CC7C6CFF", "#DCD6FF");
    public void SetSuccess(string label) => SetState(label, "#B8143328", "#CC2E8B64", "#6EE7B7");
    public void SetWarning(string label) => SetState(label, "#B8362A14", "#CCB78328", "#FCD34D");
    public void SetError(string label) => SetState(label, "#B8381820", "#CCB9384F", "#FCA5A5");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public partial class VideoAviView : UserControl
{
    private readonly ObservableCollection<VideoItem> _items = new();
    private readonly ToolManager _tools = new();
    private readonly StringBuilder _logBuffer = new();
    private readonly object _logLock = new();

    private CancellationTokenSource? _cts;
    private string? _outputDirectory;
    private string? _lastCreatedFile;
    private bool _busy;
    private double _duration;

    private bool _toolsAttempted;

    public VideoAviView()
    {
        InitializeComponent();
        QueueGrid.ItemsSource = _items;
        Loaded += VideoAviView_Loaded;
    }

    /// <summary>Vrai tant qu'un téléchargement, une conversion ou une mise à jour des outils est en cours.</summary>
    public bool IsBusy => _busy;

    /// <summary>Annule toute opération en cours (appelé à la fermeture de l'application).</summary>
    public void CancelAll() => _cts?.Cancel();

    /// <summary>Ajoute des fichiers vidéo déposés sur la fenêtre principale.</summary>
    public void AddDroppedFiles(IEnumerable<string> paths) => AddFiles(paths);

    private async void VideoAviView_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshDiskSpace();
        if (_toolsAttempted) return;
        _toolsAttempted = true;
        await PrepareToolsAsync();
    }

    private async Task PrepareToolsAsync()
    {
        SetBusy(true);
        SetPhase("⚙ PRÉPARATION", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
        try
        {
            _cts = new CancellationTokenSource();
            var progress = new Progress<string>(s =>
            {
                StatusText.Text = s;
                AppendLog($"[INIT] {s}");
            });
            await _tools.EnsureInstalledAsync(progress, _cts.Token);
            HealthDot.Fill = new SolidColorBrush(Color.FromRgb(71, 194, 139));
            HealthText.Text = "Outils opérationnels";
            StatusText.Text = "Prêt. Ajoutez des vidéos ou collez un lien pour commencer.";
            SetPhase("✓ PRÊT", "#B8143328", "#CC2E8B64", "#6EE7B7");
        }
        catch (OperationCanceledException)
        {
            HealthDot.Fill = Brushes.IndianRed;
            HealthText.Text = "Installation interrompue";
            SetPhase("⊘ ANNULÉ", "#B8362A14", "#CCB78328", "#FCD34D");
            StatusText.Text = "Préparation des outils interrompue. Cliquez sur « Mettre à jour yt-dlp / FFmpeg » pour réessayer.";
        }
        catch (Exception ex)
        {
            HealthDot.Fill = Brushes.IndianRed;
            HealthText.Text = "Installation requise";
            SetPhase("✕ ERREUR OUTILS", "#B8381820", "#CCB9384F", "#FCA5A5");
            StatusText.Text = "Outils indisponibles. Vérifiez votre connexion puis cliquez sur « Mettre à jour yt-dlp / FFmpeg ».";
            ShowError("Impossible de préparer les outils", ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetPhase(string label, string bgHex, string borderHex, string fgHex)
    {
        PhaseText.Text = label;
        PhaseBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
        PhaseBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex));
        PhaseText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
    }

    private void AppendLog(string line)
    {
        lock (_logLock)
        {
            if (_logBuffer.Length > 120_000)
                _logBuffer.Remove(0, 40_000);
            _logBuffer.AppendLine($"[{DateTime.Now:HH:mm:ss}] {line}");
        }
    }

    private void RefreshDiskSpace()
    {
        try
        {
            var targetDir = _outputDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(targetDir));
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    var freeGb = drive.AvailableFreeSpace / (1024d * 1024d * 1024d);
                    DiskSpaceText.Text = $"  •  Espace libre ({drive.Name.TrimEnd('\\')}) : {freeGb:0.0} Go";
                    DiskSpaceText.Foreground = freeGb < 2.0
                        ? new SolidColorBrush(Color.FromRgb(252, 165, 165))
                        : (Brush)FindResource("Muted");
                }
            }
        }
        catch { DiskSpaceText.Text = ""; }
    }

    private bool CheckDiskSpaceBeforeWork(long requiredBytes = 500L * 1024 * 1024)
    {
        try
        {
            var targetDir = _outputDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(targetDir));
            if (string.IsNullOrEmpty(root)) return true;

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return true;

            RefreshDiskSpace();
            if (drive.AvailableFreeSpace < requiredBytes)
            {
                var freeMb = drive.AvailableFreeSpace / (1024d * 1024d);
                var reqMb = requiredBytes / (1024d * 1024d);
                var ans = MessageBox.Show(
                    $"L'espace disque disponible sur {drive.Name} est faible ({freeMb:0} Mo libres pour environ {reqMb:0} Mo recommandés).\n\nVoulez-vous continuer malgré tout ?",
                    "Espace disque faible — VideoAVI",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                return ans == MessageBoxResult.Yes;
            }
        }
        catch { }
        return true;
    }

    private void AddFiles(IEnumerable<string> paths)
    {
        var allowed = new[] { ".mp4", ".mkv", ".webm", ".mov", ".m4v", ".avi", ".wmv", ".flv", ".mpeg", ".mpg" };
        int added = 0;
        int duplicates = 0;
        int alreadyConverted = 0;

        foreach (var path in paths.Where(File.Exists))
        {
            if (!allowed.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                continue;

            if (_items.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                duplicates++;
                continue;
            }

            var item = new VideoItem { Path = path };
            var expectedAvi = BuildCandidateOutputPath(path);
            if (File.Exists(expectedAvi))
            {
                item.SetWarning("⚠ AVI déjà existant");
                alreadyConverted++;
            }

            _items.Add(item);
            added++;
        }

        UpdateCount();
        RefreshDiskSpace();

        if (duplicates > 0 || alreadyConverted > 0)
        {
            var notes = new List<string>();
            if (duplicates > 0) notes.Add($"{duplicates} doublon(s) ignoré(s)");
            if (alreadyConverted > 0) notes.Add($"{alreadyConverted} fichier(s) ont déjà un .avi dans le dossier de sortie");
            StatusText.Text = $"{added} ajouté(s) ({string.Join(" • ", notes)}).";
        }
    }

    private void UpdateCount() => QueueCount.Text = $"{_items.Count} fichier(s) dans la file";

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Ajouter des vidéos",
            Multiselect = true,
            Filter = "Fichiers vidéo|*.mp4;*.mkv;*.webm;*.mov;*.m4v;*.avi;*.wmv;*.flv;*.mpeg;*.mpg|Tous les fichiers|*.*"
        };
        if (dialog.ShowDialog() == true)
            AddFiles(dialog.FileNames);
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _items.Clear();
        Progress.Value = 0;
        PercentText.Text = "0 %";
        UpdateCount();
        SetPhase("⏸ EN ATTENTE", "#901D2738", "#38FFFFFF", "#C4D0E4");
        StatusText.Text = "File vidée.";
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        foreach (VideoItem item in QueueGrid.SelectedItems.Cast<VideoItem>().ToArray())
            _items.Remove(item);
        UpdateCount();
    }

    private void MoveUpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || QueueGrid.SelectedItem is not VideoItem selected) return;
        int idx = _items.IndexOf(selected);
        if (idx > 0)
        {
            _items.Move(idx, idx - 1);
            QueueGrid.SelectedItem = selected;
        }
    }

    private void MoveDownButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || QueueGrid.SelectedItem is not VideoItem selected) return;
        int idx = _items.IndexOf(selected);
        if (idx >= 0 && idx < _items.Count - 1)
        {
            _items.Move(idx, idx + 1);
            QueueGrid.SelectedItem = selected;
        }
    }

    private void RetryErrorsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        int count = 0;
        foreach (var item in _items.Where(x => x.Status.StartsWith("✕") || x.Status.StartsWith("⊘")))
        {
            item.ResetToPending();
            count++;
        }
        StatusText.Text = count > 0
            ? $"{count} élément(s) remis en attente."
            : "Aucun élément en erreur ou annulé à relancer.";
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choisir le dossier de sortie", Multiselect = false };
        if (dialog.ShowDialog() == true)
        {
            _outputDirectory = dialog.FolderName;
            OutputBox.Text = _outputDirectory;
            RefreshDiskSpace();
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(_lastCreatedFile) && File.Exists(_lastCreatedFile))
            {
                Process.Start("explorer.exe", $"/select,\"{_lastCreatedFile}\"");
                return;
            }

            var dir = _outputDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Directory.CreateDirectory(dir);
            Process.Start("explorer.exe", $"\"{dir}\"");
        }
        catch (Exception ex)
        {
            ShowError("Impossible d'ouvrir le dossier", ex);
        }
    }

    private void LogButton_Click(object sender, RoutedEventArgs e)
    {
        string text;
        lock (_logLock)
            text = _logBuffer.Length > 0 ? _logBuffer.ToString() : "Aucune sortie technique enregistrée pour le moment.";

        var win = new Window
        {
            Title = "Journal technique (yt-dlp / FFmpeg)",
            Width = 780,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this),
            Background = new SolidColorBrush(Color.FromRgb(14, 19, 29)),
            Foreground = (Brush)FindResource("Text")
        };
        win.SourceInitialized += (_, _) => Windows11Backdrop.Apply(win, preferAcrylic: false);

        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Margin = new Thickness(14)
        };
        box.CaretIndex = box.Text.Length;
        box.ScrollToEnd();
        win.Content = box;
        win.ShowDialog();
    }

    private void QueueArea_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void QueueArea_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            AddFiles(files);
        e.Handled = true;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true);
        _cts = new CancellationTokenSource();
        SetPhase("↻ MISE À JOUR", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
        try
        {
            var progress = new Progress<string>(s =>
            {
                StatusText.Text = s;
                AppendLog($"[UPDATE] {s}");
            });
            await _tools.UpdateAllAsync(progress, _cts.Token);
            HealthDot.Fill = new SolidColorBrush(Color.FromRgb(71, 194, 139));
            HealthText.Text = "Outils à jour";
            SetPhase("✓ À JOUR", "#B8143328", "#CC2E8B64", "#6EE7B7");
            MessageBox.Show("yt-dlp, FFmpeg et FFprobe sont à jour.", "VideoAVI", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SetPhase("✕ ERREUR", "#B8381820", "#CCB9384F", "#FCA5A5");
            ShowError("La mise à jour a échoué", ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            MessageBox.Show("Colle une adresse commençant par http:// ou https://", "Lien invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await RunBusyAsync(async token =>
        {
            SetPhase("🔍 ANALYSE DU LIEN", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
            StatusText.Text = "Récupération des informations de la vidéo…";
            var lines = await RunProcessAsync(_tools.YtDlpPath, new[] { "--no-playlist", "--dump-single-json", "--no-warnings", "--", url }, token, null, true);
            var jsonLine = lines.LastOrDefault(l => l.TrimStart().StartsWith("{"));
            if (string.IsNullOrWhiteSpace(jsonLine))
                throw new InvalidOperationException("Impossible de lire les informations de ce lien.");

            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "Vidéo sans titre" : "Vidéo sans titre";
            var uploader = root.TryGetProperty("uploader", out var uProp) ? uProp.GetString() : null;

            string durationStr = "Inconnue";
            if (root.TryGetProperty("duration", out var dProp) && dProp.ValueKind == JsonValueKind.Number)
            {
                var ts = TimeSpan.FromSeconds(dProp.GetDouble());
                durationStr = ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
            }

            long estBytes = 0;
            if (root.TryGetProperty("filesize_approx", out var fsApprox) && fsApprox.ValueKind == JsonValueKind.Number)
                estBytes = fsApprox.GetInt64();
            else if (root.TryGetProperty("filesize", out var fsExact) && fsExact.ValueKind == JsonValueKind.Number)
                estBytes = fsExact.GetInt64();

            var sizeStr = estBytes > 0
                ? (estBytes >= 1_000_000_000 ? $"~{estBytes / 1_000_000_000d:0.00} Go" : $"~{estBytes / 1_000_000d:0.0} Mo")
                : "Variable selon résolution";

            PreviewTitleText.Text = string.IsNullOrWhiteSpace(uploader) ? title : $"{title}  ({uploader})";
            PreviewMetaText.Text = $"Durée : {durationStr}   •   Taille estimée : {sizeStr}";
            PreviewCard.Visibility = Visibility.Visible;

            SetPhase("✓ APERÇU PRÊT", "#B8143328", "#CC2E8B64", "#6EE7B7");
            StatusText.Text = "Aperçu chargé. Cliquez sur « Télécharger » pour lancer.";
        });
    }

    private void ClosePreview_Click(object sender, RoutedEventArgs e) => PreviewCard.Visibility = Visibility.Collapsed;

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            MessageBox.Show("Colle une adresse commençant par http:// ou https://", "Lien invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!CheckDiskSpaceBeforeWork(800L * 1024 * 1024))
            return;

        await RunBusyAsync(async token =>
        {
            SetPhase("↓ TÉLÉCHARGEMENT", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
            StatusText.Text = "Démarrage du téléchargement avec yt-dlp…";
            Progress.Value = 0;
            PercentText.Text = "0 %";

            var dir = _outputDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Directory.CreateDirectory(dir);
            var resolution = ResolutionBox.SelectedIndex switch { 0 => "720", 1 => "1080", _ => "0" };
            var template = System.IO.Path.Combine(dir, "%(title).80B [%(height)sp].%(ext)s");
            var args = new List<string> { "--no-playlist", "--newline", "--windows-filenames", "--merge-output-format", "mp4", "-P", dir, "-o", template, "--print", "after_move:filepath" };
            if (resolution != "0") { args.Add("-S"); args.Add($"res:{resolution},ext:mp4:m4a"); }
            args.Add("-f"); args.Add("bv*+ba/b"); args.Add("--"); args.Add(url);

            var downloaded = await RunProcessAsync(_tools.YtDlpPath, args, token, line =>
            {
                var match = Regex.Match(line, @"\[download\]\s+([\d.]+)%");
                if (match.Success && double.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var pct))
                {
                    Dispatcher.Invoke(() =>
                    {
                        var clamped = Math.Clamp(pct, 0, 100);
                        Progress.Value = clamped;
                        PercentText.Text = $"{clamped:0} %";
                        StatusText.Text = $"Téléchargement en cours… {clamped:0.0} %";
                    });
                }
            }, true);

            var file = downloaded.Select(x => x.Trim()).LastOrDefault(x => File.Exists(x));
            if (file is null)
                throw new InvalidOperationException("yt-dlp a terminé, mais le fichier téléchargé n'a pas été retrouvé.");

            _lastCreatedFile = file;
            RefreshDiskSpace();

            var existing = _items.FirstOrDefault(x => string.Equals(x.Path, file, StringComparison.OrdinalIgnoreCase));
            var item = existing ?? new VideoItem { Path = file };
            if (existing is null)
            {
                _items.Add(item);
                UpdateCount();
            }

            if (AutoConvertBox.IsChecked == true)
            {
                await ConvertOneAsync(item, token);
                TriggerEndOfQueueAction();
            }
            else
            {
                item.SetSuccess("✓ Téléchargé");
                Progress.Value = 100;
                PercentText.Text = "100 %";
                SetPhase("✓ TÉLÉCHARGEMENT TERMINÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
                StatusText.Text = $"Téléchargement terminé : {System.IO.Path.GetFileName(file)}";
                TriggerEndOfQueueAction();
            }
        });
    }

    private async void ConvertButton_Click(object sender, RoutedEventArgs e)
    {
        var pending = _items.Where(x => !x.Status.StartsWith("✓") && !x.Status.StartsWith("⊘")).ToArray();
        if (pending.Length == 0)
        {
            StatusText.Text = "Aucun fichier en attente à convertir.";
            return;
        }

        long totalInputBytes = pending.Sum(x => { try { return new FileInfo(x.Path).Length; } catch { return 100L * 1024 * 1024; } });
        if (!CheckDiskSpaceBeforeWork(Math.Max(400L * 1024 * 1024, totalInputBytes)))
            return;

        await RunBusyAsync(async token =>
        {
            for (var i = 0; i < pending.Length; i++)
            {
                StatusText.Text = $"Fichier {i + 1}/{pending.Length} : {pending[i].Name}";
                await ConvertOneAsync(pending[i], token);
            }
            Progress.Value = 100;
            PercentText.Text = "100 %";
            SetPhase("✓ CONVERSION TERMINÉE", "#B8143328", "#CC2E8B64", "#6EE7B7");
            StatusText.Text = $"Terminé : {pending.Length} vidéo(s) convertie(s) avec succès.";
            RefreshDiskSpace();
            TriggerEndOfQueueAction();
        });
    }

    private void TriggerEndOfQueueAction()
    {
        switch (EndActionBox.SelectedIndex)
        {
            case 1:
                SystemSounds.Asterisk.Play();
                break;
            case 2:
                OpenFolderButton_Click(this, new RoutedEventArgs());
                break;
        }
    }

    private async Task ConvertOneAsync(VideoItem item, CancellationToken token)
    {
        SetPhase("⚙ CONVERSION AVI", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
        item.SetRunning("🔍 Analyse…");
        var hasAudio = await HasAudioAsync(item.Path, token);
        var output = GetUniqueOutputPath(item.Path);
        var q = QualityBox.SelectedIndex switch { 0 => "3", 2 => "5", _ => "4" };

        var args = new List<string>
        {
            "-nostdin", "-y", "-hide_banner", "-v", "error", "-stats",
            "-i", item.Path,
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", "scale=720:576:force_original_aspect_ratio=decrease:force_divisible_by=16,setsar=1",
            "-fpsmax", "25",
            "-c:v", "mpeg4", "-vtag", "XVID", "-q:v", q, "-maxrate", "4000k", "-bufsize", "2000k", "-bf", "0", "-pix_fmt", "yuv420p",
            "-c:a", "libmp3lame", "-b:a", "128k", "-ar", "44100", "-ac", "2",
            output
        };

        item.SetRunning("⚙ Conversion 0 %");
        StatusText.Text = $"Conversion en cours : {item.Name}";
        try
        {
            await RunProcessAsync(_tools.FfmpegPath, args, token, line =>
            {
                var m = Regex.Match(line, @"time=(\d{2}):(\d{2}):(\d{2}(?:\.\d+)?)");
                if (m.Success)
                {
                    var seconds = int.Parse(m.Groups[1].Value) * 3600
                                + int.Parse(m.Groups[2].Value) * 60
                                + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    if (_duration > 0)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            var pct = Math.Clamp(seconds / _duration * 100, 0, 99);
                            Progress.Value = pct;
                            PercentText.Text = $"{pct:0} %";
                            item.SetRunning($"⚙ Conversion {pct:0} %");
                        });
                    }
                }
            }, false, item.Path);

            item.OutputPath = output;
            _lastCreatedFile = output;

            if (new FileInfo(output).Length >= 4L * 1024 * 1024 * 1024)
                item.SetWarning("✓ Terminé (> 4 Go FAT32)");
            else if (!hasAudio)
                item.SetWarning("✓ Terminé (sans son)");
            else
                item.SetSuccess("✓ Terminé");

            Progress.Value = 100;
            PercentText.Text = "100 %";
            SetPhase("✓ TERMINÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
            StatusText.Text = $"Conversion terminée : {System.IO.Path.GetFileName(output)}";
        }
        catch (OperationCanceledException)
        {
            item.SetWarning("⊘ Annulé");
            try { if (File.Exists(output)) File.Delete(output); } catch { }
            throw;
        }
        catch
        {
            item.SetError("✕ Erreur");
            throw;
        }
    }

    private async Task<bool> HasAudioAsync(string path, CancellationToken token)
    {
        var output = await RunProcessAsync(_tools.FfprobePath, new[] { "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0", path }, token, null, true);
        return output.Any(x => !string.IsNullOrWhiteSpace(x));
    }

    private string BuildCandidateOutputPath(string source)
    {
        var dir = _outputDirectory ?? System.IO.Path.GetDirectoryName(source)!;
        var name = System.IO.Path.GetFileNameWithoutExtension(source);
        if (CleanNameBox.IsChecked == true)
        {
            name = name.Normalize(NormalizationForm.FormD);
            name = Regex.Replace(name, @"\p{Mn}", "");
            name = Regex.Replace(name, @"[^A-Za-z0-9]+", "_").Trim('_');
            if (name.Length > 40) name = name[..40];
            if (string.IsNullOrWhiteSpace(name)) name = "video";
        }
        return System.IO.Path.Combine(dir, name + ".avi");
    }

    private string GetUniqueOutputPath(string source)
    {
        var basePath = BuildCandidateOutputPath(source);
        if (!File.Exists(basePath)) return basePath;

        var dir = System.IO.Path.GetDirectoryName(basePath)!;
        var name = System.IO.Path.GetFileNameWithoutExtension(basePath);
        int i = 2;
        string candidate;
        do
        {
            candidate = System.IO.Path.Combine(dir, $"{name}_{i++}.avi");
        } while (File.Exists(candidate));
        return candidate;
    }

    private async Task<string[]> RunProcessAsync(string exe, IEnumerable<string> arguments, CancellationToken token, Action<string>? onLine, bool collectOutput, string? durationSource = null)
    {
        if (durationSource is not null)
        {
            var d = await RunProcessAsync(_tools.FfprobePath, new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", durationSource }, token, null, true);
            _duration = d.Length > 0 && double.TryParse(d[0], CultureInfo.InvariantCulture, out var sec) ? sec : 0;
        }

        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);

        AppendLog($"$ {System.IO.Path.GetFileName(exe)} {string.Join(" ", arguments)}");

        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var lines = new List<string>();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                AppendLog(e.Data);
                lock (lines) if (collectOutput) lines.Add(e.Data);
                onLine?.Invoke(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                AppendLog(e.Data);
                onLine?.Invoke(e.Data);
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            throw;
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Le programme {System.IO.Path.GetFileName(exe)} s'est terminé avec le code {process.ExitCode}.\nClique sur « Journal » pour consulter le détail technique.");

        lock (lines) return lines.ToArray();
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        if (_busy) return;
        SetBusy(true);
        _cts = new CancellationTokenSource();
        Progress.Value = 0;
        PercentText.Text = "0 %";
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            SetPhase("⊘ ANNULÉ", "#B8362A14", "#CCB78328", "#FCD34D");
            StatusText.Text = "Opération annulée par l'utilisateur.";
        }
        catch (Exception ex)
        {
            SetPhase("✕ ERREUR", "#B8381820", "#CCB9384F", "#FCA5A5");
            StatusText.Text = "Une erreur est survenue (consultez « Journal »).";
            ShowError("Opération impossible", ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        DownloadButton.IsEnabled = !busy;
        PreviewButton.IsEnabled = !busy;
        ConvertButton.IsEnabled = !busy;
        UpdateButton.IsEnabled = !busy;
        MoveUpButton.IsEnabled = !busy;
        MoveDownButton.IsEnabled = !busy;
        RetryErrorsButton.IsEnabled = !busy;
        UrlBox.IsEnabled = !busy;
        AddButtonEnabled(!busy);
        CancelButton.IsEnabled = busy;
        OpenFolderButton.IsEnabled = true;
        LogButton.IsEnabled = true;
    }

    private void AddButtonEnabled(bool enabled)
    {
        foreach (var button in FindVisualChildren<Button>(this))
        {
            if (button != CancelButton && button != OpenFolderButton && button != LogButton)
                button.IsEnabled = enabled;
        }
        CancelButton.IsEnabled = _busy;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject dep) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(dep); i++)
        {
            var child = VisualTreeHelper.GetChild(dep, i);
            if (child is T t) yield return t;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private static void ShowError(string title, Exception ex)
        => MessageBox.Show($"{ex.Message}", title, MessageBoxButton.OK, MessageBoxImage.Error);
}
