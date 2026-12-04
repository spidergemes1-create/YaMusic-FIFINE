using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

static class PlayerControls {
    static bool IsPlayer(Process process) {
        try {
            string path = process.MainModule.FileName;
            string name = Path.GetFileName(path);
            if (!name.Equals("Яндекс Музыка.exe", StringComparison.OrdinalIgnoreCase) &&
                !name.Equals("YandexMusic.exe", StringComparison.OrdinalIgnoreCase)) return false;
            var product = FileVersionInfo.GetVersionInfo(path).ProductName;
            return product == "Яндекс Музыка" || product == "Yandex Music";
        } catch (System.ComponentModel.Win32Exception) { return false; }
          catch (InvalidOperationException) { return false; }
    }

    static bool IsPlayer(uint pid) {
        if (pid == 0 || pid > Int32.MaxValue) return false;
        try {
            using (var process = Process.GetProcessById((int)pid)) return IsPlayer(process);
        } catch (ArgumentException) { return false; }
    }

    public static bool Rate(bool like, bool checkFocus = false) {
        var players = Process.GetProcessesByName("Яндекс Музыка")
            .Concat(Process.GetProcessesByName("YandexMusic")).ToArray();
        IntPtr previous = GetForegroundWindow();
        IntPtr window = IntPtr.Zero;
        bool minimized = false;
        try {
            var windows = players.Where(IsPlayer).Select(p => p.MainWindowHandle)
                .Where(h => h != IntPtr.Zero).Distinct().ToArray();
            if (windows.Length != 1) return false;
            window = windows[0];
            minimized = IsIconic(window);
            if (minimized) ShowWindowAsync(window, 9);
            SetForegroundWindow(window);
            for (int attempt = 0; attempt < 12 && GetForegroundWindow() != window; attempt++)
                Thread.Sleep(35);
            if (GetForegroundWindow() != window) return false;
            Thread.Sleep(100);
            if (GetForegroundWindow() != window || ModifiersPressed()) return false;
            if (checkFocus) return true;
            ushort scan = like ? (ushort)0x21 : (ushort)0x20;
            var input = new[] {
                new KeyboardInput { Type = 1, Scan = scan, Flags = 8 },
                new KeyboardInput { Type = 1, Scan = scan, Flags = 10 }
            };
            uint sent = SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(KeyboardInput)));
            Thread.Sleep(85);
            return sent == input.Length;
        } finally {
            if (window != IntPtr.Zero && minimized) ShowWindowAsync(window, 7);
            var active = GetForegroundWindow();
            if (previous != IntPtr.Zero && previous != window && active == window)
                SetForegroundWindow(previous);
            foreach (var player in players) player.Dispose();
        }
    }

    static bool ModifiersPressed() {
        return new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => GetAsyncKeyState(key) < 0);
    }

    // INPUT has an eight-byte prefix and a 32-byte union on Windows x64.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct KeyboardInput {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, KeyboardInput[] inputs, int inputSize);

    public static bool AdjustVolume(float delta) {
        bool changed = false;
        var devices = (DeviceEnumerator)new MMDeviceEnumerator();
        try {
            DeviceCollection outputs;
            devices.EnumAudioEndpoints(0, 1, out outputs);
            try {
                uint count;
                outputs.GetCount(out count);
                for (uint i = 0; i < count; i++) {
                    Device output;
                    outputs.Item(i, out output);
                    try {
                        changed |= AdjustOutput(output, delta);
                    } catch (COMException) {
                        // An audio endpoint can disappear while Windows switches devices.
                    } finally { Release(output); }
                }
            } finally { Release(outputs); }
        } finally { Release(devices); }
        return changed;
    }

    static bool AdjustOutput(Device output, float delta) {
        object managerObject;
        var id = typeof(SessionManager).GUID;
        output.Activate(ref id, 23, IntPtr.Zero, out managerObject);
        try {
            SessionEnumerator sessions;
            ((SessionManager)managerObject).GetSessionEnumerator(out sessions);
            try {
                int count;
                bool changed = false;
                sessions.GetCount(out count);
                for (int i = 0; i < count; i++) {
                    SessionControl control;
                    sessions.GetSession(i, out control);
                    try {
                        int state;
                        uint pid;
                        control.GetState(out state);
                        if (state == 2 || control.GetProcessId(out pid) != 0 || !IsPlayer(pid)) continue;
                        var volume = (SimpleVolume)control;
                        float level;
                        volume.GetMasterVolume(out level);
                        var origin = Guid.Empty;
                        volume.SetMasterVolume(Math.Max(0f, Math.Min(1f, level + delta)), ref origin);
                        changed = true;
                    } catch (COMException) {
                        // A track change may end a session between enumeration and adjustment.
                    } finally { Release(control); }
                }
                return changed;
            } finally { Release(sessions); }
        } finally { Release(managerObject); }
    }

    static void Release(object value) { if (value != null) Marshal.ReleaseComObject(value); }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator {}
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface DeviceEnumerator { void EnumAudioEndpoints(int flow, uint mask, out DeviceCollection devices); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface DeviceCollection { void GetCount(out uint count); void Item(uint index, out Device device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Device { void Activate(ref Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface SessionManager {
        void UnusedSessionControl();
        void UnusedSimpleAudioVolume();
        void GetSessionEnumerator(out SessionEnumerator sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface SessionEnumerator { void GetCount(out int count); void GetSession(int index, out SessionControl control); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface SessionControl {
        void GetState(out int state);
        void UnusedGetDisplayName();
        void UnusedSetDisplayName();
        void UnusedGetIconPath();
        void UnusedSetIconPath();
        void UnusedGetGroupingParam();
        void UnusedSetGroupingParam();
        void UnusedRegisterAudioSessionNotification();
        void UnusedUnregisterAudioSessionNotification();
        void UnusedGetSessionIdentifier();
        void UnusedGetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint pid);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface SimpleVolume {
        void SetMasterVolume(float level, ref Guid context);
        void GetMasterVolume(out float level);
    }
}
