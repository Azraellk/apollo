// Turns an unpacked copy of Helium into Apollo: swaps the name, the icons and the logo images.
// "Helium" and "Apollo" have the same length, so names are replaced in place and no offsets move.
// Written for the C# 5 compiler that ships with Windows, so no newer syntax.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

public static class ApolloPatcher
{
    static int I32(byte[] b, int o) { return BitConverter.ToInt32(b, o); }
    static int U16(byte[] b, int o) { return BitConverter.ToUInt16(b, o); }
    static void Put(byte[] b, int o, int v) { BitConverter.GetBytes(v).CopyTo(b, o); }

    // ---------- Settings ----------

    // Sets values in a profile's Preferences file and leaves everything else as it was.
    // Paths look like "browser.theme.user_color2"; values are JSON, such as "true" or "2".
    public static string EditPreferences(string json, string[] paths, string[] values)
    {
        JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 };
        Dictionary<string, object> root = (Dictionary<string, object>)js.DeserializeObject(json);
        for (int i = 0; i < paths.Length; i++)
        {
            string[] keys = paths[i].Split('.');
            Dictionary<string, object> node = root;
            for (int k = 0; k < keys.Length - 1; k++)
            {
                object next;
                node.TryGetValue(keys[k], out next);
                if (!(next is Dictionary<string, object>)) node[keys[k]] = next = new Dictionary<string, object>();
                node = (Dictionary<string, object>)next;
            }
            node[keys[keys.Length - 1]] = js.DeserializeObject(values[i]);
        }
        return js.Serialize(root);
    }

    // ---------- Name ----------

    // Text that must keep saying Helium: the copyright holder, and servers run by the Helium team.
    static readonly string[] Keep = { " Authors", " services", " Services" };

    static bool Matches(byte[] b, int at, string text, int step)
    {
        if (at + text.Length * step > b.Length) return false;
        for (int k = 0; k < text.Length; k++)
        {
            if (b[at + k * step] != text[k]) return false;
            if (step == 2 && b[at + k * 2 + 1] != 0) return false;
        }
        return true;
    }

    // step 1 = UTF-8 (language files), step 2 = UTF-16 (names inside programs)
    static int Rename(byte[] b, int step)
    {
        int count = 0;
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i] != (byte)'H' || !Matches(b, i, "Helium", step)) continue;
            bool keep = false;
            foreach (string s in Keep) if (Matches(b, i + 6 * step, s, step)) keep = true;
            if (keep) continue;
            for (int k = 0; k < 6; k++) b[i + k * step] = (byte)"Apollo"[k];
            count++;
        }
        return count;
    }

    public static int RenameInPak(string file)
    {
        byte[] b = File.ReadAllBytes(file);
        int n = Rename(b, 1);
        if (n > 0) File.WriteAllBytes(file, b);
        return n;
    }

    // ---------- Programs ----------

    public static string PatchProgram(string file, Bitmap logo)
    {
        byte[] b = File.ReadAllBytes(file);
        int names = Rename(b, 2);
        int icons = 0;
        int pe = I32(b, 60);
        int dirs = pe + 24 + (U16(b, pe + 24) == 0x20b ? 112 : 96);

        if (logo != null) icons = PatchIcons(b, pe, dirs, logo) + PatchDrawnLogos(b, logo.GetPixel(2, 2));

        // The original signature no longer matches the file, so remove it instead of leaving it broken.
        int cert = I32(b, dirs + 32), certSize = I32(b, dirs + 36);
        if (cert > 0)
        {
            Put(b, dirs + 32, 0);
            Put(b, dirs + 36, 0);
            if (cert + certSize == b.Length) Array.Resize(ref b, cert);
        }
        File.WriteAllBytes(file, b);
        return Path.GetFileName(file) + ": " + names + " names, " + icons + " icons";
    }

    // App, app list, and the document icons used when Apollo is the default browser.
    static readonly string[] IconGroups =
        { "101", "IDR_MAINFRAME", "IDR_X001_APP_LIST", "IDR_X006_HTML_DOC", "IDR_X007_PDF_DOC" };

    class Leaf { public string Type, Name; public int Entry, Offset; }

    static int PatchIcons(byte[] b, int pe, int dirs, Bitmap logo)
    {
        int rva = I32(b, dirs + 16), sections = U16(b, pe + 6), adjust = 0, root = -1;
        for (int i = 0; i < sections; i++)
        {
            int h = pe + 24 + U16(b, pe + 20) + i * 40;
            int va = I32(b, h + 12), size = Math.Max(I32(b, h + 8), I32(b, h + 16));
            if (rva >= va && rva < va + size) { adjust = I32(b, h + 20) - va; root = rva + adjust; }
        }
        if (root < 0) return 0;

        List<Leaf> leaves = new List<Leaf>();
        Walk(b, root, root, null, null, adjust, leaves);
        Dictionary<string, Leaf> images = new Dictionary<string, Leaf>();
        foreach (Leaf l in leaves) if (l.Type == "3") images[l.Name] = l;

        int done = 0;
        foreach (Leaf g in leaves)
        {
            if (g.Type != "14" || Array.IndexOf(IconGroups, g.Name) < 0) continue;
            int count = U16(b, g.Offset + 4);
            for (int k = 0; k < count; k++)
            {
                int e = g.Offset + 6 + k * 14;
                Leaf img;
                if (!images.TryGetValue(U16(b, e + 12).ToString(), out img)) continue;
                int room = I32(b, img.Entry + 4), px = b[e] == 0 ? 256 : b[e];
                bool png = b[img.Offset] == 0x89;
                byte[] data = null;
                if (png) data = PngThatFits(logo, px, room);
                else if (U16(b, img.Offset + 14) == 32) data = Dib(logo, px, room);
                if (data == null) continue;
                Array.Clear(b, img.Offset, room);
                data.CopyTo(b, img.Offset);
                Put(b, img.Entry + 4, data.Length);
                Put(b, e + 8, data.Length);
                done++;
            }
        }
        return done;
    }

    static void Walk(byte[] b, int root, int dir, string type, string name, int adjust, List<Leaf> found)
    {
        int n = U16(b, dir + 12) + U16(b, dir + 14);
        for (int i = 0; i < n; i++)
        {
            int e = dir + 16 + i * 8, id = I32(b, e), o = I32(b, e + 4);
            string label = id.ToString();
            if (id < 0)
            {
                int q = root + (id & 0x7fffffff);
                label = Encoding.Unicode.GetString(b, q + 2, U16(b, q) * 2);
            }
            string t = type ?? label, nm = type == null ? null : (name ?? label);
            if (o < 0) { Walk(b, root, root + (o & 0x7fffffff), t, nm, adjust, found); continue; }
            found.Add(new Leaf { Type = t, Name = nm, Entry = root + o, Offset = I32(b, root + o) + adjust });
        }
    }

    // ---------- Logo images ----------

    // Loads the logo. Pass a color to repaint its background.
    public static Bitmap LoadLogo(string file, int argb)
    {
        using (Bitmap src = new Bitmap(file))
        {
            Bitmap logo = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(logo)) g.DrawImage(src, 0, 0, src.Width, src.Height);
            if (argb == 0) return logo;
            Color c = Color.FromArgb(argb);
            for (int y = 0; y < logo.Height; y++)
                for (int x = 0; x < logo.Width; x++)
                {
                    // The logo is white on a color with no green, so green tells how white a pixel is.
                    int w = logo.GetPixel(x, y).G;
                    logo.SetPixel(x, y, Color.FromArgb(255, Mix(c.R, w), Mix(c.G, w), Mix(c.B, w)));
                }
            return logo;
        }
    }

    static int Mix(int color, int white) { return (color * (255 - white) + 255 * white) / 255; }

    public static Bitmap Render(Bitmap logo, int px)
    {
        // Draw large, then shrink, for smooth rounded corners.
        int big = Math.Max(px * 4, 256), r = big * 44 / 100;
        using (Bitmap canvas = new Bitmap(big, big, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(canvas))
            using (GraphicsPath p = new GraphicsPath())
            using (TextureBrush brush = new TextureBrush(logo))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                p.AddArc(0, 0, r, r, 180, 90);
                p.AddArc(big - r, 0, r, r, 270, 90);
                p.AddArc(big - r, big - r, r, r, 0, 90);
                p.AddArc(0, big - r, r, r, 90, 90);
                p.CloseFigure();
                brush.ScaleTransform((float)big / logo.Width, (float)big / logo.Height);
                g.FillPath(brush, p);
            }
            Bitmap result = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(canvas, new Rectangle(0, 0, px, px), 0, 0, big, big, GraphicsUnit.Pixel);
            }
            return result;
        }
    }

    static byte[] PngThatFits(Bitmap logo, int px, int room)
    {
        // Fewer shades make a smaller file. Stop at the first version that fits the old icon's space.
        foreach (int step in new int[] { 1, 8, 16, 32, 64 })
            using (Bitmap bmp = Render(logo, px))
            {
                if (step > 1)
                    for (int y = 0; y < px; y++)
                        for (int x = 0; x < px; x++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            bmp.SetPixel(x, y, Color.FromArgb(Snap(c.A, step), Snap(c.R, step), Snap(c.G, step), Snap(c.B, step)));
                        }
                byte[] png = Png(bmp);
                if (png.Length <= room) return png;
            }
        return null;
    }

    static int Snap(int v, int step) { return Math.Min(255, (v + step / 2) / step * step); }

    static byte[] Png(Bitmap bmp)
    {
        byte[] raw;
        using (MemoryStream m = new MemoryStream()) { bmp.Save(m, ImageFormat.Png); raw = m.ToArray(); }
        using (MemoryStream o = new MemoryStream())
        {
            o.Write(raw, 0, 8);
            for (int p = 8; p < raw.Length; )
            {
                int len = (raw[p] << 24 | raw[p + 1] << 16 | raw[p + 2] << 8 | raw[p + 3]) + 12;
                if (char.IsUpper((char)raw[p + 4])) o.Write(raw, p, len); // required chunks only
                p += len;
            }
            return o.ToArray();
        }
    }

    static byte[] Dib(Bitmap logo, int px, int room)
    {
        int maskRow = (px + 31) / 32 * 4, size = 40 + px * px * 4 + maskRow * px;
        if (size > room) return null;
        byte[] d = new byte[size];
        Put(d, 0, 40); Put(d, 4, px); Put(d, 8, px * 2);
        d[12] = 1; d[14] = 32;
        using (Bitmap bmp = Render(logo, px))
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                    Put(d, 40 + ((px - 1 - y) * px + x) * 4, bmp.GetPixel(x, y).ToArgb());
        return d;
    }

    // Replaces Helium's logo and colors inside a .pak file. Logo images are found by how they look:
    // a white mark on a blue tile. Pages are compressed text, so those are unpacked, edited and packed again.
    public static int PatchPak(string file, Bitmap logo, int accent)
    {
        byte[] b = File.ReadAllBytes(file);
        if (I32(b, 0) != 5) return 0;
        int n = U16(b, 8), aliases = U16(b, 10), table = 12, start = table + (n + 1) * 6 + aliases * 4, done = 0;
        using (MemoryStream o = new MemoryStream(b.Length))
        {
            o.Write(b, 0, start);
            byte[] head = new byte[start];
            Array.Copy(b, head, start);
            for (int i = 0; i <= n; i++)
            {
                int from = I32(b, table + i * 6 + 2);
                Put(head, table + i * 6 + 2, (int)o.Position);
                if (i == n) break;
                int len = I32(b, table + (i + 1) * 6 + 2) - from;
                byte[] swap = len > 60 && b[from] == 0x89 && b[from + 1] == 0x50 ? NewLogo(b, from, len, logo)
                    : len > 20 && b[from] == 0x1f && b[from + 1] == 0x8b ? NewPage(b, from, len, accent) : null;
                if (swap != null) { o.Write(swap, 0, swap.Length); done++; }
                else o.Write(b, from, len);
            }
            if (done == 0) return 0;
            o.Position = 0;
            o.Write(head, 0, start);
            File.WriteAllBytes(file, o.ToArray());
        }
        return done;
    }

    static byte[] NewLogo(byte[] b, int from, int len, Bitmap logo)
    {
        int w = b[from + 18] << 8 | b[from + 19], h = b[from + 22] << 8 | b[from + 23];
        if (w != h || Array.IndexOf(new int[] { 16, 24, 32, 48, 64, 128, 256, 512 }, w) < 0) return null;
        try
        {
            using (MemoryStream m = new MemoryStream(b, from, len))
            using (Bitmap bmp = new Bitmap(m))
            {
                int blue = 0, white = 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        if (c.A < 128) continue;
                        if (Math.Abs(c.R - 0x35) < 36 && Math.Abs(c.G - 0x51) < 36 && Math.Abs(c.B - 0xD2) < 36) blue++;
                        else if (c.R > 215 && c.G > 215 && c.B > 215) white++;
                    }
                if (blue < w * h * 0.35 || white < w * h * 0.04) return IsStar(bmp) ? OneColorLogo(bmp) : null;
            }
            using (Bitmap r = Render(logo, w)) return Png(r);
        }
        catch (ArgumentException) { return null; } // not an image Windows can read
    }

    // ---------- Pages ----------

    const string Star56 = "M33.3232 52.0297L28 56L22.6768 52.0297L25.0958 33.0855L10.0649 44.6731L4 42L4.74054 35.3577L22.1898 28L4.74054 20.6423L4 14L10.0649 11.3269L25.0958 22.9145L22.6768 3.97031L28 0L33.3232 3.97031L30.9042 22.9145L45.9351 11.3269L52 14L51.2595 20.6423L33.8102 28L51.2595 35.3577L52 42L45.9351 44.6731L30.9042 33.0855L33.3232 52.0297Z";
    const string Star256 = "<path d=\"M152.62 237.85L128 256L103.38 237.85L114.568 151.248L45.05 204.22L17 192L20.425 161.635L101.128 128L20.425 94.365L17 64L45.05 51.78L114.568 104.752L103.38 18.15L128 0L152.62 18.15L141.432 104.752L210.95 51.78L239 64L235.575 94.365L154.872 128L235.575 161.635L239 192L210.95 204.22L141.432 151.248L152.62 237.85Z\" fill=\"currentColor\"></path>";

    static byte[] NewPage(byte[] b, int from, int len, int accent)
    {
        byte[] raw;
        using (MemoryStream o = new MemoryStream())
        using (GZipStream z = new GZipStream(new MemoryStream(b, from, len), CompressionMode.Decompress))
        {
            z.CopyTo(o);
            raw = o.ToArray();
        }
        Encoding latin = Encoding.GetEncoding(28591); // one char per byte, so nothing else changes
        string old = latin.GetString(raw);
        string page = old.Replace(Star56, SvgLogo())
            // The welcome page can load its own icon, which is already the Apollo logo.
            .Replace(Star256, "<image href=\"/favicon.png\" width=\"256\" height=\"256\"></image>")
            .Replace("<title>Helium Setup</title>", "<title>Apollo Setup</title>");
        if (page.Contains("--helium-blue:") && page.Contains("--bg-gradient-start:")) page += Palette(Color.FromArgb(accent));
        if (page == old) return null;
        using (MemoryStream o = new MemoryStream())
        {
            using (GZipStream z = new GZipStream(o, CompressionLevel.Optimal, true))
            {
                byte[] bytes = latin.GetBytes(page);
                z.Write(bytes, 0, bytes.Length);
            }
            return o.ToArray();
        }
    }

    static string Blend(Color a, Color b, double partOfB)
    {
        return "#" + ((int)(a.R + (b.R - a.R) * partOfB)).ToString("x2") + ((int)(a.G + (b.G - a.G) * partOfB)).ToString("x2")
            + ((int)(a.B + (b.B - a.B) * partOfB)).ToString("x2");
    }

    // The welcome page's color set, built from one color.
    static string Palette(Color c)
    {
        // Buttons have white text, so darken pale colors until it is readable.
        Color button = c;
        while (0.299 * button.R + 0.587 * button.G + 0.114 * button.B > 140)
            button = Color.FromArgb(button.R * 9 / 10, button.G * 9 / 10, button.B * 9 / 10);
        Color white = Color.White, black = Color.FromArgb(12, 10, 12), gray = Color.FromArgb(120, 116, 122), pale = Color.FromArgb(200, 196, 202);
        return ":root{--helium-blue:" + Blend(button, white, 0) + ";--helium-blue-hover:" + Blend(button, white, .1)
            + ";--helium-blue-press:" + Blend(button, black, .12) + ";--helium-elevated:" + Blend(button, white, 0)
            + ";--primary:" + Blend(black, c, .22) + ";--secondary:" + Blend(gray, c, .2) + ";--tertiary:" + Blend(gray, c, .1)
            + ";--bg-surface:" + Blend(white, c, .02) + ";--bg-gradient-start:" + Blend(white, c, .05) + ";--bg-gradient-end:" + Blend(white, c, .4)
            + ";--intro-gradient-start:" + Blend(white, c, .13) + ";--intro-gradient-end:" + Blend(white, c, .05) + ";--tooltip-bg:" + Blend(white, c, .1)
            + "}@media(prefers-color-scheme:dark){:root{--helium-elevated:" + Blend(white, c, .35)
            + ";--primary:" + Blend(white, c, .06) + ";--secondary:" + Blend(pale, c, .16) + ";--tertiary:" + Blend(gray, c, .16)
            + ";--bg-surface:" + Blend(black, c, .05) + ";--bg-gradient-start:" + Blend(black, c, .12) + ";--bg-gradient-end:" + Blend(black, c, .5)
            + ";--tooltip-bg:" + Blend(black, c, .3) + "}}";
    }

    // ---------- One-color logo ----------

    // The logo as a disc with five cutouts, measured on the original 894-pixel drawing.
    // Each cutout: inner tip, one side, rim, other side.
    const double CenterX = 449, CenterY = 446, Radius = 360;
    static readonly double[][] Cutouts =
    {
        new double[] { 391, 371, 222, 262, 239, 158, 333, 182 },
        new double[] { 505, 371, 568, 182, 659, 158, 682, 262 },
        new double[] { 539, 473, 747, 474, 793, 552, 703, 601 },
        new double[] { 445, 536, 508, 722, 436, 800, 369, 720 },
        new double[] { 359, 470, 191, 583, 104, 538, 150, 456 },
    };

    // The small gray logo on new tabs has no blue to look for, so compare its shape with the star.
    static bool IsStar(Bitmap bmp)
    {
        int w = bmp.Width;
        using (Bitmap star = new Bitmap(w, w, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(star))
        {
            string[] xy = Star56.Trim('M', 'Z').Split('L');
            PointF[] points = Array.ConvertAll(xy, delegate(string p)
            {
                string[] v = p.Split(' ');
                return new PointF(float.Parse(v[0], CultureInfo.InvariantCulture) * w / 56, float.Parse(v[1], CultureInfo.InvariantCulture) * w / 56);
            });
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.FillPolygon(Brushes.Black, points);
            double same = 0, all = 0;
            for (int y = 0; y < w; y++)
                for (int x = 0; x < w; x++)
                {
                    int a = star.GetPixel(x, y).A, b = bmp.GetPixel(x, y).A;
                    same += Math.Min(a, b);
                    all += Math.Max(a, b);
                }
            return same > all * 0.7;
        }
    }

    static byte[] OneColorLogo(Bitmap old)
    {
        int w = old.Width;
        double k = w * 0.48 / Radius;
        using (Bitmap bmp = new Bitmap(w, w, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        using (GraphicsPath p = new GraphicsPath(FillMode.Alternate))
        using (SolidBrush brush = new SolidBrush(Color.FromArgb(255, old.GetPixel(w / 2, w / 2))))
        {
            p.AddEllipse((float)(w * 0.02), (float)(w * 0.02), (float)(w * 0.96), (float)(w * 0.96));
            foreach (double[] c in Cutouts)
            {
                PointF[] hole = new PointF[4];
                for (int i = 0; i < 4; i++)
                    hole[i] = new PointF((float)(w / 2.0 + (c[i * 2] - CenterX) * k), (float)(w / 2.0 + (c[i * 2 + 1] - CenterY) * k));
                p.AddPolygon(hole);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.FillPath(brush, p);
            return Png(bmp);
        }
    }

    static string N(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

    static string SvgLogo()
    {
        double k = 27 / Radius;
        StringBuilder d = new StringBuilder("M1 28A27 27 0 0 1 55 28A27 27 0 0 1 1 28Z");
        foreach (double[] c in Cutouts)
        {
            d.Append('M');
            // Drawn against the direction of the disc, which is what makes it a hole.
            foreach (int i in new int[] { 0, 6, 4, 2 })
                d.Append(i == 0 ? "" : "L").Append(N(28 + (c[i] - CenterX) * k)).Append(' ').Append(N(28 + (c[i + 1] - CenterY) * k));
            d.Append('Z');
        }
        return d.ToString();
    }

    // The toolbar draws its logo from a list of commands and numbers inside chrome.dll.
    // Helium's star takes 76 entries. The disc and cutouts take 69, so they fit in the same place.
    const int Move = 7, Line = 11, Circle = 24, Close = 27, StarEntries = 76;

    static int PatchDrawnLogos(byte[] b, Color tile)
    {
        int done = 0;
        for (int i = 64; i + StarEntries * 4 <= b.Length; i += 4)
        {
            if (b[i] != Move || I32(b, i) != Move) continue;
            float x = BitConverter.ToSingle(b, i + 4), y = BitConverter.ToSingle(b, i + 8);
            bool small = x == 33.19f && y == 51.17f, large = x == 145.97f && y == 207.81f;
            if (!(small || large) || I32(b, i + 12) != Line || I32(b, i + (StarEntries - 1) * 4) != Close) continue;

            double middle = small ? 28 : 128, k = (small ? 26 : 103) / Radius;
            int at = i;
            Action<int> cmd = delegate(int v) { Put(b, at, v); at += 4; };
            Action<double> num = delegate(double v) { BitConverter.GetBytes((float)v).CopyTo(b, at); at += 4; };
            cmd(Circle); num(middle); num(middle); num(Radius * k);
            foreach (double[] c in Cutouts)
            {
                foreach (int j in new int[] { 0, 6, 4, 2 })
                {
                    cmd(j == 0 ? Move : Line);
                    num(middle + (c[j] - CenterX) * k);
                    num(middle + (c[j + 1] - CenterY) * k);
                }
                cmd(Close);
            }
            while (at < i + StarEntries * 4) cmd(Close);

            // The large one sits on a colored tile, set just before it.
            if (large && BitConverter.ToSingle(b, i - 64) == 52 && BitConverter.ToSingle(b, i - 60) == 80)
            {
                at = i - 64;
                num(tile.R); num(tile.G); num(tile.B);
            }
            done++;
        }
        return done;
    }

    // ---------- Shortcuts ----------

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath(IntPtr f, int c, IntPtr d, uint fl); void GetIDList(out IntPtr p); void SetIDList(IntPtr p);
        void GetDescription(IntPtr n, int c); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory(IntPtr d, int c); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments(IntPtr a, int c); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c);
        void GetIconLocation(IntPtr p, int c, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r); void Resolve(IntPtr h, uint f);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropertyKey { public Guid Id; public uint Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type; public ushort R1, R2, R3; public IntPtr Value, Extra; }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    interface IPropertyStore
    {
        void GetCount(out uint c); void GetAt(uint i, out PropertyKey k);
        void GetValue(ref PropertyKey k, out PropVariant v); void SetValue(ref PropertyKey k, ref PropVariant v); void Commit();
    }

    // Chromium marks per-user installs with the MD5 of the user's ID, written in base 32.
    public static string UserId(string sid)
    {
        byte[] hash;
        using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create()) hash = md5.ComputeHash(Encoding.UTF8.GetBytes(sid));
        StringBuilder id = new StringBuilder();
        for (int bit = 0; bit < hash.Length * 8; bit += 5)
        {
            int v = 0;
            for (int k = bit; k < bit + 5; k++) v = v << 1 | (k < hash.Length * 8 ? hash[k / 8] >> (7 - k % 8) & 1 : 0);
            id.Append("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"[v]);
        }
        return id.ToString();
    }

    // appId groups the running window with its pinned shortcut on the taskbar.
    public static void Shortcut(string link, string target, string args, string icon, string about, string appId)
    {
        object o = new ShellLink();
        IShellLinkW s = (IShellLinkW)o;
        s.SetPath(target);
        s.SetArguments(args);
        s.SetIconLocation(icon, 0);
        s.SetDescription(about);
        s.SetWorkingDirectory(Path.GetDirectoryName(icon));
        if (!string.IsNullOrEmpty(appId))
        {
            PropertyKey k = new PropertyKey { Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
            PropVariant v = new PropVariant { Type = 31, Value = Marshal.StringToCoTaskMemUni(appId) };
            IPropertyStore store = (IPropertyStore)o;
            store.SetValue(ref k, ref v);
            store.Commit();
            Marshal.FreeCoTaskMem(v.Value);
        }
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)o).Save(link, true);
        Marshal.ReleaseComObject(o);
    }
}
