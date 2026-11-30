// Draws the launcher's icon (an original "VI" on a Leonida sunset, with a palm) at the usual
// sizes and writes them as one .ico with PNG images inside.
//   MakeIcon.exe <out.ico> [test]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static void Main(string[] args)
    {
        string output = args.Length > 0 ? args[0] : "matport.ico";
        bool test = args.Length > 1 && args[1] == "test";
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes)
            using (var bmp = Draw(s, test))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
            }
        using (var f = new BinaryWriter(File.Create(output)))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0);
                f.Write((short)1); f.Write((short)32);
                f.Write(pngs[i].Length); f.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) f.Write(p);
        }
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Bitmap Draw(int s, bool test)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var r = new RectangleF(0, 0, s - 1, s - 1);
            using (var back = Rounded(r, s * 0.2f))
            {
                var sky = new LinearGradientBrush(r, Color.Black, Color.Black, 90f);
                var blend = new ColorBlend
                {
                    Colors = test
                        ? new[] { Color.FromArgb(18, 60, 72), Color.FromArgb(22, 140, 150), Color.FromArgb(120, 220, 200) }
                        : new[] { Color.FromArgb(52, 18, 82), Color.FromArgb(214, 52, 132), Color.FromArgb(255, 160, 72) },
                    Positions = new[] { 0f, 0.55f, 1f },
                };
                sky.InterpolationColors = blend;
                g.FillPath(sky, back);
                g.SetClip(back);
                if (s >= 32)
                {
                    // A sun low on the sea and a palm leaning in from the left.
                    using (var sun = new SolidBrush(Color.FromArgb(90, 255, 230, 150)))
                        g.FillEllipse(sun, s * 0.52f, s * 0.48f, s * 0.6f, s * 0.6f);
                    Palm(g, s * 0.14f, s * 1.02f, s * 0.78f, s * 0.12f, s / 256f, Color.FromArgb(150, 20, 8, 40));
                }
                g.ResetClip();
                using (var edge = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1f, s / 64f)))
                    g.DrawPath(edge, back);
            }
            // "VI": bold, slanted, sunset-filled with a dark outline.
            using (var font = new Font("Impact", s * 0.56f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var path = new GraphicsPath())
            {
                var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                path.AddString("VI", font.FontFamily, (int)font.Style, font.Size, new RectangleF(0, s * 0.02f, s, s), fmt);
                var shear = new Matrix();
                shear.Shear(-0.12f, 0f);
                shear.Translate(s * 0.06f, 0, MatrixOrder.Append);
                path.Transform(shear);
                using (var outline = new Pen(Color.FromArgb(235, 25, 8, 40), Math.Max(1.5f, s / 18f)) { LineJoin = LineJoin.Round })
                    g.DrawPath(outline, path);
                var fill = new LinearGradientBrush(new RectangleF(0, s * 0.2f, s, s * 0.6f), Color.White, Color.White, 90f);
                fill.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(255, 236, 250), Color.FromArgb(255, 112, 190), Color.FromArgb(255, 186, 84) },
                    Positions = new[] { 0f, 0.5f, 1f },
                };
                g.FillPath(fill, path);
            }
        }
        return bmp;
    }

    // A palm: a curved trunk and drooping fronds, filled in one colour.
    internal static void Palm(Graphics g, float x, float baseY, float height, float lean, float scale, Color color)
    {
        using (var brush = new SolidBrush(color))
        {
            var top = new PointF(x + lean, baseY - height);
            int n = 18;
            var left = new List<PointF>();
            var right = new List<PointF>();
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float px = x + lean * t * t + (float)Math.Sin(t * Math.PI) * height * 0.06f;
                float py = baseY - height * t;
                float w = (9f - 5f * t) * scale * 2.2f;
                left.Add(new PointF(px - w, py));
                right.Insert(0, new PointF(px + w, py));
            }
            left.AddRange(right);
            g.FillPolygon(brush, left.ToArray());
            float[] angles = { 200, 225, 250, 280, 310, 335, 355, 170 };
            foreach (float a in angles)
            {
                double rad = a * Math.PI / 180;
                float len = height * 0.42f;
                var pts = new List<PointF>();
                var back = new List<PointF>();
                for (int i = 0; i <= 12; i++)
                {
                    float t = i / 12f;
                    float cx = top.X + (float)Math.Cos(rad) * len * t;
                    float cy = top.Y + (float)Math.Sin(rad) * len * t + len * 0.45f * t * t;
                    float w = (float)Math.Sin(Math.PI * t) * len * 0.09f;
                    pts.Add(new PointF(cx, cy - w));
                    back.Insert(0, new PointF(cx, cy + w));
                }
                pts.AddRange(back);
                g.FillPolygon(brush, pts.ToArray());
            }
        }
    }
}
