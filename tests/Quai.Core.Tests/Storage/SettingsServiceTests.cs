using Quai.Core.Local;
using Quai.Core.Models;
using Quai.Core.Storage;
using Quai.Core.Tests.Support;
using Quai.Core.ViewModels;

namespace Quai.Core.Tests.Storage;

public class SettingsServiceTests
{
    [Fact]
    public void Defaults_apply_when_there_is_no_file()
    {
        using var temp = new TempDirectory();
        var settings = new JsonSettingsService(temp.File("settings.json")).Current;

        Assert.Equal(AppTheme.System, settings.Theme);
        Assert.Equal("Cascadia Mono", settings.TerminalFontFamily);
        Assert.Equal(12, settings.TerminalFontSize);
        Assert.True(settings.TerminalFluentBackground);
    }

    [Fact]
    public void A_file_from_an_older_version_gets_the_fluent_background()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        File.WriteAllText(path, """{ "theme": "dark", "terminalFontFamily": "Consolas", "terminalFontSize": 14, "checkForUpdates": true }""");

        var settings = new JsonSettingsService(path).Current;

        Assert.True(settings.TerminalFluentBackground);
        Assert.Equal("Consolas", settings.TerminalFontFamily);
    }

    [Fact]
    public void The_classic_background_choice_is_persisted()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        var service = new JsonSettingsService(path);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;

        service.Update(s => s.TerminalFluentBackground = false);
        service.Update(s => s.TerminalFluentBackground = false);

        Assert.Equal(1, notifications);
        Assert.False(new JsonSettingsService(path).Current.TerminalFluentBackground);
        Assert.Contains("\"terminalFluentBackground\": false", File.ReadAllText(path));
    }

    [Fact]
    public void Choosing_the_current_value_again_is_not_announced()
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));
        var notifications = 0;
        service.Changed += (_, _) => notifications++;

        service.Update(s => s.Theme = AppTheme.System);

        Assert.Equal(0, notifications);
    }

    [Fact]
    public void Updates_are_persisted_and_announced_once()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        var service = new JsonSettingsService(path);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;

        service.Update(s =>
        {
            s.Theme = AppTheme.Dark;
            s.TerminalFontFamily = " Consolas ";
            s.TerminalFontSize = 18;
        });
        service.Update(s => s.Theme = AppTheme.Dark);

        Assert.Equal(1, notifications);
        var reloaded = new JsonSettingsService(path).Current;
        Assert.Equal(AppTheme.Dark, reloaded.Theme);
        Assert.Equal("Consolas", reloaded.TerminalFontFamily);
        Assert.Equal(18, reloaded.TerminalFontSize);
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(path));
    }

    [Fact]
    public void The_local_shell_chosen_on_the_settings_page_is_saved()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var shells = new TwoShells();
        var page = new SettingsViewModel(new JsonSettingsService(paths), paths, shells);
        Assert.Equal(0, page.LocalShellIndex);

        page.LocalShellIndex = 1;

        // Au lancement suivant : le réglage est relu, et le bouton « Terminal local » ouvre ce shell.
        var reloaded = new JsonSettingsService(paths);
        Assert.Equal("cmd", reloaded.Current.LocalShell);
        Assert.Equal(1, new SettingsViewModel(reloaded, paths, shells).LocalShellIndex);
        var terminals = new TerminalsViewModel(new FakeSessionFactory(), new KeyStrings(), new ImmediateDispatcher(), settings: reloaded, shells: shells);
        Assert.Equal("Invite de commandes", terminals.OpenLocal()!.Title);
    }

    /// <summary>Un réglage oublié dans la comparaison « rien n'a changé » ne serait jamais enregistré : tous sont passés en revue.</summary>
    [Theory]
    [MemberData(nameof(EverySetting))]
    public void Every_setting_changed_alone_is_saved_and_announced(string name)
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        var service = new JsonSettingsService(path);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;
        var property = typeof(AppSettings).GetProperty(name)!;
        object changed = property.GetValue(new AppSettings()) switch
        {
            bool value => !value,
            int value => value + 1,
            string value => value + "x",
            AppTheme.System => AppTheme.Dark,
            var other => throw new InvalidOperationException($"Type à prévoir dans ce test : {name} ({other?.GetType().Name})."),
        };

        service.Update(s => property.SetValue(s, changed));

        Assert.Equal(changed, property.GetValue(service.Current));
        Assert.Equal(changed, property.GetValue(new JsonSettingsService(path).Current));
        Assert.Equal(1, notifications);
    }

    public static TheoryData<string> EverySetting() =>
        [.. typeof(AppSettings).GetProperties().Where(p => p.CanWrite).Select(p => p.Name)];

    private sealed class TwoShells : ILocalShellCatalog
    {
        public IReadOnlyList<LocalShell> GetShells() =>
        [
            new("pwsh", "PowerShell", @"C:\Program Files\PowerShell\7\pwsh.exe", ["-NoLogo"]),
            new("cmd", "Invite de commandes", @"C:\Windows\System32\cmd.exe", []),
        ];
    }

    [Fact]
    public void Current_is_a_copy()
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));

        service.Current.TerminalFontSize = 30;

        Assert.Equal(12, service.Current.TerminalFontSize);
    }

    [Theory]
    [InlineData(2, 8)]
    [InlineData(500, 32)]
    [InlineData(16, 16)]
    public void Font_size_is_clamped(int requested, int expected)
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));

        service.Update(s => s.TerminalFontSize = requested);

        Assert.Equal(expected, service.Current.TerminalFontSize);
    }

    [Fact]
    public void Out_of_range_values_in_the_file_are_repaired()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        File.WriteAllText(path, """{ "theme": 42, "terminalFontFamily": "  ", "terminalFontSize": -3 }""");

        var settings = new JsonSettingsService(path).Current;

        Assert.Equal(AppTheme.System, settings.Theme);
        Assert.Equal("Cascadia Mono", settings.TerminalFontFamily);
        Assert.Equal(8, settings.TerminalFontSize);
    }

    [Fact]
    public void A_corrupt_file_falls_back_to_defaults_and_is_set_aside()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        File.WriteAllText(path, "pas du json");

        var service = new JsonSettingsService(path);

        Assert.Equal(12, service.Current.TerminalFontSize);
        Assert.Single(Directory.GetFiles(temp.Path, "settings.json.corrompu-*"));
    }

    [Fact]
    public void The_view_model_reflects_and_saves_each_change()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var service = new JsonSettingsService(paths);
        service.Update(s => s.Theme = AppTheme.Light);
        var notifications = 0;
        service.Changed += (_, _) => notifications++;

        var vm = new SettingsViewModel(service, paths);
        Assert.Equal(1, vm.ThemeIndex);
        Assert.Equal(12, vm.TerminalFontSize);
        Assert.True(vm.TerminalFluentBackground);
        Assert.Equal(0, notifications);

        vm.ThemeIndex = 2;
        vm.TerminalFontFamily = "Consolas";
        vm.TerminalFontSize = 17.6;
        vm.TerminalFluentBackground = false;

        var saved = new JsonSettingsService(paths).Current;
        Assert.Equal(AppTheme.Dark, saved.Theme);
        Assert.Equal("Consolas", saved.TerminalFontFamily);
        Assert.Equal(18, saved.TerminalFontSize);
        Assert.False(saved.TerminalFluentBackground);
        Assert.Equal(4, notifications);
        Assert.False(new SettingsViewModel(service, paths).TerminalFluentBackground);
        Assert.Equal(temp.Path, vm.DataDirectory);
        Assert.Contains("Consolas", vm.SuggestedFonts);
    }

    [Fact]
    public void Transient_empty_input_is_not_saved_and_reset_restores_defaults()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path);
        var service = new JsonSettingsService(paths);
        var vm = new SettingsViewModel(service, paths) { TerminalFontFamily = "Consolas", TerminalFontSize = 20 };

        vm.TerminalFontFamily = string.Empty;
        vm.TerminalFontSize = double.NaN;
        vm.ThemeIndex = 9;
        Assert.Equal("Consolas", service.Current.TerminalFontFamily);
        Assert.Equal(20, service.Current.TerminalFontSize);
        Assert.Equal(AppTheme.System, service.Current.Theme);

        vm.ResetTerminalFontCommand.Execute(null);
        Assert.Equal("Cascadia Mono", service.Current.TerminalFontFamily);
        Assert.Equal(12, service.Current.TerminalFontSize);
        Assert.Equal(12, vm.TerminalFontSize);
    }

    [Fact]
    public void The_version_has_no_build_metadata()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+", AppInfo.Version);
        Assert.DoesNotContain("+", AppInfo.Version);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(0, 0)]
    [InlineData(-4, 0)]
    [InlineData(2, 5)]
    [InlineData(9000, 600)]
    public void Keepalive_is_kept_within_bounds_and_zero_disables_it(int typed, int applied)
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));

        service.Update(s => s.KeepAliveSeconds = typed);

        Assert.Equal(applied, service.Current.KeepAliveSeconds);
        Assert.Equal(applied, new JsonSettingsService(temp.File("settings.json")).Current.KeepAliveSeconds);
        Assert.Equal(applied == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(applied), service.Current.KeepAliveInterval);
    }

    [Fact]
    public void Older_files_get_the_default_keepalive_and_automatic_reconnection()
    {
        using var temp = new TempDirectory();
        var path = temp.File("settings.json");
        File.WriteAllText(path, """{ "theme": "dark", "terminalFontSize": 14 }""");

        var settings = new JsonSettingsService(path).Current;

        Assert.Equal(AppSettings.DefaultKeepAliveSeconds, settings.KeepAliveSeconds);
        Assert.True(settings.AutoReconnect);
    }

    [Fact]
    public void The_connector_reads_the_keepalive_from_the_settings_at_each_connection()
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));
        var prompts = new ScriptedPrompts();
        var connector = new Quai.Core.Ssh.SshConnector(
            new Quai.Core.Ssh.KnownHostsStore(temp.File("known_hosts")), new InMemorySecretStore(), prompts, prompts, settings: service);

        Assert.Equal(TimeSpan.FromSeconds(30), connector.KeepAliveInterval);
        service.Update(s => s.KeepAliveSeconds = 0);
        Assert.Equal(Timeout.InfiniteTimeSpan, connector.KeepAliveInterval);
    }

    [Fact]
    public void The_settings_page_shows_the_keepalive_actually_applied()
    {
        using var temp = new TempDirectory();
        var service = new JsonSettingsService(temp.File("settings.json"));
        var page = new SettingsViewModel(service, new AppPaths(temp.Path));

        page.KeepAliveSeconds = 2;
        Assert.Equal(5, page.KeepAliveSeconds);
        page.AutoReconnect = false;

        Assert.Equal(5, service.Current.KeepAliveSeconds);
        Assert.False(service.Current.AutoReconnect);
    }
}
