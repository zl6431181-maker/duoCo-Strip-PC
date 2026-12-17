using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DuoCoStripPC
{
    public class SplashIntroOverlay : Grid
    {
        private enum SplashPhase
        {
            Idle = 0,
            WaitingMedia = 1,
            PlayingClip = 2,
            FadeOut = 3,
            Done = 4
        }

        private readonly Border _backdrop;
        private readonly MediaElement _video;
        private readonly ScaleTransform _videoScale;
        private readonly TranslateTransform _videoTranslate;

        private readonly DispatcherTimer _timer;
        private readonly Stopwatch _sw = new Stopwatch();
        private SplashPhase _phase = SplashPhase.Idle;
        private double _phaseStartSec;
        private bool _mediaOpened;
        private bool _seekIssued;

        public event Action Finished;

        public SplashIntroOverlay()
        {
            Visibility = Visibility.Collapsed;
            Cursor = Cursors.Hand;
            ClipToBounds = true;

            _backdrop = new Border
            {
                Background = Brushes.Black
            };
            Children.Add(_backdrop);

            _videoScale = new ScaleTransform(1, 1);
            _videoTranslate = new TranslateTransform(0, 0);
            var vidTf = new TransformGroup();
            vidTf.Children.Add(_videoScale);
            vidTf.Children.Add(_videoTranslate);

            _video = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Manual,
                IsMuted = true,
                Volume = 0,
                ScrubbingEnabled = true,
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = vidTf,
                Opacity = 0
            };
            _video.MediaOpened += OnMediaOpened;
            _video.MediaFailed += delegate { Finish(); };
            Children.Add(_video);

            // Click anywhere to skip immediately
            MouseLeftButtonUp += delegate { Finish(); };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnTick;
        }

        public static string ExtractIntroVideoIfNeeded()
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "duoCoStripPC");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "intro.mp4");

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("media.intro.mp4"))
                {
                    if (s == null) return File.Exists(path) ? path : null;
                    bool needWrite = !File.Exists(path);
                    if (!needWrite)
                    {
                        var fi = new FileInfo(path);
                        if (fi.Length != s.Length) needWrite = true;
                    }
                    if (needWrite)
                    {
                        using (FileStream fs = File.Create(path))
                        {
                            s.CopyTo(fs);
                        }
                    }
                }
                return path;
            }
            catch
            {
                return File.Exists(path) ? path : null;
            }
        }

        public void Start()
        {
            string videoPath = ExtractIntroVideoIfNeeded();
            if (string.IsNullOrEmpty(videoPath) || !File.Exists(videoPath))
            {
                Finish();
                return;
            }

            ResetVisuals();
            Visibility = Visibility.Visible;
            _sw.Restart();

            _mediaOpened = false;
            _seekIssued = false;
            _phase = SplashPhase.WaitingMedia;
            _phaseStartSec = 0;
            _video.Source = new Uri(videoPath, UriKind.Absolute);
            _video.IsMuted = true;
            _video.Volume = 0;
            _video.Play();

            _timer.Start();
        }

        private void ResetVisuals()
        {
            Opacity = 1.0;
            _backdrop.Opacity = 1.0;
            _video.Opacity = 0;
            _videoScale.ScaleX = 1;
            _videoScale.ScaleY = 1;
            _videoTranslate.X = 0;
            _videoTranslate.Y = 0;
        }

        private void OnMediaOpened(object sender, RoutedEventArgs e)
        {
            _mediaOpened = true;
            if (_phase == SplashPhase.WaitingMedia && !_seekIssued)
            {
                _seekIssued = true;
                _video.IsMuted = true;
                _video.Volume = 0;
                _video.Position = TimeSpan.FromSeconds(4.0);
                _video.Play();
                JumpToPhase(SplashPhase.PlayingClip);
            }
        }

        private void JumpToPhase(SplashPhase next)
        {
            _phase = next;
            _phaseStartSec = _sw.Elapsed.TotalSeconds;
            if (next == SplashPhase.FadeOut)
            {
                try { _video.Pause(); } catch { }
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            double now = _sw.Elapsed.TotalSeconds;
            double dt = now - _phaseStartSec;

            switch (_phase)
            {
                case SplashPhase.WaitingMedia:
                    if (!_mediaOpened && dt > 1.2)
                    {
                        Finish();
                    }
                    break;

                case SplashPhase.PlayingClip:
                    // Smooth fade-in at 4.0s and hold until 6.0s (2.0s muted full-bleed playback)
                    _video.Opacity = Math.Min(1.0, dt / 0.14);
                    if (_video.Position.TotalSeconds >= 6.0 || dt >= 2.15)
                    {
                        JumpToPhase(SplashPhase.FadeOut);
                    }
                    break;

                case SplashPhase.FadeOut:
                    {
                        // Smooth 0.38s fade out & subtle lift revealing the main interface
                        const double dur = 0.38;
                        double p = Math.Min(1.0, dt / dur);
                        double ease = 1.0 - Math.Pow(1.0 - p, 3);
                        Opacity = Math.Max(0.0, 1.0 - ease);
                        _videoScale.ScaleX = 1.0 + 0.04 * ease;
                        _videoScale.ScaleY = 1.0 + 0.04 * ease;
                        if (p >= 1.0)
                        {
                            Finish();
                        }
                    }
                    break;
            }
        }

        public void Finish()
        {
            _timer.Stop();
            _phase = SplashPhase.Done;
            try
            {
                _video.Stop();
                _video.Close();
                _video.Source = null;
            }
            catch { }
            Opacity = 1.0;
            Visibility = Visibility.Collapsed;
            var h = Finished;
            if (h != null) h();
        }
    }
}
