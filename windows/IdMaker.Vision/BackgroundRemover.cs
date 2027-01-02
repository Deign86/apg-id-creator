// Cuts the person out of an ordinary photograph, on this computer.
//
// The model is MODNet (see Models/README.md). What it is given and how its
// answer is read is Core's (Matting.cs), which the web app uses too; this
// runs it with ONNX Runtime.

using IdMaker.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace IdMaker.Vision;

public sealed class OnnxBackgroundRemover : IBackgroundRemover, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _input;

    private OnnxBackgroundRemover(InferenceSession session)
    {
        _session = session;
        _input = session.InputMetadata.Keys.First();
    }

    // The model's folder and file name, beside the program on Windows and inside the bundle on the Mac.
    public const string ModelFolder = "Models";
    public const string ModelFile = "modnet.onnx";

    /// <summary>Where the model sits beside the program.</summary>
    public static string DefaultModelPath => Path.Combine(AppContext.BaseDirectory, ModelFolder, ModelFile);

    /// <summary>
    /// Load the model. Returns null, with the reason, when it is missing or
    /// will not load — the app then carries on without background removal
    /// rather than failing to start.
    /// </summary>
    public static OnnxBackgroundRemover? TryCreate(out string problem, string? modelPath = null)
    {
        var path = modelPath ?? DefaultModelPath;
        if (!File.Exists(path)) { problem = $"The background-removal model is missing ({path})."; return null; }
        try
        {
            using var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
            problem = "";
            return new OnnxBackgroundRemover(new InferenceSession(path, options));
        }
        catch (Exception e) when (e is OnnxRuntimeException or DllNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            problem = "The background remover could not start on this computer: " + e.Message;
            return null;
        }
    }

    public byte[]? Matte(RgbaImage image)
    {
        var (w, h) = Matting.ModelSize(image.Width, image.Height);
        var input = new DenseTensor<float>(Matting.Input(image, w, h), new[] { 1, 3, h, w });

        float[] matte;
        try
        {
            using var results = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_input, input) });
            matte = results[0].AsEnumerable<float>().ToArray();
        }
        catch (OnnxRuntimeException) { return null; }
        if (matte.Length != w * h) return null;
        return Matting.Upscale(matte, w, h, image.Width, image.Height);
    }

    public void Dispose() => _session.Dispose();
}
