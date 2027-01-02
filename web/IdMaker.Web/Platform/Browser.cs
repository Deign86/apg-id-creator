// The functions of wwwroot/js/browser.js, by the same names.

using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace IdMaker.Web.Platform;

[SupportedOSPlatform("browser")]
public static partial class Browser
{
    private const string Module = "browser";

    public static Task Load() => JSHost.ImportAsync(Module, "../js/browser.js");

    [JSImport("boot", Module)] public static partial Task<bool> Boot(bool own);
    [JSImport("wordWidth", Module)] public static partial double WordWidth(string font, double px, string word);
    [JSImport("inkAbove", Module)] public static partial double InkAbove(string font, double px, string sample);
    [JSImport("inkBelow", Module)] public static partial double InkBelow(string font, double px, string sample);

    [JSImport("putPicture", Module)] public static partial void PutPicture(int id, int width, int height, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba);
    [JSImport("dropPicture", Module)] public static partial void DropPicture(int id);
    [JSImport("takeChosen", Module)] public static partial string TakeChosen(string inputId);
    [JSImport("takeDropped", Module)] public static partial string TakeDropped();
    [JSImport("forgetFile", Module)] public static partial void ForgetFile(int id);
    [JSImport("fileText", Module)] public static partial Task<string> FileText(int id);
    [JSImport("decode", Module)] public static partial Task<string> Decode(int id, int tallest);
    [JSImport("pixels", Module)] public static partial byte[] Pixels();

    [JSImport("show", Module)] public static partial void Show(string canvasId, string job);
    [JSImport("rgb", Module)] public static partial byte[] Rgb(string job);
    [JSImport("downloadPng", Module)] public static partial Task DownloadPng(string job, string name);
    [JSImport("showPad", Module)] public static partial void ShowPad(string canvasId, string hint, double units, double aspect, string strokes);
    [JSImport("follow", Module)] public static partial void Follow(string id);
    [JSImport("trailSoFar", Module)] public static partial double[] TrailSoFar();

    [JSImport("findPerson", Module)] public static partial Task<string> FindPerson([JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> input, int width, int height);
    [JSImport("matteBytes", Module)] public static partial byte[] MatteBytes();

    [JSImport("getItem", Module)] public static partial string? GetItem(string key);
    [JSImport("setItem", Module)] public static partial void SetItem(string key, string? value);
    [JSImport("keepSecret", Module)] public static partial Task KeepSecret(string name, string secret);
    [JSImport("keptSecrets", Module)] public static partial Task<string> KeptSecrets();
    [JSImport("offerArt", Module)] public static partial Task<string> OfferArt(int front, int back);
    [JSImport("useArt", Module)] public static partial Task UseArt(int width, int height);
    [JSImport("builtInArt", Module)] public static partial Task BuiltInArt();
    [JSImport("artPixels", Module)] public static partial byte[] ArtPixels(int width, int height);

    [JSImport("download", Module)] public static partial void Download(string name, string type, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);
    [JSImport("focus", Module)] public static partial void Focus(string id);
    [JSImport("reveal", Module)] public static partial void Reveal(string id);
    [JSImport("scrollTop", Module)] public static partial void ScrollTop(string id);
    [JSImport("modal", Module)] public static partial void Modal(string id);
    [JSImport("press", Module)] public static partial void Press(string id);
    [JSImport("copy", Module)] public static partial Task<bool> Copy(string text);
    [JSImport("selectAll", Module)] public static partial void SelectAll(string id);
    [JSImport("setTheme", Module)] public static partial void SetTheme(string choice);
    [JSImport("whenSeen", Module)] public static partial void WhenSeen([JSMarshalAs<JSType.Function>] Action seen);
    [JSImport("guard", Module)] public static partial void Guard(bool on);
}
