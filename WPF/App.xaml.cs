using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace OtpTool
{
    public partial class App : Application
    {
        private static Mutex gate;
        private static EventWaitHandle showSignal;   // 新实例通知旧实例"把窗口显示出来"

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // 兜底：任何未处理异常都落一份日志，别让程序静默消失
            DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs a)
            {
                LogCrash(a.Exception);
                Msg.Show("程序遇到错误：" + a.Exception.Message, "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Error);
                a.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs a)
            {
                LogCrash(a.ExceptionObject as Exception);
            };

            AppCfg.Load();
            Theme.Load();   // Load 内部已经 Apply，不要重复刷资源 / 材质

            // 单实例：若已有实例，通知它恢复窗口（含从托盘唤起），然后安静退出
            bool isNew;
            gate = new Mutex(true, "OtpTool.SingleInstance.v2", out isNew);
            if (!isNew)
            {
                // 已有实例：通知它把窗口（含托盘里的）显示出来，然后安静退出
                try
                {
                    using (EventWaitHandle sig = EventWaitHandle.OpenExisting("OtpTool.ShowWindow.v2"))
                        sig.Set();
                }
                catch { }
                Shutdown();
                return;
            }

            // 本实例作为旧实例时，监听"显示窗口"通知
            try
            {
                bool created;
                showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "OtpTool.ShowWindow.v2", out created);
                Thread watcher = new Thread(new ThreadStart(delegate
                {
                    while (showSignal.WaitOne())
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            Window w = MainWindow;
                            if (w != null)
                            {
                                w.Show();
                                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                                w.Activate();
                                w.Topmost = true;
                                w.Topmost = false;   // 闪一下确保置前
                            }
                        }));
                    }
                }));
                watcher.IsBackground = true;
                watcher.Start();
            }
            catch { }

            // 解锁
            if (!Unlock())
            {
                Shutdown();
                return;
            }

            // 先显示主窗口，避免同步/解密慢时看起来像"启动不起来"
            MainWindow = new MainWindow();
            MainWindow.Show();

            // 启动后台静默检查更新：失败不打扰用户，发现新版本时在状态栏提示一次
            UpdateService.Check(false, delegate
            {
                if (UpdateService.HasNew)
                {
                    MainWindow mw = MainWindow as MainWindow;
                    if (mw != null) mw.SetStatus("发现新版本 " + UpdateService.LatestTag + "，点右下角版本号查看");
                }
            });

            // 启动自动同步放到窗口显示之后，后台线程执行，不阻塞界面出现
            if (AppCfg.SyncOnStart && !string.IsNullOrEmpty(AppCfg.SyncMode) && AppCfg.SyncMode != "none")
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { SyncEngine.Pull(); } catch { }
                });
            }
        }

        private static void LogCrash(Exception ex)
        {
            if (ex == null) return;
            try
            {
                File.AppendAllText(Path.Combine(AppCfg.Dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + ex + "\r\n\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private bool Unlock()
        {
            Vault.Unlocked = true;
            if (!AppCfg.Encrypt) return true;

            if (AppCfg.Mode == "win")
            {
                try
                {
                    Vault.Password = CryptoBox.Unprotect(AppCfg.WinBlob);
                }
                catch (Exception ex)
                {
                    Msg.Show("无法用当前 Windows 账户解锁数据。\r\n\r\n如果换过系统账户或换过电脑，只能在设置里改用主密码重新开始。\r\n\r\n" + ex.Message,
                        "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }
            else
            {
                PasswordWindow f = new PasswordWindow(false, "解锁数据");
                if (f.ShowDialog() != true) return false;
                Vault.Password = f.Password;
            }

            try
            {
                Vault.ReadJson();
                return true;
            }
            catch (Exception ex)
            {
                Msg.Show("解锁失败：" + ex.Message, "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (gate != null) gate.ReleaseMutex(); } catch { }
            try { if (showSignal != null) showSignal.Close(); } catch { }
            base.OnExit(e);
        }
    }
}
