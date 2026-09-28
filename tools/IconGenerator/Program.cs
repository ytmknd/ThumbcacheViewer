using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

const string DefaultIconPath = @"Assets\ThumbcacheViewer.ico";
int[] sizes = [16, 24, 32, 48, 64, 128, 256];

if (args.Length > 0 && args[0] == "--verify")
{
    if (args.Length != 3) throw new ArgumentException("Usage: --verify <exe path> <png output path>");
    using Icon icon = Icon.ExtractAssociatedIcon(Path.GetFullPath(args[1]))
        ?? throw new InvalidOperationException("No icon found in the EXE.");
    using Bitmap bitmap = icon.ToBitmap();
    string output = Path.GetFullPath(args[2]);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    bitmap.Save(output, ImageFormat.Png);
    Console.WriteLine($"Extracted EXE icon: {bitmap.Width}x{bitmap.Height}, {output}");
    return;
}

string iconPath = Path.GetFullPath(args.Length == 0 ? DefaultIconPath : args[0]);
Directory.CreateDirectory(Path.GetDirectoryName(iconPath)!);
var images = new List<byte[]>();
foreach (int size in sizes)
{
    using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (Graphics graphics = Graphics.FromImage(bitmap))
    {
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.ScaleTransform(size / 16f, size / 16f);

        using var background = new SolidBrush(Color.FromArgb(21, 38, 65));
        using var outline = new Pen(Color.White, 0.55f);
        using GraphicsPath shape = RoundedRectangle(0.5f, 0.5f, 14.2f, 14.2f, 2.4f);
        graphics.FillPath(background, shape);
        graphics.DrawPath(outline, shape);

        FillTile(graphics, Color.FromArgb(35, 202, 225), 2.3f, 2.4f);
        FillTile(graphics, Color.FromArgb(250, 192, 59), 7.7f, 2.4f);
        FillTile(graphics, Color.FromArgb(245, 111, 100), 2.3f, 7.8f);
        FillTile(graphics, Color.FromArgb(103, 215, 144), 7.7f, 7.8f);

        using var handleBorder = new Pen(Color.FromArgb(21, 38, 65), 3.6f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var handle = new Pen(Color.White, 2.25f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawLine(handleBorder, 11.45f, 11.45f, 14.65f, 14.65f);
        graphics.DrawLine(handle, 11.45f, 11.45f, 14.65f, 14.65f);

        using var lensBorder = new SolidBrush(Color.FromArgb(21, 38, 65));
        using var lens = new SolidBrush(Color.White);
        using var glass = new SolidBrush(Color.FromArgb(35, 202, 225));
        graphics.FillEllipse(lensBorder, 7.15f, 7.15f, 6.7f, 6.7f);
        graphics.FillEllipse(lens, 7.6f, 7.6f, 5.8f, 5.8f);
        graphics.FillEllipse(glass, 8.65f, 8.65f, 3.7f, 3.7f);
    }
    using var png = new MemoryStream();
    bitmap.Save(png, ImageFormat.Png);
    images.Add(png.ToArray());
}

using (var stream = File.Create(iconPath))
using (var writer = new BinaryWriter(stream))
{
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int i = 0; i < sizes.Length; i++)
    {
        writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
        writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write((uint)images[i].Length);
        writer.Write((uint)offset);
        offset += images[i].Length;
    }
    foreach (byte[] image in images) writer.Write(image);
}
Console.WriteLine($"Generated {iconPath}: {string.Join(", ", sizes)} px (PNG entries)");

static void FillTile(Graphics graphics, Color color, float x, float y)
{
    using var brush = new SolidBrush(color);
    using GraphicsPath tile = RoundedRectangle(x, y, 4.2f, 4.2f, 0.55f);
    graphics.FillPath(brush, tile);
}

static GraphicsPath RoundedRectangle(float x, float y, float width, float height, float radius)
{
    var path = new GraphicsPath();
    float d = radius * 2;
    path.AddArc(x, y, d, d, 180, 90);
    path.AddArc(x + width - d, y, d, d, 270, 90);
    path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
    path.AddArc(x, y + height - d, d, d, 90, 90);
    path.CloseFigure();
    return path;
}
