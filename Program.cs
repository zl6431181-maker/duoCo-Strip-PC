using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace DuoCoStripPC
{
    public static class Program
    {
        private const string SingleInstanceMutexName = @"Local\duoCoStripPC_SingleInstance_Mutex";
        private const string ShowWindowEventName = @"Local\duoCoStripPC_ShowWindow_Event";

        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--self-test")
            {
                return RunSelfTest();
            }

            bool createdNew;
            using (var mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Another instance is already running: signal it to restore/focus its window and exit
                    try
                    {
                        using (var showEvt = EventWaitHandle.OpenExisting(ShowWindowEventName))
                        {
                            showEvt.Set();
                        }
                    }
                    catch { }
                    return 0;
                }

                bool isStartupLaunch = args != null && args.Length > 0 && args[0] == "--startup";
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var win = new MainWindow(isStartupLaunch);
                app.MainWindow = win;

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName))
                using (var stopWait = new ManualResetEvent(false))
                {
                    var waitThread = new Thread(delegate()
                    {
                        WaitHandle[] handles = new WaitHandle[] { stopWait, showEvent };
                        while (true)
                        {
                            int signaled = WaitHandle.WaitAny(handles);
                            if (signaled == 0) break; // App shutting down
                            if (signaled == 1)
                            {
                                try
                                {
                                    win.Dispatcher.BeginInvoke((Action)delegate
                                    {
                                        win.BringToFront();
                                    });
                                }
                                catch { }
                            }
                        }
                    })
                    {
                        IsBackground = true,
                        Name = "SingleInstanceWakeupThread"
                    };
                    waitThread.Start();

                    if (isStartupLaunch && win.ShouldStartHiddenInTray)
                    {
                        win.Show();
                        win.Hide();
                    }
                    else
                    {
                        win.Show();
                    }

                    app.Run();
                    stopWait.Set();
                    try { waitThread.Join(200); } catch { }
                }

                GC.KeepAlive(mutex);
                return 0;
            }
        }

        private static int RunSelfTest()
        {
            // 1. Verify protocol builders
            byte[] pOn = DuoCoProtocol.BuildPower(true, ProtocolVariant.StandardElkBledom);
            if (pOn.Length != 9 || pOn[0] != 0x7e || pOn[8] != 0xef) return 10;

            byte[] pRgb = DuoCoProtocol.BuildColorRgb(10, 20, 30, PinSequence.GRB, true, ProtocolVariant.StandardElkBledom);
            if (pRgb[4] != 20 || pRgb[5] != 10 || pRgb[6] != 30) return 11;

            byte[] pRbg = DuoCoProtocol.BuildColorRgb(10, 20, 30, PinSequence.RBG, true, ProtocolVariant.StandardElkBledom);
            if (pRbg[4] != 10 || pRbg[5] != 30 || pRbg[6] != 20) return 17;

            byte[] pBgr = DuoCoProtocol.BuildColorRgb(10, 20, 30, PinSequence.BGR, true, ProtocolVariant.StandardElkBledom);
            if (pBgr[4] != 30 || pBgr[5] != 20 || pBgr[6] != 10) return 18;

            var wheel = new ColorWheelControl();
            wheel.SetRgbMarker(239, 255, 0);
            wheel.MirrorHorizontal = true;
            wheel.SetRgbMarker(239, 255, 0);

            if (DuoCoProtocol.AllModes.Count != 29) return 12;
            foreach (var m in DuoCoProtocol.AllModes)
            {
                byte[] pm = DuoCoProtocol.BuildEffectMode(m.Code, ProtocolVariant.StandardElkBledom);
                if (pm.Length != 9 || pm[3] != m.Code) return 13;
            }

            // 2. Verify settings roundtrip & embedded wallpaper/video resources
            var s = new AppSettings();
            s.Save();
            var s2 = AppSettings.Load();
            if (s2.Groups.Count == 0 || !s2.UseWallpaper) return 14;
            if (MainWindow.LoadEmbeddedDefaultWallpaper() == null) return 19;
            string introPath = SplashIntroOverlay.ExtractIntroVideoIfNeeded();
            if (string.IsNullOrEmpty(introPath) || !File.Exists(introPath)) return 20;
            var splashTest = new SplashIntroOverlay();

            // 3. Verify AudioEngine embedded MP3 extraction
            using (var audio = new AudioEngine(s2))
            {
                if (audio.Tracks.Count < 9) return 15;
                foreach (var t in audio.Tracks)
                {
                    if (!File.Exists(t.FilePath)) return 16;
                }
            }

            // 4. Verify WASAPI Loopback COM probe (graceful if headless/no sound card)
            string audioDev;
            bool wasapiOk = AudioEngine.ProbeWasapiLoopbackAvailable(out audioDev);
            Console.WriteLine("WASAPI_PROBE: available=" + wasapiOk + " device=" + audioDev);

            // 5. Verify Single-Instance Mutex & Wakeup Event primitives
            bool testNew;
            using (var mTest = new Mutex(true, @"Local\duoCoStripPC_SelfTest_Mutex", out testNew))
            using (var eTest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\duoCoStripPC_SelfTest_Event"))
            {
                if (!testNew) return 21;
                eTest.Set();
                if (!eTest.WaitOne(100)) return 22;
            }

            // 6. Verify MainWindow instantiation, BringToFront & clean shutdown
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var win = new MainWindow(true);
            win.Show();
            win.Hide();
            win.BringToFront();
            win.Hide();
            var field = typeof(MainWindow).GetField("_isExiting", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (field != null) field.SetValue(win, true);
            win.Close();

            Console.WriteLine("SELF_TEST_PASSED: tracks=9 modes=29 wallpaper=OK singleInstance=OK protocol=OK ui=OK");
            return 0;
        }
    }
}
