using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace OtpTool
{
    // 轻量二维码解码器：灰度二值化 + 定位图形检测 + 双线性采样 + 标准解交织
    // 支持版本 1-10、纠错等级 L/M/Q/H、数字/字母/字节模式
    public static class QrDecode
    {
        // 每块纠错码字数（版本 1-10）
        static readonly int[] EccL = { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18 };
        static readonly int[] EccM = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        static readonly int[] EccQ = { 0, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24 };
        static readonly int[] EccH = { 0, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28 };

        // 分块结构：组1块数,组1数据码字[,组2块数,组2数据码字]
        static readonly string[] BlkL = { "", "1,19", "1,34", "1,55", "1,80", "1,108", "2,68", "2,78", "2,97", "2,116", "2,68,2,69" };
        static readonly string[] BlkM = { "", "1,16", "1,28", "1,44", "2,32", "2,43", "4,27", "4,31", "2,38,2,39", "3,36,2,37", "4,43,1,44" };
        static readonly string[] BlkQ = { "", "1,13", "1,22", "2,17", "2,24", "2,15,2,16", "4,19", "2,14,4,15", "4,18,2,19", "4,16,4,17", "6,19,2,20" };
        static readonly string[] BlkH = { "", "1,9", "1,16", "2,13", "4,9", "2,11,2,12", "4,15", "4,13,1,14", "4,14,2,15", "4,12,4,13", "6,15,2,16" };

        static readonly int[][] Align = new int[][] {
            null, null,
            new int[] { 6, 18 }, new int[] { 6, 22 }, new int[] { 6, 26 }, new int[] { 6, 30 },
            new int[] { 6, 34 }, new int[] { 6, 22, 38 }, new int[] { 6, 24, 42 },
            new int[] { 6, 26, 46 }, new int[] { 6, 28, 50 }
        };


        public static string Decode(Bitmap src)
        {
            if (src == null) return null;
            // 控制工作尺寸，太大拖慢、太小丢细节
            int maxSide = 1100;
            int w = src.Width, h = src.Height;
            double scale = 1.0;
            if (Math.Max(w, h) > maxSide) scale = (double)maxSide / Math.Max(w, h);
            int ww = Math.Max(21, (int)Math.Round(w * scale));
            int hh = Math.Max(21, (int)Math.Round(h * scale));

            byte[,] gray = new byte[hh, ww];
            using (Bitmap work = new Bitmap(ww, hh, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, ww, hh));
                }
                BitmapData bd = work.LockBits(new Rectangle(0, 0, ww, hh), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    byte[] buf = new byte[bd.Stride * hh];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                    for (int y = 0; y < hh; y++)
                    {
                        int off = y * bd.Stride;
                        for (int x = 0; x < ww; x++)
                        {
                            int b = buf[off + x * 3], gg = buf[off + x * 3 + 1], r = buf[off + x * 3 + 2];
                            gray[y, x] = (byte)((r * 299 + gg * 587 + b * 114) / 1000);
                        }
                    }
                }
                finally { work.UnlockBits(bd); }
            }

            int threshold = Otsu(gray, ww, hh);
            foreach (int delta in new int[] { 0, -18, 18, -34, 34 })
            {
                bool[,] bin = Binarize(gray, ww, hh, threshold + delta);
                string r = TryDecodeBinary(bin, ww, hh);
                if (r != null) return r;
            }
            return null;
        }

        private static int Otsu(byte[,] gray, int w, int h)
        {
            int[] hist = new int[256];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) hist[gray[y, x]]++;
            int total = w * h;
            double sum = 0;
            for (int i = 0; i < 256; i++) sum += i * hist[i];
            double sumB = 0; int wB = 0; double best = -1; int th = 128;
            for (int i = 0; i < 256; i++)
            {
                wB += hist[i];
                if (wB == 0) continue;
                int wF = total - wB;
                if (wF == 0) break;
                sumB += i * hist[i];
                double mB = sumB / wB, mF = (sum - sumB) / wF;
                double between = (double)wB * wF * (mB - mF) * (mB - mF);
                if (between > best) { best = between; th = i; }
            }
            return th;
        }

        private static bool[,] Binarize(byte[,] gray, int w, int h, int th)
        {
            bool[,] b = new bool[h, w];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) b[y, x] = gray[y, x] <= th;
            return b;
        }

        private struct Finder
        {
            public float X, Y, Unit;
            public int Hits;
        }

        private static string TryDecodeBinary(bool[,] bin, int w, int h)
        {
            List<Finder> clusters = FindFinders(bin, w, h);
            for (int i = 0; i < clusters.Count && i < 8; i++)
            if (clusters.Count < 3) return null;

            clusters.Sort(delegate(Finder a, Finder b) { return b.Hits.CompareTo(a.Hits); });
            int top = Math.Min(clusters.Count, 6);

            Finder bestTL = default(Finder), bestTR = default(Finder), bestBL = default(Finder);
            double bestArea = 0;
            for (int i = 0; i < top; i++)
                for (int j = i + 1; j < top; j++)
                    for (int k = j + 1; k < top; k++)
                    {
                        Finder a = clusters[i], b = clusters[j], c = clusters[k];
                        double ab = Dist(a, b), bc = Dist(b, c), ca = Dist(c, a);
                        // 最长边是斜边，对角点即直角点（TL）
                        Finder tl, p1, p2;
                        double hyp, s1, s2;
                        if (ab >= bc && ab >= ca) { tl = c; p1 = a; p2 = b; hyp = ab; s1 = ca; s2 = bc; }
                        else if (bc >= ab && bc >= ca) { tl = a; p1 = b; p2 = c; hyp = bc; s1 = ab; s2 = ca; }
                        else { tl = b; p1 = a; p2 = c; hyp = ca; s1 = ab; s2 = bc; }
                        if (s1 < 1 || s2 < 1) continue;
                        // 三个定位图形的模块尺寸必须一致，排除误检的图形
                        double umin = Math.Min(tl.Unit, Math.Min(p1.Unit, p2.Unit));
                        double umax = Math.Max(tl.Unit, Math.Max(p1.Unit, p2.Unit));
                        if (umin < 1 || umax / umin > 1.6) continue;
                        double ratio = s1 / s2;
                        if (ratio < 0.55 || ratio > 1.8) continue;
                        double expect = Math.Sqrt(s1 * s1 + s2 * s2);
                        if (Math.Abs(hyp - expect) > expect * 0.18) continue;
                        double area = s1 * s2;
                        if (area <= bestArea) continue;
                        bestArea = area;
                        bestTL = tl;
                        // 横向为 TR：x 更大者
                        if (p1.X >= p2.X) { bestTR = p1; bestBL = p2; }
                        else { bestTR = p2; bestBL = p1; }
                    }
            if (bestArea <= 0) return null;

            double unit = (bestTL.Unit + bestTR.Unit + bestBL.Unit) / 3.0;
            double spanX = Dist(bestTL, bestTR);
            double spanY = Dist(bestTL, bestBL);
            double estSpan = (spanX + spanY) / 2.0;
            int estSize = (int)Math.Round(estSpan / unit) + 7;
            if (estSize < 21) estSize = 21;
            if (estSize > 57) estSize = 57;

            // 尺寸靠猜容易差一档，直接把所有合法版本都试一遍（先近后远）
            List<int> order = new List<int>();
            int estVer = Math.Max(1, Math.Min(10, (estSize - 21) / 4 + 1));
            for (int d = 0; d <= 9; d++)
            {
                int a = estVer - d, b = estVer + d;
                if (a >= 1 && !order.Contains(a)) order.Add(a);
                if (d > 0 && b <= 10 && !order.Contains(b)) order.Add(b);
            }
            foreach (int ver in order)
            {
                int size = 17 + 4 * ver;
                string r = TrySample(bin, w, h, bestTL, bestTR, bestBL, size);
                if (r != null) return r;
            }
            return null;
        }

        private static double Dist(Finder a, Finder b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static string TrySample(bool[,] bin, int w, int h, Finder tl, Finder tr, Finder bl, int size)
        {
            float brx = tr.X + bl.X - tl.X;
            float bry = tr.Y + bl.Y - tl.Y;
            bool[,] m = new bool[size, size];
            int rad = 1;
            double pxPerMod = (Math.Abs(tr.X - tl.X) + Math.Abs(bl.Y - tl.Y)) / 2.0 / (size - 7);
            if (pxPerMod < 4.0) rad = 0;
            double span = size - 7.0;
            if (span <= 0) return null;
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    double u = (c + 0.5 - 3.5) / span;
                    double v = (r + 0.5 - 3.5) / span;
                    double px = (1 - u) * (1 - v) * tl.X + u * (1 - v) * tr.X + (1 - u) * v * bl.X + u * v * brx;
                    double py = (1 - u) * (1 - v) * tl.Y + u * (1 - v) * tr.Y + (1 - u) * v * bl.Y + u * v * bry;
                    m[r, c] = SampleAt(bin, w, h, px, py, rad);
                }
            }
            return DecodeMatrix(m, size);
        }

        private static bool SampleAt(bool[,] bin, int w, int h, double px, double py, int rad)
        {
            int dark = 0, light = 0;
            for (int dy = -rad; dy <= rad; dy++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    int x = (int)Math.Round(px) + dx, y = (int)Math.Round(py) + dy;
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    if (bin[y, x]) dark++; else light++;
                }
            return dark > light;
        }

        private static List<Finder> FindFinders(bool[,] bin, int w, int h)
        {
            List<Finder> hits = new List<Finder>();
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    // 从黑段开始收集 5 段
                    if (!bin[y, x]) { x++; continue; }
                    int[] run = new int[5];
                    int[] start = new int[5];
                    int state = 0;
                    int cx = x;
                    bool ok = true;
                    while (state < 5)
                    {
                        bool wantDark = (state % 2 == 0);
                        int s = cx;
                        while (cx < w && bin[y, cx] == wantDark) cx++;
                        run[state] = cx - s;
                        start[state] = s;
                        if (run[state] == 0) { ok = false; break; }
                        state++;
                    }
                    if (!ok) { x++; continue; }
                    double unit = CheckRatio(run);
                    if (unit > 0)
                    {
                        int centerX = start[2] + run[2] / 2;
                        double vy;
                        if (CheckVertical(bin, w, h, centerX, y, unit, out vy))
                        {
                            hits.Add(new Finder { X = centerX, Y = (float)vy, Unit = (float)unit, Hits = 1 });
                        }
                    }
                    x = start[0] + run[0] + 1;
                }
            }

            // 聚类
            List<Finder> clusters = new List<Finder>();
            foreach (Finder f in hits)
            {
                bool merged = false;
                for (int i = 0; i < clusters.Count; i++)
                {
                    Finder c = clusters[i];
                    double d = Math.Sqrt((c.X - f.X) * (c.X - f.X) + (c.Y - f.Y) * (c.Y - f.Y));
                    if (d < Math.Max(2.0, c.Unit * 2.5))
                    {
                        float n = c.Hits + 1;
                        c.X = (c.X * c.Hits + f.X) / n;
                        c.Y = (c.Y * c.Hits + f.Y) / n;
                        c.Unit = (c.Unit * c.Hits + f.Unit) / n;
                        c.Hits = (int)n;
                        clusters[i] = c;
                        merged = true;
                        break;
                    }
                }
                if (!merged) clusters.Add(f);
            }

            List<Finder> result = new List<Finder>();
            foreach (Finder c in clusters) if (c.Hits >= 3) result.Add(c);
            return result;
        }

        private static double CheckRatio(int[] run)
        {
            int total = run[0] + run[1] + run[2] + run[3] + run[4];
            if (total < 7) return 0;
            double unit = total / 7.0;
            double tol = unit * 0.8;
            if (Math.Abs(run[0] - unit) > tol) return 0;
            if (Math.Abs(run[1] - unit) > tol) return 0;
            if (Math.Abs(run[2] - unit * 3) > tol * 3) return 0;
            if (Math.Abs(run[3] - unit) > tol) return 0;
            if (Math.Abs(run[4] - unit) > tol) return 0;
            return unit;
        }

        private static bool CheckVertical(bool[,] bin, int w, int h, int cx, int cy, double unit, out double centerY)
        {
            centerY = cy;
            if (cx < 0 || cx >= w) return false;
            // 中心必须为黑
            if (!bin[cy, cx]) return false;
            int up = 0, down = 0;
            int y = cy;
            while (y >= 0 && bin[y, cx]) { up++; y--; }
            int upWhite = 0;
            while (y >= 0 && !bin[y, cx]) { upWhite++; y--; }
            int upBlack = 0;
            while (y >= 0 && bin[y, cx]) { upBlack++; y--; }

            y = cy + 1;
            while (y < h && bin[y, cx]) { down++; y++; }
            int downWhite = 0;
            while (y < h && !bin[y, cx]) { downWhite++; y++; }
            int downBlack = 0;
            while (y < h && bin[y, cx]) { downBlack++; y++; }

            int[] run = new int[] { upBlack, upWhite, up + down, downWhite, downBlack };
            double u2 = CheckRatio(run);
            if (u2 <= 0) return false;
            if (Math.Abs(u2 - unit) > unit * 0.8) return false;
            centerY = cy + (down - up + 1) / 2.0;
            return true;
        }

        private static bool[,] FunctionMap(int size, int version)
        {
            bool[,] fn = new bool[size, size];
            MarkFinder(fn, 0, 0);
            MarkFinder(fn, size - 7, 0);
            MarkFinder(fn, 0, size - 7);
            for (int i = 0; i < size; i++) { fn[6, i] = true; fn[i, 6] = true; }
            int[] ac = Align[version];
            if (ac != null)
            {
                for (int a = 0; a < ac.Length; a++)
                    for (int b = 0; b < ac.Length; b++)
                    {
                        int cx = ac[a], cy = ac[b];
                        if ((cx == 6 && cy == 6) || (cx == 6 && cy == size - 7) || (cx == size - 7 && cy == 6)) continue;
                        for (int dx = -2; dx <= 2; dx++)
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int x = cx + dx, y = cy + dy;
                                if (x < 0 || y < 0 || x >= size || y >= size) continue;
                                fn[y, x] = true;
                            }
                    }
            }
            for (int i = 0; i <= 8; i++) { fn[8, i] = true; fn[i, 8] = true; }
            for (int i = 0; i < 8; i++) { fn[8, size - 1 - i] = true; fn[size - 1 - i, 8] = true; }
            if (version >= 7)
            {
                for (int i = 0; i < 6; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        fn[i, size - 11 + j] = true;
                        fn[size - 11 + j, i] = true;
                    }
            }
            return fn;
        }

        private static void MarkFinder(bool[,] fn, int ox, int oy)
        {
            int n = fn.GetLength(0);
            for (int y = -1; y <= 7; y++)
                for (int x = -1; x <= 7; x++)
                {
                    int px = ox + x, py = oy + y;
                    if (px < 0 || py < 0 || px >= n || py >= n) continue;
                    fn[py, px] = true;
                }
        }

        private static string DecodeMatrix(bool[,] m, int size)
        {
            int version = (size - 17) / 4;
            if (version < 1 || version > 10) return null;
            bool[,] fn = FunctionMap(size, version);

            int mask = -1, eccLevel = -1;
            if (!ReadFormat(m, size, ref eccLevel, ref mask))
            {
                // 格式位坏了：把 32 种组合都试一遍
                for (int e = 0; e < 4 && eccLevel < 0; e++)
                {
                    for (int mk = 0; mk < 8; mk++)
                    {
                        string r = TryParse(m, fn, size, version, e, mk);
                        if (r != null) return r;
                    }
                }
                return null;
            }
            return TryParse(m, fn, size, version, eccLevel, mask);
        }

        private static bool ReadFormat(bool[,] m, int size, ref int eccLevel, ref int mask)
        {
            int bits1 = 0;
            for (int i = 0; i <= 5; i++) bits1 = (bits1 << 1) | (m[i, 8] ? 1 : 0);
            bits1 = (bits1 << 1) | (m[7, 8] ? 1 : 0);
            bits1 = (bits1 << 1) | (m[8, 8] ? 1 : 0);
            bits1 = (bits1 << 1) | (m[8, 7] ? 1 : 0);
            for (int i = 9; i < 15; i++) bits1 = (bits1 << 1) | (m[8, 14 - i] ? 1 : 0);

            int bits2 = 0;
            for (int i = 0; i < 8; i++) bits2 = (bits2 << 1) | (m[8, size - 1 - i] ? 1 : 0);
            for (int i = 8; i < 15; i++) bits2 = (bits2 << 1) | (m[size - 15 + i, 8] ? 1 : 0);

            // 读取顺序是 bit0 在前，这里翻回按 bit0 为最低位
            bits1 = Reverse15(bits1);
            bits2 = Reverse15(bits2);

            int bestDist = 99, bestData = -1;
            for (int d = 0; d < 32; d++)
            {
                int code = FormatCode(d);
                int d1 = Hamming(bits1, code);
                int d2 = Hamming(bits2, code);
                int dd = Math.Min(d1, d2);
                if (dd < bestDist) { bestDist = dd; bestData = d; }
            }
            if (bestDist > 3 || bestData < 0) return false;

            int eccBits = (bestData >> 3) & 3;
            // 0=M, 1=L, 2=H, 3=Q
            eccLevel = eccBits == 0 ? 1 : (eccBits == 1 ? 0 : (eccBits == 2 ? 3 : 2));
            mask = bestData & 7;
            return true;
        }

        private static int Reverse15(int v)
        {
            int r = 0;
            for (int i = 0; i < 15; i++) { r = (r << 1) | (v & 1); v >>= 1; }
            return r;
        }

        private static int FormatCode(int data)
        {
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            return (((data << 10) | rem) ^ 0x5412) & 0x7FFF;
        }

        private static int Hamming(int a, int b)
        {
            int v = a ^ b; int c = 0;
            while (v != 0) { c += v & 1; v >>= 1; }
            return c;
        }

        private static string TryParse(bool[,] m, bool[,] fn, int size, int version, int eccLevel, int mask)
        {
            // 去掩码后按之字形读码字
            List<byte> cw = new List<byte>();
            int cur = 0, cnt = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (fn[y, x]) continue;
                        bool bit = m[y, x];
                        if (MaskBit(mask, y, x)) bit = !bit;
                        cur = (cur << 1) | (bit ? 1 : 0);
                        cnt++;
                        if (cnt == 8) { cw.Add((byte)cur); cur = 0; cnt = 0; }
                    }
                }
            }

            string blk = GetBlockSpec(version, eccLevel);
            if (blk == null) return null;
            string[] parts = blk.Split(',');
            int g1c = int.Parse(parts[0]), g1d = int.Parse(parts[1]);
            int g2c = parts.Length > 2 ? int.Parse(parts[2]) : 0;
            int g2d = parts.Length > 3 ? int.Parse(parts[3]) : 0;
            int totalBlocks = g1c + g2c;
            int eccPer = GetEcc(version, eccLevel);
            int dataTotal = g1c * g1d + g2c * g2d;
            if (cw.Count < dataTotal + totalBlocks * eccPer) return null;

            int[] blockLen = new int[totalBlocks];
            for (int i = 0; i < g1c; i++) blockLen[i] = g1d;
            for (int i = 0; i < g2c; i++) blockLen[g1c + i] = g2d;

            byte[][] blocks = new byte[totalBlocks][];
            for (int i = 0; i < totalBlocks; i++) blocks[i] = new byte[blockLen[i] + eccPer];
            int p = 0;
            int maxLen = Math.Max(g1d, g2d);
            for (int i = 0; i < maxLen; i++)
                for (int b = 0; b < totalBlocks; b++)
                    if (i < blockLen[b]) { blocks[b][i] = cw[p]; p++; }
            for (int i = 0; i < eccPer; i++)
                for (int b = 0; b < totalBlocks; b++)
                { blocks[b][blockLen[b] + i] = cw[p]; p++; }

            // 校验：每个块的伴随式必须全零，否则说明采样出错（宁可失败也别导入错密钥）
            for (int b = 0; b < totalBlocks; b++)
            {
                bool z = SyndromesZero(blocks[b], eccPer);
                if (!z) return null;
            }

            byte[] data = new byte[dataTotal];
            int q = 0;
            for (int b = 0; b < totalBlocks; b++)
                for (int i = 0; i < blockLen[b]; i++) data[q++] = blocks[b][i];

            return ParsePayload(data, version);
        }

        private static int[] gfExp;
        private static int[] gfLog;

        private static void GfInit()
        {
            if (gfExp != null) return;
            gfExp = new int[512];
            gfLog = new int[256];
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                gfExp[i] = x;
                gfLog[x] = i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x11D;
            }
            for (int i = 255; i < 512; i++) gfExp[i] = gfExp[i - 255];
        }

        private static int GfMul(int a, int b)
        {
            if (a == 0 || b == 0) return 0;
            GfInit();
            return gfExp[gfLog[a] + gfLog[b]];
        }

        private static bool SyndromesZero(byte[] block, int eccLen)
        {
            GfInit();
            for (int i = 0; i < eccLen; i++)
            {
                int s = 0;
                int root = gfExp[i];
                for (int j = 0; j < block.Length; j++)
                {
                    s = GfMul(s, root);
                    s ^= block[j];
                }
                if (s != 0) return false;
            }
            return true;
        }

        private static int GetEcc(int version, int eccLevel)
        {
            if (eccLevel == 0) return EccL[version];
            if (eccLevel == 1) return EccM[version];
            if (eccLevel == 2) return EccQ[version];
            return EccH[version];
        }

        private static string GetBlockSpec(int version, int eccLevel)
        {
            string[] t = eccLevel == 0 ? BlkL : (eccLevel == 1 ? BlkM : (eccLevel == 2 ? BlkQ : BlkH));
            if (version < 1 || version >= t.Length) return null;
            return t[version];
        }

        private static bool MaskBit(int mask, int y, int x)
        {
            switch (mask)
            {
                case 0: return (x + y) % 2 == 0;
                case 1: return y % 2 == 0;
                case 2: return x % 3 == 0;
                case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0;
                case 5: return (x * y) % 2 + (x * y) % 3 == 0;
                case 6: return ((x * y) % 2 + (x * y) % 3) % 2 == 0;
                default: return ((x + y) % 2 + (x * y) % 3) % 2 == 0;
            }
        }

        private const string Alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

        private static string ParsePayload(byte[] d, int version)
        {
            int total = d.Length * 8;
            int pos = 0;
            StringBuilder sb = new StringBuilder();

            while (pos + 4 <= total)
            {
                int mode = Take(d, ref pos, 4, total);
                if (mode == 0) break;
                if (mode == 4)
                {
                    int len = Take(d, ref pos, version <= 9 ? 8 : 16, total);
                    List<byte> bytes = new List<byte>();
                    for (int i = 0; i < len && pos + 8 <= total; i++) bytes.Add((byte)Take(d, ref pos, 8, total));
                    sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));
                }
                else if (mode == 1)
                {
                    int len = Take(d, ref pos, version <= 9 ? 10 : 12, total);
                    int left = len;
                    while (left >= 3 && pos + 10 <= total)
                    {
                        int v = Take(d, ref pos, 10, total);
                        sb.Append(v.ToString("000"));
                        left -= 3;
                    }
                    if (left == 2 && pos + 7 <= total) sb.Append(Take(d, ref pos, 7, total).ToString("00"));
                    else if (left == 1 && pos + 4 <= total) sb.Append(Take(d, ref pos, 4, total).ToString());
                }
                else if (mode == 2)
                {
                    int len = Take(d, ref pos, version <= 9 ? 9 : 11, total);
                    int left = len;
                    while (left >= 2 && pos + 11 <= total)
                    {
                        int v = Take(d, ref pos, 11, total);
                        if (v / 45 < Alnum.Length) sb.Append(Alnum[v / 45]);
                        if (v % 45 < Alnum.Length) sb.Append(Alnum[v % 45]);
                        left -= 2;
                    }
                    if (left == 1 && pos + 6 <= total)
                    {
                        int v = Take(d, ref pos, 6, total);
                        if (v < Alnum.Length) sb.Append(Alnum[v]);
                    }
                }
                else if (mode == 7)
                {
                    // ECI，跳过指示符
                    int first = Take(d, ref pos, 8, total);
                    if ((first & 0x80) == 0) { }
                    else if ((first & 0xC0) == 0x80) Take(d, ref pos, 8, total);
                    else Take(d, ref pos, 16, total);
                }
                else
                {
                    // 不支持的模式（汉字/结构连接等）
                    return null;
                }
                if (sb.Length > 4096) break;
            }
            string s = sb.ToString();
            return s.Length > 0 ? s : null;
        }

        private static int Take(byte[] d, ref int pos, int n, int total)
        {
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                int bit = 0;
                if (pos < total) bit = (d[pos >> 3] >> (7 - (pos & 7))) & 1;
                v = (v << 1) | bit;
                pos++;
            }
            return v;
        }
    }
}







