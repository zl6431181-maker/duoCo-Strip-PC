using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DuoCoStripPC
{
    public enum ColorRingMode
    {
        RgbColor = 0,
        WarmCold = 1,
        ColdWhite = 2
    }

    public class ColorWheelControl : Grid
    {
        private readonly Image _wheelImage;
        private readonly Ellipse _reticle;
        private readonly Ellipse _reticleInner;
        private ColorRingMode _mode = ColorRingMode.RgbColor;
        private bool _mirrorHorizontal;
        private bool _isDragging;
        private double _normX = 0.5;
        private double _normY = 0.2;
        private const int BitmapSize = 260;
        private const double OuterMargin = 4.0;

        public event Action<byte, byte, byte> RgbSelected;
        public event Action<int> WarmPercentSelected;
        public event Action<int> ColdLevelSelected;

        public bool MirrorHorizontal
        {
            get { return _mirrorHorizontal; }
            set
            {
                if (_mirrorHorizontal != value)
                {
                    _mirrorHorizontal = value;
                    _normX = 1.0 - _normX;
                    RenderBitmap();
                    UpdateReticlePosition();
                }
            }
        }

        public ColorRingMode Mode
        {
            get { return _mode; }
            set
            {
                if (_mode != value)
                {
                    _mode = value;
                    RenderBitmap();
                    UpdateReticlePosition();
                }
            }
        }

        public ColorWheelControl()
        {
            Width = 260;
            Height = 260;
            Cursor = Cursors.Hand;

            _wheelImage = new Image
            {
                Width = 260,
                Height = 260,
                Stretch = Stretch.Fill
            };
            Children.Add(_wheelImage);

            _reticle = new Ellipse
            {
                Width = 22,
                Height = 22,
                Stroke = Brushes.White,
                StrokeThickness = 3,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            _reticleInner = new Ellipse
            {
                Width = 14,
                Height = 14,
                Stroke = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)),
                StrokeThickness = 1.5,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };

            Children.Add(_reticle);
            Children.Add(_reticleInner);

            RenderBitmap();
            UpdateReticlePosition();

            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
        }

        public void SetRgbMarker(byte r, byte g, byte b)
        {
            if (_mode != ColorRingMode.RgbColor) return;
            double h, s, v;
            AudioEngine.RgbToHsv(r, g, b, out h, out s, out v);
            double rad = (h - 90.0) * Math.PI / 180.0;
            double maxNormR = (BitmapSize / 2.0 - OuterMargin) / BitmapSize;
            double dist = Math.Max(0, Math.Min(1.0, s)) * maxNormR;
            double cosX = Math.Cos(rad) * dist;
            _normX = _mirrorHorizontal ? (0.5 - cosX) : (0.5 + cosX);
            _normY = 0.5 + Math.Sin(rad) * dist;
            UpdateReticlePosition();
        }

        private void RenderBitmap()
        {
            var wb = new WriteableBitmap(BitmapSize, BitmapSize, 96, 96, PixelFormats.Bgra32, null);
            byte[] pixels = new byte[BitmapSize * BitmapSize * 4];
            double cx = BitmapSize / 2.0;
            double cy = BitmapSize / 2.0;
            double outerR = BitmapSize / 2.0 - 4.0;
            double innerHole = (_mode == ColorRingMode.RgbColor) ? 0.0 : outerR * 0.42;

            for (int y = 0; y < BitmapSize; y++)
            {
                for (int x = 0; x < BitmapSize; x++)
                {
                    double dx = x - cx;
                    double dy = y - cy;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    int idx = (y * BitmapSize + x) * 4;

                    if (dist > outerR || dist < innerHole)
                    {
                        pixels[idx + 3] = 0;
                        continue;
                    }

                    byte alpha = 255;
                    if (dist > outerR - 1.5) alpha = (byte)Math.Max(0, Math.Min(255, (outerR - dist) / 1.5 * 255));
                    else if (innerHole > 0 && dist < innerHole + 1.5) alpha = (byte)Math.Max(0, Math.Min(255, (dist - innerHole) / 1.5 * 255));

                    byte r = 255, g = 255, b = 255;
                    double effDx = _mirrorHorizontal ? -dx : dx;
                    double angle = Math.Atan2(dy, effDx) * 180.0 / Math.PI + 90.0;
                    if (angle < 0) angle += 360.0;

                    if (_mode == ColorRingMode.RgbColor)
                    {
                        double sat = Math.Min(1.0, dist / outerR);
                        AudioEngine.HsvToRgb(angle, sat, 1.0, out r, out g, out b);
                    }
                    else if (_mode == ColorRingMode.WarmCold)
                    {
                        // Top=Warm (#FF9D2E), Bottom=Cool (#B5E2FF)
                        double t = (1.0 - Math.Cos(angle * Math.PI / 180.0)) / 2.0; // 0=top, 1=bottom
                        r = (byte)(255 * (1 - t) + 180 * t);
                        g = (byte)(155 * (1 - t) + 226 * t);
                        b = (byte)(45 * (1 - t) + 255 * t);
                    }
                    else
                    {
                        // Cold white intensity around ring
                        double t = angle / 360.0;
                        byte v = (byte)(50 + 205 * t);
                        r = v; g = v; b = Math.Min((byte)255, (byte)(v + 12));
                    }

                    pixels[idx + 0] = b;
                    pixels[idx + 1] = g;
                    pixels[idx + 2] = r;
                    pixels[idx + 3] = alpha;
                }
            }

            wb.WritePixels(new Int32Rect(0, 0, BitmapSize, BitmapSize), pixels, BitmapSize * 4, 0);
            _wheelImage.Source = wb;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = true;
            CaptureMouse();
            HandlePoint(e.GetPosition(this));
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_isDragging)
            {
                HandlePoint(e.GetPosition(this));
            }
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isDragging)
            {
                _isDragging = false;
                ReleaseMouseCapture();
                HandlePoint(e.GetPosition(this));
            }
        }

        private void HandlePoint(Point pt)
        {
            double cx = ActualWidth > 0 ? ActualWidth / 2.0 : 130.0;
            double cy = ActualHeight > 0 ? ActualHeight / 2.0 : 130.0;
            double outerR = Math.Min(cx, cy) - 4.0;
            double innerHole = (_mode == ColorRingMode.RgbColor) ? 0.0 : outerR * 0.42;

            double dx = pt.X - cx;
            double dy = pt.Y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > outerR && dist > 0.001)
            {
                dx = dx * outerR / dist;
                dy = dy * outerR / dist;
                dist = outerR;
            }
            if (innerHole > 0 && dist < innerHole + 8)
            {
                double targetR = innerHole + (outerR - innerHole) * 0.5;
                if (dist > 0.001)
                {
                    dx = dx * targetR / dist;
                    dy = dy * targetR / dist;
                }
                else
                {
                    dx = 0; dy = -targetR;
                }
            }

            _normX = (cx + dx) / (cx * 2.0);
            _normY = (cy + dy) / (cy * 2.0);
            UpdateReticlePosition();

            double effDx = _mirrorHorizontal ? -dx : dx;
            double angle = Math.Atan2(dy, effDx) * 180.0 / Math.PI + 90.0;
            if (angle < 0) angle += 360.0;

            if (_mode == ColorRingMode.RgbColor)
            {
                double sat = Math.Min(1.0, dist / outerR);
                byte r, g, b;
                AudioEngine.HsvToRgb(angle, sat, 1.0, out r, out g, out b);
                var h = RgbSelected;
                if (h != null) h(r, g, b);
            }
            else if (_mode == ColorRingMode.WarmCold)
            {
                double t = (1.0 - Math.Cos(angle * Math.PI / 180.0)) / 2.0; // 0=warm, 1=cold
                int warmPct = (int)Math.Round((1.0 - t) * 100.0);
                var h = WarmPercentSelected;
                if (h != null) h(warmPct);
            }
            else
            {
                int level = (int)Math.Round((angle / 360.0) * 100.0);
                var h = ColdLevelSelected;
                if (h != null) h(level);
            }
        }

        private void UpdateReticlePosition()
        {
            double w = Width;
            double h = Height;
            double x = _normX * w;
            double y = _normY * h;
            _reticle.Margin = new Thickness(x - _reticle.Width / 2.0, y - _reticle.Height / 2.0, 0, 0);
            _reticleInner.Margin = new Thickness(x - _reticleInner.Width / 2.0, y - _reticleInner.Height / 2.0, 0, 0);
        }
    }
}
