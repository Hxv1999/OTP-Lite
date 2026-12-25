// OTP Lite WPF - 导入 / 导出（设置页与主界面共用同一套逻辑）
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace OtpTool
{
    public static class DataPort
    {
        private static List<Account> ReadAll()
        {
            string json = Vault.ReadJson();
            if (string.IsNullOrEmpty(json)) return new List<Account>();
            JavaScriptSerializer js = new JavaScriptSerializer();
            List<Account> list = js.Deserialize<List<Account>>(json);
            return list ?? new List<Account>();
        }

        public static void ExportJson()
        {
            try
            {
                WinForms.SaveFileDialog d = new WinForms.SaveFileDialog();
                d.Filter = AppCfg.Encrypt ? "加密备份 (*.dat)|*.dat" : "备份文件 (*.json)|*.json";
                d.FileName = "otp-backup-" + DateTime.Now.ToString("yyyyMMdd") + (AppCfg.Encrypt ? ".dat" : ".json");
                if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                byte[] raw = Vault.ReadRaw();
                if (raw == null) { Msg.Show("还没有数据。", "OTP Lite"); return; }
                File.WriteAllBytes(d.FileName, raw);
                Msg.Show("备份已导出：\n" + d.FileName, "OTP Lite");
            }
            catch (Exception ex) { Msg.Show("导出失败：" + ex.Message, "OTP Lite"); }
        }

        public static void ExportSecrets()
        {
            try
            {
                List<Account> list = ReadAll();
                if (list.Count == 0) { Msg.Show("还没有账号。", "OTP Lite"); return; }
                WinForms.SaveFileDialog d = new WinForms.SaveFileDialog();
                d.Filter = "文本文件 (*.txt)|*.txt";
                d.FileName = "otp-secrets-" + DateTime.Now.ToString("yyyyMMdd") + ".txt";
                if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                StringBuilder sb = new StringBuilder();
                foreach (Account a in list) sb.AppendLine(a.Name + "\t" + OtpAuthUrl(a));
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(false));
                Msg.Show("已导出 " + list.Count + " 个账号的密钥文本（明文，请妥善保管）：\n" + d.FileName, "OTP Lite");
            }
            catch (Exception ex) { Msg.Show("导出失败：" + ex.Message, "OTP Lite"); }
        }

        private static string StrVal(IDictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static int IntVal(IDictionary<string, object> d, string key, int def)
        {
            int x;
            return int.TryParse(StrVal(d, key), out x) ? x : def;
        }

        /// <summary>
        /// 解析 2FAS 明文备份（.2fas）。是 2FAS 结构返回账号列表（可能为空，error 给出原因）；
        /// 不是 2FAS 结构返回 null，交回原有的 JSON / otpauth 导入逻辑。
        /// </summary>
        public static List<Account> Parse2Fas(string text, out string error, out int skipped)
        {
            bool needPassword, wrongPassword;
            return Parse2Fas(text, null, out error, out skipped, out needPassword, out wrongPassword);
        }

        /// <summary>
        /// 解析 2FAS 备份（.2fas）。明文直接解析；密码保护（servicesEncrypted）的备份用 password 解密：
        /// password 为 null 时 needPassword=true 表示需要向用户索要备份密码；密码不对时 wrongPassword=true。
        /// 不是 2FAS 结构返回 null，交回原有的 JSON / otpauth 导入逻辑。
        /// </summary>
        public static List<Account> Parse2Fas(string text, string password, out string error, out int skipped,
                                              out bool needPassword, out bool wrongPassword)
        {
            error = null;
            skipped = 0;
            needPassword = false;
            wrongPassword = false;
            Dictionary<string, object> root = null;
            try { root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text); }
            catch { return null; }
            if (root == null || (!root.ContainsKey("services") && !root.ContainsKey("servicesEncrypted"))) return null;

            List<Account> result = new List<Account>();
            object svcObj;
            root.TryGetValue("services", out svcObj);
            // JavaScriptSerializer 把 JSON 数组反序列化为 ArrayList（不是 object[]），统一按 IList 处理
            System.Collections.IList arr = svcObj as System.Collections.IList;
            int n = arr == null ? 0 : arr.Count;
            if (n == 0 && StrVal(root, "servicesEncrypted").Length > 0)
            {
                if (password == null) { needPassword = true; return result; }
                string plain;
                try
                {
                    plain = Decrypt2FasServices(StrVal(root, "servicesEncrypted"), password);
                }
                catch (FormatException ex)
                {
                    error = "2FAS 加密备份格式不正确：" + ex.Message;
                    return result;
                }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    wrongPassword = true;
                    error = "2FAS 备份密码不正确。";
                    return result;
                }
                object dec;
                try { dec = new JavaScriptSerializer().DeserializeObject(plain); }
                catch { error = "2FAS 备份解密后的内容无法解析。"; return result; }
                arr = dec as System.Collections.IList;
                Dictionary<string, object> decObj = dec as Dictionary<string, object>;
                if (arr == null && decObj != null)
                {
                    object inner;
                    if (decObj.TryGetValue("services", out inner)) arr = inner as System.Collections.IList;
                }
                if (arr == null) { error = "2FAS 备份解密后的内容无法解析。"; return result; }
            }
            if (arr == null) return result;

            foreach (object item in arr)
            {
                Dictionary<string, object> s = item as Dictionary<string, object>;
                if (s == null) { skipped++; continue; }
                object otpObj;
                s.TryGetValue("otp", out otpObj);
                Dictionary<string, object> otp = (otpObj as Dictionary<string, object>) ?? new Dictionary<string, object>();
                string type = StrVal(otp, "tokenType");
                if (type.Length == 0) type = "TOTP";
                if (!string.Equals(type, "TOTP", StringComparison.OrdinalIgnoreCase)) { skipped++; continue; }

                string secret = StrVal(s, "secret").Replace(" ", "").Trim().ToUpperInvariant();
                if (secret.Length == 0) { skipped++; continue; }
                try { Totp.Base32Decode(secret); } catch { skipped++; continue; }

                string name = StrVal(s, "name").Trim();
                string issuer = StrVal(otp, "issuer").Trim();
                string account = StrVal(otp, "account").Trim();
                string link = StrVal(otp, "link").Trim();
                if (link.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
                {
                    // 2FAS 的 otp.account 有时为空（从链接导入的条目），回退到 link 的 label
                    Account p = Totp.ParseOtpAuth(link);
                    if (p != null)
                    {
                        if (name.Length == 0 && !string.IsNullOrEmpty(p.Name) && p.Name != "未命名") name = p.Name;
                        if (account.Length == 0 && !string.IsNullOrEmpty(p.Name) && p.Name != "未命名") account = p.Name;
                        if (issuer.Length == 0 && !string.IsNullOrEmpty(p.Note)) issuer = p.Note;
                    }
                }
                if (name.Length == 0) name = issuer.Length > 0 ? issuer : (account.Length > 0 ? account : "未命名");

                string algo = StrVal(otp, "algorithm").ToUpperInvariant().Replace("-", "");
                if (algo == "SHA256") algo = "SHA-256";
                else if (algo == "SHA512") algo = "SHA-512";
                else algo = "SHA-1";
                int digits = IntVal(otp, "digits", 6);
                int period = IntVal(otp, "period", 30);
                if (digits != 6 && digits != 8) digits = 6;
                if (period <= 0) period = 30;

                List<string> notes = new List<string>();
                if (issuer.Length > 0 && issuer != name && issuer != account) notes.Add(issuer);
                if (account.Length > 0 && account != name && account != issuer) notes.Add(account);

                result.Add(new Account
                {
                    Name = name,
                    Secret = secret,
                    Algo = algo,
                    Digits = digits,
                    Period = period,
                    Note = string.Join(" · ", notes.ToArray())
                });
            }
            return result;
        }

        public static string OtpAuthUrl(Account a)
        {
            string name = string.IsNullOrEmpty(a.Name) ? "OTP" : a.Name;
            string label = Uri.EscapeDataString(string.IsNullOrEmpty(a.Note) ? name : a.Note + ":" + name);
            return "otpauth://totp/" + label + "?secret=" + a.Secret + "&issuer=" + Uri.EscapeDataString(a.Note ?? "")
                 + "&algorithm=" + (a.Algo ?? "SHA-1").Replace("-", "") + "&digits=" + a.Digits + "&period=" + a.Period;
        }

        /// <summary>导入备份或密钥文本，返回新增数量（0 表示取消或没有可导入内容）</summary>
        public static int Import()
        {
            try
            {
                WinForms.OpenFileDialog d = new WinForms.OpenFileDialog();
                d.Filter = "备份或密钥 (*.2fas;*.json;*.dat;*.txt)|*.2fas;*.json;*.dat;*.txt|2FAS 备份 (*.2fas)|*.2fas|所有文件|*.*";
                if (d.ShowDialog() != WinForms.DialogResult.OK) return 0;

                string text = null;
                byte[] head = File.ReadAllBytes(d.FileName);
                if (head.Length >= 8 && Encoding.ASCII.GetString(head, 0, 8) == "OTPENC01")
                {
                    // 加密备份：备份可能来自不同主密码环境，先试当前主密码，失败再让用户输入备份自己的密码
                    bool decrypted = false;
                    if (!string.IsNullOrEmpty(Vault.Password))
                    {
                        try { text = CryptoBox.Decrypt(head, Vault.Password); decrypted = true; }
                        catch { }
                    }
                    for (int attempt = 0; !decrypted && attempt < 3; attempt++)
                    {
                        PasswordWindow pw = new PasswordWindow(false, "备份文件密码");
                        if (pw.ShowDialog() != true) return 0;
                        try { text = CryptoBox.Decrypt(head, pw.Password); decrypted = true; }
                        catch { if (attempt < 2) Msg.Show("密码不正确，请重试。", "OTP Lite"); }
                    }
                    if (!decrypted) { Msg.Show("密码不正确，或数据文件被改动过。", "OTP Lite"); return 0; }
                }
                else text = File.ReadAllText(d.FileName, Encoding.UTF8);

                List<Account> all = ReadAll();
                int added = 0;
                int skipped = 0;
                // 2FAS 明文备份：JSON 对象里带 services / servicesEncrypted；内部可能含 otpauth 链接，
                // 必须放在 otpauth 文本分支之前判断。
                string trimmedText = text == null ? "" : text.TrimStart();
                if (trimmedText.StartsWith("{"))
                {
                    string fasErr;
                    int fasSkipped;
                    bool needPw, wrongPw;
                    List<Account> fas = Parse2Fas(text, null, out fasErr, out fasSkipped, out needPw, out wrongPw);
                    if (fas != null && needPw)
                    {
                        // 2FAS 密码保护的备份：向用户索要导出时设置的备份密码（允许留空/任意长度）
                        fasErr = null;
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            PasswordWindow pw = new PasswordWindow(false, "2FAS 备份密码",
                                "该 2FAS 备份开启了密码保护，请输入导出时设置的备份密码。", true);
                            if (pw.ShowDialog() != true) return 0;
                            fas = Parse2Fas(text, pw.Password, out fasErr, out fasSkipped, out needPw, out wrongPw);
                            if (fas != null && !wrongPw) break;
                            if (wrongPw && attempt < 2) Msg.Show("备份密码不正确，请重试。", "OTP Lite");
                        }
                    }
                    if (fas != null)
                    {
                        if (wrongPw) { Msg.Show("2FAS 备份密码不正确。", "OTP Lite"); return 0; }
                        if (!string.IsNullOrEmpty(fasErr)) { Msg.Show(fasErr, "OTP Lite"); return 0; }
                        if (fas.Count == 0)
                        {
                            Msg.Show("没有识别到可导入的 TOTP 账号（2FAS 中的 HOTP / Steam 令牌暂不支持）。", "OTP Lite");
                            return 0;
                        }
                        foreach (Account a in fas) { all.Add(a); added++; }
                        skipped = fasSkipped;
                    }
                }
                if (added == 0 && text != null && text.IndexOf("otpauth://", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    foreach (string line in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int i = line.IndexOf("otpauth://", StringComparison.OrdinalIgnoreCase);
                        if (i < 0) continue;
                        Account a = Totp.ParseOtpAuth(line.Substring(i).Trim());
                        if (a != null && !string.IsNullOrEmpty(a.Secret)) { all.Add(a); added++; }
                    }
                }
                else if (added == 0 && !string.IsNullOrEmpty(text) && text.TrimStart().StartsWith("["))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    List<Account> list = js.Deserialize<List<Account>>(text);
                    if (list != null) foreach (Account a in list) { all.Add(a); added++; }
                }

                if (added == 0)
                {
                    Msg.Show("没有识别到可导入的账号。", "OTP Lite");
                    return 0;
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Vault.WriteJson(ser.Serialize(all));
                Msg.Show("已导入 " + added + " 个账号。"
                    + (skipped > 0 ? "\n（已跳过 " + skipped + " 个 HOTP / Steam 等暂不支持的令牌）" : ""), "OTP Lite");
                return added;
            }
            catch (Exception ex)
            {
                Msg.Show("导入失败：" + ex.Message, "OTP Lite");
                return 0;
            }
        }

        // ---------------- 2FAS 密码保护备份（AES-256-GCM + PBKDF2-HMAC-SHA256） ----------------
        // .NET Framework 没有内置 AesGcm，这里用 AES-ECB 原语实现 CTR + GHASH，与 2FAS 官方导出的
        // servicesEncrypted = base64(密文‖16 字节标签) : base64(256 字节盐) : base64(12 字节 IV) 互通。

        private static string Decrypt2FasServices(string enc, string password)
        {
            string[] parts = enc.Trim().Split(':');
            if (parts.Length < 3) throw new FormatException("servicesEncrypted 应由三段 base64 组成");
            byte[] payload = B64Fas(parts[0]);
            byte[] salt = B64Fas(parts[1]);
            byte[] iv = B64Fas(parts[2]);
            if (payload.Length <= 16 || salt.Length != 256 || iv.Length != 12)
                throw new FormatException("盐、IV 或密文长度不符合 2FAS 规范");
            byte[] cipher = new byte[payload.Length - 16];
            byte[] tag = new byte[16];
            Array.Copy(payload, 0, cipher, 0, cipher.Length);
            Array.Copy(payload, cipher.Length, tag, 0, 16);
            byte[] key;
            using (Rfc2898DeriveBytes kdf = new Rfc2898DeriveBytes(password ?? "", salt, 10000, HashAlgorithmName.SHA256))
                key = kdf.GetBytes(32);
            byte[] plain = GcmDecrypt(key, iv, cipher, tag);
            return Encoding.UTF8.GetString(plain).TrimStart('\uFEFF');
        }

        private static byte[] B64Fas(string s)
        {
            s = (s ?? "").Trim();
            int pad = (4 - s.Length % 4) % 4;
            if (pad > 0) s += new string('=', pad);
            return Convert.FromBase64String(s);
        }

        private static byte[] AesEcbBlock(byte[] key, byte[] block)
        {
            using (AesManaged aes = new AesManaged())
            {
                aes.Key = key;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                using (ICryptoTransform t = aes.CreateEncryptor())
                    return t.TransformFinalBlock(block, 0, 16);
            }
        }

        private static ulong ReadU64(byte[] b, int off)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | b[off + i];
            return v;
        }

        /// <summary>GF(2^128) 乘法（GCM 域，模 x^128+x^7+x^2+x+1）。</summary>
        private static void GfMul128(ulong xHi, ulong xLo, ulong yHi, ulong yLo, out ulong zHi, out ulong zLo)
        {
            ulong vh = yHi, vl = yLo, zh = 0, zl = 0;
            for (int i = 0; i < 128; i++)
            {
                bool bit = i < 64 ? ((xHi >> (63 - i)) & 1UL) != 0 : ((xLo >> (127 - i)) & 1UL) != 0;
                if (bit) { zh ^= vh; zl ^= vl; }
                bool lsb = (vl & 1UL) != 0;
                vl = (vl >> 1) | (vh << 63);
                vh >>= 1;
                if (lsb) vh ^= 0xE100000000000000UL;
            }
            zHi = zh;
            zLo = zl;
        }

        /// <summary>AES-256-GCM 解密并校验 16 字节标签（无 AAD）；标签不符抛 CryptographicException。</summary>
        private static byte[] GcmDecrypt(byte[] key, byte[] iv, byte[] cipher, byte[] tag)
        {
            if (key.Length != 32 || iv.Length != 12 || tag.Length != 16) throw new FormatException("GCM 参数长度不合法");
            byte[] h = AesEcbBlock(key, new byte[16]);
            ulong hHi = ReadU64(h, 0), hLo = ReadU64(h, 8);

            byte[] j0 = new byte[16];
            Array.Copy(iv, 0, j0, 0, 12);
            j0[15] = 1;

            // CTR：计数器从 inc32(J0) 开始逐块递增
            byte[] counter = (byte[])j0.Clone();
            byte[] plain = new byte[cipher.Length];
            for (int off = 0; off < cipher.Length; off += 16)
            {
                uint c = ((uint)counter[12] << 24) | ((uint)counter[13] << 16) | ((uint)counter[14] << 8) | counter[15];
                c++;
                counter[12] = (byte)(c >> 24);
                counter[13] = (byte)(c >> 16);
                counter[14] = (byte)(c >> 8);
                counter[15] = (byte)c;
                byte[] ks = AesEcbBlock(key, counter);
                int len = Math.Min(16, cipher.Length - off);
                for (int i = 0; i < len; i++) plain[off + i] = (byte)(cipher[off + i] ^ ks[i]);
            }

            // GHASH：AAD 为空，长度块为 0^64 ‖ 密文比特长度
            ulong xHi = 0, xLo = 0;
            byte[] blk = new byte[16];
            for (int off = 0; off < cipher.Length; off += 16)
            {
                Array.Clear(blk, 0, 16);
                Array.Copy(cipher, off, blk, 0, Math.Min(16, cipher.Length - off));
                xHi ^= ReadU64(blk, 0);
                xLo ^= ReadU64(blk, 8);
                GfMul128(xHi, xLo, hHi, hLo, out xHi, out xLo);
            }
            xLo ^= (ulong)cipher.Length * 8UL;
            GfMul128(xHi, xLo, hHi, hLo, out xHi, out xLo);

            byte[] s = AesEcbBlock(key, j0);
            ulong calcHi = xHi ^ ReadU64(s, 0), calcLo = xLo ^ ReadU64(s, 8);
            if (calcHi != ReadU64(tag, 0) || calcLo != ReadU64(tag, 8))
                throw new CryptographicException("GCM 标签校验失败");
            return plain;
        }
    }
}
