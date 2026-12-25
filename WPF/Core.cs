// OTP Lite WPF - 核心逻辑层（算法 / 加密 / 存储 / 同步）
// 从 WinForms 版原样移植，数据格式完全兼容
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OtpTool
{
    public class Account
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Secret { get; set; }
        public string Algo { get; set; }
        public int Digits { get; set; }
        public int Period { get; set; }
        public string Note { get; set; }
        // 卡片头像里显示的文字，留空则自动取名称首字
        public string Avatar { get; set; }
        // 卡片头像图片（PNG 转 base64，方形小图；有图片时优先显示图片）
        public string AvatarImage { get; set; }
        // 所属分组（名称去首尾空格；空 = 未分组）
        public string Group { get; set; }
        // 置顶显示（置顶账号固定排在列表最上方，不参与分组）
        public bool Pinned { get; set; }
    }
    public static class Totp
    {
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        public static byte[] Base32Decode(string input)
        {
            if (input == null) throw new Exception("密钥为空");
            StringBuilder sb = new StringBuilder();
            foreach (char c in input.ToUpperInvariant())
            {
                if (char.IsWhiteSpace(c) || c == '-' || c == '_' || c == '=') continue;
                sb.Append(c);
            }
            string s = sb.ToString();
            if (s.Length == 0) throw new Exception("密钥为空");
            List<byte> outBytes = new List<byte>();
            int bits = 0;
            int val = 0;
            foreach (char c in s)
            {
                int idx = Alphabet.IndexOf(c);
                if (idx < 0) throw new Exception("密钥含非法字符：" + c);
                val = (val << 5) | idx;
                bits += 5;
                if (bits >= 8)
                {
                    bits -= 8;
                    outBytes.Add((byte)((val >> bits) & 0xFF));
                    val = val & ((1 << bits) - 1);
                }
            }
            if (outBytes.Count == 0) throw new Exception("密钥长度不足");
            return outBytes.ToArray();
        }

        private static HMAC CreateHmac(string algo, byte[] key)
        {
            string a = (algo == null ? "SHA1" : algo.ToUpperInvariant().Replace("-", ""));
            if (a == "SHA256") return new HMACSHA256(key);
            if (a == "SHA512") return new HMACSHA512(key);
            return new HMACSHA1(key);
        }

        public static string Compute(string secret, string algo, int digits, int period, long unixSeconds)
        {
            if (period <= 0) period = 30;
            if (digits <= 0) digits = 6;
            byte[] key = Base32Decode(secret);
            long counter = unixSeconds / period;
            byte[] msg = new byte[8];
            long c = counter;
            for (int i = 7; i >= 0; i--) { msg[i] = (byte)(c & 0xFF); c >>= 8; }
            byte[] hash;
            using (HMAC h = CreateHmac(algo, key)) { hash = h.ComputeHash(msg); }
            int off = hash[hash.Length - 1] & 0x0F;
            int bin = ((hash[off] & 0x7F) << 24) | ((hash[off + 1] & 0xFF) << 16)
                    | ((hash[off + 2] & 0xFF) << 8) | (hash[off + 3] & 0xFF);
            long mod = 1;
            for (int i = 0; i < digits; i++) mod *= 10;
            string code = (bin % mod).ToString();
            while (code.Length < digits) code = "0" + code;
            return code;
        }

        public static string RandomSecret()
        {
            byte[] b = new byte[20];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) { rng.GetBytes(b); }
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(Alphabet[x % 32]);
            return sb.ToString();
        }

        public static Account ParseOtpAuth(string uri)
        {
            if (uri == null) return null;
            uri = uri.Trim();
            if (!uri.ToLowerInvariant().StartsWith("otpauth://")) return null;
            try
            {
                Uri u = new Uri(uri);
                string label = Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/'));
                Dictionary<string, string> q = new Dictionary<string, string>();
                string query = u.Query.TrimStart('?');
                foreach (string part in query.Split('&'))
                {
                    if (part.Length == 0) continue;
                    int eq = part.IndexOf('=');
                    if (eq < 0) { q[part] = ""; continue; }
                    q[part.Substring(0, eq)] = Uri.UnescapeDataString(part.Substring(eq + 1));
                }
                string issuer = q.ContainsKey("issuer") ? q["issuer"] : "";
                string name = label;
                if (label.IndexOf(':') >= 0)
                {
                    string[] parts = label.Split(':');
                    if (issuer.Length == 0) issuer = parts[0].Trim();
                    name = string.Join(":", parts, 1, parts.Length - 1).Trim();
                }
                string algo = q.ContainsKey("algorithm") ? q["algorithm"].ToUpperInvariant() : "SHA1";
                algo = algo.Replace("-", "");
                if (algo == "SHA1") algo = "SHA-1";
                else if (algo == "SHA256") algo = "SHA-256";
                else if (algo == "SHA512") algo = "SHA-512";
                int digits = 6, period = 30;
                if (q.ContainsKey("digits")) int.TryParse(q["digits"], out digits);
                if (q.ContainsKey("period")) int.TryParse(q["period"], out period);
                if (digits <= 0) digits = 6;
                if (period <= 0) period = 30;
                return new Account
                {
                    Name = (name.Length > 0 ? name : (issuer.Length > 0 ? issuer : "未命名")),
                    Secret = (q.ContainsKey("secret") ? q["secret"].Replace(" ", "") : ""),
                    Algo = algo,
                    Digits = digits,
                    Period = period,
                    Note = issuer
                };
            }
            catch { return null; }
        }
    }
    public static class Qr
    {
        // 二维码版本 1–40（纠错等级 M）参数表，支持任意长度的 otpauth 链接
        static readonly int[] CapM = { 0,14,26,42,62,84,106,122,152,180,213,251,287,331,362,412,450,504,560,624,666,711,779,857,911,997,1059,1125,1190,1264,1370,1452,1538,1628,1722,1809,1911,1989,2099,2213,2331 };
        static readonly int[] Ecc = { 0,10,16,26,18,24,16,18,22,22,26,30,22,22,24,24,28,28,26,26,26,26,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28 };
        static readonly int[] G1B = { 0,1,1,1,2,2,4,4,2,3,4,1,6,8,4,5,7,10,9,3,3,17,17,4,6,8,19,22,3,21,19,2,10,14,14,12,6,29,13,40,18 };
        static readonly int[] G1D = { 0,16,28,44,32,43,27,31,38,36,43,50,36,37,40,41,45,46,43,44,41,42,46,47,45,47,46,45,45,45,47,46,46,46,46,47,47,46,46,47,47 };
        static readonly int[] G2B = { 0,0,0,0,0,0,0,0,2,2,1,4,2,1,5,5,3,1,4,11,13,0,0,14,14,13,4,3,23,7,10,29,23,21,23,26,34,14,32,7,31 };
        static readonly int[] G2D = { 0,0,0,0,0,0,0,0,39,37,44,51,37,38,41,42,46,47,44,45,42,0,0,48,46,48,47,46,46,46,48,47,47,47,47,48,48,47,47,48,48 };

        static readonly int[][] Align = new int[][] {
            null,
            null,
            new int[] { 6, 18 },
            new int[] { 6, 22 },
            new int[] { 6, 26 },
            new int[] { 6, 30 },
            new int[] { 6, 34 },
            new int[] { 6, 22, 38 },
            new int[] { 6, 24, 42 },
            new int[] { 6, 26, 46 },
            new int[] { 6, 28, 50 },
            new int[] { 6, 30, 54 },
            new int[] { 6, 32, 58 },
            new int[] { 6, 34, 62 },
            new int[] { 6, 26, 46, 66 },
            new int[] { 6, 26, 48, 70 },
            new int[] { 6, 26, 50, 74 },
            new int[] { 6, 30, 54, 78 },
            new int[] { 6, 30, 56, 82 },
            new int[] { 6, 30, 58, 86 },
            new int[] { 6, 34, 62, 90 },
            new int[] { 6, 28, 50, 72, 94 },
            new int[] { 6, 26, 50, 74, 98 },
            new int[] { 6, 30, 54, 78, 102 },
            new int[] { 6, 28, 54, 80, 106 },
            new int[] { 6, 32, 58, 84, 110 },
            new int[] { 6, 30, 58, 86, 114 },
            new int[] { 6, 34, 62, 90, 118 },
            new int[] { 6, 26, 50, 74, 98, 122 },
            new int[] { 6, 30, 54, 78, 102, 126 },
            new int[] { 6, 26, 52, 78, 104, 130 },
            new int[] { 6, 30, 56, 82, 108, 134 },
            new int[] { 6, 34, 60, 86, 112, 138 },
            new int[] { 6, 30, 58, 86, 114, 142 },
            new int[] { 6, 34, 62, 90, 118, 146 },
            new int[] { 6, 30, 54, 78, 102, 126, 150 },
            new int[] { 6, 24, 50, 76, 102, 128, 154 },
            new int[] { 6, 28, 54, 80, 106, 132, 158 },
            new int[] { 6, 32, 58, 84, 110, 136, 162 },
            new int[] { 6, 26, 54, 82, 110, 138, 166 },
            new int[] { 6, 30, 58, 86, 114, 142, 170 }
        };

        static readonly byte[] Exp = new byte[512];
        static readonly byte[] Log = new byte[256];

        static Qr()
        {
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                Exp[i] = (byte)x;
                Log[x] = (byte)i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x11D;
            }
            for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
        }

        static byte Mul(int a, int b)
        {
            if (a == 0 || b == 0) return 0;
            return Exp[Log[a] + Log[b]];
        }

        static byte[] GenPoly(int n)
        {
            byte[] r = new byte[n];
            r[n - 1] = 1;
            byte root = 1;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    r[j] = Mul(r[j], root);
                    if (j + 1 < n) r[j] ^= r[j + 1];
                }
                root = Mul(root, 2);
            }
            return r;
        }

        static byte[] EccBytes(byte[] data, int eccLen)
        {
            byte[] gen = GenPoly(eccLen);
            byte[] res = new byte[eccLen];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ res[0]);
                for (int j = 0; j < eccLen - 1; j++) res[j] = res[j + 1];
                res[eccLen - 1] = 0;
                if (factor != 0)
                    for (int j = 0; j < eccLen; j++) res[j] ^= Mul(gen[j], factor);
            }
            return res;
        }

        public static bool[,] Encode(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int v = 1;
            while (v <= 40 && bytes.Length > CapM[v]) v++;
            if (v > 40) throw new Exception("内容太长，超过二维码容量");

            int size = 17 + 4 * v;
            int eccLen = Ecc[v], g1b = G1B[v], g1d = G1D[v], g2b = G2B[v], g2d = G2D[v];
            int dataCw = g1b * g1d + g2b * g2d;

            List<bool> bits = new List<bool>();
            Append(bits, 4, 4);                                    // 字节模式
            Append(bits, bytes.Length, v < 10 ? 8 : 16);           // 长度
            for (int i = 0; i < bytes.Length; i++) Append(bits, bytes[i], 8);
            int cap = dataCw * 8;
            for (int i = 0; i < 4 && bits.Count < cap; i++) bits.Add(false);
            while (bits.Count % 8 != 0) bits.Add(false);
            List<byte> dcw = new List<byte>();
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int j = 0; j < 8; j++) if (bits[i + j]) b |= 1 << (7 - j);
                dcw.Add((byte)b);
            }
            bool pad0 = true;
            while (dcw.Count < dataCw) { dcw.Add(pad0 ? (byte)0xEC : (byte)0x11); pad0 = !pad0; }

            // 分块 + 纠错
            byte[][] blocks = new byte[g1b + g2b][];
            int p = 0;
            for (int i = 0; i < g1b; i++) { blocks[i] = new byte[g1d]; Array.Copy(dcw.ToArray(), p, blocks[i], 0, g1d); p += g1d; }
            for (int i = 0; i < g2b; i++) { blocks[g1b + i] = new byte[g2d]; Array.Copy(dcw.ToArray(), p, blocks[g1b + i], 0, g2d); p += g2d; }
            byte[][] eccs = new byte[blocks.Length][];
            for (int i = 0; i < blocks.Length; i++) eccs[i] = EccBytes(blocks[i], eccLen);

            List<byte> all = new List<byte>();
            int maxD = Math.Max(g1d, g2d);
            for (int i = 0; i < maxD; i++)
                for (int b = 0; b < blocks.Length; b++)
                    if (i < blocks[b].Length) all.Add(blocks[b][i]);
            for (int i = 0; i < eccLen; i++)
                for (int b = 0; b < eccs.Length; b++) all.Add(eccs[b][i]);

            bool[,] baseM = new bool[size, size];
            bool[,] fn = new bool[size, size];
            Finder(baseM, fn, 0, 0);
            Finder(baseM, fn, size - 7, 0);
            Finder(baseM, fn, 0, size - 7);

            for (int i = 8; i < size - 8; i++)
            {
                baseM[6, i] = i % 2 == 0; fn[6, i] = true;
                baseM[i, 6] = i % 2 == 0; fn[i, 6] = true;
            }

            int[] ac = Align[v];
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
                                baseM[y, x] = Math.Abs(dx) == 2 || Math.Abs(dy) == 2 || (dx == 0 && dy == 0);
                                fn[y, x] = true;
                            }
                    }
            }

            // 预留格式信息区
            for (int i = 0; i <= 8; i++)
            {
                if (!fn[8, i]) { fn[8, i] = true; }
                if (!fn[i, 8]) { fn[i, 8] = true; }
            }
            for (int i = 0; i < 8; i++) { fn[8, size - 1 - i] = true; fn[size - 1 - i, 8] = true; }
            baseM[size - 8, 8] = true; fn[size - 8, 8] = true;   // 固定暗模块

            if (v >= 7)
            {
                int rem = v;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int vb = (v << 12) | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((vb >> i) & 1) != 0;
                    int a = size - 11 + i % 3, b = i / 3;
                    baseM[b, a] = bit; fn[b, a] = true;
                    baseM[a, b] = bit; fn[a, b] = true;
                }
            }

            // 数据位填充
            int idx = 0;
            List<byte> seq = all;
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
                        bool bit = false;
                        if (idx < seq.Count * 8)
                            bit = ((seq[idx >> 3] >> (7 - (idx & 7))) & 1) != 0;
                        baseM[y, x] = bit;
                        idx++;
                    }
                }
            }

            // 选最优掩码
            bool[,] best = null; int bestScore = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                bool[,] m = (bool[,])baseM.Clone();
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        if (!fn[y, x] && MaskBit(mask, y, x)) m[y, x] = !m[y, x];
                DrawFormat(m, size, mask);
                int s = Penalty(m, size);
                if (s < bestScore) { bestScore = s; best = m; }
            }
            return best;
        }

        static void Append(List<bool> bits, int val, int len)
        {
            for (int i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0);
        }

        static void Finder(bool[,] m, bool[,] fn, int ox, int oy)
        {
            int n = m.GetLength(0);
            for (int y = -1; y <= 7; y++)
                for (int x = -1; x <= 7; x++)
                {
                    int px = ox + x, py = oy + y;
                    if (px < 0 || py < 0 || px >= n || py >= n) continue;
                    bool dark = (x >= 0 && x <= 6 && y >= 0 && y <= 6) &&
                        ((x == 0 || x == 6 || y == 0 || y == 6) || (x >= 2 && x <= 4 && y >= 2 && y <= 4));
                    m[py, px] = dark;
                    fn[py, px] = true;
                }
        }

        static bool MaskBit(int mask, int y, int x)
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

        static void DrawFormat(bool[,] m, int size, int mask)
        {
            int data = mask;                       // 纠错等级 M 对应 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            for (int i = 0; i <= 5; i++) m[i, 8] = ((bits >> i) & 1) != 0;
            m[7, 8] = ((bits >> 6) & 1) != 0;
            m[8, 8] = ((bits >> 7) & 1) != 0;
            m[8, 7] = ((bits >> 8) & 1) != 0;
            for (int i = 9; i < 15; i++) m[8, 14 - i] = ((bits >> i) & 1) != 0;
            for (int i = 0; i < 8; i++) m[8, size - 1 - i] = ((bits >> i) & 1) != 0;
            for (int i = 8; i < 15; i++) m[size - 15 + i, 8] = ((bits >> i) & 1) != 0;
            m[size - 8, 8] = true;
        }

        static int Penalty(bool[,] m, int n)
        {
            int score = 0;
            for (int y = 0; y < n; y++)
            {
                int run = 1;
                for (int x = 1; x < n; x++)
                {
                    if (m[y, x] == m[y, x - 1]) run++;
                    else { if (run >= 5) score += 3 + (run - 5); run = 1; }
                }
                if (run >= 5) score += 3 + (run - 5);
            }
            for (int x = 0; x < n; x++)
            {
                int run = 1;
                for (int y = 1; y < n; y++)
                {
                    if (m[y, x] == m[y - 1, x]) run++;
                    else { if (run >= 5) score += 3 + (run - 5); run = 1; }
                }
                if (run >= 5) score += 3 + (run - 5);
            }
            for (int y = 0; y < n - 1; y++)
                for (int x = 0; x < n - 1; x++)
                    if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
            int dark = 0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++) if (m[y, x]) dark++;
            int total = n * n;
            int k = Math.Abs(dark * 100 / total - 50) / 5;
            score += k * 10;

            // 定位图形相似惩罚（简化判定：1011101 前后各 4 个白）
            for (int y = 0; y < n; y++)
                for (int x = 0; x + 10 < n; x++)
                {
                    if (Pat(m, y, x, true)) score += 40;
                }
            for (int x = 0; x < n; x++)
                for (int y = 0; y + 10 < n; y++)
                {
                    if (Pat(m, y, x, false)) score += 40;
                }
            return score;
        }

        static bool Pat(bool[,] m, int y, int x, bool row)
        {
            int[] seq = { 1, 0, 1, 1, 1, 0, 1, 0, 0, 0, 0 };
            for (int i = 0; i < 11; i++)
            {
                bool v = row ? m[y, x + i] : m[y + i, x];
                if (v != (seq[i] == 1)) return false;
            }
            return true;
        }

        public static Bitmap Render(string text, int module, int quiet, Color darkC, Color lightC)
        {
            bool[,] m = Encode(text);
            int n = m.GetLength(0);
            int px = (n + quiet * 2) * module;
            Bitmap bmp = new Bitmap(px, px);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(lightC);
                using (SolidBrush b = new SolidBrush(darkC))
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                            if (m[y, x]) g.FillRectangle(b, (x + quiet) * module, (y + quiet) * module, module, module);
            }
            return bmp;
        }
    }

    // 窗口标题栏随主题变化（Windows 11 DWM 接口，Win10 及以下自动跳过）
    public static class AppCfg
    {
        public static string Dir;
        public static string DataDir;
        public static bool Encrypt;
        public static string Mode;        // "pwd" 主密码 / "win" Windows 账户（DPAPI）
        public static string WinBlob;     // base64(DPAPI(随机密码))
        public static string SyncMode;    // "none" / "folder" / "webdav"
        public static string SyncFolder;
        public static string DavUrl;
        public static string DavUser;
        public static string DavPass;     // base64(DPAPI(密码))
        public static bool SyncOnStart;
        public static bool MinToTray = true;

        public static string FilePath
        {
            get { return Path.Combine(Dir, "settings.json"); }
        }

        public static void Init()
        {
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OtpTool");
            DataDir = Dir;
            Encrypt = false;
            Mode = "pwd";
            SyncMode = "none";
            SyncOnStart = false;
        }

        private static string S(Dictionary<string, object> d, string k, string def)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return Convert.ToString(v);
            return def;
        }

        private static bool B(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToBoolean(v); } catch { return def; }
            }
            return def;
        }

        public static void Load()
        {
            Init();
            try
            {
                if (!File.Exists(FilePath)) return;
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath, Encoding.UTF8));
                if (d == null) return;
                DataDir = S(d, "dataDir", DataDir);
                Encrypt = B(d, "encrypt", false);
                Mode = S(d, "mode", "pwd");
                WinBlob = S(d, "winBlob", null);
                SyncMode = S(d, "syncMode", "none");
                SyncFolder = S(d, "syncFolder", null);
                DavUrl = S(d, "davUrl", null);
                DavUser = S(d, "davUser", null);
                DavPass = S(d, "davPass", null);
                SyncOnStart = B(d, "syncOnStart", false);
                MinToTray = B(d, "minToTray", true);
                if (string.IsNullOrEmpty(DataDir)) DataDir = Dir;
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["dataDir"] = DataDir;
                d["encrypt"] = Encrypt;
                d["mode"] = Mode;
                if (WinBlob != null) d["winBlob"] = WinBlob;
                d["syncMode"] = SyncMode;
                if (SyncFolder != null) d["syncFolder"] = SyncFolder;
                if (DavUrl != null) d["davUrl"] = DavUrl;
                if (DavUser != null) d["davUser"] = DavUser;
                if (DavPass != null) d["davPass"] = DavPass;
                d["syncOnStart"] = SyncOnStart;
                d["minToTray"] = MinToTray;
                File.WriteAllText(FilePath, js.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }
    }
    public static class CryptoBox
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("OTPENC01");
        public const int Iterations = 120000;

        private static byte[] Rand(int n)
        {
            byte[] b = new byte[n];
            using (RNGCryptoServiceProvider r = new RNGCryptoServiceProvider()) r.GetBytes(b);
            return b;
        }

        // PBKDF2-HMAC-SHA1 分块并行：结果和 Rfc2898DeriveBytes 完全一致，但多核机器快近一倍。
        // 派生 64 字节 = 4 个 20 字节块，各块彼此独立，可同时算（算法见 RFC 2898）。
        private static byte[] Pbkdf2Block(byte[] pwdBytes, byte[] salt, int iter, uint block)
        {
            using (HMACSHA1 h = new HMACSHA1(pwdBytes))
            {
                byte[] input = new byte[salt.Length + 4];
                Array.Copy(salt, input, salt.Length);
                input[salt.Length] = (byte)(block >> 24);
                input[salt.Length + 1] = (byte)(block >> 16);
                input[salt.Length + 2] = (byte)(block >> 8);
                input[salt.Length + 3] = (byte)block;
                byte[] u = h.ComputeHash(input);
                byte[] acc = (byte[])u.Clone();
                for (int i = 1; i < iter; i++)
                {
                    u = h.ComputeHash(u);
                    for (int j = 0; j < acc.Length; j++) acc[j] ^= u[j];
                }
                return acc;
            }
        }

        private static byte[] Derive(string pwd, byte[] salt, int iter, int len)
        {
            const int hlen = 20;   // HMAC-SHA1 输出 20 字节
            int blocks = (len + hlen - 1) / hlen;
            byte[] pwdBytes = Encoding.UTF8.GetBytes(pwd);
            byte[][] parts = new byte[blocks][];
            Parallel.For(0, blocks, delegate(int i)
            {
                parts[i] = Pbkdf2Block(pwdBytes, salt, iter, (uint)(i + 1));
            });
            byte[] all = new byte[blocks * hlen];
            for (int i = 0; i < blocks; i++) Array.Copy(parts[i], 0, all, i * hlen, hlen);
            byte[] key = new byte[len];
            Array.Copy(all, key, len);
            return key;
        }

        private static byte[] AesRun(byte[] key, byte[] iv, byte[] data, bool encrypt)
        {
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.Key = key;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                if (encrypt)
                {
                    using (ICryptoTransform t = aes.CreateEncryptor())
                        return t.TransformFinalBlock(data, 0, data.Length);
                }
                using (ICryptoTransform t = aes.CreateDecryptor())
                    return t.TransformFinalBlock(data, 0, data.Length);
            }
        }

        public static byte[] Encrypt(string plain, string pwd)
        {
            byte[] salt = Rand(16);
            byte[] iv = Rand(16);
            byte[] key = Derive(pwd, salt, Iterations, 64);
            byte[] ck = new byte[32];
            byte[] mk = new byte[32];
            Array.Copy(key, 0, ck, 0, 32);
            Array.Copy(key, 32, mk, 0, 32);
            byte[] data = Encoding.UTF8.GetBytes(plain);
            byte[] enc = AesRun(ck, iv, data, true);
            byte[] mac;
            using (HMACSHA256 h = new HMACSHA256(mk))
            {
                byte[] buf = new byte[iv.Length + enc.Length];
                Array.Copy(iv, 0, buf, 0, iv.Length);
                Array.Copy(enc, 0, buf, iv.Length, enc.Length);
                mac = h.ComputeHash(buf);
            }
            using (MemoryStream ms = new MemoryStream())
            {
                ms.Write(Magic, 0, Magic.Length);
                ms.Write(BitConverter.GetBytes(Iterations), 0, 4);
                ms.Write(salt, 0, 16);
                ms.Write(iv, 0, 16);
                ms.Write(mac, 0, 32);
                ms.Write(enc, 0, enc.Length);
                return ms.ToArray();
            }
        }

        public static string Decrypt(byte[] blob, string pwd)
        {
            int head = Magic.Length + 4 + 16 + 16 + 32;
            if (blob == null || blob.Length < head) throw new Exception("数据文件已损坏");
            for (int i = 0; i < Magic.Length; i++)
                if (blob[i] != Magic[i]) throw new Exception("不是本程序的数据文件");
            int iter = BitConverter.ToInt32(blob, Magic.Length);
            if (iter < 1000 || iter > 2000000) throw new Exception("数据文件已损坏");
            byte[] salt = new byte[16];
            byte[] iv = new byte[16];
            byte[] mac = new byte[32];
            Array.Copy(blob, Magic.Length + 4, salt, 0, 16);
            Array.Copy(blob, Magic.Length + 4 + 16, iv, 0, 16);
            Array.Copy(blob, Magic.Length + 4 + 32, mac, 0, 32);
            int n = blob.Length - head;
            byte[] enc = new byte[n];
            Array.Copy(blob, head, enc, 0, n);
            byte[] key = Derive(pwd, salt, iter, 64);
            byte[] ck = new byte[32];
            byte[] mk = new byte[32];
            Array.Copy(key, 0, ck, 0, 32);
            Array.Copy(key, 32, mk, 0, 32);
            byte[] calc;
            using (HMACSHA256 h = new HMACSHA256(mk))
            {
                byte[] buf = new byte[iv.Length + enc.Length];
                Array.Copy(iv, 0, buf, 0, iv.Length);
                Array.Copy(enc, 0, buf, iv.Length, enc.Length);
                calc = h.ComputeHash(buf);
            }
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= (calc[i] ^ mac[i]);
            if (diff != 0) throw new Exception("密码不正确，或数据文件被改动过");
            byte[] data = AesRun(ck, iv, enc, false);
            return Encoding.UTF8.GetString(data);
        }

        // Windows 账户保护：DPAPI 只让当前 Windows 用户解开（Win11 上进入桌面本身就过了 Hello/PIN）
        public static string Protect(string text)
        {
            byte[] b = ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(b);
        }

        public static string Unprotect(string b64)
        {
            byte[] b = Convert.FromBase64String(b64);
            byte[] d = ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(d);
        }

        public static string RandomPassword()
        {
            return Convert.ToBase64String(Rand(24));
        }
    }
    public static class Vault
    {
        public static bool Unlocked;
        public static string Password;

        // 启动解密缓存：解锁验证和加载账号原本各解密一次（每次 120000 轮 PBKDF2），
        // 这里缓存明文，并用「文件路径 + 最后写入时间 + 长度」判断文件是否已变（同步 Pull 覆盖后自动失效）。
        private static string cachedJson;
        private static string cachedPath;
        private static DateTime cachedWrite;
        private static long cachedLength;

        private static bool CacheValid(string path)
        {
            if (cachedJson == null || !string.Equals(cachedPath, path, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                FileInfo fi = new FileInfo(path);
                return fi.Exists && fi.Length == cachedLength && fi.LastWriteTimeUtc == cachedWrite;
            }
            catch { return false; }
        }

        private static void CacheSet(string path, string json)
        {
            cachedJson = json;
            cachedPath = path;
            try
            {
                FileInfo fi = new FileInfo(path);
                cachedLength = fi.Length;
                cachedWrite = fi.LastWriteTimeUtc;
            }
            catch { cachedPath = null; }
        }

        public static void InvalidateCache() { cachedJson = null; cachedPath = null; }

        public static string FileName
        {
            get { return AppCfg.Encrypt ? "accounts.dat" : "accounts.json"; }
        }

        public static string DataFile
        {
            get { return Path.Combine(AppCfg.DataDir, FileName); }
        }

        // 兼容旧版本：默认位置下的 accounts.json
        public static string LegacyFile
        {
            get { return Path.Combine(AppCfg.Dir, "accounts.json"); }
        }

        public static string Exists
        {
            get { return ExistsPath(DataFile) ? DataFile : (ExistsPath(LegacyFile) ? LegacyFile : null); }
        }

        private static bool ExistsPath(string p)
        {
            try { return !string.IsNullOrEmpty(p) && File.Exists(p); } catch { return false; }
        }

        public static string ReadJson()
        {
            string f = Exists;
            if (f == null) return null;
            if (CacheValid(f)) return cachedJson;
            string json;
            if (f.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
                json = CryptoBox.Decrypt(File.ReadAllBytes(f), Password);
            else
                json = File.ReadAllText(f, Encoding.UTF8);
            CacheSet(f, json);
            return json;
        }

        public static void WriteJson(string json)
        {
            string f = DataFile;
            string dir = Path.GetDirectoryName(f);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (AppCfg.Encrypt)
            {
                byte[] blob = CryptoBox.Encrypt(json, Password);
                File.WriteAllBytes(f, blob);
                // 旧明文文件不删除，只改名归档，避免误删；也避免和 accounts.dat 并存干扰同步端
                // 确认密文可用后用户可自行清理
                try
                {
                    string plain = Path.Combine(AppCfg.DataDir, "accounts.json");
                    if (!string.Equals(plain, f, StringComparison.OrdinalIgnoreCase)
                        && File.Exists(plain) && !File.Exists(plain + ".bak"))
                        File.Move(plain, plain + ".bak");
                    if (File.Exists(LegacyFile)
                        && !string.Equals(LegacyFile, f, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(LegacyFile, plain, StringComparison.OrdinalIgnoreCase)
                        && !File.Exists(LegacyFile + ".bak"))
                        File.Move(LegacyFile, LegacyFile + ".bak");
                }
                catch { }
            }
            else
            {
                File.WriteAllText(f, json, new UTF8Encoding(false));
                // 关闭加密后旧密文同样改名归档，避免同一目录里 .dat / .json 并存
                try
                {
                    string encf = Path.Combine(AppCfg.DataDir, "accounts.dat");
                    if (!string.Equals(encf, f, StringComparison.OrdinalIgnoreCase)
                        && File.Exists(encf) && !File.Exists(encf + ".bak"))
                        File.Move(encf, encf + ".bak");
                }
                catch { }
            }
            CacheSet(f, json);   // 刚写的内容已知，直接入缓存
        }

        // 供同步/备份用：拿到当前数据文件的原始字节
        public static byte[] ReadRaw()
        {
            string f = Exists;
            if (f == null) return null;
            return File.ReadAllBytes(f);
        }

        public static string RemoteName
        {
            get { return AppCfg.Encrypt ? "otp_accounts.dat" : "otp_accounts.json"; }
        }
    }
    public class WebDavClient
    {
        public string BaseUrl;
        public string User;
        public string Pass;

        static WebDavClient()
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            try { ServicePointManager.Expect100Continue = false; } catch { }
        }

        public string Url(string name)
        {
            string b = (BaseUrl == null ? "" : BaseUrl.Trim());
            if (b.EndsWith("/")) b = b.Substring(0, b.Length - 1);
            return b + "/" + name;
        }

        private HttpWebRequest Make(string url, string method)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = method;
            r.Timeout = 25000;
            r.ReadWriteTimeout = 25000;
            r.AllowAutoRedirect = true;
            r.UserAgent = "OtpTool";
            r.Credentials = new NetworkCredential(User, Pass);
            r.PreAuthenticate = true;
            return r;
        }

        public DateTime? RemoteTime(string name)
        {
            try
            {
                HttpWebRequest r = Make(Url(name), "HEAD");
                using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
                    return resp.LastModified;
            }
            catch (WebException wex)
            {
                HttpWebResponse e = wex.Response as HttpWebResponse;
                if (e != null && e.StatusCode == HttpStatusCode.NotFound) return null;
                throw new Exception("连接网盘失败：" + wex.Message);
            }
        }

        public byte[] Download(string name)
        {
            HttpWebRequest r = Make(Url(name), "GET");
            using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return ms.ToArray();
            }
        }

        public void Upload(string name, byte[] data)
        {
            HttpWebRequest r = Make(Url(name), "PUT");
            r.ContentType = "application/octet-stream";
            r.ContentLength = data.Length;
            using (Stream s = r.GetRequestStream()) s.Write(data, 0, data.Length);
            using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse()) { }
        }

        // 返回 true 表示目录可用（坚果云需要在网页上先建好目录）
        public bool Test()
        {
            try
            {
                RemoteTime("__otp_probe__.tmp");
                return true;
            }
            catch (Exception)
            {
                // HEAD 不存在的文件返回 404 也算连通
                try
                {
                    HttpWebRequest r = Make(Url("__otp_probe__.tmp"), "HEAD");
                    using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse()) return true;
                }
                catch (WebException wex)
                {
                    HttpWebResponse e = wex.Response as HttpWebResponse;
                    if (e != null && e.StatusCode == HttpStatusCode.NotFound) return true;
                    if (e != null && e.StatusCode == HttpStatusCode.Unauthorized) throw new Exception("账号或密码不对");
                    throw new Exception(wex.Message);
                }
            }
        }
    }
    public static class SyncEngine
    {
        public static WebDavClient Dav()
        {
            WebDavClient c = new WebDavClient();
            c.BaseUrl = AppCfg.DavUrl;
            c.User = AppCfg.DavUser;
            try { c.Pass = CryptoBox.Unprotect(AppCfg.DavPass); } catch { c.Pass = null; }
            return c;
        }

        public static string FolderFile
        {
            get
            {
                if (string.IsNullOrEmpty(AppCfg.SyncFolder)) return null;
                return Path.Combine(AppCfg.SyncFolder, Vault.RemoteName);
            }
        }

        // 上传：本地 → 网盘
        public static string Push()
        {
            byte[] data = Vault.ReadRaw();
            if (data == null) return "还没有数据可上传";
            if (AppCfg.SyncMode == "folder")
            {
                string f = FolderFile;
                if (f == null) return "还没有选择同步文件夹";
                if (!Directory.Exists(AppCfg.SyncFolder)) Directory.CreateDirectory(AppCfg.SyncFolder);
                File.WriteAllBytes(f, data);
                return "已上传到 " + AppCfg.SyncFolder;
            }
            if (AppCfg.SyncMode == "webdav")
            {
                WebDavClient c = Dav();
                c.Upload(Vault.RemoteName, data);
                return "已上传到网盘";
            }
            return "未启用同步";
        }

        // 下载：网盘 → 本地（覆盖前备份）
        public static string Pull()
        {
            byte[] remote = null;
            if (AppCfg.SyncMode == "folder")
            {
                string f = FolderFile;
                if (f == null || !File.Exists(f)) return "同步文件夹里还没有数据";
                remote = File.ReadAllBytes(f);
            }
            else if (AppCfg.SyncMode == "webdav")
            {
                WebDavClient c = Dav();
                if (c.RemoteTime(Vault.RemoteName) == null) return "网盘上还没有数据";
                remote = c.Download(Vault.RemoteName);
            }
            else return "未启用同步";

            // 校验一下能不能解开，避免下载了坏文件把本地覆盖掉
            if (AppCfg.Encrypt)
            {
                CryptoBox.Decrypt(remote, Vault.Password);
            }
            else
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.Deserialize<List<Account>>(Encoding.UTF8.GetString(remote));
            }

            string local = Vault.DataFile;
            string dir = Path.GetDirectoryName(local);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(local))
                File.Copy(local, local + ".bak", true);
            File.WriteAllBytes(local, remote);
            Vault.InvalidateCache();   // 文件被覆盖，缓存的明文已过期
            return "已从网盘更新到本机";
        }

        public static string RemoteTimeText()
        {
            try
            {
                if (AppCfg.SyncMode == "folder")
                {
                    string f = FolderFile;
                    if (f == null || !File.Exists(f)) return "网盘上还没有数据";
                    return File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm");
                }
                if (AppCfg.SyncMode == "webdav")
                {
                    DateTime? t = Dav().RemoteTime(Vault.RemoteName);
                    return t.HasValue ? t.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "网盘上还没有数据";
                }
            }
            catch (Exception ex) { return "读取失败：" + ex.Message; }
            return "未启用同步";
        }
    }
}
