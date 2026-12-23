using Quai.Core.Models;
using Quai.Core.Sftp;
using Quai.Core.Ssh;
using Quai.Core.Tests.Support;
using Renci.SshNet.Common;

namespace Quai.Core.Tests.Integration;

/// <summary>Opérations SFTP réelles sur le serveur OpenSSH de test.</summary>
public sealed class SftpSessionTests : IAsyncLifetime
{
    private readonly TempDirectory _local = new();
    private ISftpSession _session = null!;
    private SftpTransferEngine _engine = null!;
    private string _remoteRoot = string.Empty;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (string.IsNullOrEmpty(SshTestServer.Host))
        {
            return;
        }

        _session = await OpenAsync();
        _engine = new SftpTransferEngine(_session);
        _remoteRoot = RemotePath.Combine(_session.HomeDirectory, "quai-" + Guid.NewGuid().ToString("N"));
        await _session.CreateDirectoryAsync(_remoteRoot, Token);
    }

    public async ValueTask DisposeAsync()
    {
        if (_session is not null)
        {
            try
            {
                await _engine.DeleteAsync(new RemoteEntry("root", _remoteRoot, true, false, 0, DateTime.Now, 0), CancellationToken.None);
            }
            catch (Exception)
            {
                // Déjà supprimé par le test.
            }

            await _session.DisposeAsync();
        }

        _local.Dispose();
    }

    private Task<ISftpSession> OpenAsync(int? port = null) => new SshSessionFactory(Connector()).OpenSftpAsync(Profile(port), Token);

    private SshConnector Connector()
    {
        var prompts = new ScriptedPrompts();
        return new SshConnector(new KnownHostsStore(_local.File("known_hosts")), new InMemorySecretStore(), prompts, prompts);
    }

    private static ConnectionProfile Profile(int? port)
    {
        var profile = SshTestServer.KeyProfile(SshTestServer.KeyFile);
        profile.Port = port ?? profile.Port;
        return profile;
    }

    private string Remote(string name) => RemotePath.Combine(_remoteRoot, name);

    private string LocalFile(string name, string content)
    {
        var path = _local.File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task<RemoteEntry> EntryAsync(string name) =>
        (await _session.ListAsync(_remoteRoot, Token)).Single(e => e.Name == name);

    [Fact]
    public async Task The_home_directory_is_absolute_and_listable()
    {
        SshTestServer.SkipUnlessAvailable();

        Assert.StartsWith("/", _session.HomeDirectory);
        Assert.True(_session.IsConnected);
        var entries = await _session.ListAsync(_session.HomeDirectory, Token);
        Assert.Contains(entries, e => e.FullPath == _remoteRoot && e.IsDirectory);
        Assert.DoesNotContain(entries, e => e.Name is "." or "..");
    }

    [Fact]
    public async Task A_file_round_trips_with_its_content_size_and_date()
    {
        SshTestServer.SkipUnlessAvailable();
        var source = LocalFile("envoi.txt", "Bonjour, quai ! é è à\n");
        var stamp = new DateTime(2024, 5, 17, 10, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, stamp);
        var uploaded = new List<long>();

        await _engine.UploadAsync(source, _remoteRoot, overwrite: true, new Collector(uploaded), Token);

        var entry = await EntryAsync("envoi.txt");
        Assert.False(entry.IsDirectory);
        Assert.Equal(new FileInfo(source).Length, entry.Size);
        Assert.Equal(stamp, entry.LastWriteTime.ToUniversalTime());
        Assert.Equal(entry.Size, uploaded[^1]);

        var target = Directory.CreateDirectory(_local.File("retour")).FullName;
        var downloaded = new List<long>();
        await _engine.DownloadAsync(entry, target, overwrite: true, new Collector(downloaded), Token);

        var copy = Path.Combine(target, "envoi.txt");
        Assert.Equal(File.ReadAllText(source), File.ReadAllText(copy));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(copy));
        Assert.Equal(entry.Size, downloaded[^1]);
    }

    [Fact]
    public async Task A_directory_tree_is_uploaded_measured_downloaded_and_deleted_recursively()
    {
        SshTestServer.SkipUnlessAvailable();
        LocalFile(Path.Combine("projet", "a.txt"), "aaaa");
        LocalFile(Path.Combine("projet", "sous", "b.txt"), "bbbbbbbb");
        LocalFile(Path.Combine("projet", "sous", "plus", "c.bin"), new string('c', 5000));
        Directory.CreateDirectory(_local.File(Path.Combine("projet", "vide")));
        var source = _local.File("projet");

        Assert.Equal(4 + 8 + 5000, await SftpTransferEngine.MeasureLocalAsync(source, Token));
        var progress = new List<long>();
        await _engine.UploadAsync(source, _remoteRoot, overwrite: true, new Collector(progress), Token);

        var entry = await EntryAsync("projet");
        Assert.True(entry.IsDirectory);
        Assert.Equal(5012, await _engine.MeasureRemoteAsync(entry, Token));
        Assert.Equal(5012, progress[^1]);
        Assert.Equal(progress.Order(), progress);
        Assert.Contains(await _session.ListAsync(Remote("projet"), Token), e => e is { Name: "vide", IsDirectory: true });

        var target = Directory.CreateDirectory(_local.File("copie")).FullName;
        await _engine.DownloadAsync(entry, target, overwrite: true, null, Token);
        Assert.Equal("bbbbbbbb", File.ReadAllText(Path.Combine(target, "projet", "sous", "b.txt")));
        Assert.Equal(5000, new FileInfo(Path.Combine(target, "projet", "sous", "plus", "c.bin")).Length);
        Assert.True(Directory.Exists(Path.Combine(target, "projet", "vide")));

        await _engine.DeleteAsync(entry, Token);
        Assert.False(await _session.ExistsAsync(Remote("projet"), Token));
    }

    [Fact]
    public async Task Folders_are_created_renamed_and_removed()
    {
        SshTestServer.SkipUnlessAvailable();

        await _session.CreateDirectoryAsync(Remote("nouveau"), Token);
        Assert.True((await EntryAsync("nouveau")).IsDirectory);

        await _session.RenameAsync(Remote("nouveau"), Remote("renommé"), Token);
        Assert.False(await _session.ExistsAsync(Remote("nouveau"), Token));
        Assert.True(await _session.ExistsAsync(Remote("renommé"), Token));

        await _session.DeleteDirectoryAsync(Remote("renommé"), Token);
        Assert.False(await _session.ExistsAsync(Remote("renommé"), Token));
    }

    [Fact]
    public async Task Permissions_are_read_and_changed()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("script.sh", "#!/bin/sh\n"), _remoteRoot, overwrite: true, null, Token);

        await _session.ChangePermissionsAsync(Remote("script.sh"), 0b111_101_000, Token);
        Assert.Equal("-rwxr-x---", UnixPermissions.ToSymbolic((await EntryAsync("script.sh")).Permissions));

        await _session.ChangePermissionsAsync(Remote("script.sh"), 0b110_000_000, Token);
        Assert.Equal("600", UnixPermissions.ToOctal((await EntryAsync("script.sh")).Permissions));
    }

    [Fact]
    public async Task Special_bits_are_read_and_survive_a_permission_change()
    {
        SshTestServer.SkipUnlessAvailable();
        await _session.CreateDirectoryAsync(Remote("partage"), Token);
        await RunRemoteAsync($"chmod 3775 '{Remote("partage")}'");

        var entry = await EntryAsync("partage");
        Assert.Equal("drwxrwsr-t", UnixPermissions.ToSymbolic(entry.Permissions, isDirectory: true));

        // Ce que fait l'éditeur de droits : retirer la lecture et l'exécution aux autres.
        await _session.ChangePermissionsAsync(entry.FullPath, entry.Permissions & ~0b101, Token);

        Assert.Equal("3770", await RunRemoteAsync($"stat -c %a '{Remote("partage")}'"));
    }

    [Fact]
    public async Task Uploading_over_an_existing_file_replaces_it()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("fichier.txt", "première version, plus longue"), _remoteRoot, overwrite: true, null, Token);

        await _engine.UploadAsync(LocalFile("fichier.txt", "v2"), _remoteRoot, overwrite: true, null, Token);

        await AssertOnlyFileAsync("fichier.txt", "v2");
    }

    // ---- Remplacement : l'ancien fichier reste entier tant que le nouveau n'est pas arrivé ------------------

    /// <summary>Le dossier de test ne contient que ce fichier, avec ce contenu : ni perte, ni reste d'un envoi.</summary>
    private async Task AssertOnlyFileAsync(string name, string content)
    {
        Assert.Equal([name], (await _session.ListAsync(_remoteRoot, Token)).Select(e => e.Name));
        Assert.Equal(content, await RunRemoteAsync($"cat '{Remote(name)}'"));
    }

    /// <summary>
    /// Un premier remplacement réussi dans la session : Quai sait ensuite quel propriétaire le serveur donne à ses fichiers, et
    /// prend un chemin plus court pour les suivants. Les deux chemins doivent donner le même résultat.
    /// </summary>
    private async Task ReplaceOnceAsync()
    {
        await RunRemoteAsync($"mkdir '{Remote("autre")}' && echo v1 > '{Remote("autre/premier.txt")}'");
        await _engine.UploadAsync(LocalFile("premier.txt", "v2"), Remote("autre"), overwrite: true, null, Token);
        Assert.Equal("v2", await RunRemoteAsync($"cat '{Remote("autre/premier.txt")}' && rm -r '{Remote("autre")}'"));
    }

    private string BigLocalFile(string name)
    {
        var path = _local.File(name);
        using var stream = File.Create(path);
        stream.SetLength(64L * 1024 * 1024);
        return path;
    }

    [Fact]
    public async Task Without_permission_to_replace_an_existing_file_is_left_alone()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("fichier.txt", "ORIGINAL"), _remoteRoot, overwrite: false, null, Token);
        var source = LocalFile("fichier.txt", "nouvelle version");

        await Assert.ThrowsAsync<DestinationExistsException>(() => _engine.UploadAsync(source, _remoteRoot, overwrite: false, null, Token));

        // Même arrivé juste après la vérification : le serveur refuse de créer un fichier qui existe, sans y toucher.
        await using (var content = File.OpenRead(source))
        {
            await Assert.ThrowsAsync<SftpException>(() => _session.CreateFileAsync(content, Remote("fichier.txt"), null, Token));
        }

        await AssertOnlyFileAsync("fichier.txt", "ORIGINAL");
    }

    [Fact]
    public async Task Without_permission_to_replace_an_existing_local_file_is_left_alone()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("fichier.txt", "distant"), _remoteRoot, overwrite: false, null, Token);
        var local = LocalFile(Path.Combine("cible", "fichier.txt"), "ORIGINAL LOCAL");
        var entry = await EntryAsync("fichier.txt");

        await Assert.ThrowsAsync<DestinationExistsException>(() => _engine.DownloadAsync(entry, _local.File("cible"), overwrite: false, null, Token));

        Assert.Equal("ORIGINAL LOCAL", File.ReadAllText(local));
        Assert.Equal([local], Directory.GetFiles(_local.File("cible")));
    }

    [Fact]
    public async Task A_cancelled_upload_keeps_the_file_it_was_replacing()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("base.bin", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _engine.UploadAsync(BigLocalFile("base.bin"), _remoteRoot, overwrite: true, new CancelAfter(cancellation, threshold: 512 * 1024), cancellation.Token));

        await AssertOnlyFileAsync("base.bin", "ORIGINAL");
    }

    [Fact]
    public async Task A_locked_local_file_keeps_the_file_it_would_have_replaced()
    {
        SshTestServer.SkipUnlessAvailable();
        var source = LocalFile("base.db", "ORIGINAL");
        await _engine.UploadAsync(source, _remoteRoot, overwrite: true, null, Token);

        await using (new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => _engine.UploadAsync(source, _remoteRoot, overwrite: true, null, Token));
        }

        await AssertOnlyFileAsync("base.db", "ORIGINAL");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_read_only_server_file_is_neither_replaced_nor_removed(bool afterAnother)
    {
        SshTestServer.SkipUnlessAvailable();
        if (afterAnother)
        {
            await ReplaceOnceAsync();
        }

        await _engine.UploadAsync(LocalFile("protege.conf", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);
        await RunRemoteAsync($"chmod 444 '{Remote("protege.conf")}'");

        await Assert.ThrowsAsync<SftpPermissionDeniedException>(
            () => _engine.UploadAsync(LocalFile("protege.conf", "nouvelle version"), _remoteRoot, overwrite: true, null, Token));

        await AssertOnlyFileAsync("protege.conf", "ORIGINAL");
    }

    [Fact]
    public async Task Replacing_a_file_keeps_its_permissions_and_group_and_takes_the_new_date()
    {
        SshTestServer.SkipUnlessAvailable();
        var source = LocalFile("deploy.sh", "v1");
        await _engine.UploadAsync(source, _remoteRoot, overwrite: true, null, Token);
        await RunRemoteAsync($"chgrp {SshTestServer.SharedGroup} '{Remote("deploy.sh")}' && chmod 750 '{Remote("deploy.sh")}'");
        File.WriteAllText(source, "v2");
        File.SetLastWriteTimeUtc(source, new DateTime(2024, 5, 17, 10, 30, 0, DateTimeKind.Utc));

        await _engine.UploadAsync(source, _remoteRoot, overwrite: true, null, Token);

        Assert.Equal($"750 {SshTestServer.SharedGroup} 1715941800", await RunRemoteAsync($"stat -c '%a %G %Y' '{Remote("deploy.sh")}'"));
        await AssertOnlyFileAsync("deploy.sh", "v2");
    }

    [Fact]
    public async Task Replacing_through_a_symbolic_link_updates_its_target_and_keeps_the_link()
    {
        SshTestServer.SkipUnlessAvailable();
        await RunRemoteAsync($"mkdir '{Remote("ailleurs")}' && echo ancien > '{Remote("ailleurs/site.conf")}' && ln -s ailleurs/site.conf '{Remote("site.conf")}'");

        await _engine.UploadAsync(LocalFile("site.conf", "nouveau"), _remoteRoot, overwrite: true, null, Token);

        Assert.True((await EntryAsync("site.conf")).IsSymbolicLink);
        Assert.Equal("nouveau", await RunRemoteAsync($"cat '{Remote("ailleurs/site.conf")}'"));
        Assert.Equal("site.conf", await RunRemoteAsync($"ls -A '{Remote("ailleurs")}'"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_is_still_replaced_in_a_folder_closed_to_new_files(bool afterAnother)
    {
        SshTestServer.SkipUnlessAvailable();
        if (afterAnother)
        {
            await ReplaceOnceAsync();
        }

        await RunRemoteAsync($"mkdir '{Remote("ferme")}' && echo ancien > '{Remote("ferme/site.conf")}' && chmod 555 '{Remote("ferme")}'");

        await _engine.UploadAsync(LocalFile("site.conf", "nouveau"), Remote("ferme"), overwrite: true, null, Token);

        Assert.Equal("nouveau", await RunRemoteAsync($"cat '{Remote("ferme/site.conf")}'"));
        await RunRemoteAsync($"chmod 755 '{Remote("ferme")}'");
    }

    [Theory]
    [InlineData("autre-proprietaire.conf", "root:root 666")]
    [InlineData("autre-groupe.conf", "{0}:root 640")]
    [InlineData("monte.conf", "{0}:{0} 644")]
    public async Task A_file_that_cannot_be_replaced_by_an_equal_is_updated_in_place(string name, string rights)
    {
        // Les deux premiers changeraient de propriétaire ou de groupe : un serveur web pourrait ne plus pouvoir les lire.
        // Le troisième est monté seul dans un conteneur : le système permet de l'écrire, pas de le remplacer.
        SshTestServer.SkipUnlessAvailable();
        var folder = RemotePath.Combine(_session.HomeDirectory, "droits");
        Assert.SkipUnless(await _session.ExistsAsync(RemotePath.Combine(folder, name), Token), "Serveur de test sans le droit de monter un fichier.");
        var expected = string.Format(rights, SshTestServer.User);
        var before = await RunRemoteAsync(
            $"cd '{folder}' && stat -c '%U:%G %a' '{name}' && if test -w '{name}'; then echo modifiable; else id; ls -la; getfacl '{name}' 2>&1; cat /proc/self/attr/current 2>&1; fi; true");
        Assert.True(before == $"{expected}\nmodifiable", $"Fichier de départ inattendu, relancer tests/integration/start-sshd.sh :\n{before}");
        var names = await RunRemoteAsync($"ls -Ai '{folder}'");
        var content = Guid.NewGuid().ToString("N");

        await _engine.UploadAsync(LocalFile(name, content), folder, overwrite: true, null, Token);

        Assert.Equal(content, await RunRemoteAsync($"cat '{folder}/{name}'"));
        Assert.Equal(expected, await RunRemoteAsync($"stat -c '%U:%G %a' '{folder}/{name}'"));
        Assert.Equal(names, await RunRemoteAsync($"ls -Ai '{folder}'"));
    }

    [Fact]
    public async Task A_running_program_is_replaced_like_any_other_file()
    {
        // Linux refuse d'écrire dans un programme en cours d'exécution, mais laisse un autre fichier prendre sa place.
        // Copié sous son propre nom : sur certaines distributions, « sleep » est un binaire commun à tous les outils, qui s'y fie.
        SshTestServer.SkipUnlessAvailable();
        var program = Remote("sleep");
        await RunRemoteAsync($"cp /bin/sleep '{program}' && chmod 750 '{program}'");
        var process = await RunRemoteAsync($"'{program}' 60 </dev/null >/dev/null 2>&1 & sleep 0.3; echo $!");
        Assert.Equal(program, await RunRemoteAsync($"readlink /proc/{process}/exe"));

        await _engine.UploadAsync(LocalFile("sleep", "nouvelle version"), _remoteRoot, overwrite: true, null, Token);

        // « kill » réussit : le programme lancé auparavant tournait toujours.
        Assert.Equal("nouvelle version\n750", await RunRemoteAsync($"kill {process} && cat '{program}' && echo && stat -c %a '{program}'"));
    }

    [Fact]
    public async Task A_server_that_refuses_the_new_content_keeps_the_original()
    {
        // Quota atteint, taille limitée : le fichier s'ouvre, puis son contenu est refusé. Réessayer sur place viderait l'original.
        SshTestServer.SkipUnlessAvailable();
        await using var full = await OpenAsync(SshTestServer.NoWritePort);
        await _engine.UploadAsync(LocalFile("base.db", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);

        await Assert.ThrowsAnyAsync<SftpException>(
            () => new SftpTransferEngine(full).UploadAsync(LocalFile("base.db", "nouveau"), _remoteRoot, overwrite: true, null, Token));

        await AssertOnlyFileAsync("base.db", "ORIGINAL");
    }

    [Fact]
    public async Task A_folder_is_never_replaced_by_a_file_of_the_same_name()
    {
        // Sans « posix-rename », prendre la place d'un dossier serait possible en l'écartant d'abord.
        SshTestServer.SkipUnlessAvailable();
        await using var basic = await OpenAsync(SshTestServer.BasicPort);
        await RunRemoteAsync($"mkdir '{Remote("site")}' && echo contenu > '{Remote("site/index.html")}'");

        await Assert.ThrowsAnyAsync<SftpException>(
            () => new SftpTransferEngine(basic).UploadAsync(LocalFile("site", "un fichier"), _remoteRoot, overwrite: true, null, Token));

        Assert.Equal("site\ncontenu", await RunRemoteAsync($"ls -A '{_remoteRoot}' && cat '{Remote("site/index.html")}'"));
    }

    [Fact]
    public async Task Replacing_several_files_in_a_row_keeps_the_permissions_of_each()
    {
        SshTestServer.SkipUnlessAvailable();
        await RunRemoteAsync($"cd '{_remoteRoot}' && touch a b c d && chmod 755 a && chmod 644 b && chmod 4755 c && chmod 640 d");

        foreach (var name in new[] { "a", "b", "c", "d" })
        {
            await _engine.UploadAsync(LocalFile(name, "nouveau"), _remoteRoot, overwrite: true, null, Token);
        }

        Assert.Equal("a 755 7\nb 644 7\nc 4755 7\nd 640 7", await RunRemoteAsync($"cd '{_remoteRoot}' && stat -c '%n %a %s' *"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_private_file_is_never_readable_by_others_while_it_is_replaced(bool afterAnother)
    {
        SshTestServer.SkipUnlessAvailable();
        if (afterAnother)
        {
            await ReplaceOnceAsync();
        }

        await _engine.UploadAsync(LocalFile(".env", "SECRET=1"), _remoteRoot, overwrite: true, null, Token);
        await RunRemoteAsync($"chmod 600 '{Remote(".env")}'");
        await using var observer = await OpenAsync();
        var seen = new List<string>();
        var spy = new OnFirstReport(() => seen.AddRange(
            observer.ListAsync(_remoteRoot, Token).GetAwaiter().GetResult().Select(e => UnixPermissions.ToSymbolic(e.Permissions))));

        await _engine.UploadAsync(BigLocalFile(".env"), _remoteRoot, overwrite: true, spy, Token);

        Assert.NotEmpty(seen);
        Assert.All(seen, mode => Assert.Equal("-rw-------", mode));
        Assert.Equal("600", await RunRemoteAsync($"stat -c %a '{Remote(".env")}'"));
    }

    [Fact]
    public async Task Replacing_works_on_a_server_without_atomic_rename()
    {
        SshTestServer.SkipUnlessAvailable();
        await using var basic = await OpenAsync(SshTestServer.BasicPort);
        var engine = new SftpTransferEngine(basic);
        await _engine.UploadAsync(LocalFile("fichier.txt", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.UploadAsync(BigLocalFile("fichier.txt"), _remoteRoot, overwrite: true, new CancelAfter(cancellation, threshold: 512 * 1024), cancellation.Token));
        await AssertOnlyFileAsync("fichier.txt", "ORIGINAL");

        var original = await RunRemoteAsync($"stat -c %i '{Remote("fichier.txt")}'");
        await engine.UploadAsync(LocalFile("fichier.txt", "v2"), _remoteRoot, overwrite: true, null, Token);

        // Un autre fichier a pris sa place : l'original n'a pas été réécrit, donc jamais exposé à une coupure.
        await AssertOnlyFileAsync("fichier.txt", "v2");
        Assert.NotEqual(original, await RunRemoteAsync($"stat -c %i '{Remote("fichier.txt")}'"));
    }

    [Fact]
    public async Task The_original_comes_back_when_the_new_file_cannot_take_its_place()
    {
        // Sans « posix-rename », l'original s'écarte le temps d'un renommage ; ici, c'est ensuite celui du nouveau qui est refusé.
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("fichier.txt", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);
        var original = await RunRemoteAsync($"ls -Ai '{_remoteRoot}'");
        using var basic = await Connector().ConnectAsync(Profile(SshTestServer.BasicPort), info => new Renci.SshNet.SftpClient(info), Token);
        await using var content = File.OpenRead(LocalFile("fichier.txt", "nouveau"));

        await new SshFileReplacer(HeldPartialClient.Wrap(basic)).ReplaceAsync(content, Remote("fichier.txt"), DateTime.UtcNow, null, Token);

        // Revenu, puis mis à jour sur place : le même fichier, et lui seul.
        Assert.Equal(original, await RunRemoteAsync($"ls -Ai '{_remoteRoot}'"));
        await AssertOnlyFileAsync("fichier.txt", "nouveau");
    }

    [Fact]
    public async Task Replacing_works_on_a_server_that_refuses_any_rename()
    {
        SshTestServer.SkipUnlessAvailable();
        await using var locked = await OpenAsync(SshTestServer.NoRenamePort);
        await _engine.UploadAsync(LocalFile("fichier.txt", "ORIGINAL"), _remoteRoot, overwrite: true, null, Token);

        await new SftpTransferEngine(locked).UploadAsync(LocalFile("fichier.txt", "nouvelle version"), _remoteRoot, overwrite: true, null, Token);

        await AssertOnlyFileAsync("fichier.txt", "nouvelle version");
    }

    [Fact]
    public async Task A_refused_download_keeps_the_local_file_it_was_replacing()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("prive.txt", "distant"), _remoteRoot, overwrite: true, null, Token);
        await RunRemoteAsync($"chmod 000 '{Remote("prive.txt")}'");
        var local = LocalFile(Path.Combine("cible", "prive.txt"), "ORIGINAL LOCAL");

        await Assert.ThrowsAsync<SftpPermissionDeniedException>(
            async () => await _engine.DownloadAsync(await EntryAsync("prive.txt"), _local.File("cible"), overwrite: true, null, Token));

        Assert.Equal("ORIGINAL LOCAL", File.ReadAllText(local));
        Assert.Equal([local], Directory.GetFiles(_local.File("cible")));
    }

    [Fact]
    public async Task A_cancelled_download_keeps_the_local_file_it_was_replacing()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(BigLocalFile("gros.bin"), _remoteRoot, overwrite: true, null, Token);
        var entry = await EntryAsync("gros.bin");
        var local = LocalFile(Path.Combine("cible", "gros.bin"), "ORIGINAL LOCAL");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _engine.DownloadAsync(entry, _local.File("cible"), overwrite: true, new CancelAfter(cancellation, threshold: 512 * 1024), cancellation.Token));

        Assert.Equal("ORIGINAL LOCAL", File.ReadAllText(local));
        Assert.Equal([local], Directory.GetFiles(_local.File("cible")));
    }

    [Fact]
    public async Task A_cancelled_upload_stops_and_leaves_no_partial_file()
    {
        SshTestServer.SkipUnlessAvailable();
        var big = _local.File("gros.bin");
        await using (var stream = File.Create(big))
        {
            stream.SetLength(64L * 1024 * 1024);
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var progress = new CancelAfter(cancellation, threshold: 512 * 1024);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _engine.UploadAsync(big, _remoteRoot, overwrite: true, progress, cancellation.Token));

        Assert.True(progress.Last < 64L * 1024 * 1024);
        Assert.False(await _session.ExistsAsync(Remote("gros.bin"), Token));
    }

    [Fact]
    public async Task A_cancelled_download_stops_and_leaves_no_partial_file()
    {
        SshTestServer.SkipUnlessAvailable();
        var big = _local.File("gros.bin");
        await using (var stream = File.Create(big))
        {
            stream.SetLength(64L * 1024 * 1024);
        }

        await _engine.UploadAsync(big, _remoteRoot, overwrite: true, null, Token);
        var entry = await EntryAsync("gros.bin");
        var target = Directory.CreateDirectory(_local.File("cible")).FullName;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _engine.DownloadAsync(entry, target, overwrite: true, new CancelAfter(cancellation, threshold: 512 * 1024), cancellation.Token));

        Assert.False(File.Exists(Path.Combine(target, "gros.bin")));
    }

    [Fact]
    public async Task A_link_to_a_directory_is_browsable_and_deleted_without_touching_its_target()
    {
        SshTestServer.SkipUnlessAvailable();
        await _session.CreateDirectoryAsync(Remote("cible"), Token);
        await _engine.UploadAsync(LocalFile("dans-cible.txt", "x"), Remote("cible"), overwrite: true, null, Token);
        await RunRemoteAsync($"ln -s '{Remote("cible")}' '{Remote("lien")}'");

        var link = await EntryAsync("lien");
        Assert.True(link.IsSymbolicLink);
        Assert.True(link.IsDirectory);
        Assert.Single(await _session.ListAsync(link.FullPath, Token));

        await _engine.DeleteAsync(link, Token);

        Assert.DoesNotContain(await _session.ListAsync(_remoteRoot, Token), e => e.Name == "lien");
        Assert.True(await _session.ExistsAsync(Remote("cible/dans-cible.txt"), Token));
    }

    [Fact]
    public async Task A_link_to_a_file_is_renamed_and_deleted_without_touching_its_target()
    {
        SshTestServer.SkipUnlessAvailable();
        await _engine.UploadAsync(LocalFile("original.txt", "contenu précieux"), _remoteRoot, overwrite: true, null, Token);
        await RunRemoteAsync($"ln -s '{Remote("original.txt")}' '{Remote("raccourci")}'");

        var link = await EntryAsync("raccourci");
        Assert.True(link.IsSymbolicLink);
        Assert.False(link.IsDirectory);

        await _engine.RenameAsync(link, Remote("raccourci-renommé"), Token);
        var names = (await _session.ListAsync(_remoteRoot, Token)).Select(e => e.Name).Order().ToArray();
        Assert.Equal(["original.txt", "raccourci-renommé"], names);

        var renamed = await EntryAsync("raccourci-renommé");
        Assert.True(renamed.IsSymbolicLink);
        await _engine.DeleteAsync(renamed, Token);

        var remaining = Assert.Single(await _session.ListAsync(_remoteRoot, Token));
        Assert.Equal("original.txt", remaining.Name);
        Assert.False(remaining.IsSymbolicLink);
        Assert.Equal(new FileInfo(_local.File("original.txt")).Length, remaining.Size);
    }

    [Fact]
    public async Task Listing_a_missing_directory_fails()
    {
        SshTestServer.SkipUnlessAvailable();

        await Assert.ThrowsAnyAsync<Exception>(() => _session.ListAsync(Remote("absent"), Token));
    }

    /// <summary>Commande lancée sur le serveur ; retourne ce qu'elle affiche.</summary>
    private static async Task<string> RunRemoteAsync(string command)
    {
        var prompts = new ScriptedPrompts();
        using var temp = new TempDirectory();
        var connector = new SshConnector(new KnownHostsStore(temp.File("known_hosts")), new InMemorySecretStore(), prompts, prompts);
        using var client = await connector.ConnectAsync(
            SshTestServer.KeyProfile(SshTestServer.KeyFile), info => new Renci.SshNet.SshClient(info), Token);
        using var result = client.CreateCommand(command);
        result.CommandTimeout = TimeSpan.FromSeconds(30);
        result.Execute();
        Assert.Equal(0, result.ExitStatus);
        return result.Result.Trim();
    }

    private sealed class Collector(List<long> values) : IProgress<long>
    {
        public void Report(long value)
        {
            lock (values)
            {
                values.Add(value);
            }
        }
    }

    private sealed class OnFirstReport(Action action) : IProgress<long>
    {
        private int _done;

        public void Report(long value)
        {
            if (value > 0 && Interlocked.Exchange(ref _done, 1) == 0)
            {
                action();
            }
        }
    }

    private sealed class CancelAfter(CancellationTokenSource cancellation, long threshold) : IProgress<long>
    {
        public long Last { get; private set; }

        public void Report(long value)
        {
            Last = value;
            if (value >= threshold)
            {
                cancellation.Cancel();
            }
        }
    }
}
