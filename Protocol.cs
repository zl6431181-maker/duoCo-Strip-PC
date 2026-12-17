using System;
using System.Collections.Generic;
using System.Text;

namespace DuoCoStripPC
{
    public static class DuoCoProtocol
    {
        public static readonly List<EffectModeInfo> AllModes = new List<EffectModeInfo>
        {
            new EffectModeInfo(0x80, "静态红色", "Static Red", "静态模式", "#FF2A2A"),
            new EffectModeInfo(0x81, "静态蓝色", "Static Blue", "静态模式", "#2979FF"),
            new EffectModeInfo(0x82, "静态绿色", "Static Green", "静态模式", "#00E676"),
            new EffectModeInfo(0x83, "静态青色", "Static Cyan", "静态模式", "#00E5FF"),
            new EffectModeInfo(0x84, "静态黄色", "Static Yellow", "静态模式", "#FFEA00"),
            new EffectModeInfo(0x85, "静态紫色", "Static Purple", "静态模式", "#D500F9"),
            new EffectModeInfo(0x86, "静态白色", "Static White", "静态模式", "#FFFFFF"),

            new EffectModeInfo(0x87, "三色跳变", "Three Color Jumping", "跳变模式", "#FF5252"),
            new EffectModeInfo(0x88, "七色跳变", "Seven Color Jumping", "跳变模式", "#FFAB40"),

            new EffectModeInfo(0x89, "三色渐变", "Three Color Cross Fade", "渐变模式", "#448AFF"),
            new EffectModeInfo(0x8A, "七色渐变", "Seven Color Cross Fade", "渐变模式", "#69F0AE"),
            new EffectModeInfo(0x8B, "红色渐变", "Red Gradual Change", "渐变模式", "#FF4081"),
            new EffectModeInfo(0x8C, "绿色渐变", "Green Gradual Change", "渐变模式", "#00C853"),
            new EffectModeInfo(0x8D, "蓝色渐变", "Blue Gradual Change", "渐变模式", "#3D5AFE"),
            new EffectModeInfo(0x8E, "黄色渐变", "Yellow Gradual Change", "渐变模式", "#FFD600"),
            new EffectModeInfo(0x8F, "青色渐变", "Cyan Gradual Change", "渐变模式", "#18FFFF"),
            new EffectModeInfo(0x90, "紫色渐变", "Purple Gradual Change", "渐变模式", "#AA00FF"),
            new EffectModeInfo(0x91, "白色渐变", "White Gradual Change", "渐变模式", "#E0E0E0"),
            new EffectModeInfo(0x92, "红绿渐变", "Red Green Cross Fade", "渐变模式", "#AEEA00"),
            new EffectModeInfo(0x93, "红蓝渐变", "Red Blue Cross Fade", "渐变模式", "#E040FB"),
            new EffectModeInfo(0x94, "绿蓝渐变", "Green Blue Cross Fade", "渐变模式", "#00BFA5"),

            new EffectModeInfo(0x95, "七色频闪", "Seven Color Strobe", "频闪模式", "#FF6D00"),
            new EffectModeInfo(0x96, "红色频闪", "Red Strobe Flash", "频闪模式", "#FF1744"),
            new EffectModeInfo(0x97, "绿色频闪", "Green Strobe Flash", "频闪模式", "#00E676"),
            new EffectModeInfo(0x98, "蓝色频闪", "Blue Strobe Flash", "频闪模式", "#2979FF"),
            new EffectModeInfo(0x99, "黄色频闪", "Yellow Strobe Flash", "频闪模式", "#FFEA00"),
            new EffectModeInfo(0x9A, "青色频闪", "Cyan Strobe Flash", "频闪模式", "#00E5FF"),
            new EffectModeInfo(0x9B, "紫色频闪", "Purple Strobe Flash", "频闪模式", "#D500F9"),
            new EffectModeInfo(0x9C, "白色频闪", "White Strobe Flash", "频闪模式", "#F5F5F5")
        };

        public static byte[] BuildPower(bool on, ProtocolVariant variant)
        {
            if (variant == ProtocolVariant.LegacyPrefix00)
            {
                return on
                    ? new byte[] { 0x7e, 0x00, 0x04, 0xf0, 0x00, 0x01, 0xff, 0x00, 0xef }
                    : new byte[] { 0x7e, 0x00, 0x04, 0x00, 0x00, 0x00, 0xff, 0x00, 0xef };
            }
            return on
                ? new byte[] { 0x7e, 0x04, 0x04, 0xf0, 0x00, 0x01, 0xff, 0x00, 0xef }
                : new byte[] { 0x7e, 0x04, 0x04, 0x00, 0x00, 0x00, 0xff, 0x00, 0xef };
        }

