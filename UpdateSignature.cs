using System.Security.Cryptography;
using System.Text;

namespace RgbZentrale;

/// <summary>
/// Unterschrift unter jeder neuen Version. Prüfsumme und Datei kommen beide von GitHub; wer das Konto übernimmt, könnte also beides tauschen.
/// Die Unterschrift kann nur machen, wer den geheimen Schlüssel hat (liegt bei Mick, nie im Projekt). In der App steckt nur der öffentliche.
/// Unterschrieben sind Versionsnummer, Größe und SHA-256, damit auch keine alte Datei als neue Version ausgegeben werden kann.
/// Diese Datei benutzt auch das Werkzeug zum Unterschreiben (tools/Signieren) – so ist der Text auf beiden Seiten immer derselbe.
/// </summary>
public static class UpdateSignature
{
    /// <summary>Name der Datei im Release.</summary>
    public const string FileName = "RGB-Unifier.sig";
    public const string Extension = ".sig";
    /// <summary>Eine Unterschrift hat 64 Byte, als Text 88 Zeichen – mehr wird gar nicht erst gelesen.</summary>
    public const int MaxLength = 200;

    private static byte[] Message(string version, long size, string sha256) =>
        Encoding.UTF8.GetBytes($"RGB-Unifier-Update-1\n{version}\n{size.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n{sha256.ToLowerInvariant()}");

    public static string Sign(ECDsa key, string version, long size, string sha256) =>
        Convert.ToBase64String(key.SignData(Message(version, size, sha256), HashAlgorithmName.SHA256));

    /// <summary>true = genau diese Datei wurde für genau diese Version unterschrieben. Alles Unklare ist false.</summary>
    public static bool Check(string publicKeyPem, string signature, string version, long size, string sha256)
    {
        if (string.IsNullOrWhiteSpace(publicKeyPem) || signature.Length > MaxLength) return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            return key.KeySize == 256 && key.VerifyData(Message(version, size, sha256), Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return false; }
    }
}
