using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DuoCoStripPC
{
    public class ThemePalette
    {
        public Brush WindowBg { get; set; }
        public Brush SidebarBg { get; set; }
        public Brush CardBg { get; set; }
        public Brush CardAltBg { get; set; }
        public Brush BorderBrush { get; set; }
        public Brush TextPrimary { get; set; }
        public Brush TextMuted { get; set; }
        public Brush AccentBrush { get; set; }
        public Brush AccentSoftBrush { get; set; }

        public static ThemePalette FromSkin(ThemeSkin skin)
        {
            return FromSkin(skin, false, 100, null);
        }

        public static ThemePalette FromSkin(ThemeSkin skin, bool hasWallpaper, int cardOpacityPct)
        {
            return FromSkin(skin, hasWallpaper, cardOpacityPct, null);
        }

        public static ThemePalette FromSkin(ThemeSkin skin, bool hasWallpaper, int cardOpacityPct, AppSettings settings)
        {
            byte cardAlpha = hasWallpaper ? (byte)Math.Max(40, Math.Min(255, cardOpacityPct * 255 / 100)) : (byte)255;
            byte sideAlpha = hasWallpaper ? (byte)Math.Max(70, Math.Min(245, (cardOpacityPct + 6) * 255 / 100)) : (byte)255;
            ThemePalette pal;
            switch (skin)
            {
                case ThemeSkin.CyberPurple:
                    pal = new ThemePalette
                    {
                        WindowBg = Solid("#120D1D", 255),
                        SidebarBg = Solid("#1A132B", sideAlpha),
                        CardBg = Solid("#221938", cardAlpha),
                        CardAltBg = Solid("#2C2147", cardAlpha),
                        BorderBrush = Solid("#3B2D5E", 255),
                        TextPrimary = Solid("#F5F2FF", 255),
                        TextMuted = Solid("#A799C9", 255),
                        AccentBrush = Solid("#B366FF", 255),
                        AccentSoftBrush = Solid("#352059", 220)
                    };
                    break;
                case ThemeSkin.ClassicDark:
                    pal = new ThemePalette
                    {
                        WindowBg = Solid("#141414", 255),
                        SidebarBg = Solid("#1C1C1C", sideAlpha),
                        CardBg = Solid("#242424", cardAlpha),
                        CardAltBg = Solid("#2E2E2E", cardAlpha),
                        BorderBrush = Solid("#3A3A3A", 255),
                        TextPrimary = Solid("#F3F3F3", 255),
                        TextMuted = Solid("#9E9E9E", 255),
                        AccentBrush = Solid("#29B6F6", 255),
                        AccentSoftBrush = Solid("#1B384A", 220)
                    };
                    break;
                case ThemeSkin.CleanLight:
                    pal = new ThemePalette
                    {
                        WindowBg = Solid("#F4F6FA", 255),
                        SidebarBg = Solid("#FFFFFF", sideAlpha),
                        CardBg = Solid("#FFFFFF", cardAlpha),
                        CardAltBg = Solid("#EDF1F7", cardAlpha),
                        BorderBrush = Solid("#DCE2EC", 255),
                        TextPrimary = Solid("#1E2430", 255),
                        TextMuted = Solid("#647084", 255),
                        AccentBrush = Solid("#3B82F6", 255),
                        AccentSoftBrush = Solid("#DBEAFE", 220)
                    };
                    break;
                default: // MidnightNeon
                    pal = new ThemePalette
                    {
                        WindowBg = Solid("#0D111A", 255),
                        SidebarBg = Solid("#131926", sideAlpha),
                        CardBg = Solid("#192133", cardAlpha),
                        CardAltBg = Solid("#222C42", cardAlpha),
                        BorderBrush = Solid("#2D3A54", 255),
                        TextPrimary = Solid("#F0F4FA", 255),
                        TextMuted = Solid("#8B9BB4", 255),
                        AccentBrush = Solid("#00D2FF", 255),
                        AccentSoftBrush = Solid("#12364D", 220)
                    };
                    break;
            }

            if (settings != null)
            {
                if (!string.IsNullOrWhiteSpace(settings.CustomTextPrimaryHex))
                {
                    SolidColorBrush customPrim = TrySolid(settings.CustomTextPrimaryHex, 255);
                    if (customPrim != null) pal.TextPrimary = customPrim;
                }
                if (!string.IsNullOrWhiteSpace(settings.CustomTextMutedHex))
                {
                    SolidColorBrush customMuted = TrySolid(settings.CustomTextMutedHex, 255);
                    if (customMuted != null) pal.TextMuted = customMuted;
                }
                if (!string.IsNullOrWhiteSpace(settings.CustomAccentHex))
                {
                    SolidColorBrush customAccent = TrySolid(settings.CustomAccentHex, 255);
                    if (customAccent != null)
                    {
                        pal.AccentBrush = customAccent;
                        SolidColorBrush soft = TrySolid(settings.CustomAccentHex, 70);
                        if (soft != null) pal.AccentSoftBrush = soft;
                    }
                }
            }
            return pal;
        }

        private static SolidColorBrush TrySolid(string hex, byte alpha)
        {
            try
            {
                string h = hex.Trim();
                if (!h.StartsWith("#")) h = "#" + h;
                return Solid(h, alpha);
            }
            catch
            {
                return null;
            }
        }

        private static SolidColorBrush Solid(string hex, byte alpha)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            c.A = alpha;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    public static class UiFactory
    {
        public static Border CreateCard(ThemePalette p, Thickness padding, Thickness margin)
        {
            return new Border
            {
                Background = p.CardBg,
                BorderBrush = p.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = padding,
                Margin = margin
            };
        }

        public static Button CreatePillButton(string text, ThemePalette p, bool primary)
        {
            var btn = new Button
            {
                Content = text,
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 13,
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = primary ? Brushes.White : p.TextPrimary,
                Background = primary ? p.AccentBrush : p.CardAltBg,
                BorderBrush = primary ? p.AccentBrush : p.BorderBrush,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Resources[typeof(Border)] = CreateRoundedStyle();
            return btn;
        }

        private static Style CreateRoundedStyle()
        {
            var st = new Style(typeof(Border));
            st.Setters.Add(new Setter(Border.CornerRadiusProperty, new CornerRadius(8)));
            return st;
        }

        public static TextBlock CreateSectionTitle(string text, ThemePalette p)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = p.TextPrimary,
                Margin = new Thickness(0, 0, 0, 10)
            };
        }

        public static string PromptInput(Window owner, string title, string prompt, string defaultVal)
        {
            var dlg = new Window
            {
                Title = title,
                Width = 360,
                Height = 165,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                Background = new SolidColorBrush(Color.FromRgb(25, 33, 51)),
                Foreground = Brushes.White
            };

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 8), Foreground = Brushes.White });
            var tb = new TextBox
            {
                Text = defaultVal ?? "",
                Padding = new Thickness(6),
                Margin = new Thickness(0, 0, 0, 14),
                FontSize = 13
            };
            root.Children.Add(tb);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = new Button { Content = "取消", Width = 76, Height = 30, Margin = new Thickness(0, 0, 8, 0) };
            var okBtn = new Button { Content = "确定", Width = 76, Height = 30, IsDefault = true };

            string result = null;
            cancelBtn.Click += delegate { dlg.DialogResult = false; dlg.Close(); };
            okBtn.Click += delegate { result = tb.Text; dlg.DialogResult = true; dlg.Close(); };

            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(okBtn);
            root.Children.Add(btnRow);

            dlg.Content = root;
            tb.Focus();
            tb.SelectAll();
            return dlg.ShowDialog() == true ? result : null;
        }
    }
}
