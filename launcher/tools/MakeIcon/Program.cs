// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.
//
//   MakeIcon <drawing.svg> <out.ico>                 an icon of 16 to 256 pixels
//   MakeIcon <drawing.svg> <out.png> <width> [<height>] [<background #rrggbb>]   one picture
//
// Sizes under 256 are stored as plain 32-bit bitmaps and 256 as PNG: the layout every
// version of Windows and every icon reader takes.

using System.Drawing.Imaging;
using PhalanxLauncher;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: MakeIcon <drawing.svg> <out.ico> | MakeIcon <drawing.svg> <out.png> <width> [<height>] [<#background>]");
    return 2;
}

var art = SvgArt.Parse(File.ReadAllText(args[0]));
string output = args[1];

if (output.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
{
    int width = args.Length > 2 ? int.Parse(args[2]) : 256;
    int height = args.Length > 3 && int.TryParse(args[3], out int h) ? h : (int)Math.Round(width * art.ViewBox.Height / art.ViewBox.Width);
    string? background = args.Skip(3).FirstOrDefault(a => a.StartsWith('#'));
    using var picture = art.Render(width, height);
    if (background is null)
    {
        picture.Save(output, ImageFormat.Png);
    }
    else
    {
        using var flat = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(flat))
        {
            g.Clear(ColorTranslator.FromHtml(background));
            g.DrawImageUnscaled(picture, 0, 0);
        }
        flat.Save(output, ImageFormat.Png);
    }
    Console.WriteLine($"{output}: {width}x{height}");
    return 0;
}

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var images = new List<byte[]>();
foreach (int size in sizes)
{
    using var picture = art.Render(size, size, size >= 128 ? 2 : 8);
    images.Add(size == 256 ? Png(picture) : Dib(picture));
}

using (var file = new BinaryWriter(File.Create(output)))
{
    file.Write((ushort)0);
    file.Write((ushort)1);
    file.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int n = 0; n < sizes.Length; n++)
    {
        file.Write((byte)(sizes[n] == 256 ? 0 : sizes[n]));
        file.Write((byte)(sizes[n] == 256 ? 0 : sizes[n]));
        file.Write((byte)0);
        file.Write((byte)0);
        file.Write((ushort)1);
        file.Write((ushort)32);
        file.Write(images[n].Length);
        file.Write(offset);
        offset += images[n].Length;
    }
    foreach (var image in images) file.Write(image);
}
Console.WriteLine($"{output}: {string.Join(", ", sizes)} pixels");
return 0;

static byte[] Png(Bitmap picture)
{
    using var stream = new MemoryStream();
    picture.Save(stream, ImageFormat.Png);
    return stream.ToArray();
}

// A device-independent bitmap as icons hold it: the header with the height doubled, the colour
// rows bottom-up as BGRA, then the one-bit mask rows (set where the pixel is fully clear).
static byte[] Dib(Bitmap picture)
{
    int size = picture.Width;
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    w.Write(40);
    w.Write(size);
    w.Write(size * 2);
    w.Write((ushort)1);
    w.Write((ushort)32);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    w.Write(0);
    for (int y = size - 1; y >= 0; y--)
        for (int x = 0; x < size; x++)
        {
            var c = picture.GetPixel(x, y);
            w.Write(c.B);
            w.Write(c.G);
            w.Write(c.R);
            w.Write(c.A);
        }
    int maskRow = (size + 31) / 32 * 4;
    for (int y = size - 1; y >= 0; y--)
    {
        var row = new byte[maskRow];
        for (int x = 0; x < size; x++)
            if (picture.GetPixel(x, y).A == 0)
                row[x / 8] |= (byte)(0x80 >> (x % 8));
        w.Write(row);
    }
    w.Flush();
    return stream.ToArray();
}
