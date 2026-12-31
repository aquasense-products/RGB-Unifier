using System.Security.Cryptography;
using System.Text;
using RgbZentrale;

// neu <Ordner für den geheimen Schlüssel> <Datei für den öffentlichen>   legt das Schlüsselpaar an (nur einmal nötig)
// unterschreiben <Ordner> <öffentlicher> <exe> <Version>                 schreibt RGB-Unifier.sig neben die exe und prüft sie gleich
// pruefen <öffentlicher> <exe> <Version>                                 prüft eine vorhandene Unterschrift
// Das Passwort wird immer abgefragt und nie angezeigt oder gespeichert.

const string KeyName = "rgb-unifier-geheim.pem";
Console.OutputEncoding = Encoding.UTF8;
try
{
    switch (args)
    {
        case ["neu", var folder, var publicFile]: return Create(folder, publicFile);
        case ["unterschreiben", var folder, var publicFile, var exe, var version]: return Sign(folder, publicFile, exe, version);
        case ["pruefen", var publicFile, var exe, var version]: return Verify(publicFile, exe, version);
        default:
            Console.WriteLine("Aufruf:\n  neu <Schlüssel-Ordner> <öffentlicher Schlüssel>\n  unterschreiben <Schlüssel-Ordner> <öffentlicher Schlüssel> <exe> <Version>\n  pruefen <öffentlicher Schlüssel> <exe> <Version>");
            return 2;
    }
}
catch (CryptographicException) { return Fail("Falsches Passwort oder beschädigte Schlüssel-Datei."); }
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Fail(ex.Message); }

static int Create(string folder, string publicFile)
{
    string file = Path.Combine(folder, KeyName);
    if (File.Exists(file)) return Fail($"Es gibt schon einen Schlüssel: {file}\nEr wird nicht ersetzt, sonst nehmen installierte Apps keine Updates mehr an.");
    if (File.Exists(publicFile)) return Fail($"Es gibt schon einen öffentlichen Schlüssel: {publicFile}");
    for (var d = new DirectoryInfo(Path.GetFullPath(folder)); d != null; d = d.Parent)
        if (Path.Exists(Path.Combine(d.FullName, ".git"))) return Fail("Der geheime Schlüssel darf nicht in einem Git-Projekt liegen. Bitte einen anderen Ordner nehmen.");

    Console.WriteLine("Denk dir ein Passwort für den Schlüssel aus (mindestens 12 Zeichen). Ohne Passwort und Datei gibt es später keine Updates mehr.");
    string first = Password("Passwort: ");
    if (first.Length < 12) return Fail("Das Passwort ist zu kurz, es wurde nichts angelegt.");
    if (Password("Noch einmal: ") != first) return Fail("Die beiden Eingaben sind verschieden, es wurde nichts angelegt.");

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var how = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
    Directory.CreateDirectory(folder);
    using (var to = new StreamWriter(new FileStream(file, FileMode.CreateNew))) to.WriteLine(key.ExportEncryptedPkcs8PrivateKeyPem(first, how));
    File.WriteAllText(publicFile, key.ExportSubjectPublicKeyInfoPem() + "\n");
    Console.WriteLine($"Fertig.\n  Geheim:     {Path.GetFullPath(file)}\n  Öffentlich: {Path.GetFullPath(publicFile)}\nKopiere die geheime Datei jetzt an einen zweiten Ort, zum Beispiel auf einen USB-Stick.");
    return 0;
}

static int Sign(string folder, string publicFile, string exe, string version)
{
    if (!Version.TryParse(version, out _)) return Fail("Die Versionsnummer muss so aussehen wie im Release, zum Beispiel 1.12.2.");
    string pem = File.ReadAllText(Path.Combine(folder, KeyName));
    using var key = ECDsa.Create();
    key.ImportFromEncryptedPem(pem, Password("Passwort: "));
    var (size, hash) = Read(exe);
    string signature = UpdateSignature.Sign(key, version, size, hash);
    if (!UpdateSignature.Check(File.ReadAllText(publicFile), signature, version, size, hash))
        return Fail("Der geheime Schlüssel passt nicht zum öffentlichen in der App. Es wurde nichts geschrieben.");
    string file = SignatureFile(exe);
    File.WriteAllText(file, signature + "\n");
    Console.WriteLine($"Unterschrieben für Version {version}: {file}\nDiese Datei gehört zusammen mit der exe ins Release.");
    return 0;
}

static int Verify(string publicFile, string exe, string version)
{
    var (size, hash) = Read(exe);
    if (!UpdateSignature.Check(File.ReadAllText(publicFile), File.ReadAllText(SignatureFile(exe)), version, size, hash)) return Fail("Die Unterschrift passt nicht.");
    Console.WriteLine($"Die Unterschrift passt zu Version {version}.");
    return 0;
}

static string SignatureFile(string exe) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!, UpdateSignature.FileName);

static (long Size, string Hash) Read(string exe)
{
    using var f = File.OpenRead(exe);
    return (f.Length, Convert.ToHexString(SHA256.HashData(f)));
}

static string Password(string ask)
{
    Console.Write(ask);
    if (Console.IsInputRedirected) { string line = Console.ReadLine() ?? ""; Console.WriteLine(); return line; }
    var text = new StringBuilder();
    while (Console.ReadKey(intercept: true) is var k && k.Key != ConsoleKey.Enter)
    {
        if (k.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
        else if (!char.IsControl(k.KeyChar)) text.Append(k.KeyChar);
    }
    Console.WriteLine();
    return text.ToString();
}

static int Fail(string why)
{
    Console.Error.WriteLine(why);
    return 1;
}
