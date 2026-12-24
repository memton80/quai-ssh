using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quai.Core.Localization;
using Quai.Core.ReleaseNotes;
using Quai.Core.Storage;
using Quai.Core.Updates;
using Semver;

namespace Quai.Core.ViewModels;

/// <summary>Une version de la page « Nouveautés ».</summary>
public sealed class NewsVersionViewModel(ReleaseNote note, string badge, bool isAvailable)
{
    public string Version => note.Version;

    public string Title => note.Title;

    public string Date => note.Date;

    public IReadOnlyList<NoteBlock> Blocks => note.Blocks;

    /// <summary>« 1.2.7 · Vos fichiers mieux protégés ».</summary>
    public string Heading => Title.Length == 0 ? Version : $"{Version} · {Title}";

    /// <summary>« Installée », « Disponible » ou vide.</summary>
    public string Badge => badge;

    public bool HasBadge => badge.Length > 0;

    public bool IsInstalled => HasBadge && !isAvailable;

    /// <summary>Publiée mais pas encore installée.</summary>
    public bool IsAvailable => isAvailable;

    public Uri GitHubPage => GitHubReleaseSource.VersionPage(Version);

    /// <summary>Nom lu par les lecteurs d'écran dans la liste.</summary>
    public override string ToString() => HasBadge ? $"{Heading}, {Badge}" : Heading;
}

/// <summary>
/// Page « Nouveautés » : notes livrées avec l'application, complétées par celles des versions plus récentes quand une
/// mise à jour est disponible. Après une mise à jour, un point la signale dans le volet jusqu'à ce qu'elle soit ouverte.
/// </summary>
public sealed partial class NewsViewModel : ObservableObject
{
    // Enregistré après une mise à jour depuis une version qui n'avait pas cette page : tout y est nouveau.
    private const string NothingSeen = "0.0.0";

    private readonly IReleaseNotesSource _source;
    private readonly ISettingsService _settings;
    private readonly IStrings _strings;
    private readonly ILogger _logger;
    private readonly Func<IReadOnlyList<ReleaseNote>> _readInstalled;
    private readonly string _currentVersion;
    private readonly SemVersion? _current;
    private bool _loaded;

    public NewsViewModel(IReleaseNotesSource source, ISettingsService settings, IStrings strings, ILogger<NewsViewModel>? logger = null)
        : this(source, settings, strings, EmbeddedReleaseNotes.Read, AppInfo.Version, logger)
    {
    }

    internal NewsViewModel(
        IReleaseNotesSource source,
        ISettingsService settings,
        IStrings strings,
        Func<IReadOnlyList<ReleaseNote>> readInstalled,
        string currentVersion,
        ILogger<NewsViewModel>? logger = null)
    {
        _source = source;
        _settings = settings;
        _strings = strings;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _readInstalled = readInstalled;
        _currentVersion = currentVersion;
        _current = Parse(currentVersion);
    }

    /// <summary>De la plus récente à la plus ancienne ; vide avant <see cref="Load"/>.</summary>
    public ObservableCollection<NewsVersionViewModel> Versions { get; } = [];

    [ObservableProperty]
    public partial NewsVersionViewModel? SelectedVersion { get; set; }

    /// <summary>Quai a été mis à jour et la page n'a pas encore été ouverte.</summary>
    [ObservableProperty]
    public partial bool HasUnread { get; set; }

    /// <summary>
    /// Lit les notes livrées avec l'application, une seule fois et au premier besoin (page ouverte, mise à jour) : le
    /// démarrage habituel ne les lit pas.
    /// </summary>
    public void Load()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        foreach (var note in _readInstalled())
        {
            var badge = note.Version == _currentVersion ? _strings.Get("News_Installed") : string.Empty;
            Versions.Add(new NewsVersionViewModel(note, badge, isAvailable: false));
        }

        SelectedVersion = Find(_currentVersion) ?? Versions.FirstOrDefault();
    }

    /// <summary>Au démarrage : y a-t-il des notes que l'utilisateur n'a pas vues ?</summary>
    /// <param name="afterUpdate">Relancé par l'installateur au bout d'une mise à jour.</param>
    public void Start(bool afterUpdate)
    {
        var seen = Parse(_settings.Current.LastSeenNotes);
        if (seen is null)
        {
            if (!afterUpdate)
            {
                // Première installation : rien n'est « nouveau ».
                MarkSeen();
                return;
            }

            seen = Parse(NothingSeen)!;
            _settings.Update(s => s.LastSeenNotes = NothingSeen);
        }

        if (_current is null || seen.ComparePrecedenceTo(_current) >= 0)
        {
            return;
        }

        Load();
        HasUnread = Versions.Any(v => !v.IsAvailable && IsBetween(v.Version, seen, _current));
    }

    /// <summary>Page ouverte : le point disparaît.</summary>
    public void MarkSeen()
    {
        HasUnread = false;
        if (_current is null)
        {
            return;
        }

        _settings.Update(s =>
        {
            // Retour à une version plus ancienne : ce qui a déjà été vu le reste.
            if (Parse(s.LastSeenNotes) is not { } seen || seen.ComparePrecedenceTo(_current) < 0)
            {
                s.LastSeenNotes = _current.ToString();
            }
        });
    }

    /// <summary>
    /// Ajoute les notes des versions publiées depuis celle en cours. Sans réseau, ou si la réponse n'est pas celle attendue,
    /// la page garde les notes livrées avec l'application.
    /// </summary>
    public async Task LoadAvailableAsync(AvailableUpdate update, CancellationToken cancellationToken = default)
    {
        Load();
        try
        {
            var latest = Parse(update.Version);
            var published = ReleaseNotesParser.Parse(await _source.GetAsync(update.Tag, cancellationToken) ?? string.Empty);
            var index = 0;
            foreach (var note in published.Where(n => _current is not null && IsBetween(n.Version, _current, latest) && Find(n.Version) is null))
            {
                Versions.Insert(index++, new NewsVersionViewModel(note, _strings.Get("News_Available"), isAvailable: true));
            }

            _logger.LogInformation("Notes de {Count} version(s) à venir lues sur GitHub", index);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Notes de la version {Version} illisibles ({Error})", update.Version, ex.GetType().Name);
        }
    }

    /// <summary>Sélectionne une version ; faux si ses notes ne sont pas connues (la sélection ne change pas).</summary>
    public bool Show(string version)
    {
        Load();
        if (Find(version) is not { } found)
        {
            return false;
        }

        SelectedVersion = found;
        return true;
    }

    private NewsVersionViewModel? Find(string version) => Versions.FirstOrDefault(v => v.Version == version);

    /// <summary>Plus récente que <paramref name="after"/>, sans dépasser <paramref name="upTo"/>.</summary>
    private static bool IsBetween(string version, SemVersion after, SemVersion? upTo) =>
        Parse(version) is { } parsed && parsed.ComparePrecedenceTo(after) > 0 && upTo is not null && parsed.ComparePrecedenceTo(upTo) <= 0;

    private static SemVersion? Parse(string version) => SemVersion.TryParse(version, SemVersionStyles.Strict, out var parsed) ? parsed : null;
}
