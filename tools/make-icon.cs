#:package System.Drawing.Common@9.0.0
// Builds BobTag's Windows icon from the Bob photo.
//   dotnet run tools\make-icon.cs <source.png> <out.ico> [preview.png]
// - Removes the white background (flood fill from the edges, so white inside the cork is kept) with soft edges.
// - Trims to the cork, centres it on a transparent square.
// - Writes an .ico with 16-256 px images (PNG-compressed, supported since Windows Vista).
#pragma warning disable CA1416 // Windows-only APIs
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

var source = args[0];
var output = args[1];
var preview = args.Length > 2 ? args[2] : null;

using var original = new Bitmap(source);
int w = original.Width, h = original.Height;

// Read pixels (BGRA).
using var src = original.Clone(new Rectangle(0, 0, w, h), PixelFormat.Format32bppArgb);
var data = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
var px = new byte[data.Stride * h];
Marshal.Copy(data.Scan0, px, 0, px.Length);

int Idx(int x, int y) => y * data.Stride + x * 4;
int MinChannel(int x, int y) { var i = Idx(x, y); return Math.Min(px[i], Math.Min(px[i + 1], px[i + 2])); }

// Flood fill near-white background from every edge pixel.
const int BackgroundThreshold = 225;  // min(R,G,B) above this counts as background white
var background = new bool[w, h];
var queue = new Queue<(int X, int Y)>();
void Seed(int x, int y) { if (!background[x, y] && MinChannel(x, y) > BackgroundThreshold) { background[x, y] = true; queue.Enqueue((x, y)); } }
for (var x = 0; x < w; x++) { Seed(x, 0); Seed(x, h - 1); }
for (var y = 0; y < h; y++) { Seed(0, y); Seed(w - 1, y); }
while (queue.Count > 0)
{
    var (x, y) = queue.Dequeue();
    if (x > 0) Seed(x - 1, y);
    if (x < w - 1) Seed(x + 1, y);
    if (y > 0) Seed(x, y - 1);
    if (y < h - 1) Seed(x, y + 1);
}

// Background -> transparent. Pixels bordering the background get partial transparency by how white they are
// (soft, anti-aliased edge instead of a white halo).
for (var y = 0; y < h; y++)
for (var x = 0; x < w; x++)
{
    var i = Idx(x, y);
    if (background[x, y]) { px[i + 3] = 0; continue; }
    var bordersBackground = (x > 0 && background[x - 1, y]) || (x < w - 1 && background[x + 1, y])
                            || (y > 0 && background[x, y - 1]) || (y < h - 1 && background[x, y + 1]);
    if (bordersBackground)
    {
        var whiteness = Math.Clamp((MinChannel(x, y) - 170) / (double)(BackgroundThreshold - 170), 0, 1);
        px[i + 3] = (byte)(255 * (1 - 0.8 * whiteness));
    }
}
Marshal.Copy(px, 0, data.Scan0, px.Length);
src.UnlockBits(data);

// Trim to the visible cork and centre it on a transparent square (with a small margin).
int minX = w, minY = h, maxX = 0, maxY = 0;
for (var y = 0; y < h; y++)
for (var x = 0; x < w; x++)
    if (px[Idx(x, y) + 3] > 20) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
var content = Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
var side = (int)(Math.Max(content.Width, content.Height) * 1.04);
using var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
using (var g = Graphics.FromImage(square))
{
    g.Clear(Color.Transparent);
    g.DrawImage(src, new Rectangle((side - content.Width) / 2, (side - content.Height) / 2, content.Width, content.Height), content, GraphicsUnit.Pixel);
}

// Render each icon size as PNG.
int[] sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16];
var images = new List<byte[]>();
foreach (var size in sizes)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.DrawImage(square, 0, 0, size, size);
    }
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    images.Add(ms.ToArray());
    if (size == 256 && preview is not null) bmp.Save(preview, ImageFormat.Png);
}

// Write the .ico: header, directory entries, then the PNG images.
using (var fs = File.Create(output))
using (var bw = new BinaryWriter(fs))
{
    bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var n = 0; n < sizes.Length; n++)
    {
        bw.Write((byte)(sizes[n] >= 256 ? 0 : sizes[n]));
        bw.Write((byte)(sizes[n] >= 256 ? 0 : sizes[n]));
        bw.Write((byte)0); bw.Write((byte)0);
        bw.Write((short)1); bw.Write((short)32);
        bw.Write(images[n].Length); bw.Write(offset);
        offset += images[n].Length;
    }
    foreach (var image in images) bw.Write(image);
}

Console.WriteLine($"wrote {output}: {sizes.Length} sizes, {new FileInfo(output).Length / 1024} KB; cork {content.Width}x{content.Height} on {side}x{side}");
