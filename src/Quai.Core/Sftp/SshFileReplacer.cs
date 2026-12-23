using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Quai.Core.Sftp;

/// <summary>
/// Remplace un fichier du serveur sans mettre l'ancien en danger : le nouveau contenu arrive dans un fichier provisoire du
/// même dossier (<c>.quai-….partial</c>), qui a le propriétaire et les droits de l'original et prend sa place d'un seul
/// renommage. Échec, annulation ou coupure en route : l'original n'a pas bougé.
/// </summary>
/// <remarks>
/// Si le serveur ne permet pas un remplaçant équivalent (dossier fermé aux nouveaux fichiers, propriétaire ou groupe que ce
/// compte ne peut pas reprendre, renommage refusé), le fichier est réécrit sur place, comme le font <c>scp</c> et <c>sftp</c>.
/// C'est le seul cas où une coupure peut l'abîmer.
/// </remarks>
internal sealed class SshFileReplacer(ISftpClient client)
{
    // Propriétaire et groupe que le serveur donne à nos nouveaux fichiers, constatés sur un fichier provisoire.
    private (int UserId, int GroupId)? _ours;

    public async Task ReplaceAsync(
        Stream content,
        string remotePath,
        DateTime lastWriteTimeUtc,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        // Demandés ensemble, pour ne pas allonger l'attente : un fichier en lecture seule est refusé avant d'envoyer quoi que
        // ce soit, et le chemin réel fait remplacer, à travers un lien symbolique, le fichier visé et non le lien.
        var lookup = client.GetAsync(remotePath, cancellationToken);
        try
        {
            await Task.WhenAll(lookup, EnsureWritableAsync(remotePath, cancellationToken)).ConfigureAwait(false);
        }
        catch (SftpException ex) when (ex is not SftpPermissionDeniedException && lookup is { IsCompletedSuccessfully: true, Result.IsRegularFile: true })
        {
            // Pas une question de droits : un programme en cours d'exécution, par exemple, ne s'ouvre pas en écriture mais se
            // remplace. Si ce fichier ne le peut pas non plus, la suite échouera sans y avoir touché.
        }

        var original = await lookup.ConfigureAwait(false);

        if (!await TryReplaceAsync(content, original, lastWriteTimeUtc, progress, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RewriteAsync(content, original, lastWriteTimeUtc, progress).ConfigureAwait(false);
        }
    }

    /// <summary>Faux si le serveur ne permet pas un remplaçant équivalent (l'original est intact).</summary>
    private async Task<bool> TryReplaceAsync(
        Stream content,
        ISftpFile original,
        DateTime lastWriteTimeUtc,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var partial = Beside(original.FullName, "partial");
        var replaced = false;
        try
        {
            // À nous et lisible par tous : le provisoire naît avec des droits équivalents. Sinon il les reçoit encore vide : un
            // fichier privé (clé, .env…) n'est lisible par personne d'autre pendant l'envoi, et un refus n'en coûte aucun.
            var alike = _ours == (original.UserId, original.GroupId) && original.OthersCanRead;
            if (alike || await Task.Run(() => TryPrepare(partial, original), cancellationToken).ConfigureAwait(false))
            {
                await SshSftpSession.SendAsync(client, content, partial, overwrite: true, progress, cancellationToken).ConfigureAwait(false);
                replaced = await Task.Run(() => TryTakePlace(partial, original, lastWriteTimeUtc), CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (SftpPermissionDeniedException) when (content.Position == 0)
        {
            // Dossier fermé aux nouveaux fichiers. Refusé plus tard (quota, taille limitée), réessayer sur place viderait l'original.
        }
        finally
        {
            if (!replaced)
            {
                await DiscardAsync(partial).ConfigureAwait(false);
            }
        }

        return replaced;
    }

    /// <summary>Écrit sur place, faute de mieux. Non interruptible : annulé en route, l'envoi laisserait un fichier tronqué.</summary>
    private async Task RewriteAsync(Stream content, ISftpFile original, DateTime lastWriteTimeUtc, IProgress<long>? progress)
    {
        content.Position = 0;
        await SshSftpSession.SendAsync(client, content, original.FullName, overwrite: true, progress, CancellationToken.None).ConfigureAwait(false);
        await Task.Run(() => TrySetDate(original, lastWriteTimeUtc)).ConfigureAwait(false);
    }

    /// <summary>Ouvre le fichier en écriture, sans le vider, puis le referme : le serveur refuse ici ce qu'il refuserait d'écrire.</summary>
    private async Task EnsureWritableAsync(string path, CancellationToken cancellationToken)
    {
        await using var probe = await client.OpenAsync(path, FileMode.Open, FileAccess.Write, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Crée le fichier provisoire, vide, avec le propriétaire et les droits de l'original ; faux s'il ne peut pas les avoir.</summary>
    private bool TryPrepare(string partial, ISftpFile original)
    {
        client.Open(partial, FileMode.CreateNew, FileAccess.Write).Dispose();
        var file = client.Get(partial);
        _ours = (file.UserId, file.GroupId);
        return TryCopyRights(ref file, original);
    }

    /// <summary>Le fichier arrivé au complet prend la place de l'original ; faux s'il ne peut pas, ou pas avec les mêmes droits.</summary>
    private bool TryTakePlace(string partial, ISftpFile original, DateTime lastWriteTimeUtc)
    {
        // Droits revus après l'envoi : écrire dans un fichier lui retire setuid et setgid.
        var file = client.Get(partial);
        if (!TryCopyRights(ref file, original))
        {
            return false;
        }

        TrySetDate(file, lastWriteTimeUtc);
        try
        {
            try
            {
                client.RenameFile(partial, original.FullName, isPosix: true);
            }
            catch (NotSupportedException)
            {
                Swap(partial, original.FullName);
            }

            return true;
        }
        catch (SftpException)
        {
            // Dossier « sticky » (comme /tmp : seul le propriétaire d'un fichier peut le remplacer), fichier monté seul dans un
            // conteneur ou ouvert par un programme sous Windows, renommage interdit… Le code d'erreur varie selon le serveur.
            return false;
        }
    }

    /// <summary>
    /// Serveur sans l'extension <c>posix-rename</c> : le renommage simple refuse une destination existante. L'original
    /// s'écarte le temps d'un renommage, et revient si le nouveau ne peut pas prendre sa place.
    /// </summary>
    private void Swap(string partial, string destination)
    {
        var aside = Beside(destination, "original");
        client.RenameFile(destination, aside);
        try
        {
            client.RenameFile(partial, destination);
        }
        catch
        {
            client.RenameFile(aside, destination);
            throw;
        }

        client.DeleteFile(aside);
    }

    /// <summary>Donne au fichier provisoire le propriétaire, le groupe et les droits de l'original ; faux si le serveur refuse.</summary>
    private bool TryCopyRights(ref ISftpFile file, ISftpFile original)
    {
        try
        {
            if (file.UserId != original.UserId || file.GroupId != original.GroupId)
            {
                file.UserId = original.UserId;
                file.GroupId = original.GroupId;
                file.UpdateStatus();

                // Relu : changer de propriétaire ou de groupe retire aussi setuid et setgid.
                file = client.Get(file.FullName);
            }

            var mode = SshSftpSession.ReadMode(original.Attributes);
            if (SshSftpSession.ReadMode(file.Attributes) != mode)
            {
                file.SetPermissions(UnixPermissions.ToSshNetMode(mode));
            }

            return true;
        }
        catch (SftpException)
        {
            return false;
        }
    }

    private static void TrySetDate(ISftpFile file, DateTime lastWriteTimeUtc)
    {
        try
        {
            file.LastWriteTimeUtc = lastWriteTimeUtc;
            file.UpdateStatus();
        }
        catch (SftpException)
        {
            // La date de modification est un confort, pas une obligation.
        }
    }

    private async Task DiscardAsync(string partial)
    {
        try
        {
            await client.DeleteFileAsync(partial, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Jamais créé, ou connexion perdue : il reste au pire un fichier provisoire, au nom reconnaissable.
        }
    }

    /// <summary>Nom provisoire unique dans le même dossier : un renommage ne change jamais de disque.</summary>
    private static string Beside(string path, string suffix) =>
        RemotePath.Combine(RemotePath.GetParent(path) ?? RemotePath.Root, $".quai-{Guid.NewGuid():N}.{suffix}");
}
