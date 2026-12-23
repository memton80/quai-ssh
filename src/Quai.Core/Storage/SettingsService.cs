using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quai.Core.Models;

namespace Quai.Core.Storage;

/// <summary>Réglages de l'application, enregistrés à chaque modification et relus si une autre fenêtre de Quai les change.</summary>
public interface ISettingsService
{
    /// <summary>Déclenché après chaque modification enregistrée.</summary>
    event EventHandler? Changed;

    /// <summary>Copie des réglages en vigueur.</summary>
    AppSettings Current { get; }

    /// <summary>Applique une modification, l'enregistre et notifie si quelque chose a changé.</summary>
    void Update(Action<AppSettings> change);
}

public sealed class JsonSettingsService : ISettingsService
{
    private readonly SharedJsonFile<AppSettings> _file;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();

    // Révision que cette fenêtre applique : celle de sa première lecture, puis de sa dernière annonce.
    private int? _applied;

    public JsonSettingsService(AppPaths paths, ILogger<JsonSettingsService>? logger = null)
        : this(paths.SettingsFile, logger)
    {
    }

    public JsonSettingsService(string path, ILogger<JsonSettingsService>? logger = null)
    {
        _logger = logger ?? NullLogger<JsonSettingsService>.Instance;
        _file = new SharedJsonFile<AppSettings>(path, QuaiJsonContext.Default.AppSettings, _logger);
    }

    public event EventHandler? Changed;

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return Load().Clone();
            }
        }
    }

    public void Update(Action<AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            var current = Load();
            var updated = current.Clone();
            change(updated);
            updated.Normalize();
            if (!Same(current, updated))
            {
                try
                {
                    _file.Write(updated);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Le réglage reste appliqué pour cette session même s'il n'a pas pu être enregistré.
                    _logger.LogWarning(ex, "Enregistrement des réglages impossible");
                }
            }

            // Déjà dans le fichier ne veut pas dire déjà appliqué ici : une autre fenêtre a pu faire le même choix avant.
            if (_file.Revision == _applied)
            {
                return;
            }

            _applied = _file.Revision;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Rien n'a changé si le fichier serait le même. Pas de comparaison champ par champ : un réglage oublié n'y serait
    /// jamais enregistré, sans que rien ne le signale.
    /// </summary>
    private static bool Same(AppSettings a, AppSettings b) =>
        JsonSerializer.Serialize(a, QuaiJsonContext.Default.AppSettings) == JsonSerializer.Serialize(b, QuaiJsonContext.Default.AppSettings);

    private AppSettings Load()
    {
        AppSettings settings;
        try
        {
            settings = _file.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Réglages inaccessibles, valeurs par défaut en attendant");
            settings = new AppSettings();
        }

        _applied ??= _file.Revision;
        settings.Normalize();
        return settings;
    }
}
