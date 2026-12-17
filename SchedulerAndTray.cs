using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;

namespace DuoCoStripPC
{
    public static class AppIconGenerator
    {
        public static Icon CreateLedIcon()
        {
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bgBrush = new SolidBrush(Color.FromArgb(20, 24, 38)))
                {
                    g.FillEllipse(bgBrush, 2, 2, 60, 60);
                }

                // Rainbow arc segments
                Color[] cols = new[]
                {
                    Color.FromArgb(255, 64, 96),
                    Color.FromArgb(255, 180, 40),
                    Color.FromArgb(64, 235, 140),
                    Color.FromArgb(40, 210, 255),
                    Color.FromArgb(145, 90, 255),
                    Color.FromArgb(255, 70, 210)
                };

                for (int i = 0; i < cols.Length; i++)
                {
                    using (var pen = new Pen(cols[i], 8f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawArc(pen, 10, 10, 44, 44, i * 60f - 85f, 46f);
                    }
                }

                // Center bulb glyph
                using (var centerBrush = new SolidBrush(Color.White))
                {
                    g.FillEllipse(centerBrush, 24, 24, 16, 16);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }
    }

    public class SoftwareScheduler : IDisposable
    {
        private readonly AppSettings _settings;
        private readonly BleManager _ble;
        private readonly DispatcherTimer _timer;

        public event Action<string> Triggered;

        public SoftwareScheduler(AppSettings settings, BleManager ble)
        {
            _settings = settings;
            _ble = ble;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private async void OnTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            string minuteKey = now.ToString("yyyy-MM-dd HH:mm");
            int dowBit = GetDayBit(now.DayOfWeek);

            bool changed = false;
            foreach (var item in _settings.Schedules)
            {
                if (!item.Enabled) continue;
                if (item.Hour != now.Hour || item.Minute != now.Minute) continue;
                if (item.WeekMask != 0 && (item.WeekMask & dowBit) == 0) continue;
                if (string.Equals(item.LastTriggeredDate, minuteKey, StringComparison.Ordinal)) continue;

                item.LastTriggeredDate = minuteKey;
                changed = true;

                byte[] cmd = DuoCoProtocol.BuildPower(item.IsTurnOn, _settings.ProtocolMode);
                await _ble.SendCommandAsync(cmd);

                var h = Triggered;
                if (h != null)
                {
                    h((item.IsTurnOn ? "定时开灯" : "定时关灯") + " 已执行 (" + now.ToString("HH:mm") + ")");
                }
            }
            if (changed) _settings.Save();
        }

        private static int GetDayBit(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Monday: return 1 << 0;
                case DayOfWeek.Tuesday: return 1 << 1;
                case DayOfWeek.Wednesday: return 1 << 2;
                case DayOfWeek.Thursday: return 1 << 3;
                case DayOfWeek.Friday: return 1 << 4;
                case DayOfWeek.Saturday: return 1 << 5;
                case DayOfWeek.Sunday: return 1 << 6;
                default: return 1;
            }
        }

        public void Dispose()
        {
            _timer.Stop();
        }
    }

    public class TrayManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;

        public TrayManager(Window mainWindow, Action powerOn, Action powerOff, Action exitApp)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开 duoCo Strip PC", null, delegate { RestoreWindow(mainWindow); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("开灯 (Turn On)", null, delegate { if (powerOn != null) powerOn(); });
            menu.Items.Add("关灯 (Turn Off)", null, delegate { if (powerOff != null) powerOff(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 (Exit)", null, delegate { if (exitApp != null) exitApp(); });

            _notifyIcon = new NotifyIcon
            {
                Icon = AppIconGenerator.CreateLedIcon(),
                Text = "duoCo Strip PC - 蓝牙灯带控制器",
                Visible = true,
                ContextMenuStrip = menu
            };

            _notifyIcon.DoubleClick += delegate { RestoreWindow(mainWindow); };
        }

        private static void RestoreWindow(Window win)
        {
            if (win == null) return;
            win.Show();
            if (win.WindowState == WindowState.Minimized)
                win.WindowState = WindowState.Normal;
            win.Activate();
        }

        public void Dispose()
        {
            try
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            catch { }
        }
    }
}
