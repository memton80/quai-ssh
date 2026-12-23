using Quai.Core.Models;
using Quai.Core.Sftp;
using Quai.Core.Storage;
using Quai.Core.Tests.Support;
using Quai.Core.ViewModels;

namespace Quai.Core.Tests.Storage;

/// <summary>
/// Deux fenêtres de Quai ouvertes en même temps (deux processus) partagent les mêmes fichiers : ce que l'une enregistre
/// n'est ni effacé ni ignoré par l'autre.
/// </summary>
public sealed class TwoWindowsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private (JsonConnectionRepository First, JsonConnectionRepository Second) OpenBookTwice(params ConnectionProfile[] saved)
    {
        var path = _temp.File("connections.json");
        foreach (var profile in saved)
        {
            new JsonConnectionRepository(path).Save(profile);
        }

        // Les deux fenêtres ont affiché le carnet avant toute modification.
        var windows = (new JsonConnectionRepository(path), new JsonConnectionRepository(path));
        Assert.Equal(saved.Length, windows.Item1.GetAll().Count);
        Assert.Equal(saved.Length, windows.Item2.GetAll().Count);
        return windows;
    }

    private string[] NamesOnDisk() => Names(new JsonConnectionRepository(_temp.File("connections.json")));

    private static string[] Names(IConnectionRepository repository) => [.. repository.GetAll().Select(c => c.Name)];

    // ---- Carnet --------------------------------------------------------------------------------

    [Fact]
    public void Connections_added_in_each_window_are_all_kept()
    {
        var (first, second) = OpenBookTwice();

        first.Save(new ConnectionProfile { Name = "A", Host = "a" });
        second.Save(new ConnectionProfile { Name = "B", Host = "b" });
        first.Save(new ConnectionProfile { Name = "C", Host = "c" });

        Assert.Equal(["A", "B", "C"], NamesOnDisk());
        Assert.Equal(["A", "B", "C"], Names(first));
        Assert.Equal(["A", "B", "C"], Names(second));
    }

    [Fact]
    public void A_connection_deleted_in_one_window_is_not_brought_back_by_the_other()
    {
        var old = new ConnectionProfile { Name = "Ancienne", Host = "a" };
        var (first, second) = OpenBookTwice(old);

        Assert.True(first.Delete(old.Id));
        second.Save(new ConnectionProfile { Name = "Nouvelle", Host = "b" });

        Assert.Equal(["Nouvelle"], NamesOnDisk());
        Assert.Null(second.Find(old.Id));
        Assert.False(second.Delete(old.Id));
    }

    [Fact]
    public void A_connection_opened_in_one_window_shows_what_the_other_has_changed()
    {
        var profile = new ConnectionProfile { Name = "Web", Host = "ancien.example.org" };
        var (first, second) = OpenBookTwice(profile);

        profile.Host = "nouveau.example.org";
        first.Save(profile);

        Assert.Equal("nouveau.example.org", second.Find(profile.Id)!.Host);
    }

    [Theory]
    [InlineData("{ pas du json")]
    [InlineData("")]
    public void A_book_damaged_while_running_does_not_cost_the_connections_in_memory(string damaged)
    {
        var (window, _) = OpenBookTwice(new ConnectionProfile { Name = "A", Host = "a" });
        File.WriteAllText(_temp.File("connections.json"), damaged);

        Assert.Equal(["A"], Names(window));
        window.Save(new ConnectionProfile { Name = "B", Host = "b" });

        Assert.Equal(["A", "B"], NamesOnDisk());
    }

    [Fact]
    public void A_book_removed_while_running_is_written_again_in_full()
    {
        var (window, _) = OpenBookTwice(new ConnectionProfile { Name = "A", Host = "a" });
        File.Delete(_temp.File("connections.json"));

        Assert.Equal(["A"], Names(window));
        window.Save(new ConnectionProfile { Name = "B", Host = "b" });

        Assert.Equal(["A", "B"], NamesOnDisk());
    }

    // ---- Snippets et réglages --------------------------------------------------------------------

    [Fact]
    public void Snippets_added_in_each_window_are_all_kept()
    {
        var path = _temp.File("snippets.json");
        var (first, second) = (new JsonSnippetRepository(path), new JsonSnippetRepository(path));
        Assert.Empty(first.GetAll());
        Assert.Empty(second.GetAll());

        first.Save(new Snippet { Name = "Disque", Command = "df -h" });
        second.Save(new Snippet { Name = "Mémoire", Command = "free -h" });

        Assert.Equal(["Disque", "Mémoire"], new JsonSnippetRepository(path).GetAll().Select(s => s.Name));
        Assert.Equal(["Disque", "Mémoire"], first.GetAll().Select(s => s.Name));
    }

    [Fact]
    public void Settings_changed_in_each_window_are_all_kept()
    {
        var path = _temp.File("settings.json");
        var (first, second) = (new JsonSettingsService(path), new JsonSettingsService(path));
        Assert.Equal(first.Current.TerminalFontSize, second.Current.TerminalFontSize);

        first.Update(s => s.Theme = AppTheme.Dark);
        second.Update(s => s.TerminalFontSize = 18);

        var saved = new JsonSettingsService(path).Current;
        Assert.Equal((AppTheme.Dark, 18), (saved.Theme, saved.TerminalFontSize));
        Assert.Equal((AppTheme.Dark, 18), (first.Current.Theme, first.Current.TerminalFontSize));
    }

    [Fact]
    public void Two_saves_with_the_same_date_and_size_are_told_apart()
    {
        // La date des fichiers avance par pas (16 ms sous Windows) : elle ne suffit pas à voir deux enregistrements rapprochés.
        var path = _temp.File("settings.json");
        var (first, second) = (new JsonSettingsService(path), new JsonSettingsService(path));
        first.Update(s => s.TerminalFontSize = 14);
        var date = File.GetLastWriteTimeUtc(path);

        second.Update(s => s.TerminalFontSize = 18);
        File.SetLastWriteTimeUtc(path, date);

        Assert.Equal(18, first.Current.TerminalFontSize);
    }

    [Fact]
    public void A_setting_already_chosen_in_one_window_still_applies_when_chosen_in_the_other()
    {
        // Seconde fenêtre encore en thème clair : y choisir « sombre » doit l'assombrir, même si le fichier le dit déjà.
        var path = _temp.File("settings.json");
        var (first, second) = (new JsonSettingsService(path), new JsonSettingsService(path));
        Assert.Equal(first.Current.Theme, second.Current.Theme);
        first.Update(s => s.Theme = AppTheme.Dark);
        var applied = 0;
        second.Changed += (_, _) => applied++;

        second.Update(s => s.Theme = AppTheme.Dark);
        second.Update(s => s.Theme = AppTheme.Dark);

        Assert.Equal(1, applied);
    }

    // ---- Retour dans une fenêtre ---------------------------------------------------------------------

    [Fact]
    public void Coming_back_to_a_window_shows_what_the_other_has_saved()
    {
        var (first, second) = OpenBookTwice();
        var snippets = _temp.File("snippets.json");
        var book = new ConnectionsViewModel(second, new InMemorySecretStore(), new FakeDialogService(), new KeyStrings());
        var page = new SnippetsViewModel(new JsonSnippetRepository(snippets), second, new FakeDialogService(), new KeyStrings());
        Assert.True(book.IsEmpty && page.IsEmpty);
        first.Save(new ConnectionProfile { Name = "Web", Host = "web", Folder = "Prod" });
        new JsonSnippetRepository(snippets).Save(new Snippet { Name = "Disque", Command = "df -h" });

        book.Refresh();
        page.Refresh();

        Assert.Equal("Web", Assert.Single(book.Connections).Name);
        Assert.Contains(book.Filters, f => f is { Kind: ConnectionFilterKind.Folder, Value: "Prod" });
        Assert.Equal("Disque", Assert.Single(page.Items).Name);
    }

    [Fact]
    public void Coming_back_to_a_window_leaves_an_unchanged_list_alone()
    {
        // Mêmes éléments, pas des copies : la liste garde sa sélection et sa position.
        var (_, window) = OpenBookTwice(new ConnectionProfile { Name = "Web", Host = "web" });
        var snippets = new JsonSnippetRepository(_temp.File("snippets.json"));
        snippets.Save(new Snippet { Name = "Disque", Command = "df -h" });
        var book = new ConnectionsViewModel(window, new InMemorySecretStore(), new FakeDialogService(), new KeyStrings());
        var page = new SnippetsViewModel(snippets, window, new FakeDialogService(), new KeyStrings());
        var (connection, snippet) = (book.Connections[0], page.Items[0]);

        book.Refresh();
        page.Refresh();

        Assert.Same(connection, book.Connections[0]);
        Assert.Same(snippet, page.Items[0]);
    }

    // ---- Fichiers distants en cours de modification -------------------------------------------------

    private void StartWindow(RemoteEditFiles files) =>
        _ = new SftpSessionsViewModel(new FakeSessionFactory(), new FakeDialogService(), new KeyStrings(), new ImmediateDispatcher(), editFiles: files);

    [Fact]
    public void Opening_a_second_window_keeps_the_files_being_edited_in_the_first()
    {
        using var first = new RemoteEditFiles(_temp.File("edits"));
        StartWindow(first);
        var copy = first.NewLocalPath("nginx.conf");
        File.WriteAllText(copy, "modification en cours");

        using var second = new RemoteEditFiles(_temp.File("edits"));
        StartWindow(second);

        Assert.Equal("modification en cours", File.ReadAllText(copy));
    }

    [Fact]
    public void Copies_left_by_a_window_that_is_gone_are_removed_without_touching_the_others()
    {
        using var running = new RemoteEditFiles(_temp.File("edits"));
        var kept = running.NewLocalPath("en-cours.txt");
        File.WriteAllText(kept, "en cours");
        string left;
        using (var gone = new RemoteEditFiles(_temp.File("edits")))
        {
            left = gone.NewLocalPath("reste.txt");
            File.WriteAllText(left, "reste");
        }

        using var starting = new RemoteEditFiles(_temp.File("edits"));
        StartWindow(starting);

        Assert.False(File.Exists(left));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void Copies_left_by_an_earlier_version_are_removed()
    {
        // Jusqu'à la 1.2.6 : « edits\<guid>\<nom> », sans rien qui signale une fenêtre ouverte.
        var left = _temp.File(Path.Combine("edits", Guid.NewGuid().ToString("N"), "ancien.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(left)!);
        File.WriteAllText(left, "reste");

        using var starting = new RemoteEditFiles(_temp.File("edits"));
        StartWindow(starting);

        Assert.False(File.Exists(left));
    }
}
