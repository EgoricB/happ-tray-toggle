using System;
using System.Drawing;

using System.Drawing.Imaging;
using System.IO;

// Draw at the target size so the status stays legible at 100% and 125% DPI.
internal static class Art
{
    internal static readonly Color On = Color.FromArgb(30, 213, 91);

    static Bitmap Draw(int size, string state)
    {
        if(size<1 || size>256) throw new ArgumentOutOfRangeException("size");
        Color color;
        switch(state) {
            case "main": case "on":
            case "off": color=On;break;

            default: throw new ArgumentOutOfRangeException("state");
        }
        // Coverage on a centred grid avoids jagged edges and keeps the fill flat.
        Bitmap bmp = new Bitmap(size,size,PixelFormat.Format32bppArgb);
        double radius = size * .413; double hole = state=="off" ? size*.272 : 0;
        const int steps=8;
        for(int y=0;y<size;y++) for(int x=0;x<size;x++) {
            int inside=0;
            for(int sy=0;sy<steps;sy++) for(int sx=0;sx<steps;sx++) {
                double dx=x+(sx+.5)/steps-size/2.0;
                double dy=y+(sy+.5)/steps-size/2.0;
                double distance=dx*dx+dy*dy;
                if(distance<=radius*radius && distance>=hole*hole) inside++;
            }
            if(inside>0)
                bmp.SetPixel(x,y,Color.FromArgb((inside*255+32)/64,color));
        }
        return bmp;
    }

    // Classic 32-bit DIB with a fallback transparency mask, bottom row first.
    static byte[] Frame(int size, string state)
    {
        using (Bitmap icon = Draw(size, state))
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

    static byte[] Ico(string state, params int[] sizes)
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
                frames[index] = Frame(size, state);
                w.Write((byte)(size & 255)); w.Write((byte)(size & 255));
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(frames[index].Length); w.Write(offset);
                offset += frames[index].Length;
            }
            foreach (byte[] frame in frames) w.Write(frame);
            return data.ToArray();
        }
    }

    internal static Icon Make(int size, string state)
    {
        using (MemoryStream image = new MemoryStream(Ico(state, size)))
        using (Icon icon = new Icon(image, size, size))
            return (Icon)icon.Clone();
    }

#if GENERATE
    static void Main()
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        File.WriteAllBytes("HappTray.ico", Ico("main", sizes));

    }
#endif
}
