using Microsoft.Win32;
using OrgaLanceur.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OrgaLanceur;

public sealed class CommandViewModel
{
    public CommandEntry Entry { get; init; } = new();
    public string Nom => Entry.Nom;
    public string Categorie => Entry.Categorie;
    public string ModeLabel => Entry.Interactif
        ? "Fenêtre PS"
        : (Entry.Type == "script_ps" ? "Script .ps1" : (Entry.Type == "script_bat" ? "Script .bat" : "PowerShell"));
}

public sealed class OrgaPreviewItem
{
    public string SourcePath { get; init; } = "";
    public string DestinationPath { get; init; } = "";
    public string Motif { get; init; } = "";
    public string FileName => Path.GetFileName(SourcePath);
    public string DestinationPreview => $"{Path.GetFileName(Path.GetDirectoryName(DestinationPath))}/{Path.GetFileName(DestinationPath)}";
}

public partial class MainWindow : Window
{
    private AppConfig _config;
    private readonly ObservableCollection<CommandViewModel> _filteredCommands = new();
    private readonly ObservableCollection<OrgaPreviewItem> _orgaPreview = new();
    private CancellationTokenSource? _activeCts;
    private bool _isInitializing = true;

    public MainWindow()
    {
        InitializeComponent();
        _config = ConfigService.Load();

        CommandsGrid.ItemsSource = _filteredCommands;
        OrgaPreviewGrid.ItemsSource = _orgaPreview;
        TargetFolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        SourceInitialized += (_, _) => ApplyBackdropFromConfig();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ThemeSelectorBox.SelectedIndex = _config.Theme switch
        {
            "Emeraude" => 1,
            "Bleu" => 2,
            "Ambre" => 3,
            _ => 0
        };
        BackdropSelectorBox.SelectedIndex = Math.Clamp(_config.Backdrop, 0, 2);
        ApplyThemePalette(_config.Theme);

        RefreshCategoryFilter();
        ApplyCommandFilter();
        RefreshLocalScripts();
        _isInitializing = false;
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (VideoView.IsBusy)
        {
            var result = MessageBox.Show(
                "Un téléchargement ou une conversion VideoAVI est actuellement en cours.\n\nVoulez-vous vraiment l'arrêter et fermer OrgaLanceur ?",
                "Traitement en cours — OrgaLanceur",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        VideoView.CancelAll();
        _activeCts?.Cancel();
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Les ComboBox / DataGrid des onglets remontent aussi leur SelectionChanged jusqu'ici : on ne garde que celui du TabControl.
        if (!ReferenceEquals(e.OriginalSource, MainTabs)) return;
        if (HostStatusBar is null || VideoTab is null) return;

        // L'onglet VideoAVI possède sa propre barre d'état (progression, conversion, annulation).
        HostStatusBar.Visibility = ReferenceEquals(MainTabs.SelectedItem, VideoTab) ? Visibility.Collapsed : Visibility.Visible;
    }

    // =========================================================
    // THÈMES & TRANSPARENCE WINDOWS 11
    // =========================================================
    private void ApplyBackdropFromConfig()
    {
        if (_config.Backdrop == 2)
        {
            Background = new SolidColorBrush(Color.FromRgb(14, 19, 29));
            GlassTintLayer.Background = new SolidColorBrush(Color.FromArgb(255, 14, 19, 29));
            BackdropToggleButton.Content = "🪟 Fond : Sombre opaque";
            return;
        }

        GlassTintLayer.Background = new SolidColorBrush(Color.FromArgb(106, 11, 16, 25));
        bool preferAcrylic = _config.Backdrop == 0;
        bool ok = Windows11Backdrop.Apply(this, preferAcrylic, darkTitleBar: true);
        BackdropToggleButton.Content = ok
            ? (preferAcrylic ? "🪟 Fond : Acrylic Win11" : "🪟 Fond : Mica Win11")
            : "🪟 Fond : Sombre";
    }

    private void ApplyThemePalette(string themeName)
    {
        var (accentHex, hoverHex) = themeName switch
        {
            "Emeraude" => ("#10B981", "#34D399"),
            "Bleu" => ("#3B82F6", "#60A5FA"),
            "Ambre" => ("#F59E0B", "#FBBF24"),
            _ => ("#7C6CFF", "#8E80FF")
        };

        Application.Current.Resources["Accent"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
        Application.Current.Resources["AccentHover"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hoverHex));
        QuickDebloatButton.Background = (Brush)Application.Current.Resources["Accent"];
        QuickDebloatButton.BorderBrush = (Brush)Application.Current.Resources["AccentHover"];
    }

    private void BackdropToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _config.Backdrop = (_config.Backdrop + 1) % 3;
        BackdropSelectorBox.SelectedIndex = _config.Backdrop;
        ConfigService.Save(_config);
        ApplyBackdropFromConfig();
    }

    private void BackdropSelectorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _config.Backdrop = BackdropSelectorBox.SelectedIndex;
        ConfigService.Save(_config);
        ApplyBackdropFromConfig();
    }

