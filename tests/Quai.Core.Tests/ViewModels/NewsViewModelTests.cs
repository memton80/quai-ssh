using Quai.Core.ReleaseNotes;
using Quai.Core.Storage;
using Quai.Core.Tests.Support;
using Quai.Core.Updates;
using Quai.Core.ViewModels;

namespace Quai.Core.Tests.ViewModels;

public sealed class NewsViewModelTests : IDisposable
{
    private const string Installed = "## 1.2.0 · Deux\n\n*2 mai 2027*\n\ntexte\n\n## 1.1.0 · Un\n\ntexte\n\n## 1.0.0 · Zéro\n\ntexte";

    private const string Published = "## 1.4.0 · Pas encore proposée\n\n## 1.3.0 · Trois\n\nneuf\n\n## 1.2.1 · Sautée\n\nneuf\n\n" + "## 1.2.0 · Réécrite\n\n## 1.1.0 · Un";

    private readonly TempDirectory _temp = new();
    private readonly JsonSettingsService _settings;
    private int _reads;

    public NewsViewModelTests() => _settings = new JsonSettingsService(_temp.File("settings.json"));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void The_installed_version_is_marked_and_selected()
    {
        var news = News("1.1.0");

        Assert.Equal(["1.2.0", "1.1.0", "1.0.0"], news.Versions.Select(v => v.Version));
        Assert.Equal(["", "News_Installed", ""], news.Versions.Select(v => v.Badge));
        Assert.Equal("1.1.0", news.SelectedVersion?.Version);
        Assert.Equal("1.1.0 · Un", news.SelectedVersion?.Heading);
        Assert.Equal("1.1.0 · Un, News_Installed", news.SelectedVersion?.ToString());
        Assert.Equal("https://github.com/memton80/quai-ssh/releases/tag/v1.1.0", news.SelectedVersion?.GitHubPage.AbsoluteUri);
    }

    [Fact]
    public void A_ci_build_shows_the_latest_notes_without_any_mark()
    {
        var news = News("0.0.0-ci.12");
        news.Start(afterUpdate: false);

        Assert.Equal("1.2.0", news.SelectedVersion?.Version);
        Assert.All(news.Versions, v => Assert.False(v.HasBadge));
        Assert.False(news.HasUnread);
    }

    [Fact]
    public void A_first_installation_has_nothing_unread()
    {
        var news = News("1.2.0");
        news.Start(afterUpdate: false);

        Assert.False(news.HasUnread);
        Assert.Equal("1.2.0", _settings.Current.LastSeenNotes);
    }

    [Fact]
    public void After_an_update_the_mark_stays_until_the_page_is_opened()
    {
        Started("1.1.0");

        Assert.True(Started("1.2.0").HasUnread);
        var restarted = Started("1.2.0");
        Assert.True(restarted.HasUnread);

        restarted.MarkSeen();

        Assert.False(restarted.HasUnread);
        Assert.False(Started("1.2.0").HasUnread);
    }

    /// <summary>Versions jusqu'à la 1.2.7 : pas de page, donc rien d'enregistré ; seul l'installateur dit que c'est une mise à jour.</summary>
    [Fact]
    public void An_update_from_a_version_without_this_page_is_marked_even_after_a_restart()
    {
        Assert.True(Started("1.2.0", afterUpdate: true).HasUnread);
        Assert.True(Started("1.2.0").HasUnread);
    }

    [Fact]
    public void The_notes_are_read_once_and_never_by_an_ordinary_start()
    {
        Started("1.2.0");
        var news = Started("1.2.0");
        Assert.Equal(0, _reads);

        news.Load();
        news.Load();
        Assert.True(news.Show("1.1.0"));

        Assert.Equal(1, _reads);
        Assert.Equal("1.1.0", news.SelectedVersion?.Version);
    }

    [Fact]
    public void An_update_without_any_notes_is_not_marked()
    {
        Started("1.2.0");

        Assert.False(Started("1.2.5").HasUnread);
    }

    [Fact]
    public void Going_back_to_an_older_version_marks_nothing_and_forgets_nothing()
    {
        Started("1.2.0");

        var older = Started("1.1.0");
        Assert.False(older.HasUnread);
        older.MarkSeen();

        Assert.False(Started("1.2.0").HasUnread);
    }

