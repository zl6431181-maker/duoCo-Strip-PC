using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace DuoCoStripPC
{
    public static class WinRtAsyncExtensions
    {
        public static Task<T> AsNetTask<T>(this IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> asyncInfo, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    try { tcs.TrySetResult(asyncInfo.GetResults()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }
                else if (status == AsyncStatus.Canceled)
                {
                    tcs.TrySetCanceled();
                }
                else
                {
                    tcs.TrySetException(asyncInfo.ErrorCode ?? new Exception("WinRT async error"));
                }
            };
            return tcs.Task;
        }
    }

    public class DiscoveredBleDevice
    {
        public ulong Address { get; set; }
        public string MacText { get; set; }
        public string Name { get; set; }
        public short Rssi { get; set; }
        public DateTime LastSeen { get; set; }
        public bool IsLikelyLedStrip { get; set; }
    }

    public class ConnectedBleSession : IDisposable
    {
        public ulong Address { get; set; }
        public string MacText { get; set; }
        public string DeviceName { get; set; }
        public BluetoothLEDevice Device { get; set; }
        public GattDeviceService Service { get; set; }
        public GattCharacteristic WriteChar { get; set; }
        public GattCharacteristic NotifyChar { get; set; }
        public bool UseWriteWithoutResponse { get; set; }
        public bool IsConnected { get; set; }
        public SemaphoreSlim WriteLock { get; private set; }

        public ConnectedBleSession()
        {
            WriteLock = new SemaphoreSlim(1, 1);
        }

        public void Dispose()
        {
            IsConnected = false;
            try
            {
                if (NotifyChar != null)
                {
                    // Best-effort cleanup
                }
            }
            catch { }
            try { if (Service != null) Service.Dispose(); } catch { }
            try { if (Device != null) Device.Dispose(); } catch { }
            Service = null;
            WriteChar = null;
            NotifyChar = null;
            Device = null;
        }
    }

    public class BleManager : IDisposable
    {
        public const int MaxConnectedDevices = 8;

        private readonly AppSettings _settings;
        private BluetoothLEAdvertisementWatcher _watcher;
        private readonly ConcurrentDictionary<ulong, DiscoveredBleDevice> _discovered = new ConcurrentDictionary<ulong, DiscoveredBleDevice>();
        private readonly ConcurrentDictionary<ulong, ConnectedBleSession> _connected = new ConcurrentDictionary<ulong, ConnectedBleSession>();
        private readonly ConcurrentDictionary<ulong, bool> _connecting = new ConcurrentDictionary<ulong, bool>();
        private readonly ConcurrentDictionary<ulong, int> _autoAttempts = new ConcurrentDictionary<ulong, int>();
        private readonly object _scanLock = new object();
        private bool _isScanning;
        private bool _manualScanRequested;
        private volatile bool _autoDiscoveryActive;
        private long _lastThrottleTicks;

        public event Action<DiscoveredBleDevice> DeviceDiscovered;
        public event Action<string> LogMessage;
        public event Action ConnectionsChanged;
        public event Action<bool> ScanStateChanged;

        public bool IsScanning { get { return _isScanning; } }
        public int ConnectedCount { get { return _connected.Count; } }

        public BleManager(AppSettings settings)
        {
            _settings = settings;
        }

        public IList<DiscoveredBleDevice> GetDiscoveredDevices()
        {
            return _discovered.Values
                .OrderByDescending(d => d.IsLikelyLedStrip)
                .ThenByDescending(d => d.Rssi)
                .ToList();
        }

        public IList<ConnectedBleSession> GetConnectedSessions()
        {
            return _connected.Values.ToList();
        }

        public bool IsConnected(ulong address)
        {
            ConnectedBleSession sess;
            return _connected.TryGetValue(address, out sess) && sess.IsConnected;
        }

        public static string FormatMac(ulong address)
        {
            byte[] bytes = BitConverter.GetBytes(address);
            return string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                bytes[5], bytes[4], bytes[3], bytes[2], bytes[1], bytes[0]);
        }

        public static bool LooksLikeLedController(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string up = name.ToUpperInvariant();
            return up.Contains("ELK") || up.Contains("MELK") || up.Contains("BLEDOM") ||
                   up.Contains("LED") || up.Contains("DUOCO") || up.Contains("STRIP") ||
                   up.Contains("RGB") || up.Contains("LOTUS") || up.Contains("MODEL");
        }

        public async Task<string> CheckBluetoothStatusAsync()
        {
            try
            {
                var adapter = await BluetoothAdapter.GetDefaultAsync().AsNetTask();
                if (adapter == null) return "未检测到蓝牙适配器 (No Bluetooth adapter)";
                if (!adapter.IsLowEnergySupported) return "当前蓝牙硬件不支持低功耗蓝牙 BLE";
                var radio = await adapter.GetRadioAsync().AsNetTask();
                if (radio == null) return "无法读取蓝牙开关状态";
                if (radio.State != Windows.Devices.Radios.RadioState.On)
                    return "蓝牙已关闭，请在 Windows 设置中开启蓝牙";
                return "OK";
            }
            catch (Exception ex)
            {
                return "蓝牙状态检查异常: " + ex.Message;
            }
        }

        public void StartScan()
        {
            _manualScanRequested = true;
            _autoDiscoveryActive = false;
            StartWatcherInternal("开始扫描附近 BLE 设备...");
        }

        private void StartWatcherInternal(string logMsg)
        {
            lock (_scanLock)
            {
                if (_isScanning) return;
                try
                {
                    if (_watcher == null)
                    {
                        _watcher = new BluetoothLEAdvertisementWatcher();
                        _watcher.ScanningMode = BluetoothLEScanningMode.Active;
                        _watcher.Received += OnAdvertisementReceived;
                        _watcher.Stopped += OnWatcherStopped;
                    }
                    _watcher.Start();
                    _isScanning = true;
                    if (!string.IsNullOrEmpty(logMsg)) Log(logMsg);
                    RaiseScanStateChanged(true);
                }
                catch (Exception ex)
                {
                    _isScanning = false;
                    Log("启动扫描失败: " + ex.Message);
                    RaiseScanStateChanged(false);
                }
            }
        }

        public void StopScan()
        {
            _manualScanRequested = false;
            _autoDiscoveryActive = false;
            lock (_scanLock)
            {
                if (!_isScanning || _watcher == null) return;
                try
                {
                    _watcher.Stop();
                    _isScanning = false;
                    Log("已停止扫描。");
                    RaiseScanStateChanged(false);
                }
                catch (Exception ex)
                {
                    Log("停止扫描异常: " + ex.Message);
                }
            }
        }

        private void OnWatcherStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
        {
            _isScanning = false;
            RaiseScanStateChanged(false);
        }

        private void OnAdvertisementReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
        {
            string localName = args.Advertisement != null ? args.Advertisement.LocalName : string.Empty;
            bool likely = LooksLikeLedController(localName);
            SavedDevice saved = _settings.SavedDevices.FirstOrDefault(d => d.Address == args.BluetoothAddress);
            if (_settings.FilterKnownNamesOnly && !likely && saved == null)
            {
                return;
            }

            string mac = FormatMac(args.BluetoothAddress);
            if (string.IsNullOrWhiteSpace(localName))
            {
                localName = "未知设备 (" + mac.Substring(Math.Max(0, mac.Length - 5)) + ")";
            }

            DiscoveredBleDevice item;
            if (_discovered.TryGetValue(args.BluetoothAddress, out item))
            {
                if (!localName.StartsWith("未知设备")) item.Name = localName;
                item.Rssi = args.RawSignalStrengthInDBm;
                item.LastSeen = DateTime.Now;
                if (likely) item.IsLikelyLedStrip = true;
            }
            else
            {
                item = new DiscoveredBleDevice
                {
                    Address = args.BluetoothAddress,
                    MacText = mac,
                    Name = localName,
                    Rssi = args.RawSignalStrengthInDBm,
                    LastSeen = DateTime.Now,
                    IsLikelyLedStrip = likely
                };
                _discovered[args.BluetoothAddress] = item;
            }

            var handler = DeviceDiscovered;
            if (handler != null) handler(item);

            if (_autoDiscoveryActive && _settings.AutoConnectOnStart &&
                _connected.Count < MaxConnectedDevices &&
                !_connected.ContainsKey(args.BluetoothAddress) &&
                !_connecting.ContainsKey(args.BluetoothAddress))
            {
                bool shouldAuto = false;
                if (saved != null)
                {
                    shouldAuto = saved.AutoConnect;
                }
                else if (_settings.SavedDevices.Count == 0 && likely)
                {
                    // First-time launch: automatically discover & connect known LED strip controllers
                    shouldAuto = true;
                }

                if (shouldAuto)
                {
                    int attempts = _autoAttempts.AddOrUpdate(args.BluetoothAddress, 1, (k, v) => v + 1);
                    if (attempts <= 2)
                    {
                        string targetName = saved != null ? saved.CustomName : item.Name;
                        Task.Run(async delegate { await ConnectAsync(args.BluetoothAddress, targetName); });
                    }
                }
            }
        }

        public async Task<bool> ConnectAsync(ulong address, string fallbackName)
        {
            if (_connected.ContainsKey(address))
            {
                return true;
            }
            if (!_connecting.TryAdd(address, true))
            {
                return false;
            }
            if (_connected.Count >= MaxConnectedDevices)
            {
                bool unused;
                _connecting.TryRemove(address, out unused);
                Log("已达到最大连接数限制 (8台设备)，请先断开部分设备。");
                return false;
            }

            string mac = FormatMac(address);
            Log("正在连接设备 " + (string.IsNullOrEmpty(fallbackName) ? mac : fallbackName) + " [" + mac + "] ...");

            try
            {
                var bleDevice = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsNetTask();
                if (bleDevice == null)
                {
                    Log("连接失败: 无法打开 BLE 设备 " + mac);
                    return false;
                }

                string devName = !string.IsNullOrWhiteSpace(bleDevice.Name) ? bleDevice.Name : fallbackName;
                var svcResult = await bleDevice.GetGattServicesAsync(BluetoothCacheMode.Uncached).AsNetTask();
                if (svcResult.Status != GattCommunicationStatus.Success || svcResult.Services == null || svcResult.Services.Count == 0)
                {
                    // Retry once with Cached fallback (helps right after startup before Windows refreshes GATT cache)
                    await Task.Delay(350);
                    svcResult = await bleDevice.GetGattServicesAsync(BluetoothCacheMode.Cached).AsNetTask();
                }
                if (svcResult.Status != GattCommunicationStatus.Success || svcResult.Services == null || svcResult.Services.Count == 0)
                {
                    Log("连接失败: 获取 GATT 服务失败 (" + svcResult.Status + ")");
                    bleDevice.Dispose();
                    return false;
                }

                Guid preferredSvc;
                Guid preferredChar;
                Guid.TryParse(_settings.ServiceUuid, out preferredSvc);
                Guid.TryParse(_settings.WriteCharUuid, out preferredChar);

                GattDeviceService targetSvc = null;
                GattCharacteristic targetWriteChar = null;
                GattCharacteristic targetNotifyChar = null;

                // 1. Try preferred UUIDs first
                foreach (var svc in svcResult.Services)
                {
                    if (preferredSvc != Guid.Empty && svc.Uuid == preferredSvc)
                    {
                        var charRes = await svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsNetTask();
                        if (charRes.Status == GattCommunicationStatus.Success)
                        {
                            foreach (var ch in charRes.Characteristics)
                            {
                                if (preferredChar != Guid.Empty && ch.Uuid == preferredChar)
                                    targetWriteChar = ch;
                                else if (ch.Uuid.ToString().StartsWith("0000fff4", StringComparison.OrdinalIgnoreCase))
                                    targetNotifyChar = ch;
                            }
                            if (targetWriteChar != null)
                            {
                                targetSvc = svc;
                                break;
                            }
                        }
                    }
                }

                // 2. Fallback: well-known LED controller UUIDs or any writable characteristic
                if (targetWriteChar == null)
                {
                    string[] knownSvcPrefixes = new[] { "0000fff0", "0000ffe0", "0000ae00", "0000ffd0" };
                    foreach (var svc in svcResult.Services)
                    {
                        string suuid = svc.Uuid.ToString().ToLowerInvariant();
                        bool isKnownSvc = knownSvcPrefixes.Any(p => suuid.StartsWith(p));
                        var charRes = await svc.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsNetTask();
                        if (charRes.Status != GattCommunicationStatus.Success) continue;

                        foreach (var ch in charRes.Characteristics)
                        {
                            var props = ch.CharacteristicProperties;
                            bool writable = (props & GattCharacteristicProperties.WriteWithoutResponse) != 0 ||
                                            (props & GattCharacteristicProperties.Write) != 0;
                            if (writable && (isKnownSvc || targetWriteChar == null))
                            {
                                targetSvc = svc;
                                targetWriteChar = ch;
                                if (isKnownSvc) break;
                            }
                            if ((props & GattCharacteristicProperties.Notify) != 0 && targetNotifyChar == null)
                            {
                                targetNotifyChar = ch;
                            }
                        }
                        if (targetWriteChar != null && isKnownSvc) break;
                    }
                }

                if (targetWriteChar == null)
                {
                    Log("连接失败: 未找到可写 GATT 特征值 (请检查设备是否为灯带控制器)。");
                    bleDevice.Dispose();
                    return false;
                }

                bool useNoResp = (targetWriteChar.CharacteristicProperties & GattCharacteristicProperties.WriteWithoutResponse) != 0;

                var session = new ConnectedBleSession
                {
                    Address = address,
                    MacText = mac,
                    DeviceName = devName,
                    Device = bleDevice,
                    Service = targetSvc,
                    WriteChar = targetWriteChar,
                    NotifyChar = targetNotifyChar,
                    UseWriteWithoutResponse = useNoResp,
                    IsConnected = true
                };

                bleDevice.ConnectionStatusChanged += delegate(BluetoothLEDevice sender, object o)
                {
                    if (sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected)
                    {
                        ConnectedBleSession removed;
                        if (_connected.TryRemove(address, out removed))
                        {
                            removed.Dispose();
                            Log("设备已断开: " + devName + " [" + mac + "]");
                            RaiseConnectionsChanged();
                        }
                    }
                };

                if (targetNotifyChar != null)
                {
                    try
                    {
                        targetNotifyChar.ValueChanged += delegate(GattCharacteristic ch, GattValueChangedEventArgs args)
                        {
                            var reader = DataReader.FromBuffer(args.CharacteristicValue);
                            byte[] rx = new byte[reader.UnconsumedBufferLength];
                            reader.ReadBytes(rx);
                            Log("RX [" + mac + "]: " + DuoCoProtocol.ToHex(rx));
                        };
                        await targetNotifyChar.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.Notify).AsNetTask();
                    }
                    catch { }
                }

                _connected[address] = session;
                EnsureSavedDevice(address, mac, devName);

                Log("连接成功: " + devName + " (SVC=" + targetSvc.Uuid.ToString().Substring(0, 8) +
                    ", CHAR=" + targetWriteChar.Uuid.ToString().Substring(0, 8) + ")");

                // MELK / handshake sync if needed
                if (_settings.ProtocolMode == ProtocolVariant.MelkHandshake ||
                    (!string.IsNullOrEmpty(devName) && devName.ToUpperInvariant().Contains("MELK")))
                {
                    await WriteToSessionAsync(session, DuoCoProtocol.BuildTimeSync(DateTime.Now));
                    await Task.Delay(50);
                    await WriteToSessionAsync(session, DuoCoProtocol.BuildPower(true, _settings.ProtocolMode));
                }

                RaiseConnectionsChanged();
                return true;
            }
            catch (Exception ex)
            {
                Log("连接异常 [" + mac + "]: " + ex.Message);
                return false;
            }
            finally
            {
                bool unused;
                _connecting.TryRemove(address, out unused);
            }
        }

        public void Disconnect(ulong address)
        {
            ConnectedBleSession session;
            if (_connected.TryRemove(address, out session))
            {
                string name = session.DeviceName;
                session.Dispose();
                Log("已主动断开: " + name);
                RaiseConnectionsChanged();
            }
        }

        public void DisconnectAll()
        {
            foreach (var addr in _connected.Keys.ToList())
            {
                Disconnect(addr);
            }
        }

        public async Task SendCommandAsync(byte[] payload, bool throttle = false)
        {
            if (payload == null || payload.Length == 0) return;

            if (throttle)
            {
                long nowTicks = DateTime.UtcNow.Ticks;
                long prev = Interlocked.Read(ref _lastThrottleTicks);
                if (nowTicks - prev < TimeSpan.FromMilliseconds(35).Ticks)
                {
                    return;
                }
                Interlocked.Exchange(ref _lastThrottleTicks, nowTicks);
            }

            var targets = GetActiveTargetSessions();
            if (targets.Count == 0)
            {
                if (!throttle)
                    Log("TX (未连接设备，仅预览): " + DuoCoProtocol.ToHex(payload));
                return;
            }

            if (!throttle)
            {
                Log("TX (" + targets.Count + "台): " + DuoCoProtocol.ToHex(payload));
            }

            var tasks = targets.Select(s => WriteToSessionAsync(s, payload)).ToArray();
            await Task.WhenAll(tasks);
        }

        private List<ConnectedBleSession> GetActiveTargetSessions()
        {
            string activeGroup = _settings.ActiveGroup;
            var all = _connected.Values.Where(s => s.IsConnected).ToList();
            if (string.IsNullOrEmpty(activeGroup) || activeGroup == "全部设备")
            {
                return all;
            }

            var allowedAddresses = new HashSet<ulong>(
                _settings.SavedDevices
                    .Where(d => string.Equals(d.GroupName, activeGroup, StringComparison.Ordinal))
                    .Select(d => d.Address));

            return all.Where(s => allowedAddresses.Contains(s.Address)).ToList();
        }

        private async Task WriteToSessionAsync(ConnectedBleSession session, byte[] payload)
        {
            if (session == null || !session.IsConnected || session.WriteChar == null) return;
            await session.WriteLock.WaitAsync();
            try
            {
                var writer = new DataWriter();
                writer.WriteBytes(payload);
                IBuffer buf = writer.DetachBuffer();
                var option = session.UseWriteWithoutResponse
                    ? GattWriteOption.WriteWithoutResponse
                    : GattWriteOption.WriteWithResponse;

                var status = await session.WriteChar.WriteValueAsync(buf, option).AsNetTask();
                if (status != GattCommunicationStatus.Success && session.UseWriteWithoutResponse)
                {
                    // Retry once with WriteWithResponse
                    var writer2 = new DataWriter();
                    writer2.WriteBytes(payload);
                    await session.WriteChar.WriteValueAsync(writer2.DetachBuffer(), GattWriteOption.WriteWithResponse).AsNetTask();
                }
            }
            catch (Exception ex)
            {
                Log("写入异常 [" + session.MacText + "]: " + ex.Message);
            }
            finally
            {
                session.WriteLock.Release();
            }
        }

        private void EnsureSavedDevice(ulong address, string mac, string name)
        {
            var existing = _settings.SavedDevices.FirstOrDefault(d => d.Address == address);
            if (existing == null)
            {
                _settings.SavedDevices.Add(new SavedDevice
                {
                    Address = address,
                    MacText = mac,
                    OriginalName = name,
                    CustomName = name,
                    GroupName = _settings.Groups.FirstOrDefault() ?? "默认分组",
                    AutoConnect = true,
                    PinOrder = _settings.GlobalPinSequence
                });
                _settings.Save();
            }
        }

        public async Task AutoConnectSavedAsync()
        {
            if (!_settings.AutoConnectOnStart) return;
            _autoAttempts.Clear();

            var autoList = _settings.SavedDevices.Where(d => d.AutoConnect).Take(MaxConnectedDevices).ToList();
            foreach (var d in autoList)
            {
                _autoAttempts[d.Address] = 1;
                await ConnectAsync(d.Address, d.CustomName);
            }

            // If first-time launch (no saved devices) or some auto-connect devices weren't reachable yet,
            // run an active BLE advertisement scan for 10s so Windows discovers & connects automatically.
            bool needDiscovery = (_settings.SavedDevices.Count == 0) ||
                                 autoList.Any(d => !IsConnected(d.Address));
            if (needDiscovery && _connected.Count < MaxConnectedDevices)
            {
                _autoDiscoveryActive = true;
                StartWatcherInternal("正在自动搜索附近灯带设备并连接...");
                await Task.Delay(10000);
                _autoDiscoveryActive = false;
                if (!_manualScanRequested)
                {
                    StopScan();
                }
            }
        }

        private void Log(string msg)
        {
            var h = LogMessage;
            if (h != null) h("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
        }

        private void RaiseConnectionsChanged()
        {
            var h = ConnectionsChanged;
            if (h != null) h();
        }

        private void RaiseScanStateChanged(bool scanning)
        {
            var h = ScanStateChanged;
            if (h != null) h(scanning);
        }

        public void Dispose()
        {
            StopScan();
            DisconnectAll();
        }
    }
}
