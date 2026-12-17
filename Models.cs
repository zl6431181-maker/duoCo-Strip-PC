using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace DuoCoStripPC
{
    public enum PinSequence
    {
        RGB = 0,
        RBG = 1,
        GRB = 2,
        GBR = 3,
        BRG = 4,
        BGR = 5
    }

    public enum ProtocolVariant
    {
        StandardElkBledom = 0,
        MelkHandshake = 1,
        LegacyPrefix00 = 2
    }

    public enum RhythmStyle
    {
        Dynamic = 0,
        Classic = 1,
        Disco = 2,
        Soft = 3,
        BassPunch = 4,
        RgbPrism = 5,
        EnergyBreath = 6,
        DualColorJump = 7,
        TrebleSparkle = 8,
        RainbowWave = 9,
        AutoHardwareMode = 10
    }

    public enum MusicColorPalette
    {
        FullRainbow = 0,
        CyberBluePurple = 1,
        FlameRedOrange = 2,
        AuroraGreenCyan = 3,
        PoliceRedBlue = 4,
        WarmCoolWhite = 5
    }

    public enum PlayRepeatMode
    {
        ListLoop = 0,
        SingleLoop = 1,
        Shuffle = 2
    }

    public enum ThemeSkin
    {
        MidnightNeon = 0,
        CyberPurple = 1,
        ClassicDark = 2,
        CleanLight = 3
    }

    public class EffectModeInfo
    {
        public byte Code { get; set; }
        public string NameZh { get; set; }
        public string NameEn { get; set; }
        public string CategoryZh { get; set; }
        public string PreviewHex { get; set; }

        public EffectModeInfo(byte code, string nameZh, string nameEn, string categoryZh, string previewHex)
        {
            Code = code;
            NameZh = nameZh;
            NameEn = nameEn;
            CategoryZh = categoryZh;
            PreviewHex = previewHex;
        }
    }

    [DataContract]
    public class SavedDevice
    {
        [DataMember] public ulong Address { get; set; }
        [DataMember] public string MacText { get; set; }
        [DataMember] public string OriginalName { get; set; }
        [DataMember] public string CustomName { get; set; }
        [DataMember] public string GroupName { get; set; }
        [DataMember] public bool AutoConnect { get; set; }
        [DataMember] public PinSequence PinOrder { get; set; }
    }

    [DataContract]
    public class ScheduleItem
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public bool IsTurnOn { get; set; }
        [DataMember] public int Hour { get; set; }
        [DataMember] public int Minute { get; set; }
        [DataMember] public bool Enabled { get; set; }
        /// <summary>Bitmask: bit 0=Mon .. bit 6=Sun; 0 = once/every day</summary>
        [DataMember] public int WeekMask { get; set; }
        [DataMember] public string LastTriggeredDate { get; set; }

        public ScheduleItem()
        {
            Id = Guid.NewGuid().ToString("N");
            WeekMask = 0x7F; // Every day by default
        }
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember] public List<SavedDevice> SavedDevices { get; set; }
        [DataMember] public List<string> Groups { get; set; }
        [DataMember] public string ActiveGroup { get; set; }
        [DataMember] public List<ScheduleItem> Schedules { get; set; }
        [DataMember] public List<string> CustomMusicPaths { get; set; }
        [DataMember] public PinSequence GlobalPinSequence { get; set; }
        [DataMember] public bool SoftwarePinRemap { get; set; }
        [DataMember] public bool MirrorColorWheel { get; set; }
        [DataMember] public bool RgbSimulateCct { get; set; }
        [DataMember] public int ConfigSchemaVersion { get; set; }
        [DataMember] public bool UseWallpaper { get; set; }
        [DataMember] public string CustomWallpaperPath { get; set; }
        [DataMember] public int WallpaperDimPercent { get; set; }
        [DataMember] public int CardOpacityPercent { get; set; }
        [DataMember] public string CustomFontFamily { get; set; }
        [DataMember] public int FontSizeOffset { get; set; }
        [DataMember] public string CustomTextPrimaryHex { get; set; }
        [DataMember] public string CustomTextMutedHex { get; set; }
        [DataMember] public string CustomAccentHex { get; set; }
        [DataMember] public bool EnableSplashIntro { get; set; }
        [DataMember] public ProtocolVariant ProtocolMode { get; set; }
        [DataMember] public string ServiceUuid { get; set; }
        [DataMember] public string WriteCharUuid { get; set; }
        [DataMember] public bool AutoConnectOnStart { get; set; }
        [DataMember] public bool FilterKnownNamesOnly { get; set; }
        [DataMember] public bool ShakeEnabled { get; set; }
        [DataMember] public bool MinimizeToTray { get; set; }
        [DataMember] public bool EnglishUi { get; set; }
        [DataMember] public ThemeSkin Skin { get; set; }
        [DataMember] public int Brightness { get; set; }
        [DataMember] public int Speed { get; set; }
        [DataMember] public int MicSensitivity { get; set; }
        [DataMember] public bool MusicOffOnSilence { get; set; }
        [DataMember] public int MusicMaxBrightness { get; set; }
        [DataMember] public int MusicBeatThreshold { get; set; }
        [DataMember] public int MusicDecaySpeed { get; set; }
        [DataMember] public bool MusicAutoCycleModes { get; set; }
        [DataMember] public MusicColorPalette MusicPalette { get; set; }
        [DataMember] public RhythmStyle MusicStyle { get; set; }
        [DataMember] public byte LastR { get; set; }
        [DataMember] public byte LastG { get; set; }
        [DataMember] public byte LastB { get; set; }
        [DataMember] public List<string> MemoryColors { get; set; }

        public AppSettings()
        {
            SavedDevices = new List<SavedDevice>();
            Groups = new List<string> { "默认分组" };
            ActiveGroup = "全部设备";
            Schedules = new List<ScheduleItem>
            {
                new ScheduleItem { IsTurnOn = true, Hour = 19, Minute = 0, Enabled = false, WeekMask = 0x7F },
                new ScheduleItem { IsTurnOn = false, Hour = 23, Minute = 30, Enabled = false, WeekMask = 0x7F }
            };
            CustomMusicPaths = new List<string>();
            GlobalPinSequence = PinSequence.RGB;
            SoftwarePinRemap = true;
            MirrorColorWheel = false;
            RgbSimulateCct = true;
            ConfigSchemaVersion = 3;
            UseWallpaper = true;
            CustomWallpaperPath = string.Empty;
            WallpaperDimPercent = 42;
            CardOpacityPercent = 82;
            CustomFontFamily = "Microsoft YaHei UI";
            FontSizeOffset = 0;
            CustomTextPrimaryHex = string.Empty;
            CustomTextMutedHex = string.Empty;
            CustomAccentHex = string.Empty;
            EnableSplashIntro = true;
            ProtocolMode = ProtocolVariant.StandardElkBledom;
            ServiceUuid = "0000fff0-0000-1000-8000-00805f9b34fb";
            WriteCharUuid = "0000fff3-0000-1000-8000-00805f9b34fb";
            AutoConnectOnStart = true;
            FilterKnownNamesOnly = false;
            ShakeEnabled = true;
            MinimizeToTray = true;
            EnglishUi = false;
            Skin = ThemeSkin.MidnightNeon;
            Brightness = 100;
            Speed = 60;
            MicSensitivity = 70;
            MusicOffOnSilence = false;
            MusicMaxBrightness = 100;
            MusicBeatThreshold = 50;
            MusicDecaySpeed = 65;
            MusicAutoCycleModes = false;
            MusicPalette = MusicColorPalette.FullRainbow;
            MusicStyle = RhythmStyle.Dynamic;
            LastR = 255;
            LastG = 64;
            LastB = 180;
            MemoryColors = CreateEmptyMemoryColors();
        }

        private static List<string> CreateEmptyMemoryColors()
        {
            var list = new List<string>(10);
            for (int i = 0; i < 10; i++) list.Add(string.Empty);
            return list;
        }

        public static string GetConfigPath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "duoCoStripPC");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.json");
        }

        public static AppSettings Load()
        {
            try
            {
                string path = GetConfigPath();
                if (!File.Exists(path)) return new AppSettings();
                using (var fs = File.OpenRead(path))
                {
                    var ser = new DataContractJsonSerializer(typeof(AppSettings));
                    var obj = ser.ReadObject(fs) as AppSettings;
                    if (obj == null) return new AppSettings();
                    if (obj.SavedDevices == null) obj.SavedDevices = new List<SavedDevice>();
                    if (obj.Groups == null || obj.Groups.Count == 0) obj.Groups = new List<string> { "默认分组" };
                    if (obj.Schedules == null) obj.Schedules = new List<ScheduleItem>();
                    if (obj.CustomMusicPaths == null) obj.CustomMusicPaths = new List<string>();
                    if (string.IsNullOrEmpty(obj.ServiceUuid)) obj.ServiceUuid = "0000fff0-0000-1000-8000-00805f9b34fb";
                    if (string.IsNullOrEmpty(obj.WriteCharUuid)) obj.WriteCharUuid = "0000fff3-0000-1000-8000-00805f9b34fb";
                    if (string.IsNullOrEmpty(obj.ActiveGroup)) obj.ActiveGroup = "全部设备";
                    if (obj.MusicMaxBrightness <= 0) obj.MusicMaxBrightness = 100;
                    if (obj.MusicBeatThreshold <= 0) obj.MusicBeatThreshold = 50;
                    if (obj.MusicDecaySpeed <= 0) obj.MusicDecaySpeed = 65;
                    if (obj.MemoryColors == null) obj.MemoryColors = CreateEmptyMemoryColors();
                    while (obj.MemoryColors.Count < 10) obj.MemoryColors.Add(string.Empty);
                    if (obj.MemoryColors.Count > 10) obj.MemoryColors.RemoveRange(10, obj.MemoryColors.Count - 10);
                    if (obj.ConfigSchemaVersion < 2)
                    {
                        obj.ConfigSchemaVersion = 2;
                        obj.UseWallpaper = true;
                        obj.WallpaperDimPercent = 42;
                        obj.CardOpacityPercent = 82;
                    }
                    if (obj.ConfigSchemaVersion < 3)
                    {
                        obj.ConfigSchemaVersion = 3;
                        obj.EnableSplashIntro = true;
                    }
                    if (obj.CardOpacityPercent <= 0) obj.CardOpacityPercent = 82;
                    if (obj.CustomWallpaperPath == null) obj.CustomWallpaperPath = string.Empty;
                    if (string.IsNullOrEmpty(obj.CustomFontFamily)) obj.CustomFontFamily = "Microsoft YaHei UI";
                    if (obj.CustomTextPrimaryHex == null) obj.CustomTextPrimaryHex = string.Empty;
                    if (obj.CustomTextMutedHex == null) obj.CustomTextMutedHex = string.Empty;
                    if (obj.CustomAccentHex == null) obj.CustomAccentHex = string.Empty;
                    return obj;
                }
            }
            catch
            {
                return new AppSettings();
            }
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                using (var ms = new MemoryStream())
                {
                    var ser = new DataContractJsonSerializer(typeof(AppSettings));
                    ser.WriteObject(ms, this);
                    File.WriteAllBytes(path, ms.ToArray());
                }
            }
            catch
            {
                // Ignore transient disk write failures
            }
        }
    }
}
