using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;

namespace AudioWidgetPro
{
    public static class Program
    {
        private static Mutex _singleInstanceMutex;

        [STAThread]
        public static void Main(string[] args)
        {
            Win11Native.EnablePerMonitorDpi();

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, @"Global\AudioWidgetProSingleInstance", out createdNew);
            if (!createdNew)
            {
                Logger.Write("重复启动被拦截 PID=" + Process.GetCurrentProcess().Id);
                return;
            }

            Logger.Write("===== AudioWidget Pro v3.3.0 (液态玻璃悬浮岛 · 桌面贴底 · 自愈引擎) 启动 PID=" + Process.GetCurrentProcess().Id + " =====");

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Logger.WriteCrash(e.ExceptionObject as Exception);
            };

            try
            {
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    Logger.WriteCrash(e.Exception);
                    Logger.Write("UI 异常已捕获: " + e.Exception.Message);
                    e.Handled = true;
                };

                var win = new MainWindow();
                app.Run(win);
            }
            catch (Exception ex)
            {
                Logger.WriteCrash(ex);
                Logger.Write("致命启动异常: " + ex.Message);
            }
            finally
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            }
        }
    }
}