    [Fact]
    public void An_unreadable_setting_counts_as_a_first_installation()
    {
        _settings.Update(s => s.LastSeenNotes = "n'importe quoi");

        Assert.False(Started("1.2.0").HasUnread);
        Assert.Equal("1.2.0", _settings.Current.LastSeenNotes);
    }

    [Fact]
    public async Task The_notes_of_every_skipped_version_are_added_on_top()
    {
        var source = new FakeSource(Published);
        var news = News("1.2.0", source);
        var selected = news.SelectedVersion;

        await news.LoadAvailableAsync(Update("1.3.0"), TestContext.Current.CancellationToken);

        Assert.Equal("v1.3.0", source.Tag);
        Assert.Equal(["1.3.0", "1.2.1", "1.2.0", "1.1.0", "1.0.0"], news.Versions.Select(v => v.Version));
        Assert.Equal(["News_Available", "News_Available", "News_Installed", "", ""], news.Versions.Select(v => v.Badge));
        Assert.Equal([true, true, false, false, false], news.Versions.Select(v => v.IsAvailable));
        Assert.Equal("Deux", news.Versions[2].Title); // les notes installées ne sont pas remplacées
        Assert.Same(selected, news.SelectedVersion);
        Assert.False(news.HasUnread);
    }

    [Fact]
    public async Task Loading_twice_adds_nothing_twice()
    {
        var news = News("1.2.0", new FakeSource(Published));

        await news.LoadAvailableAsync(Update("1.3.0"), TestContext.Current.CancellationToken);
        await news.LoadAvailableAsync(Update("1.3.0"), TestContext.Current.CancellationToken);

        Assert.Equal(5, news.Versions.Count);
    }

    [Fact]
    public async Task The_available_version_can_be_shown_once_its_notes_are_there()
    {
        var news = News("1.2.0", new FakeSource(Published));
        Assert.False(news.Show("1.3.0"));
        Assert.Equal("1.2.0", news.SelectedVersion?.Version);

        await news.LoadAvailableAsync(Update("1.3.0"), TestContext.Current.CancellationToken);

        Assert.True(news.Show("1.3.0"));
        Assert.Equal("1.3.0", news.SelectedVersion?.Version);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Without_an_answer_the_installed_notes_stay(FakeSource source)
    {
        var news = News("1.2.0", source);

        await news.LoadAvailableAsync(Update("1.3.0"), TestContext.Current.CancellationToken);

        Assert.Equal(3, news.Versions.Count);
        Assert.False(news.Show("1.3.0"));
    }

    public static TheoryData<FakeSource> Failures() =>
    [
        new FakeSource(null),
        new FakeSource("<html>page d'erreur</html>"),
        new FakeSource(null, new HttpRequestException("pas de réseau")),
        new FakeSource(null, new TaskCanceledException("délai dépassé")),
    ];

    /// <summary>La vraie page : notes embarquées et version en cours.</summary>
    [Fact]
    public void The_application_shows_its_own_notes()
    {
        var news = new NewsViewModel(new FakeSource(null), _settings, new KeyStrings());
        news.Load();

        Assert.Equal(EmbeddedReleaseNotes.Read().Count, news.Versions.Count);
        Assert.Equal(AppInfo.Version, news.SelectedVersion?.Version);
    }

    private NewsViewModel Started(string version, bool afterUpdate = false)
    {
        var news = Unloaded(version);
        news.Start(afterUpdate);
        return news;
    }

    private NewsViewModel News(string version, FakeSource? source = null)
    {
        var news = Unloaded(version, source);
        news.Load();
        return news;
    }

    private NewsViewModel Unloaded(string version, FakeSource? source = null) =>
        new(source ?? new FakeSource(null), _settings, new KeyStrings(), ReadInstalled, version);

    private IReadOnlyList<ReleaseNote> ReadInstalled()
    {
        _reads++;
        return ReleaseNotesParser.Parse(Installed);
    }

    private static AvailableUpdate Update(string version) =>
        new(version, $"v{version}", GitHubReleaseSource.VersionPage(version));

    public sealed class FakeSource(string? markdown, Exception? error = null) : IReleaseNotesSource
    {
        public string? Tag { get; private set; }

        public Task<string?> GetAsync(string tag, CancellationToken cancellationToken = default)
        {
            Tag = tag;
            return error is null ? Task.FromResult(markdown) : Task.FromException<string?>(error);
        }
    }
}
