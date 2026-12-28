using System;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// Which output device the game's own sound is on (Sounds.cs follows it): read straight from Windows' audio - each
// device's sessions, which process each is and whether it's playing. Done by hand, not with NAudio's session classes:
// those sign up for change notices as they're made and take that back when they're cleaned up - where the audio lacks
// that (Wine), making one failed halfway and its clean-up then threw on the garbage collector's thread, taking the game
// down with it. Here nothing is signed up for, every call's result is only checked (never thrown), nothing has a
// clean-up of its own, and everything is let go of as soon as it's read.
internal static class AudioSessions {
    private const uint ClsctxAll = 0x17;
    private static readonly Guid ClsidDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDeviceCollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IAudioDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioDevice {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        [PreserveSig] int OpenPropertyStore(uint access, out nint store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISessionManager2 {
        [PreserveSig] int GetAudioSessionControl(nint sessionGuid, uint flags, out nint control);
        [PreserveSig] int GetSimpleAudioVolume(nint sessionGuid, uint flags, out nint volume);
        [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISessionEnumerator {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISessionControl2 {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out nint name);
        [PreserveSig] int SetDisplayName(nint name, nint context);
        [PreserveSig] int GetIconPath(out nint path);
        [PreserveSig] int SetIconPath(nint path, nint context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(ref Guid grouping, nint context);
        [PreserveSig] int RegisterAudioSessionNotification(nint client);
        [PreserveSig] int UnregisterAudioSessionNotification(nint client);
        [PreserveSig] int GetSessionIdentifier(out nint id);
        [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    internal static void LetGo(object? com) {
        try { if(com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com); } catch(Exception) { }
    }

    /// <summary>The output device the game is playing on: one where this process (the game - we're in it) has sound going.
    /// Ours counts too, on the device we play on - so another device with sound of this process going is where the game
    /// went; none: where we are already (or, nothing open yet, the Windows default). Its id, or empty: the default.
    /// Throws (caught by the one asking) only if the devices can't be read at all.</summary>
    internal static string FindGameSoundDevice(string ours, System.Collections.Generic.HashSet<string> skip) {
        var pid = (uint)Environment.ProcessId;
        object? made = null;
        IDeviceCollection? devices = null;
        string? found = null;
        var oursActive = false;
        var readAny = false;
        try {
            var type = Type.GetTypeFromCLSID(ClsidDeviceEnumerator, false) ?? throw new InvalidOperationException("no audio device list");
            made = Activator.CreateInstance(type);
            if(made is not IDeviceEnumerator enumerator) throw new InvalidOperationException("no audio device list");
            if(enumerator.EnumAudioEndpoints(0 /* render */, 1 /* active */, out devices) != 0 || devices == null) throw new InvalidOperationException("the devices couldn't be listed");
            if(devices.GetCount(out var count) != 0) throw new InvalidOperationException("the devices couldn't be counted");
            for(uint d = 0; d < count && d < 64; d++) {
                IAudioDevice? device = null;
                object? managerObject = null;
                ISessionEnumerator? sessions = null;
                try {
                    if(devices.Item(d, out device) != 0 || device == null) continue;
                    if(device.GetId(out var id) != 0 || string.IsNullOrEmpty(id)) continue;
                    // (a controller's own speaker / haptics - the DualSense's: the game plays its rumble there, not its sound)
                    if(skip.Contains(id)) continue;
                    var iid = IidSessionManager2;
                    if(device.Activate(ref iid, ClsctxAll, 0, out managerObject) != 0 || managerObject is not ISessionManager2 manager) continue;
                    if(manager.GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                    if(sessions.GetCount(out var sessionCount) != 0) continue;
                    readAny = true;
                    var playing = false;
                    for(var i = 0; i < sessionCount && i < 256 && !playing; i++) {
                        object? session = null;
                        try {
                            if(sessions.GetSession(i, out session) != 0 || session is not ISessionControl2 control) continue;
                            playing = control.GetProcessId(out var owner) == 0 && owner == pid && control.GetState(out var state) == 0 && state == 1 /* active */;
                        } catch(Exception) { }
                        finally { LetGo(session); }
                    }
                    if(!playing) continue;
                    if(id == ours) oursActive = true;
                    else found ??= id;
                } catch(Exception) { }
                finally {
                    LetGo(sessions);
                    LetGo(managerObject);
                    LetGo(device);
                }
            }
        } finally {
            LetGo(devices);
            LetGo(made);
        }
        if(!readAny && found == null && !oursActive) throw new InvalidOperationException("no device's sound could be read");
        return found ?? (oursActive ? ours : string.Empty);
    }

    /// <summary>The device our sounds belong on, the game's own - empty: the Windows default - and whether they have to leave the one they're on
    /// (empty: not known). Throws only if the devices can't be read at all.</summary>
    internal static (string Device, bool Leave) WhereTo(string ours) {
        // (Wine / Proton: its audio lacks what's needed to look - and Linux's own sound moves us with the game anyway)
        if(RunningOnWine) return (string.Empty, false);
        var controllers = ControllerSoundDevices();
        var wanted = FindGameSoundDevice(ours, controllers);
        var to = From(ours, wanted, controllers, DefaultDevice);
        if(to.Leave && LoggingOn) Log.Debug("[sound] the game's sound moved to another device - following it");
        return to;
    }

    /// <summary>Whether ours leave the device they're on, and for which.</summary>
    /// <param name="wanted">Where the game's sound was found (empty: nowhere).</param>
    /// <param name="standard">The Windows default (empty: none).</param>
    internal static (string Device, bool Leave) From(string ours, string wanted, System.Collections.Generic.HashSet<string> controllers, Func<string> standard) {
        // (on a controller: off it, to the default if the game's sound isn't found. That can be a controller itself, a headset with "Xbox" in its
        // name: ours would be opened there again, and leave it again, every few seconds)
        if(wanted.Length == 0 && controllers.Contains(ours)) wanted = standard();
        return (wanted, ours.Length > 0 && wanted.Length > 0 && wanted != ours);
    }

    private static string DefaultDevice() {
        try {
            using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            return device.ID;
        } catch(Exception) { return string.Empty; }
    }

    // (a game controller's own audio - a DualSense's speaker and haptics, an Xbox pad's headset jack: the game plays
    // there too, but it's not where its sound is - never followed)
    private static readonly string[] ControllerWords = { "wireless controller", "dualsense", "dualshock", "controller", "xbox", "gamepad", "haptic" };
    private static System.Collections.Generic.HashSet<string>? controllerDevices;
    private static DateTime controllerDevicesAt;

    /// <summary>The output devices that are game controllers (by their names) - looked up again a minute on at most.</summary>
    internal static System.Collections.Generic.HashSet<string> ControllerSoundDevices() {
        if(controllerDevices != null && (DateTime.UtcNow - controllerDevicesAt).TotalSeconds < 60) return controllerDevices;
        var found = new System.Collections.Generic.HashSet<string>();
        try {
            using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach(var device in devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active)) {
                try {
                    var name = (device.FriendlyName + " " + device.DeviceFriendlyName).ToLowerInvariant();
                    foreach(var word in ControllerWords) if(name.Contains(word)) { found.Add(device.ID); break; }
                } catch(Exception) { }
                finally { device.Dispose(); }
            }
        } catch(Exception) { }
        controllerDevicesAt = DateTime.UtcNow;
        return controllerDevices = found;
    }

    private static bool? onWine;
    /// <summary>Running under Wine / Proton (Linux, the Steam Deck): its ntdll has wine_get_version.</summary>
    internal static bool RunningOnWine {
        get {
            if(onWine is { } known) return known;
            var wine = false;
            // (its ntdll's own export - hidden by some Wine builds: then its registry key, or the variables it's started with)
            try { var ntdll = GetModuleHandleW("ntdll.dll"); wine = ntdll != 0 && GetProcAddress(ntdll, "wine_get_version") != 0; } catch(Exception) { }
            try { wine |= RegistryKeyExists(HkeyCurrentUser, "Software\\Wine") || RegistryKeyExists(HkeyLocalMachine, "Software\\Wine"); } catch(Exception) { }
            try { wine |= !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINELOADER")); } catch(Exception) { }
            onWine = wine;
            return wine;
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    internal static extern nint GetModuleHandleW(string name);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi, ExactSpelling = true)]
    internal static extern nint GetProcAddress(nint module, string name);
    private static readonly nint HkeyCurrentUser = unchecked((nint)(int)0x80000001), HkeyLocalMachine = unchecked((nint)(int)0x80000002);
    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    internal static extern int RegOpenKeyExW(nint key, string subKey, uint options, uint desired, out nint result);
    [System.Runtime.InteropServices.DllImport("advapi32.dll")]
    internal static extern int RegCloseKey(nint key);
    internal static bool RegistryKeyExists(nint root, string path) {
        if(RegOpenKeyExW(root, path, 0, 0x20019 /* KEY_READ */, out var key) != 0) return false;
        RegCloseKey(key);
        return true;
    }
}
