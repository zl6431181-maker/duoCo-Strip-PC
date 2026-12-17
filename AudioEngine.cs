using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

namespace DuoCoStripPC
{
    public class MusicTrack
    {
        public string Title { get; set; }
        public string FilePath { get; set; }
        public bool IsBuiltIn { get; set; }
    }

    public class AudioFrameMetrics
    {
        public double Overall { get; set; }
        public double Bass { get; set; }
        public double Mid { get; set; }
        public double Treble { get; set; }
        public bool IsBeat { get; set; }
        public double[] SpectrumBars { get; set; }

        public AudioFrameMetrics()
        {
            SpectrumBars = new double[12];
        }
    }

    #region Windows Core Audio & WASAPI Loopback COM Interop
    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr p;
        public int p2;
    }

    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        int GetCount(out int cProps);
        int GetAt(int iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT propvar);
        int Commit();
    }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        int RegisterEndpointNotificationCallback(IntPtr pClient);
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint NumFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    internal static class CoreAudioHelper
    {
        public static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        public static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        public static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00aa00389b71");
        public static readonly Guid KSDATAFORMAT_SUBTYPE_PCM = new Guid("00000001-0000-0010-8000-00aa00389b71");

        [DllImport("ole32.dll")]
        public static extern int PropVariantClear(ref PROPVARIANT pvar);

        public static string GetDeviceFriendlyName(IMMDevice device)
        {
            if (device == null) return "未知音频设备";
            IPropertyStore props = null;
            try
            {
                if (device.OpenPropertyStore(0, out props) == 0 && props != null)
                {
                    var key = new PROPERTYKEY
                    {
                        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                        pid = 14
                    };
                    PROPVARIANT pv;
                    if (props.GetValue(ref key, out pv) == 0)
                    {
                        string name = (pv.vt == 31 && pv.p != IntPtr.Zero) ? Marshal.PtrToStringUni(pv.p) : null;
                        PropVariantClear(ref pv);
                        if (!string.IsNullOrWhiteSpace(name)) return name;
                    }
                }
            }
            catch { }
            finally
            {
                if (props != null) Marshal.ReleaseComObject(props);
            }
            return "默认系统输出设备";
        }
    }
    #endregion

    public class AudioEngine : IDisposable
    {
        private readonly MediaPlayer _player = new MediaPlayer();
        private readonly List<MusicTrack> _tracks = new List<MusicTrack>();
        private readonly DispatcherTimer _tickTimer = new DispatcherTimer();
        private readonly Random _rng = new Random();
        private readonly AppSettings _settings;

        private Thread _loopbackThread;
        private volatile bool _stopLoopback;
        private volatile bool _restartLoopbackRequested;
        private string _renderDeviceName = "正在检测系统播放设备...";

        // Thread-safe shared audio metrics from WASAPI loopback
        private readonly object _metricsLock = new object();
        private double _capBass;
        private double _capMid;
        private double _capTreble;
        private double _capOverall;
        private bool _capBeatFlag;
        private readonly double[] _capBars = new double[12];
        private DateTime _lastLoopbackPacketTime = DateTime.MinValue;
        private bool _loopbackHealthy;

        private int _currentIndex = -1;
        private bool _isPlaying;
        private bool _isMusicSyncActive;
        private double _smoothedOutputBri;
        private double _hue = 0;
        private int _beatHoldTicks = 0;
        private int _classicIndex = 0;
        private int _dualToggle = 0;
        private int _autoCycleBeatCount = 0;
        private double _hwEnergyAvg = 0;
        private int _hwBeatWindowCount = 0;
        private DateTime _lastHwSwitchTime = DateTime.MinValue;
        private byte _lastHwModeSent = 0;

        private static readonly RhythmStyle[] AutoCyclePool = new[]
        {
            RhythmStyle.Dynamic,
            RhythmStyle.BassPunch,
            RhythmStyle.RgbPrism,
            RhythmStyle.DualColorJump,
            RhythmStyle.Disco,
            RhythmStyle.TrebleSparkle,
            RhythmStyle.RainbowWave
        };

        private static readonly byte[][] ClassicBeatPalette = new[]
        {
            new byte[] { 255, 20, 40 },
            new byte[] { 20, 255, 90 },
            new byte[] { 30, 110, 255 },
            new byte[] { 255, 220, 0 },
            new byte[] { 0, 240, 255 },
            new byte[] { 210, 20, 255 },
            new byte[] { 255, 95, 10 }
        };

        public PlayRepeatMode RepeatMode { get; set; }
        public RhythmStyle MusicStyle { get; set; }
        public int Sensitivity { get; set; }
        public MusicColorPalette ColorPalette { get; set; }

        public bool IsPlaying { get { return _isPlaying; } }
        public bool IsMusicSyncActive { get { return _isMusicSyncActive; } set { _isMusicSyncActive = value; } }
        public int CurrentIndex { get { return _currentIndex; } }
        public IList<MusicTrack> Tracks { get { return _tracks; } }
        public string RenderDeviceName { get { return _renderDeviceName; } }
        public bool LoopbackHealthy { get { return _loopbackHealthy; } }

        public event Action<int> TrackChanged;
        public event Action<bool> PlayStateChanged;
        public event Action<TimeSpan, TimeSpan> ProgressUpdated;
        public event Action<AudioFrameMetrics> SpectrumUpdated;
        public event Action<double, byte, byte, byte> RhythmSampled;
        public event Action<byte, int> HardwareModeTriggered;
        public event Action<RhythmStyle> AutoModeSwitched;
        public event Action<string> AudioDeviceChanged;

        public AudioEngine(AppSettings settings)
        {
            _settings = settings;
            Sensitivity = settings != null ? settings.MicSensitivity : 70;
            RepeatMode = PlayRepeatMode.ListLoop;
            MusicStyle = settings != null ? settings.MusicStyle : RhythmStyle.Dynamic;
            ColorPalette = settings != null ? settings.MusicPalette : MusicColorPalette.FullRainbow;

            _player.MediaEnded += OnMediaEnded;
            _player.MediaOpened += OnMediaOpened;

            ExtractBuiltInMusic();
            LoadCustomMusic(settings != null ? settings.CustomMusicPaths : null);

            StartWasapiLoopback();

            _tickTimer.Interval = TimeSpan.FromMilliseconds(40); // 25Hz fluid visual & BLE tick
            _tickTimer.Tick += OnTick;
            _tickTimer.Start();
        }

        private void StartWasapiLoopback()
        {
            _stopLoopback = false;
            _loopbackThread = new Thread(WasapiLoopbackWorker)
            {
                IsBackground = true,
                Name = "WasapiLoopbackAudioThread"
            };
            _loopbackThread.Start();
        }

        public void RefreshAudioEndpoints()
        {
            _restartLoopbackRequested = true;
        }

        public static bool ProbeWasapiLoopbackAvailable(out string deviceName)
        {
            deviceName = string.Empty;
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object audioClientObj = null;
            IntPtr formatPtr = IntPtr.Zero;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null)
                    return false;
                deviceName = CoreAudioHelper.GetDeviceFriendlyName(device);
                Guid iidClient = CoreAudioHelper.IID_IAudioClient;
                if (device.Activate(ref iidClient, 23, IntPtr.Zero, out audioClientObj) != 0 || audioClientObj == null)
                    return false;
                var client = (IAudioClient)audioClientObj;
                if (client.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                    return false;
                int hr = client.Initialize(0, 0x00020000, 400000, 0, formatPtr, IntPtr.Zero);
                return hr == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                if (audioClientObj != null) Marshal.ReleaseComObject(audioClientObj);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        private void WasapiLoopbackWorker()
        {
            // Run as MTA for Core Audio COM
            while (!_stopLoopback)
            {
                IMMDeviceEnumerator enumerator = null;
                IMMDevice device = null;
                IAudioClient audioClient = null;
                IAudioCaptureClient captureClient = null;
                IntPtr formatPtr = IntPtr.Zero;

                try
                {
                    _restartLoopbackRequested = false;
                    enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                    if (enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device) != 0 || device == null)
                    {
                        SetAudioDeviceStatus("未找到默认音频输出设备", false);
                        Thread.Sleep(1000);
                        continue;
                    }

                    string devName = CoreAudioHelper.GetDeviceFriendlyName(device);
                    Guid iidClient = CoreAudioHelper.IID_IAudioClient;
                    object clientObj;
                    if (device.Activate(ref iidClient, 23, IntPtr.Zero, out clientObj) != 0 || clientObj == null)
                    {
                        SetAudioDeviceStatus("无法激活系统音频输出监听", false);
                        Thread.Sleep(1000);
                        continue;
                    }

                    audioClient = (IAudioClient)clientObj;
                    if (audioClient.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                    {
                        SetAudioDeviceStatus("无法获取音频混音格式", false);
                        Thread.Sleep(1000);
                        continue;
                    }

                    ushort wFormatTag = (ushort)Marshal.ReadInt16(formatPtr, 0);
                    ushort channels = (ushort)Marshal.ReadInt16(formatPtr, 2);
                    uint sampleRate = (uint)Marshal.ReadInt32(formatPtr, 4);
                    ushort blockAlign = (ushort)Marshal.ReadInt16(formatPtr, 12);
                    ushort bitsPerSample = (ushort)Marshal.ReadInt16(formatPtr, 14);
                    bool isFloat = (wFormatTag == 3);

                    if (wFormatTag == 0xFFFE && bitsPerSample >= 16)
                    {
                        byte[] guidBytes = new byte[16];
                        Marshal.Copy(IntPtr.Add(formatPtr, 24), guidBytes, 0, 16);
                        Guid subFormat = new Guid(guidBytes);
                        isFloat = (subFormat == CoreAudioHelper.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                    }

                    // Initialize shared-mode loopback (AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000)
                    int hrInit = audioClient.Initialize(0, 0x00020000, 400000, 0, formatPtr, IntPtr.Zero);
                    Marshal.FreeCoTaskMem(formatPtr);
                    formatPtr = IntPtr.Zero;

                    if (hrInit != 0)
                    {
                        SetAudioDeviceStatus("WASAPI Loopback 初始化失败 (0x" + hrInit.ToString("X8") + ")", false);
                        Thread.Sleep(1200);
                        continue;
                    }

                    Guid iidCapture = CoreAudioHelper.IID_IAudioCaptureClient;
                    object capObj;
                    if (audioClient.GetService(ref iidCapture, out capObj) != 0 || capObj == null)
                    {
                        SetAudioDeviceStatus("无法获取音频捕获服务", false);
                        Thread.Sleep(1000);
                        continue;
                    }

                    captureClient = (IAudioCaptureClient)capObj;
                    audioClient.Start();
                    SetAudioDeviceStatus(devName, true);

                    // 3-band filter state + AGC + beat detector state
                    double lpState = 0;
                    double hpPrevIn = 0, hpState = 0;
                    double alphaLow = Math.Min(0.5, 2.0 * Math.PI * 180.0 / Math.Max(8000.0, sampleRate));
                    double alphaHigh = Math.Exp(-2.0 * Math.PI * 2400.0 / Math.Max(8000.0, sampleRate));

                    double agcPeak = 0.05;
                    double avgBass = 0.01;
                    long lastBeatTicks = 0;
                    double[] bandSmooth = new double[12];
                    double[] goertzelFreqs = new double[] { 60, 110, 180, 300, 480, 750, 1150, 1750, 2600, 4000, 6200, 9500 };

                    float[] monoWindow = new float[512];
                    int monoPos = 0;

                    while (!_stopLoopback && !_restartLoopbackRequested)
                    {
                        uint nextFrames;
                        int hrNext = captureClient.GetNextPacketSize(out nextFrames);
                        if (hrNext != 0)
                        {
                            // Device invalidated (e.g., user plugged/unplugged headphones)
                            break;
                        }

                        if (nextFrames == 0)
                        {
                            // Decay levels smoothly when silent
                            if ((DateTime.UtcNow - _lastLoopbackPacketTime).TotalMilliseconds > 80)
                            {
                                lock (_metricsLock)
                                {
                                    _capOverall *= 0.72;
                                    _capBass *= 0.72;
                                    _capMid *= 0.72;
                                    _capTreble *= 0.72;
                                    for (int i = 0; i < 12; i++) _capBars[i] *= 0.72;
                                }
                            }
                            Thread.Sleep(12);
                            continue;
                        }

                        double sumSqTotal = 0, sumSqBass = 0, sumSqMid = 0, sumSqTreble = 0;
                        int sampleCount = 0;

                        while (nextFrames > 0 && !_stopLoopback && !_restartLoopbackRequested)
                        {
                            IntPtr dataPtr;
                            uint framesRead, flags;
                            ulong devPos, qpcPos;
                            int hrBuf = captureClient.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos);
                            if (hrBuf != 0) break;

                            try
                            {
                                bool silent = (flags & 0x2) != 0 || dataPtr == IntPtr.Zero;
                                if (!silent && framesRead > 0 && channels > 0)
                                {
                                    _lastLoopbackPacketTime = DateTime.UtcNow;
                                    int step = Math.Max(1, (int)(framesRead / 256)); // Keep CPU ultra-low
                                    for (uint f = 0; f < framesRead; f++)
                                    {
                                        float sample = 0f;
                                        int frameOffset = (int)f * blockAlign;
                                        if (isFloat && bitsPerSample == 32)
                                        {
                                            for (int ch = 0; ch < Math.Min((int)channels, 2); ch++)
                                            {
                                                int bits = Marshal.ReadInt32(dataPtr, frameOffset + ch * 4);
                                                sample += BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
                                            }
                                            sample /= Math.Min((int)channels, 2);
                                        }
                                        else if (!isFloat && bitsPerSample == 16)
                                        {
                                            for (int ch = 0; ch < Math.Min((int)channels, 2); ch++)
                                            {
                                                short pcm = Marshal.ReadInt16(dataPtr, frameOffset + ch * 2);
                                                sample += pcm / 32768.0f;
                                            }
                                            sample /= Math.Min((int)channels, 2);
                                        }

                                        if (f % (uint)step == 0)
                                        {
                                            monoWindow[monoPos] = sample;
                                            monoPos = (monoPos + 1) % monoWindow.Length;
                                        }

                                        lpState += alphaLow * (sample - lpState);
                                        hpState = alphaHigh * (hpState + sample - hpPrevIn);
                                        hpPrevIn = sample;
                                        double midVal = sample - lpState - hpState;

                                        sumSqTotal += sample * sample;
                                        sumSqBass += lpState * lpState;
                                        sumSqMid += midVal * midVal;
                                        sumSqTreble += hpState * hpState;
                                        sampleCount++;
                                    }
                                }
                            }
                            finally
                            {
                                captureClient.ReleaseBuffer(framesRead);
                            }

                            if (captureClient.GetNextPacketSize(out nextFrames) != 0)
                            {
                                nextFrames = 0;
                                break;
                            }
                        }

                        if (sampleCount > 0)
                        {
                            double rmsTotal = Math.Sqrt(sumSqTotal / sampleCount);
                            double rmsBass = Math.Sqrt(sumSqBass / sampleCount);
                            double rmsMid = Math.Sqrt(sumSqMid / sampleCount);
                            double rmsTreble = Math.Sqrt(sumSqTreble / sampleCount);

                            // AGC: track dynamic peak with slow decay so low Windows volume still dances nicely
                            agcPeak = Math.Max(0.015, Math.Max(rmsTotal * 1.15, agcPeak * 0.994));

                            double sensGain = 0.5 + (Sensitivity / 100.0) * 1.8;
                            double normTotal = Math.Min(1.0, (rmsTotal / agcPeak) * sensGain);
                            double normBass = Math.Min(1.0, (rmsBass / agcPeak) * sensGain * 1.35);
                            double normMid = Math.Min(1.0, (rmsMid / agcPeak) * sensGain * 1.25);
                            double normTreble = Math.Min(1.0, (rmsTreble / agcPeak) * sensGain * 1.6);

                            // Beat detection on bass + total energy spike using user threshold
                            double threshPct = _settings != null ? _settings.MusicBeatThreshold : 50;
                            double beatMultiplier = 1.12 + (threshPct / 100.0) * 0.55;
                            double beatFloor = 0.12 + (threshPct / 100.0) * 0.18;
                            double beatSignal = normBass * 0.72 + normTotal * 0.28;
                            bool isBeat = false;
                            long nowTicks = DateTime.UtcNow.Ticks;
                            if (beatSignal > Math.Max(beatFloor, avgBass * beatMultiplier) &&
                                (nowTicks - lastBeatTicks) > TimeSpan.FromMilliseconds(140).Ticks)
                            {
                                isBeat = true;
                                lastBeatTicks = nowTicks;
                            }
                            avgBass = avgBass * 0.88 + beatSignal * 0.12;

                            // Compute 12 Goertzel spectrum bars from monoWindow
                            double effSampleRate = sampleRate / Math.Max(1.0, Math.Round(sampleRate / 24000.0));
                            for (int b = 0; b < 12; b++)
                            {
                                double mag = ComputeGoertzelMagnitude(monoWindow, goertzelFreqs[b], sampleRate);
                                double scaledBar = Math.Min(1.0, (mag / (agcPeak * 18.0 + 0.005)) * sensGain);
                                // Blend with band energy so visualizer always looks rich and responsive
                                double bandGuide = (b < 3) ? normBass : (b < 8 ? normMid : normTreble);
                                double target = Math.Min(1.0, scaledBar * 0.55 + bandGuide * 0.45);
                                bandSmooth[b] = target > bandSmooth[b] ? target : (bandSmooth[b] * 0.78 + target * 0.22);
                            }

                            lock (_metricsLock)
                            {
                                _capOverall = normTotal;
                                _capBass = normBass;
                                _capMid = normMid;
                                _capTreble = normTreble;
                                if (isBeat) _capBeatFlag = true;
                                Array.Copy(bandSmooth, _capBars, 12);
                            }
                        }

                        Thread.Sleep(15);
                    }
                }
                catch
                {
                    SetAudioDeviceStatus("音频监听重连中...", false);
                    Thread.Sleep(1000);
                }
                finally
                {
                    if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                    if (audioClient != null)
                    {
                        try { audioClient.Stop(); } catch { }
                        Marshal.ReleaseComObject(audioClient);
                    }
                    if (captureClient != null) Marshal.ReleaseComObject(captureClient);
                    if (device != null) Marshal.ReleaseComObject(device);
                    if (enumerator != null) Marshal.ReleaseComObject(enumerator);
                }
            }
        }

        private static double ComputeGoertzelMagnitude(float[] samples, double targetFreq, uint sampleRate)
        {
            int n = samples.Length;
            double k = 0.5 + (n * targetFreq) / Math.Max(8000.0, sampleRate);
            double omega = (2.0 * Math.PI * k) / n;
            double coeff = 2.0 * Math.Cos(omega);
            double q0 = 0, q1 = 0, q2 = 0;
            for (int i = 0; i < n; i++)
            {
                q0 = coeff * q1 - q2 + samples[i];
                q2 = q1;
                q1 = q0;
            }
            double real = q1 - q2 * Math.Cos(omega);
            double imag = q2 * Math.Sin(omega);
            return Math.Sqrt(real * real + imag * imag) / (n * 0.5);
        }

        private void SetAudioDeviceStatus(string name, bool healthy)
        {
            _renderDeviceName = name;
            _loopbackHealthy = healthy;
            var h = AudioDeviceChanged;
            if (h != null) h(name);
        }

        public static string GetBuiltInMusicDir()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "duoCoStripPC", "musics");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private void ExtractBuiltInMusic()
        {
            string dir = GetBuiltInMusicDir();
            var asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames();
            foreach (string resName in names.OrderBy(n => n))
            {
                if (!resName.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) continue;
                string fileName = resName;
                int idx = resName.IndexOf("musics.", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) fileName = resName.Substring(idx + "musics.".Length);

                string outPath = Path.Combine(dir, fileName);
                try
                {
                    if (!File.Exists(outPath))
                    {
                        using (Stream s = asm.GetManifestResourceStream(resName))
                        using (FileStream fs = File.Create(outPath))
                        {
                            if (s != null) s.CopyTo(fs);
                        }
                    }
                    _tracks.Add(new MusicTrack
                    {
                        Title = Path.GetFileNameWithoutExtension(fileName),
                        FilePath = outPath,
                        IsBuiltIn = true
                    });
                }
                catch { }
            }

            if (_tracks.Count == 0 && Directory.Exists(dir))
            {
                foreach (string f in Directory.GetFiles(dir, "*.mp3"))
                {
                    _tracks.Add(new MusicTrack
                    {
                        Title = Path.GetFileNameWithoutExtension(f),
                        FilePath = f,
                        IsBuiltIn = true
                    });
                }
            }
        }

        private void LoadCustomMusic(List<string> paths)
        {
            if (paths == null) return;
            foreach (string p in paths)
            {
                if (File.Exists(p) && !_tracks.Any(t => string.Equals(t.FilePath, p, StringComparison.OrdinalIgnoreCase)))
                {
                    _tracks.Add(new MusicTrack
                    {
                        Title = Path.GetFileNameWithoutExtension(p),
                        FilePath = p,
                        IsBuiltIn = false
                    });
                }
            }
        }

        public bool AddLocalFiles(IEnumerable<string> files, AppSettings settings)
        {
            bool added = false;
            foreach (string f in files)
            {
                if (!File.Exists(f)) continue;
                if (_tracks.Any(t => string.Equals(t.FilePath, f, StringComparison.OrdinalIgnoreCase))) continue;
                _tracks.Add(new MusicTrack
                {
                    Title = Path.GetFileNameWithoutExtension(f),
                    FilePath = f,
                    IsBuiltIn = false
                });
                if (settings != null && !settings.CustomMusicPaths.Contains(f))
                {
                    settings.CustomMusicPaths.Add(f);
                }
                added = true;
            }
            if (added && settings != null) settings.Save();
            return added;
        }

        public void PlayTrack(int index)
        {
            if (_tracks.Count == 0) return;
            if (index < 0) index = _tracks.Count - 1;
            if (index >= _tracks.Count) index = 0;

            _currentIndex = index;
            string path = _tracks[index].FilePath;
            try
            {
                _player.Open(new Uri(path, UriKind.Absolute));
                _player.Play();
                _isPlaying = true;
                RaiseTrackChanged();
                RaisePlayStateChanged();
            }
            catch { }
        }

        public void TogglePlayPause()
        {
            if (_tracks.Count == 0) return;
            if (_currentIndex < 0)
            {
                PlayTrack(0);
                return;
            }

            if (_isPlaying)
            {
                _player.Pause();
                _isPlaying = false;
            }
            else
            {
                _player.Play();
                _isPlaying = true;
            }
            RaisePlayStateChanged();
        }

        public void Next()
        {
            if (_tracks.Count == 0) return;
            if (RepeatMode == PlayRepeatMode.Shuffle && _tracks.Count > 1)
            {
                int nextIdx;
                do { nextIdx = _rng.Next(_tracks.Count); } while (nextIdx == _currentIndex);
                PlayTrack(nextIdx);
            }
            else
            {
                PlayTrack((_currentIndex + 1) % _tracks.Count);
            }
        }

        public void Previous()
        {
            if (_tracks.Count == 0) return;
            PlayTrack((_currentIndex - 1 + _tracks.Count) % _tracks.Count);
        }

        public void Seek(double seconds)
        {
            try
            {
                if (_player.NaturalDuration.HasTimeSpan)
                {
                    _player.Position = TimeSpan.FromSeconds(seconds);
                }
            }
            catch { }
        }

        private void OnMediaOpened(object sender, EventArgs e)
        {
            RaiseProgress();
        }

        private void OnMediaEnded(object sender, EventArgs e)
        {
            if (RepeatMode == PlayRepeatMode.SingleLoop)
            {
                _player.Position = TimeSpan.Zero;
                _player.Play();
            }
            else
            {
                Next();
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_isPlaying)
            {
                RaiseProgress();
            }

            // Snapshot WASAPI loopback metrics
            var metrics = new AudioFrameMetrics();
            lock (_metricsLock)
            {
                metrics.Overall = _capOverall;
                metrics.Bass = _capBass;
                metrics.Mid = _capMid;
                metrics.Treble = _capTreble;
                metrics.IsBeat = _capBeatFlag;
                _capBeatFlag = false;
                Array.Copy(_capBars, metrics.SpectrumBars, 12);
            }

            // Always update live spectrum visualizer in UI
            var sh = SpectrumUpdated;
            if (sh != null) sh(metrics);

            if (_isMusicSyncActive)
            {
                if (_settings != null && _settings.MusicAutoCycleModes && MusicStyle != RhythmStyle.AutoHardwareMode && metrics.IsBeat)
                {
                    _autoCycleBeatCount++;
                    if (_autoCycleBeatCount >= 16)
                    {
                        _autoCycleBeatCount = 0;
                        int curPos = Array.IndexOf(AutoCyclePool, MusicStyle);
                        RhythmStyle nextStyle = AutoCyclePool[(curPos + 1) % AutoCyclePool.Length];
                        MusicStyle = nextStyle;
                        if (_settings != null) _settings.MusicStyle = nextStyle;
                        var ac = AutoModeSwitched;
                        if (ac != null) ac(nextStyle);
                    }
                }

                if (MusicStyle == RhythmStyle.AutoHardwareMode)
                {
                    EvaluateAutoHardwareMode(metrics);
                }

                byte r, g, b;
                ComputeMusicBeatColor(metrics, MusicStyle, out r, out g, out b);
                if (MusicStyle != RhythmStyle.AutoHardwareMode)
                {
                    var rh = RhythmSampled;
                    if (rh != null) rh(metrics.Overall, r, g, b);
                }
            }
        }

        private void EvaluateAutoHardwareMode(AudioFrameMetrics m)
        {
            _hwEnergyAvg = _hwEnergyAvg * 0.90 + m.Overall * 0.10;
            if (m.IsBeat) _hwBeatWindowCount++;

            if ((DateTime.UtcNow - _lastHwSwitchTime).TotalSeconds < 2.2) return;

            byte targetMode;
            int targetSpeed;

            if (_hwEnergyAvg < 0.05)
            {
                targetMode = 0x8A; // 七色渐变 (calm)
                targetSpeed = 25;
            }
            else if (_hwBeatWindowCount >= 5 && _hwEnergyAvg > 0.35)
            {
                targetMode = 0x95; // 七色频闪 (drop / climax)
                targetSpeed = 88;
            }
            else if (_hwBeatWindowCount >= 2 || _hwEnergyAvg > 0.22)
            {
                targetMode = 0x88; // 七色跳变 (rhythmic)
                targetSpeed = 68;
            }
            else
            {
                targetMode = 0x89; // 三色渐变 (melodic)
                targetSpeed = 48;
            }

            _hwBeatWindowCount = 0;
            _lastHwSwitchTime = DateTime.UtcNow;

            if (targetMode != _lastHwModeSent)
            {
                _lastHwModeSent = targetMode;
                var h = HardwareModeTriggered;
                if (h != null) h(targetMode, targetSpeed);
            }
        }

        private void ComputeMusicBeatColor(AudioFrameMetrics m, RhythmStyle style, out byte r, out byte g, out byte b)
        {
            if (m.IsBeat && _beatHoldTicks <= 0) _beatHoldTicks = 3;
            else if (_beatHoldTicks > 0) _beatHoldTicks--;

            bool offOnSilence = _settings != null && _settings.MusicOffOnSilence;
            double maxBri = _settings != null ? Math.Max(0.1, _settings.MusicMaxBrightness / 100.0) : 1.0;
            int decaySetting = _settings != null ? _settings.MusicDecaySpeed : 65;
            // Higher decaySetting = snappier drop (lower smoothing retention)
            double retain = 0.85 - (decaySetting / 100.0) * 0.65;

            if (m.Overall < 0.02 && m.Bass < 0.03)
            {
                _smoothedOutputBri *= 0.65;
                if (offOnSilence)
                {
                    r = 0; g = 0; b = 0;
                    return;
                }
                double idleH = MapHueToPalette(_hue, ColorPalette);
                HsvToRgb(idleH, ColorPalette == MusicColorPalette.WarmCoolWhite ? 0.25 : 0.9, 0.06 * maxBri, out r, out g, out b);
                return;
            }

            if (style == RhythmStyle.RgbPrism)
            {
                // Low -> Red, Mid -> Green, High -> Blue
                double rRaw = Math.Min(1.0, m.Bass * 1.15);
                double gRaw = Math.Min(1.0, m.Mid * 1.15);
                double bRaw = Math.Min(1.0, m.Treble * 1.25);
                r = (byte)Math.Round(rRaw * 255.0 * maxBri);
                g = (byte)Math.Round(gRaw * 255.0 * maxBri);
                b = (byte)Math.Round(bRaw * 255.0 * maxBri);
                return;
            }

            if (style == RhythmStyle.DualColorJump)
            {
                if (m.IsBeat) _dualToggle = 1 - _dualToggle;
                double h1, h2, s1 = 1.0, s2 = 1.0;
                GetDualColors(ColorPalette, out h1, out s1, out h2, out s2);
                double targetBri = m.IsBeat ? 1.0 : Math.Min(1.0, 0.15 + m.Overall * 0.85);
                _smoothedOutputBri = targetBri > _smoothedOutputBri ? targetBri : (_smoothedOutputBri * retain + targetBri * (1.0 - retain));
                double useH = (_dualToggle == 0) ? h1 : h2;
                double useS = (_dualToggle == 0) ? s1 : s2;
                HsvToRgb(useH, useS, _smoothedOutputBri * maxBri, out r, out g, out b);
                return;
            }

            if (style == RhythmStyle.Classic)
            {
                if (m.IsBeat)
                {
                    _classicIndex = (_classicIndex + 1 + _rng.Next(2)) % ClassicBeatPalette.Length;
                }
                if (ColorPalette == MusicColorPalette.FullRainbow)
                {
                    byte[] baseCol = ClassicBeatPalette[_classicIndex];
                    double targetBri = m.IsBeat ? 1.0 : Math.Min(1.0, 0.20 + m.Overall * 0.80);
                    _smoothedOutputBri = targetBri > _smoothedOutputBri ? targetBri : (_smoothedOutputBri * retain + targetBri * (1.0 - retain));
                    double bri = _smoothedOutputBri * maxBri;
                    r = (byte)Math.Round(baseCol[0] * bri);
                    g = (byte)Math.Round(baseCol[1] * bri);
                    b = (byte)Math.Round(baseCol[2] * bri);
                    return;
                }
            }

            double val = Math.Max(0.08, Math.Min(1.0, m.Overall));
            double sat = 1.0;

            switch (style)
            {
                case RhythmStyle.Dynamic:
                    if (m.IsBeat)
                    {
                        _hue = (_hue + 95 + _rng.Next(65)) % 360;
                        val = 1.0;
                    }
                    else
                    {
                        _hue = (_hue + m.Treble * 3.5) % 360;
                        val = Math.Min(1.0, 0.08 + m.Bass * 0.65 + m.Overall * 0.35);
                    }
                    break;

                case RhythmStyle.Classic:
                    val = m.IsBeat ? 1.0 : Math.Min(1.0, 0.22 + m.Overall * 0.78);
                    if (m.IsBeat) _hue = (_hue + 72) % 360;
                    break;

                case RhythmStyle.Disco:
                    if (m.IsBeat || m.Treble > 0.55)
                        _hue = _rng.Next(360);
                    else
                        _hue = (_hue + 14.0) % 360;
                    val = m.IsBeat ? 1.0 : Math.Min(1.0, 0.06 + m.Overall * 0.88);
                    break;

                case RhythmStyle.BassPunch:
                    if (m.IsBeat) _hue = (_hue + 45 + _rng.Next(30)) % 360;
                    val = m.IsBeat ? 1.0 : Math.Min(1.0, Math.Pow(m.Bass, 1.35) * 1.15);
                    break;

                case RhythmStyle.TrebleSparkle:
                    if (m.Treble > 0.42 || m.IsBeat)
                    {
                        _hue = (_hue + 120 + _rng.Next(50)) % 360;
                        sat = m.Treble > 0.55 ? 0.35 : 0.85; // High-frequency white sparkle flash
                        val = Math.Min(1.0, 0.45 + m.Treble * 0.75);
                    }
                    else
                    {
                        sat = 1.0;
                        val = Math.Min(0.55, 0.12 + m.Bass * 0.45);
                    }
                    break;

                case RhythmStyle.EnergyBreath:
                    _hue = (_hue + 0.8 + m.Mid * 2.5) % 360;
                    val = Math.Min(1.0, 0.15 + m.Overall * 0.85);
                    sat = 0.92;
                    break;

                case RhythmStyle.RainbowWave:
                    _hue = (_hue + 3.0 + m.Overall * 16.0 + (m.IsBeat ? 35.0 : 0.0)) % 360;
                    val = Math.Min(1.0, 0.25 + m.Overall * 0.75);
                    break;

                case RhythmStyle.AutoHardwareMode:
                    _hue = (_hue + 2.0 + m.Overall * 8.0) % 360;
                    val = m.IsBeat ? 1.0 : Math.Min(1.0, 0.20 + m.Overall * 0.80);
                    break;

                case RhythmStyle.Soft:
                default:
                    _hue = (_hue + 1.0 + m.Mid * 3.0) % 360;
                    val = Math.Min(1.0, 0.20 + m.Overall * 0.80);
                    sat = 0.88;
                    break;
            }

            _smoothedOutputBri = val > _smoothedOutputBri ? val : (_smoothedOutputBri * retain + val * (1.0 - retain));
            double finalHue = MapHueToPalette(_hue, ColorPalette);
            if (ColorPalette == MusicColorPalette.WarmCoolWhite) sat = 0.35;
            HsvToRgb(finalHue, sat, Math.Min(1.0, _smoothedOutputBri) * maxBri, out r, out g, out b);
        }

        private static double MapHueToPalette(double rawHue, MusicColorPalette pal)
        {
            double t = (((rawHue % 360.0) + 360.0) % 360.0) / 360.0;
            switch (pal)
            {
                case MusicColorPalette.CyberBluePurple:
                    return 185.0 + Math.Abs(t * 2.0 - 1.0) * 125.0; // Cyan(185) <-> Magenta(310)
                case MusicColorPalette.FlameRedOrange:
                    return 345.0 + Math.Abs(t * 2.0 - 1.0) * 65.0;  // Red(345) <-> Gold(50)
                case MusicColorPalette.AuroraGreenCyan:
                    return 110.0 + Math.Abs(t * 2.0 - 1.0) * 95.0;  // Green(110) <-> SkyBlue(205)
                case MusicColorPalette.PoliceRedBlue:
                    return (t < 0.5) ? 0.0 : 230.0;                 // Red <-> Blue
                case MusicColorPalette.WarmCoolWhite:
                    return (t < 0.5) ? 35.0 : 205.0;                // Warm Amber <-> Cool Daylight
                default:
                    return rawHue;
            }
        }

        private static void GetDualColors(MusicColorPalette pal, out double h1, out double s1, out double h2, out double s2)
        {
            s1 = 1.0; s2 = 1.0;
            switch (pal)
            {
                case MusicColorPalette.CyberBluePurple: h1 = 190; h2 = 295; break;
                case MusicColorPalette.FlameRedOrange: h1 = 0; h2 = 42; break;
                case MusicColorPalette.AuroraGreenCyan: h1 = 130; h2 = 195; break;
                case MusicColorPalette.PoliceRedBlue: h1 = 0; h2 = 235; break;
                case MusicColorPalette.WarmCoolWhite: h1 = 35; s1 = 0.65; h2 = 205; s2 = 0.25; break;
                default: h1 = 195; h2 = 320; break;
            }
        }

        public static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            double c = v * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = v - c;

            double r1 = 0, g1 = 0, b1 = 0;
            if (h < 60) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }

            r = (byte)Math.Round((r1 + m) * 255.0);
            g = (byte)Math.Round((g1 + m) * 255.0);
            b = (byte)Math.Round((b1 + m) * 255.0);
        }

        public static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
        {
            double rd = r / 255.0;
            double gd = g / 255.0;
            double bd = b / 255.0;
            double max = Math.Max(rd, Math.Max(gd, bd));
            double min = Math.Min(rd, Math.Min(gd, bd));
            double delta = max - min;

            h = 0;
            if (delta > 0.0001)
            {
                if (max == rd) h = 60.0 * (((gd - bd) / delta) % 6.0);
                else if (max == gd) h = 60.0 * (((bd - rd) / delta) + 2.0);
                else h = 60.0 * (((rd - gd) / delta) + 4.0);
            }
            if (h < 0) h += 360.0;

            s = max <= 0.0001 ? 0 : delta / max;
            v = max;
        }

        private void RaiseTrackChanged()
        {
            var h = TrackChanged;
            if (h != null) h(_currentIndex);
        }

        private void RaisePlayStateChanged()
        {
            var h = PlayStateChanged;
            if (h != null) h(_isPlaying);
        }

        private void RaiseProgress()
        {
            try
            {
                TimeSpan pos = _player.Position;
                TimeSpan dur = _player.NaturalDuration.HasTimeSpan ? _player.NaturalDuration.TimeSpan : TimeSpan.Zero;
                var h = ProgressUpdated;
                if (h != null) h(pos, dur);
            }
            catch { }
        }

        public void Dispose()
        {
            _stopLoopback = true;
            _tickTimer.Stop();
            try
            {
                if (_loopbackThread != null && _loopbackThread.IsAlive)
                    _loopbackThread.Join(300);
            }
            catch { }
            try { _player.Close(); } catch { }
        }
    }
}
