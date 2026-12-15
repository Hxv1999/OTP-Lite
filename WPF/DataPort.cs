// OTP Lite WPF - 导入 / 导出（设置页与主界面共用同一套逻辑）
using System;
using System.Collections.Generic;
using System.IO;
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
                d.Filter = "备份或密钥 (*.json;*.dat;*.txt)|*.json;*.dat;*.txt|所有文件|*.*";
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
                if (text != null && text.IndexOf("otpauth://", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    foreach (string line in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int i = line.IndexOf("otpauth://", StringComparison.OrdinalIgnoreCase);
                        if (i < 0) continue;
                        Account a = Totp.ParseOtpAuth(line.Substring(i).Trim());
                        if (a != null && !string.IsNullOrEmpty(a.Secret)) { all.Add(a); added++; }
                    }
                }
                else if (!string.IsNullOrEmpty(text) && text.TrimStart().StartsWith("["))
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
                Msg.Show("已导入 " + added + " 个账号。", "OTP Lite");
                return added;
            }
            catch (Exception ex)
            {
                Msg.Show("导入失败：" + ex.Message, "OTP Lite");
                return 0;
            }
        }
    }
}
