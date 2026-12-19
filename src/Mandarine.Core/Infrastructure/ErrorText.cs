using System.Runtime.InteropServices;

namespace Mandarine.Core;

/// <summary>What to tell the user about a failure: the usual causes in plain words, the technical message only as a last resort.</summary>
public static class ErrorText
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    public static string For(Exception exception)
    {
        var all = Chain(exception).ToList();
        var text = string.Join(' ', all.Select(e => e.Message));

        if (all.Any(e => e is IOException && (e.HResult is SharingViolation or LockViolation)))
        {
            return "Le fichier est utilisé par un autre programme. Fermez-le (Word, un lecteur PDF, Photos…) puis réessayez.";
        }

        if (all.Any(e => e is UnauthorizedAccessException))
        {
            return "Mandarine n'a pas le droit d'écrire à cet endroit. Choisissez un autre dossier de destination dans les paramètres, ou vérifiez que le fichier n'est pas en lecture seule.";
        }

        if (all.Any(e => e is FileNotFoundException or DirectoryNotFoundException))
        {
            return "Le fichier a été déplacé ou supprimé.";
        }

        if (all.Any(e => e is PathTooLongException))
        {
            return "Le chemin du fichier est trop long pour Windows. Rapprochez le fichier de la racine du disque.";
        }

        if (all.Any(e => e is OutOfMemoryException))
        {
            return "Ce fichier est trop lourd pour la mémoire disponible. Fermez d'autres programmes ou réduisez-le d'abord.";
        }

        if (text.Contains("password", StringComparison.OrdinalIgnoreCase) || text.Contains("encrypt", StringComparison.OrdinalIgnoreCase)
            || text.Contains("mot de passe", StringComparison.OrdinalIgnoreCase) || text.Contains("protégé", StringComparison.OrdinalIgnoreCase))
        {
            return "Ce PDF est protégé par un mot de passe. Utilisez d'abord « Déverrouiller le PDF ».";
        }

        if (all.Any(e => e is IOException && e.HResult == unchecked((int)0x80070070)))
        {
            return "Le disque est plein. Libérez de la place puis réessayez.";
        }

        return exception.Message;
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
