// What the portrait-matting model is given, and how its answer is read.
//
// The model is MODNet (see IdMaker.Vision/Models/README.md). It wants the
// picture scaled so its short side is 512 pixels, both sides a multiple of
// 32, colours mapped to -1..1; it answers with one number per pixel, 0 for
// background to 1 for person, at that size. That is scaled back up to the
// photo.
//
// The desktop apps run the model with ONNX Runtime (IdMaker.Vision) and the
// web app with the same runtime's browser build (web/IdMaker.Web). The
// arithmetic around it is here once, so a photo is cut out the same way in all three.

namespace IdMaker.Core;

public static class Matting
{
    private const int ShortSide = 512;
    private const int MaxLongSide = 1024;       // a very tall or wide picture is not worth four times the work
    private const int Multiple = 32;

    /// <summary>The size the model is run at for a picture of this size.</summary>
    public static (int W, int H) ModelSize(int width, int height)
    {
        var k = (double)ShortSide / Math.Min(width, height);
        if (Math.Max(width, height) * k > MaxLongSide) k = (double)MaxLongSide / Math.Max(width, height);
        static int Snap(double v) => Math.Max(Multiple, (int)Math.Round(v / Multiple) * Multiple);
        return (Snap(width * k), Snap(height * k));
    }

    /// <summary>The picture at the model's size, as planes of red, green and blue in -1..1.</summary>
    public static float[] Input(RgbaImage image, int w, int h)
    {
        var plane = w * h;
        var span = new float[3 * plane];
        if (w <= image.Width && h <= image.Height)
        {
            var small = image.Shrink(w, h);          // area average: no shimmer from skipped pixels
            for (var i = 0; i < plane; i++)
            {
                span[i] = small.Data[i * 4] / 127.5f - 1;
                span[plane + i] = small.Data[i * 4 + 1] / 127.5f - 1;
                span[2 * plane + i] = small.Data[i * 4 + 2] / 127.5f - 1;
            }
            return span;
        }
        // a small picture: blend the four nearest pixels
        for (var y = 0; y < h; y++)
        {
            var fy = Math.Clamp((y + 0.5) * image.Height / h - 0.5, 0, image.Height - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(image.Height - 1, y0 + 1);
            var ty = fy - y0;
            for (var x = 0; x < w; x++)
            {
                var fx = Math.Clamp((x + 0.5) * image.Width / w - 0.5, 0, image.Width - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(image.Width - 1, x0 + 1);
                var tx = fx - x0;
                for (var c = 0; c < 3; c++)
                {
                    double a = image.Data[(y0 * image.Width + x0) * 4 + c], b = image.Data[(y0 * image.Width + x1) * 4 + c];
                    double d = image.Data[(y1 * image.Width + x0) * 4 + c], e = image.Data[(y1 * image.Width + x1) * 4 + c];
                    var v = (a * (1 - tx) + b * tx) * (1 - ty) + (d * (1 - tx) + e * tx) * ty;
                    span[c * plane + y * w + x] = (float)(v / 127.5 - 1);
                }
            }
        }
        return span;
    }

    /// <summary>The model's answer at the photo's own size, 0 (background) to 255 (person).</summary>
    public static byte[] Upscale(float[] matte, int w, int h, int outW, int outH)
    {
        var result = new byte[outW * outH];
        for (var y = 0; y < outH; y++)
        {
            var fy = Math.Clamp((y + 0.5) * h / outH - 0.5, 0, h - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(h - 1, y0 + 1);
            var ty = (float)(fy - y0);
            for (var x = 0; x < outW; x++)
            {
                var fx = Math.Clamp((x + 0.5) * w / outW - 0.5, 0, w - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(w - 1, x0 + 1);
                var tx = (float)(fx - x0);
                var v = (matte[y0 * w + x0] * (1 - tx) + matte[y0 * w + x1] * tx) * (1 - ty)
                      + (matte[y1 * w + x0] * (1 - tx) + matte[y1 * w + x1] * tx) * ty;
                result[y * outW + x] = (byte)Math.Clamp((int)(v * 255 + 0.5f), 0, 255);
            }
        }
        return result;
    }
}
