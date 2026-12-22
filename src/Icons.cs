using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

// Draw at the target size so the status stays legible at 100% and 125% DPI.
internal static class Art
{
    internal static readonly Color On = Color.FromArgb(30, 213, 91);

    internal const int PulseFrames = 12;
    internal const int FrameMs = 40;

    static Bitmap Draw(int size, string state, int frame)
    {
        if (size < 1 || size > 256) throw new ArgumentOutOfRangeException("size");
        if (state != "main" && state != "on" && state != "off")
            throw new ArgumentOutOfRangeException("state");

        double radius = size * .413, inner = 0, outer = 0;
        int opacity = 0;
        if (frame >= 0) {
            // The shell clips to the icon bounds. Compress the button to give the
            // fading ripple room to expand, then ease back to the original size.
            double t = (double)frame / PulseFrames;
            double release = Math.Max(0, (frame - 2.0) / (PulseFrames - 2));
            double scale = frame == 0 ? .82 : .69 + .31 * release * release * (3 - 2 * release);
            radius *= scale;
            double width = Math.Max(1, size * .052);
            outer = size * (.33 + .17 * (1 - Math.Pow(1 - t, 3)));
            inner = outer - width;
            opacity = (int)Math.Round(220 * (1 - t));
        }
        double hole = state == "off" ? radius * (.272 / .413) : 0;

        // Sample both shapes together so the hollow centre stays transparent.
        Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        const int steps = 8;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) {
            int alpha = 0;
            for (int sy = 0; sy < steps; sy++) for (int sx = 0; sx < steps; sx++) {
                double dx = x + (sx + .5) / steps - size / 2.0;
                double dy = y + (sy + .5) / steps - size / 2.0;
                double distance = dx * dx + dy * dy;
                if (distance <= radius * radius && distance >= hole * hole) alpha += 255;
                else if (opacity > 0 && distance >= inner * inner && distance <= outer * outer)
                    alpha += opacity;
            }
            if (alpha > 0)
                bmp.SetPixel(x, y, Color.FromArgb((alpha + 32) / 64, On));
        }
        return bmp;
    }

    // Classic 32-bit DIB with a fallback transparency mask, bottom row first.
    static byte[] Frame(int size, string state, int frame)
    {
        using (Bitmap icon = Draw(size, state, frame))
        using (MemoryStream data = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(data))
        {
            if (size == 256)
            {
                icon.Save(data, ImageFormat.Png);
                return data.ToArray();
            }
            int stride = (size + 31) / 32 * 4;
            byte[] mask = new byte[size * stride];
            w.Write(40); w.Write(size); w.Write(size * 2);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(0); w.Write(size * size * 4);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int row = 0; row < size; row++)
                for (int x = 0; x < size; x++)
                {
                    Color pixel = icon.GetPixel(x, size - row - 1);
                    w.Write(pixel.ToArgb());
                    if (pixel.A == 0) mask[row * stride + x / 8] |= (byte)(128 >> (x % 8));
                }
            w.Write(mask);
            return data.ToArray();
        }
    }

    static byte[] Ico(string state, int frame, params int[] sizes)
    {
        using (MemoryStream data = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(data))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            byte[][] frames = new byte[sizes.Length][];
            for (int index = 0; index < sizes.Length; index++)
            {
                int size = sizes[index];
                if (size <= 0 || size > 256) throw new ArgumentOutOfRangeException("size");
                frames[index] = Frame(size, state, frame);
                w.Write((byte)(size & 255)); w.Write((byte)(size & 255));
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(frames[index].Length); w.Write(offset);
                offset += frames[index].Length;
            }
            foreach (byte[] dataFrame in frames) w.Write(dataFrame);
            return data.ToArray();
        }
    }

    internal static Icon Make(int size, string state)
    {
        return Render(size, state, -1);
    }

    internal static Icon MakePulse(int size, bool active, int frame)
    {
        if (frame < 0 || frame >= PulseFrames) throw new ArgumentOutOfRangeException("frame");
        return Render(size, active ? "on" : "off", frame);
    }

    static Icon Render(int size, string state, int frame)
    {
        using (MemoryStream image = new MemoryStream(Ico(state, frame, size)))
        using (Icon icon = new Icon(image, size, size))
            return (Icon)icon.Clone();
    }

#if GENERATE
    static void Main()
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        File.WriteAllBytes("HappTray.ico", Ico("main", -1, sizes));

    }
#endif
}
