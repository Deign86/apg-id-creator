// Picture files the operator chose, opened by the browser.
//
// Core asks for a picture, and for the person in it, and expects an answer
// at once. A browser gives neither without being waited for, so a file is
// prepared first (Prepare) and Core is then handed what was prepared. The
// pictures stay in this page's memory; none is stored or sent anywhere.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using IdMaker.Core;

namespace IdMaker.Web.Platform;

/// <summary>A file chosen in this browser. Path is what Core knows it by; it is a name only, there is no such file.</summary>
public sealed record ChosenFile(int Id, string Name, long Size)
{
    public string Path => $"/chosen/{Id}/{Name}";

    public static List<ChosenFile> From(string json) =>
        JsonSerializer.Deserialize<List<ChosenFile>>(json, StoreJson.Options) ?? new();
}

[SupportedOSPlatform("browser")]
public sealed class Pictures : IBackgroundRemover
{
    // A batch keeps every photo it uses until its PDF is made, and a page has far less memory than a program.
    public const int BatchTallest = 1600;
    public const int MostBatchRows = 50;

    private readonly Dictionary<string, (RgbaImage? Image, string Error)> _opened = new();
    private byte[]? _matte;

    /// <summary>Why the background remover would not run, or "".</summary>
    public string RemoverProblem { get; private set; } = "";

    /// <summary>
    /// Open a picture, and find the person in it when its background is one
    /// Core would want taken away. What was prepared before is let go.
    /// </summary>
    public async Task Prepare(ChosenFile file, bool person, int tallest = PhotoPipeline.WorkingMaxHeight, string what = "photo")
    {
        Forget();
        await Open(file, tallest, what);
        if (!person || _opened[file.Path].Image is not { } image) return;
        // Core cuts out the same kinds of background, and no others (PhotoPipeline.Analyse)
        if (PhotoPipeline.ClassifyBackground(image) is not (PhotoBackground.Other or PhotoBackground.Checkerboard)) return;
        _matte = await FindPerson(image);
    }

    /// <summary>Open one more picture beside what is prepared.</summary>
    public async Task Open(ChosenFile file, int tallest, string what)
    {
        var problem = PhotoPipeline.FileProblem(file.Name, file.Size, what);
        if (problem.Length > 0) { _opened[file.Path] = (null, problem); return; }
        var said = await Browser.Decode(file.Id, tallest);
        var size = said.Split(',');
        _opened[file.Path] = size.Length == 2 && int.TryParse(size[0], NumberStyles.None, CultureInfo.InvariantCulture, out var w)
                             && int.TryParse(size[1], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            ? (new RgbaImage(w, h, Browser.Pixels()), "")
            : (null, said);
    }

    public void Forget()
    {
        _opened.Clear();
        _matte = null;
    }

    private async Task<byte[]?> FindPerson(RgbaImage image)
    {
        var (w, h) = Matting.ModelSize(image.Width, image.Height);
        var input = MemoryMarshal.AsBytes<float>(Matting.Input(image, w, h)).ToArray();
        RemoverProblem = await Browser.FindPerson(input, w, h);
        if (RemoverProblem.Length > 0) return null;
        var matte = MemoryMarshal.Cast<byte, float>(Browser.MatteBytes()).ToArray();
        return matte.Length == w * h ? Matting.Upscale(matte, w, h, image.Width, image.Height) : null;
    }

    /// <summary>For Core: the picture prepared under this path.</summary>
    public (RgbaImage? Image, string Error) Decode(string path) =>
        _opened.TryGetValue(path, out var found) ? found : (null, "This file couldn’t be opened as a picture. Choose it again.");

    /// <summary>For Core: the person found in the photo prepared.</summary>
    public byte[]? Matte(RgbaImage image) => _matte;
}
