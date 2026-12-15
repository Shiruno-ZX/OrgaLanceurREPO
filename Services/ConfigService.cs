using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OrgaLanceur.Services;

public sealed class CommandEntry
{
    [JsonPropertyName("nom")]
    public string Nom { get; set; } = "";

    [JsonPropertyName("categorie")]
    public string Categorie { get; set; } = "Système";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "powershell";

    [JsonPropertyName("commande")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Commande { get; set; }

    [JsonPropertyName("fichier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fichier { get; set; }

    [JsonPropertyName("interactif")]
    public bool Interactif { get; set; } = false;

    [JsonPropertyName("admin")]
    public bool Admin { get; set; } = false;

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";
}

public sealed class AppConfig
{
    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "Violet";

    [JsonPropertyName("backdrop")]
    public int Backdrop { get; set; } = 0;

    [JsonPropertyName("categories")]
    public Dictionary<string, List<string>> Categories { get; set; } = new();

    [JsonPropertyName("commandes")]
    public List<CommandEntry> Commandes { get; set; } = new();
}

public static class ConfigService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static string AppDir => AppContext.BaseDirectory;
    public static string ConfigPath => Path.Combine(AppDir, "config.json");
    public static string ScriptsDir => Path.Combine(AppDir, "scripts_perso");

    public static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            Theme = "Violet",
            Backdrop = 0,
            Categories = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Images"] = new() { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg", ".ico" },
                ["Documents"] = new() { ".pdf", ".doc", ".docx", ".odt", ".xls", ".xlsx", ".csv", ".txt", ".md", ".pptx" },
                ["Archives"] = new() { ".zip", ".rar", ".7z", ".tar", ".gz" },
                ["Installateurs"] = new() { ".exe", ".msi", ".msix" },
                ["Videos_Audio"] = new() { ".mp4", ".mkv", ".avi", ".mov", ".mp3", ".wav", ".flac" },
                ["Scripts_Code"] = new() { ".ps1", ".bat", ".cmd", ".py", ".cs", ".java", ".json", ".xml" }
            },
            Commandes = new List<CommandEntry>
            {
                new()
                {
                    Nom = "Debloat & Optimisation Windows (Chris Titus WinUtil)",
                    Categorie = "Debloat & Tweaks",
                    Type = "powershell",
                    Commande = "irm https://christitus.com/win | iex",
                    Interactif = true,
                    Admin = true,
                    Description = "Ouvre l'utilitaire graphique complet de Chris Titus Tech (Debloat, Tweaks, Installateurs, Mises à jour)."
                },
                new()
                {
                    Nom = "Lister les mises à jour disponibles (winget upgrade)",
                    Categorie = "Mises à jour",
                    Type = "powershell",
                    Commande = "winget upgrade --include-unknown",
                    Description = "Affiche tous les logiciels installés disposant d'une mise à jour via winget."
                },
                new()
                {
                    Nom = "Tout mettre à jour automatiquement (winget --all --include-unknown)",
                    Categorie = "Mises à jour",
                    Type = "powershell",
                    Commande = "winget upgrade --all --include-unknown --silent --accept-package-agreements --accept-source-agreements",
                    Admin = true,
                    Description = "Met à jour silencieusement toutes les applications gérées par winget."
                },
                new()
                {
                    Nom = "Nettoyer les fichiers temporaires (> 7 jours)",
                    Categorie = "Maintenance",
                    Type = "script_ps",
                    Fichier = "nettoyer_cache_temp.ps1",
                    Description = "Supprime en toute sécurité les fichiers temporaires anciens du dossier %TEMP%."
                },
                new()
                {
                    Nom = "Diagnostic réseau & DNS complet",
                    Categorie = "Réseau",
                    Type = "script_ps",
                    Fichier = "diagnostic_reseau.ps1",
                    Description = "Vérifie les interfaces IPv4 actives, la passerelle par défaut, les serveurs DNS et la connectivité."
                },
                new()
                {
                    Nom = "Vider le cache DNS Windows",
                    Categorie = "Réseau",
                    Type = "powershell",
                    Commande = "ipconfig /flushdns",
                    Description = "Réinitialise le cache de résolution DNS local."
                },
                new()
                {
                    Nom = "Vérifier l'espace disque (tous les lecteurs)",
                    Categorie = "Maintenance",
                    Type = "powershell",
                    Commande = "Get-PSDrive -PSProvider FileSystem | Select-Object Name, @{N='Utilise(Go)';E={[math]::Round($_.Used/1GB,2)}}, @{N='Libre(Go)';E={[math]::Round($_.Free/1GB,2)}} | Format-Table -AutoSize",
                    Description = "Affiche l'espace utilisé et disponible sur chaque partition."
                },
                new()
                {
                    Nom = "Réparer l'image système Windows (DISM / SFC)",
                    Categorie = "Maintenance",
                    Type = "script_ps",
                    Fichier = "reparer_systeme.ps1",
                    Admin = true,
                    Description = "Exécute DISM /RestoreHealth puis sfc /scannow pour réparer les fichiers système."
                }
            }
        };
    }

    public static AppConfig Load()
    {
        Directory.CreateDirectory(ScriptsDir);
        if (!File.Exists(ConfigPath))
        {
            var def = CreateDefault();
            Save(def);
            return def;
        }

        try
        {
            var raw = File.ReadAllText(ConfigPath);
            var cfg = JsonSerializer.Deserialize<AppConfig>(raw, JsonOpts) ?? CreateDefault();
            cfg.Categories ??= CreateDefault().Categories;
            cfg.Commandes ??= new List<CommandEntry>();
            return cfg;
        }
        catch
        {
            return CreateDefault();
        }
    }

    public static void Save(AppConfig cfg)
    {
        Directory.CreateDirectory(ScriptsDir);
        var json = JsonSerializer.Serialize(cfg, JsonOpts);
        File.WriteAllText(ConfigPath, json);
    }

    public static string[] ListLocalScripts()
    {
        Directory.CreateDirectory(ScriptsDir);
        var allowed = new[] { ".ps1", ".bat", ".cmd" };
        return Directory.EnumerateFiles(ScriptsDir)
            .Where(f => allowed.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
    }
}