    private void ThemeSelectorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        _config.Theme = ThemeSelectorBox.SelectedIndex switch
        {
            1 => "Emeraude",
            2 => "Bleu",
            3 => "Ambre",
            _ => "Violet"
        };
        ConfigService.Save(_config);
        ApplyThemePalette(_config.Theme);
    }

    private void SetPhase(string text, string bgHex, string borderHex, string fgHex)
    {
        PhaseText.Text = text;
        PhaseBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
        PhaseBadge.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex));
        PhaseText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
    }

    // =========================================================
    // LANCEUR DE COMMANDES, DEBLOAT & CONSOLE
    // =========================================================
    private void RefreshCategoryFilter()
    {
        var current = CategoryFilterBox.SelectedItem?.ToString() ?? "Toutes";
        var cats = new List<string> { "Toutes" };
        cats.AddRange(_config.Commandes.Select(c => c.Categorie).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase));
        CategoryFilterBox.ItemsSource = cats;
        CategoryFilterBox.SelectedItem = cats.Contains(current) ? current : "Toutes";
    }

    private void ApplyCommandFilter()
    {
        var search = SearchCommandBox.Text.Trim();
        var cat = CategoryFilterBox.SelectedItem?.ToString() ?? "Toutes";

        _filteredCommands.Clear();
        foreach (var entry in _config.Commandes)
        {
            if (cat != "Toutes" && !string.Equals(entry.Categorie, cat, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(search) &&
                !entry.Nom.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !entry.Categorie.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !entry.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            _filteredCommands.Add(new CommandViewModel { Entry = entry });
        }

        CountSummaryText.Text = $"{_filteredCommands.Count} outil(s) affiché(s)";
        if (_filteredCommands.Count > 0 && CommandsGrid.SelectedItem is null)
            CommandsGrid.SelectedIndex = 0;
    }

    private void SearchCommandBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyCommandFilter();
    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyCommandFilter();

    private void CommandsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CommandsGrid.SelectedItem is CommandViewModel vm)
        {
            SelectedCommandTitle.Text = vm.Entry.Nom;
            SelectedCommandDesc.Text = string.IsNullOrWhiteSpace(vm.Entry.Description)
                ? (vm.Entry.Commande ?? vm.Entry.Fichier ?? "Action système")
                : vm.Entry.Description;
        }
    }

    private void CommandsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CommandsGrid.SelectedItem is CommandViewModel vm)
            ExecuteCommandEntry(vm.Entry, forceAdmin: vm.Entry.Admin);
    }

    private void QuickDebloatButton_Click(object sender, RoutedEventArgs e)
    {
        var winUtil = new CommandEntry
        {
            Nom = "Debloat & Optimisation Windows (Chris Titus WinUtil)",
            Categorie = "Debloat & Tweaks",
            Type = "powershell",
            Commande = "irm https://christitus.com/win | iex",
            Interactif = true,
            Admin = true
        };
        ExecuteCommandEntry(winUtil, forceAdmin: true);
    }

    private void RunCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommandsGrid.SelectedItem is CommandViewModel vm)
            ExecuteCommandEntry(vm.Entry, forceAdmin: vm.Entry.Admin);
    }

    private void RunAdminButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommandsGrid.SelectedItem is CommandViewModel vm)
            ExecuteCommandEntry(vm.Entry, forceAdmin: true);
    }

    private static string ResolvePowerShellExecutable()
    {
        var sysPs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        return File.Exists(sysPs) ? sysPs : "powershell.exe";
    }

    private async void ExecuteCommandEntry(CommandEntry entry, bool forceAdmin)
    {
        var extraArg = ExtraArgBox.Text.Trim();
        var psExe = ResolvePowerShellExecutable();

        try
        {
            string fileName;
            string arguments;

            if (entry.Type == "script_ps")
            {
                var scriptPath = Path.Combine(ConfigService.ScriptsDir, entry.Fichier ?? "");
                if (!File.Exists(scriptPath))
                {
                    MessageBox.Show($"Le script '{entry.Fichier}' est introuvable dans :{Environment.NewLine}{ConfigService.ScriptsDir}",
                        "Script introuvable", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                fileName = psExe;
                arguments = string.IsNullOrWhiteSpace(extraArg)
                    ? $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\""
                    : $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" {extraArg}";
            }
            else if (entry.Type == "script_bat")
            {
                var batPath = Path.Combine(ConfigService.ScriptsDir, entry.Fichier ?? "");
                if (!File.Exists(batPath))
                {
                    MessageBox.Show($"Le fichier '{entry.Fichier}' est introuvable dans :{Environment.NewLine}{ConfigService.ScriptsDir}",
                        "Script introuvable", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                fileName = "cmd.exe";
                arguments = string.IsNullOrWhiteSpace(extraArg)
                    ? $"/c \"\"{batPath}\"\""
                    : $"/c \"\"{batPath}\" {extraArg}\"";
            }
            else
            {
                var raw = string.IsNullOrWhiteSpace(extraArg) ? (entry.Commande ?? "") : $"{entry.Commande} {extraArg}";
                var encodedCmd = Convert.ToBase64String(Encoding.Unicode.GetBytes(raw));
                fileName = psExe;
                arguments = entry.Interactif
                    ? $"-NoProfile -ExecutionPolicy Bypass -NoExit -EncodedCommand {encodedCmd}"
                    : $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encodedCmd}";
            }

            AppendConsole($"{Environment.NewLine}==================== {entry.Nom} ===================={Environment.NewLine}");

            if (entry.Interactif || forceAdmin)
            {
                SetPhase("⚡ FENÊTRE EXTERNE", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
                StatusText.Text = $"Lancement de « {entry.Nom} » dans une fenêtre dédiée…";
                AppendConsole($"[INFO] Ouverture dans une fenêtre PowerShell {(forceAdmin ? "(Administrateur)" : "interactive")}…{Environment.NewLine}");

                var psi = new ProcessStartInfo(fileName, arguments)
                {
                    UseShellExecute = true,
                    WorkingDirectory = ConfigService.ScriptsDir
                };
                if (forceAdmin)
                    psi.Verb = "runas";

                Process.Start(psi);
                SetPhase("✓ LANCÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
                return;
            }

            _activeCts?.Cancel();
            _activeCts = new CancellationTokenSource();
            StopProcessButton.IsEnabled = true;
            SetPhase("⚙ EXÉCUTION", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
            StatusText.Text = $"Exécution de « {entry.Nom} »…";

            int exitCode = await RunCapturedProcessAsync(fileName, arguments, ConsoleOutputBox, _activeCts.Token);
            AppendConsole($"{Environment.NewLine}[Terminé — Code de sortie : {exitCode}]{Environment.NewLine}");

            if (exitCode == 0)
            {
                SetPhase("✓ TERMINÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
                StatusText.Text = $"« {entry.Nom} » exécuté avec succès.";
            }
            else
            {
                SetPhase("⚠ CODE " + exitCode, "#B8362A14", "#CCB78328", "#FCD34D");
                StatusText.Text = $"« {entry.Nom} » terminé avec le code {exitCode}.";
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            SetPhase("⊘ ANNULÉ", "#B8362A14", "#CCB78328", "#FCD34D");
            StatusText.Text = "Élévation administrateur refusée par l'utilisateur.";
            AppendConsole($"[ANNULÉ] Demande UAC refusée.{Environment.NewLine}");
        }
        catch (OperationCanceledException)
        {
            SetPhase("⊘ ARRÊTÉ", "#B8362A14", "#CCB78328", "#FCD34D");
            StatusText.Text = "Processus arrêté par l'utilisateur.";
            AppendConsole($"{Environment.NewLine}[Processus interrompu]{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            SetPhase("✕ ERREUR", "#B8381820", "#CCB9384F", "#FCA5A5");
            StatusText.Text = "Erreur lors de l'exécution.";
            AppendConsole($"[ERREUR] {ex.Message}{Environment.NewLine}");
        }
        finally
        {
            StopProcessButton.IsEnabled = false;
        }
    }

    private static async Task<int> RunCapturedProcessAsync(string fileName, string arguments, TextBox targetBox, CancellationToken token)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = ConfigService.ScriptsDir
        };

        using var proc = new Process { StartInfo = psi };
        var pendingLines = new StringBuilder();
        var bufferLock = new object();
        using var flushTimer = new System.Threading.Timer(_ =>
        {
            string chunk;
            lock (bufferLock)
            {
                if (pendingLines.Length == 0) return;
                chunk = pendingLines.ToString();
                pendingLines.Clear();
            }
            targetBox.Dispatcher.BeginInvoke(() =>
            {
                if (targetBox.Text.Length > 250_000)
                    targetBox.Text = targetBox.Text[^150_000..];
                targetBox.AppendText(chunk);
                targetBox.ScrollToEnd();
            });
        }, null, 60, 60);

        void EnqueueLine(string? line)
        {
            if (line is null) return;
            lock (bufferLock) pendingLines.AppendLine(line);
        }

        proc.OutputDataReceived += (_, e) => EnqueueLine(e.Data);
        proc.ErrorDataReceived += (_, e) => EnqueueLine(e.Data);

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            await proc.WaitForExitAsync(token);
            string remaining;
            lock (bufferLock) { remaining = pendingLines.ToString(); pendingLines.Clear(); }
            if (remaining.Length > 0)
                await targetBox.Dispatcher.InvokeAsync(() => { targetBox.AppendText(remaining); targetBox.ScrollToEnd(); });
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        return proc.ExitCode;
    }

    private void AppendConsole(string text)
    {
        ConsoleOutputBox.AppendText(text);
        ConsoleOutputBox.ScrollToEnd();
    }

    private void StopProcessButton_Click(object sender, RoutedEventArgs e) => _activeCts?.Cancel();
    private void ClearConsoleButton_Click(object sender, RoutedEventArgs e) => ConsoleOutputBox.Clear();

    private void CopyConsoleButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(ConsoleOutputBox.Text))
            Clipboard.SetText(ConsoleOutputBox.Text);
    }

    // =========================================================
    // ORGANISATEUR DE FICHIERS (TRI + DÉTECTION SHA-256)
    // =========================================================
    private void BrowseTargetFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choisir le dossier à organiser" };
        if (dlg.ShowDialog() == true)
            TargetFolderBox.Text = dlg.FolderName;
    }

    private string ResolveCategoryForExtension(string ext)
    {
        foreach (var kvp in _config.Categories)
        {
            if (kvp.Value.Any(x => string.Equals(x, ext, StringComparison.OrdinalIgnoreCase)))
                return kvp.Key;
        }
        return "Autres";
    }

    private static string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(stream));
    }

    private async void AnalyzeFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dir = TargetFolderBox.Text.Trim();
        if (!Directory.Exists(dir))
        {
            MessageBox.Show("Le dossier cible spécifié n'existe pas.", "Dossier introuvable", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _orgaPreview.Clear();
        ApplyOrgaButton.IsEnabled = false;
        OrgaSummaryText.Text = "Analyse en cours…";
        bool detectDup = DetectDuplicatesBox.IsChecked == true;

        var items = await Task.Run(() =>
        {
            var result = new List<OrgaPreviewItem>();
            var files = Directory.EnumerateFiles(dir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (detectDup)
            {
                foreach (var group in files.GroupBy(f => new FileInfo(f).Length).Where(g => g.Count() > 1))
                {
                    var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var file in group)
                    {
                        try
                        {
                            if (!seenHashes.Add(ComputeSha256(file)))
                                duplicates.Add(file);
                        }
                        catch { }
                    }
                }
            }

            foreach (var file in files)
            {
                var fileName = Path.GetFileName(file);
                string motif = duplicates.Contains(file) ? "Doublon SHA-256" : ResolveCategoryForExtension(Path.GetExtension(file));
                string destFolder = duplicates.Contains(file) ? Path.Combine(dir, "_Doublons") : Path.Combine(dir, motif);
                result.Add(new OrgaPreviewItem
                {
                    SourcePath = file,
                    DestinationPath = Path.Combine(destFolder, fileName),
                    Motif = motif
                });
            }
            return result;
        });

        foreach (var item in items) _orgaPreview.Add(item);

        ApplyOrgaButton.IsEnabled = _orgaPreview.Count > 0;
        OrgaSummaryText.Text = _orgaPreview.Count > 0
            ? $"{_orgaPreview.Count} fichier(s) prêt(s) à être classé(s)."
            : "Aucun fichier à trier à la racine de ce dossier.";
        StatusText.Text = OrgaSummaryText.Text;
    }

    private void ApplyOrgaButton_Click(object sender, RoutedEventArgs e)
    {
        if (_orgaPreview.Count == 0) return;
        if (MessageBox.Show($"Déplacer {_orgaPreview.Count} fichier(s) selon l'aperçu ?", "Confirmation du tri",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        int moved = 0;
        var errors = new List<string>();

        foreach (var item in _orgaPreview)
        {
            try
            {
                var destDir = Path.GetDirectoryName(item.DestinationPath)!;
                Directory.CreateDirectory(destDir);

                var target = item.DestinationPath;
                var stem = Path.GetFileNameWithoutExtension(target);
                var ext = Path.GetExtension(target);
                int idx = 1;
                while (File.Exists(target))
                    target = Path.Combine(destDir, $"{stem}_{idx++}{ext}");

                File.Move(item.SourcePath, target);
                moved++;
            }
            catch (Exception ex)
            {
                errors.Add($"{item.FileName} : {ex.Message}");
            }
        }

        _orgaPreview.Clear();
        ApplyOrgaButton.IsEnabled = false;
        SetPhase("✓ TRI TERMINÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
        StatusText.Text = $"{moved} fichier(s) classé(s) avec succès.";

        if (errors.Count > 0)
            MessageBox.Show($"{moved} déplacé(s), {errors.Count} erreur(s) :{Environment.NewLine}{string.Join(Environment.NewLine, errors)}",
                "Résultat du tri", MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show($"{moved} fichier(s) classé(s) avec succès.", "Tri terminé", MessageBoxButton.OK, MessageBoxImage.Information);

        AnalyzeFolderButton_Click(sender, e);
    }

    // =========================================================
    // SCRIPTS PERSO, GLISSER-DÉPOSER & CONFIGURATION
    // =========================================================
    private void RefreshLocalScripts()
    {
        LocalScriptsList.ItemsSource = ConfigService.ListLocalScripts();
    }

    private void RefreshLocalScriptsButton_Click(object sender, RoutedEventArgs e) => RefreshLocalScripts();

    private void NewCmdTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NewCmdValueLabel is null || ImportScriptFileButton is null) return;
        bool isFile = NewCmdTypeBox.SelectedIndex == 1;
        NewCmdValueLabel.Content = isFile ? "NOM DU FICHIER DANS SCRIPTS_PERSO (.PS1 / .BAT)" : "COMMANDE POWERSHELL";
        ImportScriptFileButton.Visibility = isFile ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ImportScriptFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Importer un script dans scripts_perso",
            Filter = "Scripts (*.ps1;*.bat;*.cmd)|*.ps1;*.bat;*.cmd|Tous les fichiers (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            Directory.CreateDirectory(ConfigService.ScriptsDir);
            var dest = Path.Combine(ConfigService.ScriptsDir, Path.GetFileName(dlg.FileName));
            File.Copy(dlg.FileName, dest, overwrite: true);
            NewCmdValueBox.Text = Path.GetFileName(dest);
            if (string.IsNullOrWhiteSpace(NewCmdNameBox.Text))
                NewCmdNameBox.Text = Path.GetFileNameWithoutExtension(dest);
            RefreshLocalScripts();
        }
    }

    private void AddCommandButton_Click(object sender, RoutedEventArgs e)
    {
        var nom = NewCmdNameBox.Text.Trim();
        var val = NewCmdValueBox.Text.Trim();
        if (string.IsNullOrEmpty(nom) || string.IsNullOrEmpty(val))
        {
            MessageBox.Show("Renseignez le nom et la commande (ou le nom du script).", "Champs requis", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool isFile = NewCmdTypeBox.SelectedIndex == 1;
        string type = isFile
            ? (val.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || val.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ? "script_bat" : "script_ps")
            : "powershell";

        var entry = new CommandEntry
        {
            Nom = nom,
            Categorie = (NewCmdCategoryBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Scripts Perso",
            Type = type,
            Commande = isFile ? null : val,
            Fichier = isFile ? val : null,
            Description = NewCmdDescBox.Text.Trim(),
            Admin = NewCmdAdminBox.IsChecked == true,
            Interactif = NewCmdInteractiveBox.IsChecked == true
        };

        _config.Commandes.Add(entry);
        ConfigService.Save(_config);
        RefreshCategoryFilter();
        ApplyCommandFilter();

        NewCmdNameBox.Clear();
        NewCmdValueBox.Clear();
        NewCmdDescBox.Clear();
        StatusText.Text = $"Outil « {nom} » ajouté au catalogue.";
    }

    private void DeleteSelectedCommandButton_Click(object sender, RoutedEventArgs e)
    {
        if (CommandsGrid.SelectedItem is not CommandViewModel vm)
        {
            MessageBox.Show("Sélectionnez d'abord une entrée dans l'onglet « Lanceur & Debloat ».", "Aucune sélection", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show($"Supprimer « {vm.Entry.Nom} » de config.json ?", "Confirmer la suppression",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _config.Commandes.Remove(vm.Entry);
            ConfigService.Save(_config);
            RefreshCategoryFilter();
            ApplyCommandFilter();
        }
    }

    private void RunLocalScriptButton_Click(object sender, RoutedEventArgs e)
    {
        if (LocalScriptsList.SelectedItem is not string scriptName) return;
        MainTabs.SelectedItem = LauncherTab;
        var entry = new CommandEntry
        {
            Nom = scriptName,
            Categorie = "Scripts Perso",
            Type = scriptName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? "script_ps" : "script_bat",
            Fichier = scriptName
        };
        ExecuteCommandEntry(entry, forceAdmin: false);
    }

    private void ReloadConfigButton_Click(object sender, RoutedEventArgs e)
    {
        _config = ConfigService.Load();
        RefreshCategoryFilter();
        ApplyCommandFilter();
        RefreshLocalScripts();
        StatusText.Text = "Configuration rechargée depuis config.json.";
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
        => e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0)
            return;

        // Sur l'onglet VideoAVI, les fichiers déposés alimentent la file de conversion.
        if (ReferenceEquals(MainTabs.SelectedItem, VideoTab))
        {
            VideoView.AddDroppedFiles(dropped);
            return;
        }

        if (dropped.Length == 1 && Directory.Exists(dropped[0]))
        {
            TargetFolderBox.Text = dropped[0];
            MainTabs.SelectedItem = OrganizerTab;
            AnalyzeFolderButton_Click(sender, e);
            return;
        }

        int importedScripts = 0;
        foreach (var file in dropped.Where(File.Exists))
        {
            var ext = Path.GetExtension(file);
            if (ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(ConfigService.ScriptsDir);
                var name = Path.GetFileName(file);
                File.Copy(file, Path.Combine(ConfigService.ScriptsDir, name), overwrite: true);

                if (!_config.Commandes.Any(c => string.Equals(c.Fichier, name, StringComparison.OrdinalIgnoreCase)))
                {
                    _config.Commandes.Add(new CommandEntry
                    {
                        Nom = Path.GetFileNameWithoutExtension(name),
                        Categorie = "Scripts Perso",
                        Type = ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase) ? "script_ps" : "script_bat",
                        Fichier = name,
                        Description = "Script importé par glisser-déposer"
                    });
                }
                importedScripts++;
            }
        }

        if (importedScripts > 0)
        {
            ConfigService.Save(_config);
            RefreshCategoryFilter();
            ApplyCommandFilter();
            RefreshLocalScripts();
            MainTabs.SelectedItem = LauncherTab;
            StatusText.Text = $"{importedScripts} script(s) importé(s) et prêt(s) à être exécuté(s).";
        }
    }

    // =========================================================
    // CENTRE DE MISES À JOUR (ONGLET 4)
    // =========================================================
    private void QuickUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        MainTabs.SelectedItem = UpdatesTab;
        CheckWingetUpdatesButton_Click(sender, e);
    }

    private async void CheckWingetUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateLogBox.Text = $"Recherche des mises à jour disponibles via winget…{Environment.NewLine}{Environment.NewLine}";
        SetPhase("↻ ANALYSE WINGET", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
        StatusText.Text = "Vérification des mises à jour winget en cours…";
        try
        {
            int code = await RunCapturedProcessAsync(ResolvePowerShellExecutable(),
                "-NoProfile -ExecutionPolicy Bypass -Command \"winget upgrade --include-unknown\"",
                UpdateLogBox, CancellationToken.None);
            SetPhase(code == 0 ? "✓ À JOUR" : "⚠ TERMINÉ", "#B8143328", "#CC2E8B64", "#6EE7B7");
            StatusText.Text = "Vérification winget terminée.";
        }
        catch (Exception ex)
        {
            UpdateLogBox.AppendText($"{Environment.NewLine}[ERREUR] {ex.Message}");
            SetPhase("✕ ERREUR", "#B8381820", "#CCB9384F", "#FCA5A5");
        }
    }

    private async void UpgradeAllWingetButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateLogBox.Text = $"Installation de toutes les mises à jour winget…{Environment.NewLine}{Environment.NewLine}";
        SetPhase("⬇ MISE À JOUR", "#B8241F45", "#CC7C6CFF", "#DCD6FF");
        try
        {
            int code = await RunCapturedProcessAsync(ResolvePowerShellExecutable(),
                "-NoProfile -ExecutionPolicy Bypass -Command \"winget upgrade --all --include-unknown --silent --accept-package-agreements --accept-source-agreements\"",
                UpdateLogBox, CancellationToken.None);
            SetPhase(code == 0 ? "✓ MIS À JOUR" : "⚠ CODE " + code, "#B8143328", "#CC2E8B64", "#6EE7B7");
            StatusText.Text = "Mise à jour globale terminée.";
        }
        catch (Exception ex)
        {
            UpdateLogBox.AppendText($"{Environment.NewLine}[ERREUR] {ex.Message}");
            SetPhase("✕ ERREUR", "#B8381820", "#CCB9384F", "#FCA5A5");
        }
    }

    private async void UpdateWingetSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateLogBox.Text = $"Actualisation des dépôts winget…{Environment.NewLine}{Environment.NewLine}";
        try
        {
            await RunCapturedProcessAsync(ResolvePowerShellExecutable(),
                "-NoProfile -ExecutionPolicy Bypass -Command \"winget source update\"",
                UpdateLogBox, CancellationToken.None);
            StatusText.Text = "Dépôts winget actualisés.";
        }
        catch (Exception ex)
        {
            UpdateLogBox.AppendText($"{Environment.NewLine}[ERREUR] {ex.Message}");
        }
    }

    // =========================================================
    // RACCOURCIS DOSSIERS
    // =========================================================
    private void OpenScriptsFolderButton_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ConfigService.ScriptsDir);
        Process.Start("explorer.exe", $"\"{ConfigService.ScriptsDir}\"");
    }

    private void OpenAppFolderButton_Click(object sender, RoutedEventArgs e)
    {
        Process.Start("explorer.exe", $"\"{ConfigService.AppDir}\"");
    }

    private void OpenTargetFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dir = TargetFolderBox.Text.Trim();
        if (Directory.Exists(dir))
            Process.Start("explorer.exe", $"\"{dir}\"");
    }
}
