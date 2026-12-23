using System.Reflection;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace Quai.Core.Tests.Integration;

/// <summary>
/// Vraie connexion SFTP, à ceci près que le fichier provisoire de Quai ne peut pas prendre sa place : comme sur un serveur dont
/// l'antivirus tient encore ouvert ce qui vient d'arriver. Pour un serveur sans « posix-rename ».
/// </summary>
internal class HeldPartialClient : DispatchProxy
{
    private ISftpClient _server = null!;

    public static ISftpClient Wrap(ISftpClient server)
    {
        var client = Create<ISftpClient, HeldPartialClient>();
        ((HeldPartialClient)(object)client)._server = server;
        return client;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(ISftpClient.RenameFile) && args is [string from, string] && from.EndsWith(".partial", StringComparison.Ordinal))
        {
            throw new SftpException(StatusCode.Failure, "Fichier tenu ouvert par un autre programme (simulé).");
        }

        return method.Invoke(_server, BindingFlags.DoNotWrapExceptions, binder: null, args, culture: null);
    }
}