        public static void ApplyPinRemap(byte r, byte g, byte b, PinSequence seq, out byte o1, out byte o2, out byte o3)
        {
            switch (seq)
            {
                case PinSequence.RBG: o1 = r; o2 = b; o3 = g; break;
                case PinSequence.GRB: o1 = g; o2 = r; o3 = b; break;
                case PinSequence.GBR: o1 = g; o2 = b; o3 = r; break;
                case PinSequence.BRG: o1 = b; o2 = r; o3 = g; break;
                case PinSequence.BGR: o1 = b; o2 = g; o3 = r; break;
                default: o1 = r; o2 = g; o3 = b; break;
            }
        }

        public static byte[] BuildColorRgb(byte r, byte g, byte b, PinSequence seq, bool softwareRemap, ProtocolVariant variant)
        {
            byte c1 = r, c2 = g, c3 = b;
            if (softwareRemap)
            {
                ApplyPinRemap(r, g, b, seq, out c1, out c2, out c3);
            }
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x07;
            byte b7 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x10;
            return new byte[] { 0x7e, b1, 0x05, 0x03, c1, c2, c3, b7, 0xef };
        }

        public static byte[] BuildColorTemp(int warmPercent, ProtocolVariant variant)
        {
            int warm = Clamp(warmPercent, 0, 100);
            int cold = 100 - warm;
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x07;
            return new byte[] { 0x7e, b1, 0x05, 0x02, (byte)warm, (byte)cold, 0x00, 0x00, 0xef };
        }

        public static byte[] BuildColdWhite(int levelPercent, ProtocolVariant variant)
        {
            int lvl = Clamp(levelPercent, 0, 100);
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x07;
            return new byte[] { 0x7e, b1, 0x05, 0x01, (byte)lvl, 0x00, 0x00, 0x00, 0xef };
        }

        public static byte[] BuildBrightness(int percent, ProtocolVariant variant)
        {
            int pct = Clamp(percent, 0, 100);
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x04;
            return new byte[] { 0x7e, b1, 0x01, (byte)pct, 0x01, 0xff, 0xff, 0x00, 0xef };
        }

        public static byte[] BuildEffectMode(byte modeCode, ProtocolVariant variant)
        {
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x07;
            return new byte[] { 0x7e, b1, 0x03, modeCode, 0x03, 0xff, 0xff, 0x00, 0xef };
        }

        public static byte[] BuildSpeed(int percent, ProtocolVariant variant)
        {
            int pct = Clamp(percent, 0, 100);
            byte b1 = (variant == ProtocolVariant.LegacyPrefix00) ? (byte)0x00 : (byte)0x07;
            return new byte[] { 0x7e, b1, 0x02, (byte)pct, 0xff, 0xff, 0xff, 0x00, 0xef };
        }

        public static byte[] BuildPinSequence(PinSequence seq)
        {
            byte c1 = 1, c2 = 2, c3 = 3;
            switch (seq)
            {
                case PinSequence.RGB: c1 = 1; c2 = 2; c3 = 3; break;
                case PinSequence.RBG: c1 = 1; c2 = 3; c3 = 2; break;
                case PinSequence.GRB: c1 = 2; c2 = 1; c3 = 3; break;
                case PinSequence.GBR: c1 = 2; c2 = 3; c3 = 1; break;
                case PinSequence.BRG: c1 = 3; c2 = 1; c3 = 2; break;
                case PinSequence.BGR: c1 = 3; c2 = 2; c3 = 1; break;
            }
            return new byte[] { 0x7e, 0x06, 0x81, c1, c2, c3, 0x00, 0x00, 0xef };
        }

        public static byte[] BuildTimeSync(DateTime now)
        {
            // Day of week: Mon=1 .. Sun=7
            int dow = (int)now.DayOfWeek;
            if (dow == 0) dow = 7;
            return new byte[]
            {
                0x7e, 0x07, 0x83,
                (byte)now.Hour,
                (byte)now.Minute,
                (byte)now.Second,
                (byte)dow,
                0xff, 0xef
            };
        }

        public static byte[] BuildHardwareSchedule(ScheduleItem item)
        {
            // 7e 08 82 [HH] [MM] [SS] [type/enabled: 0x00=on,0x01=off + 0x80 enabled] [weekMask] ef
            byte actionByte = item.IsTurnOn ? (byte)0x00 : (byte)0x01;
            if (item.Enabled) actionByte |= 0x80;
            return new byte[]
            {
                0x7e, 0x08, 0x82,
                (byte)Clamp(item.Hour, 0, 23),
                (byte)Clamp(item.Minute, 0, 59),
                0x00,
                actionByte,
                (byte)(item.WeekMask & 0x7F),
                0xef
            };
        }

        public static string ToHex(byte[] data)
        {
            if (data == null) return string.Empty;
            var sb = new StringBuilder(data.Length * 3);
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[i].ToString("X2"));
            }
            return sb.ToString();
        }

        public static byte[] ParseHex(string hexText)
        {
            if (string.IsNullOrWhiteSpace(hexText)) return null;
            string cleaned = hexText.Replace(",", " ").Replace("0x", "").Replace("0X", "");
            string[] parts = cleaned.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            byte[] buf = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                buf[i] = Convert.ToByte(parts[i], 16);
            }
            return buf;
        }

        private static int Clamp(int val, int min, int max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }
    }
}
