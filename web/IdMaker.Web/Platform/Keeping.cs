// What this browser remembers between visits: the same small named values
// the desktop apps keep in files, and the sign-in.

using System.Runtime.Versioning;
using System.Text.Json;
using IdMaker.Core;

namespace IdMaker.Web.Platform;

/// <summary>The desktop apps' FileStore, in this site's own storage.</summary>
[SupportedOSPlatform("browser")]
public sealed class LocalStore : IKeyValueStore
{
    private const string Prefix = "idmaker.";           // theme.js reads "idmaker.appearance"
    public string? Get(string key) => Browser.GetItem(Prefix + key);
    public void Set(string key, string? value) => Browser.SetItem(Prefix + key, value);
}

/// <summary>
/// Keeps the sign-in so that only this browser can read it back. A browser
/// wraps and unwraps only by being waited for, and Core asks for an answer
/// at once, so what was kept is unwrapped when the page opens (Open), and
/// what Core stores is only the name it is kept under.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed class BrowserKeeper : ISecretKeeper
{
    private readonly Dictionary<string, string> _secrets;

    private BrowserKeeper(Dictionary<string, string> secrets) { _secrets = secrets; }

    public static async Task<BrowserKeeper> Open() =>
        new(JsonSerializer.Deserialize<Dictionary<string, string>>(await Browser.KeptSecrets()) ?? new());

    public string? Protect(string secret)
    {
        var name = Guid.NewGuid().ToString("N");
        _secrets.Clear();                                // one sign-in at a time
        _secrets[name] = secret;
        // not waited for, and it cannot fail here: a secret that could not be kept lasts as long as the page (browser.js)
        _ = Browser.KeepSecret(name, secret);
        return name;
    }

    public string? Unprotect(string kept) => _secrets.GetValueOrDefault(kept);
}
