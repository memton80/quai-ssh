using Renci.SshNet.Common;

namespace Quai.Core.Sftp;

/// <summary>
/// Transferts de fichiers et de dossiers entiers au-dessus des opérations élémentaires d'une session SFTP.
/// La progression est un cumul d'octets sur l'ensemble de l'élément transféré.
/// Un fichier existant, d'un côté comme de l'autre, reste entier tant que son remplaçant n'est pas arrivé au complet.
/// </summary>
public sealed class SftpTransferEngine
{
    private const int FileBufferSize = 128 * 1024;

    private readonly ISftpSession _session;

    public SftpTransferEngine(ISftpSession session)
    {
        _session = session;
    }

    /// <summary>Taille totale d'un fichier ou d'une arborescence locale.</summary>
    public static Task<long> MeasureLocalAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                if (File.Exists(path))
                {
                    return new FileInfo(path).Length;
                }

                long total = 0;
                foreach (var file in EnumerateLocalFiles(path))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    total += file.Length;
                }

                return total;
            },
            cancellationToken);

    /// <summary>Taille totale d'un fichier ou d'une arborescence distante (les liens vers des dossiers ne sont pas suivis).</summary>
    public async Task<long> MeasureRemoteAsync(RemoteEntry entry, CancellationToken cancellationToken = default)
    {
        if (!entry.IsDirectory)
        {
            return entry.Size;
        }

        long total = 0;
        foreach (var child in await _session.ListAsync(entry.FullPath, cancellationToken).ConfigureAwait(false))
        {
            if (child.IsDirectory && child.IsSymbolicLink)
            {
                continue;
            }

            total += await MeasureRemoteAsync(child, cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>Envoie un fichier ou un dossier (récursivement) dans <paramref name="remoteDirectory"/>.</summary>
    /// <param name="overwrite">Remplacer les fichiers déjà présents ; faux : aucun n'est touché, le transfert échoue.</param>
    /// <exception cref="DestinationExistsException">Un fichier existe déjà et <paramref name="overwrite"/> est faux.</exception>
    public async Task UploadAsync(
        string localPath,
        string remoteDirectory,
        bool overwrite,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var counter = new Counter(progress);
        var remotePath = RemotePath.Combine(remoteDirectory, Path.GetFileName(Path.TrimEndingDirectorySeparator(localPath)));
        var exists = await _session.ExistsAsync(remotePath, cancellationToken).ConfigureAwait(false);
        await UploadCoreAsync(localPath, remotePath, exists, overwrite, counter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Récupère un fichier ou un dossier (récursivement) dans <paramref name="localDirectory"/>.</summary>
    /// <param name="overwrite">Remplacer les fichiers déjà présents ; faux : aucun n'est touché, le transfert échoue.</param>
    /// <exception cref="DestinationExistsException">Un fichier existe déjà et <paramref name="overwrite"/> est faux.</exception>
    public async Task DownloadAsync(
        RemoteEntry entry,
        string localDirectory,
        bool overwrite,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var counter = new Counter(progress);
        await DownloadCoreAsync(entry, Path.Combine(localDirectory, ToLocalName(entry.Name)), overwrite, counter, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Supprime un fichier, ou un dossier et tout son contenu.</summary>
    public async Task DeleteAsync(RemoteEntry entry, CancellationToken cancellationToken = default)
    {
        // Un lien symbolique est supprimé en tant que lien : on ne touche jamais à sa cible.
        if (entry.IsSymbolicLink)
        {
            await _session.DeleteLinkAsync(entry.FullPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!entry.IsDirectory)
        {
            await _session.DeleteFileAsync(entry.FullPath, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var child in await _session.ListAsync(entry.FullPath, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await DeleteAsync(child, cancellationToken).ConfigureAwait(false);
        }

        await _session.DeleteDirectoryAsync(entry.FullPath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Renomme un fichier, un dossier ou un lien symbolique (sans toucher à la cible du lien).</summary>
    public Task RenameAsync(RemoteEntry entry, string newPath, CancellationToken cancellationToken = default) =>
        entry.IsSymbolicLink
            ? _session.RenameLinkAsync(entry.FullPath, newPath, cancellationToken)
            : _session.RenameAsync(entry.FullPath, newPath, cancellationToken);

    /// <summary>Remplace les caractères interdits dans un nom de fichier local (Windows).</summary>
    internal static string ToLocalName(string remoteName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(remoteName.Select(c => invalid.Contains(c) || c is ':' or '\\' ? '_' : c));
        return name.Length == 0 || name is "." or ".." ? "_" : name;
    }

    private static IEnumerable<FileInfo> EnumerateLocalFiles(string directory) =>
        new DirectoryInfo(directory).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        });

    /// <param name="exists">La destination est déjà sur le serveur.</param>
    private async Task UploadCoreAsync(
        string localPath, string remotePath, bool exists, bool overwrite, Counter counter, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Directory.Exists(localPath))
        {
            HashSet<string> present = [];
            if (exists)
            {
                present = [.. (await _session.ListAsync(remotePath, cancellationToken).ConfigureAwait(false)).Select(e => e.Name)];
            }
            else
            {
                await _session.CreateDirectoryAsync(remotePath, cancellationToken).ConfigureAwait(false);
            }

            var directory = new DirectoryInfo(localPath);
            foreach (var child in directory.EnumerateFileSystemInfos().OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                // Les jonctions et liens ne sont pas suivis (boucles possibles).
                if (child.Attributes.HasFlag(FileAttributes.ReparsePoint) && child is DirectoryInfo)
                {
                    continue;
                }

                await UploadCoreAsync(
                    child.FullName, RemotePath.Combine(remotePath, child.Name), present.Contains(child.Name), overwrite, counter, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        // Ouvert avant de toucher au serveur : un fichier verrouillé par une autre application n'y change rien.
        await using var content = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileBufferSize, useAsync: true);
        var lastWriteTimeUtc = File.GetLastWriteTimeUtc(localPath);
        if (!exists && await TryCreateAsync(content, remotePath, counter.ForFile(), cancellationToken).ConfigureAwait(false))
        {
            await TryAsync(() => _session.SetLastWriteTimeAsync(remotePath, lastWriteTimeUtc, cancellationToken)).ConfigureAwait(false);
        }
        else if (overwrite)
        {
            await _session.ReplaceFileAsync(content, remotePath, lastWriteTimeUtc, counter.ForFile(), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            throw new DestinationExistsException(RemotePath.GetName(remotePath));
        }

        counter.CompleteFile(content.Length);
    }

    /// <summary>
    /// Crée un fichier sur le serveur ; interrompu, il en est retiré (tronqué, il aurait l'air complet). Faux si un fichier
    /// porte en fait déjà ce nom : arrivé depuis la lecture du dossier, ou noté autrement (casse, accents) par le serveur.
    /// </summary>
    private async Task<bool> TryCreateAsync(FileStream content, string remotePath, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        try
        {
            await _session.CreateFileAsync(content, remotePath, progress, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SftpException) when (content.Position == 0)
        {
            // Refusé avant le premier octet : rien n'a été créé, et ce qui porte ce nom ne vient pas de nous.
            if (await _session.ExistsAsync(remotePath, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            throw;
        }
        catch
        {
            await TryAsync(() => RemoveUnfinishedAsync(remotePath, content.Position)).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Retire le fichier que l'envoi interrompu vient de créer, et lui seul : il ne contient que ce qui a été envoyé.</summary>
    private async Task RemoveUnfinishedAsync(string remotePath, long sent)
    {
        var unfinished = await _session.GetStampAsync(remotePath, CancellationToken.None).ConfigureAwait(false);
        if (unfinished.Size <= sent)
        {
            await _session.DeleteFileAsync(remotePath, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task DownloadCoreAsync(
        RemoteEntry entry, string localPath, bool overwrite, Counter counter, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (entry.IsDirectory)
        {
            Directory.CreateDirectory(localPath);
            foreach (var child in await _session.ListAsync(entry.FullPath, cancellationToken).ConfigureAwait(false))
            {
                if (child.IsDirectory && child.IsSymbolicLink)
                {
                    continue;
                }

                await DownloadCoreAsync(child, Path.Combine(localPath, ToLocalName(child.Name)), overwrite, counter, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (File.Exists(localPath))
        {
            if (!overwrite)
            {
                throw new DestinationExistsException(Path.GetFileName(localPath));
            }

            // En lecture seule ou ouvert par une autre application : refusé tout de suite, pas après le téléchargement.
            using var probe = new FileStream(localPath, FileMode.Open, FileAccess.Write, FileShare.None);
        }

        var partial = Path.Combine(Path.GetDirectoryName(localPath)!, $".quai-{Guid.NewGuid():N}.partial");
        try
        {
            await _session.DownloadFileAsync(entry.FullPath, partial, counter.ForFile(), cancellationToken).ConfigureAwait(false);
            if (!overwrite && File.Exists(localPath))
            {
                // Enregistré pendant le téléchargement par une autre application.
                throw new DestinationExistsException(Path.GetFileName(localPath));
            }

            File.Move(partial, localPath, overwrite);
        }
        catch
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Le fichier provisoire reste en place, à un nom reconnaissable.
            }

            throw;
        }

        counter.CompleteFile(entry.Size);
        try
        {
            File.SetLastWriteTime(localPath, entry.LastWriteTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // La date de modification est un confort, pas une obligation.
        }
    }

    private static async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Opération de confort ou de nettoyage : son échec ne change pas le résultat du transfert.
        }
    }

    /// <summary>Additionne la progression des fichiers successifs d'un même transfert.</summary>
    private sealed class Counter(IProgress<long>? progress)
    {
        private long _completed;

        public IProgress<long>? ForFile() => progress is null ? null : new FileProgress(this);

        public void CompleteFile(long size)
        {
            _completed += size;
            progress?.Report(_completed);
        }

        private sealed class FileProgress(Counter owner) : IProgress<long>
        {
            public void Report(long value) => owner.Report(value);
        }

        private void Report(long fileBytes) => progress?.Report(_completed + fileBytes);
    }
}
