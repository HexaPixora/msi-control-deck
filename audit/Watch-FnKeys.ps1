# Read-only Fn key recorder. Makes no firmware calls (no MSI_ACPI Get_/Set_ methods).
# Logs every MSI_Event the firmware raises, the special keys Windows sees (media, volume,
# brightness-range virtual keys only; letters and numbers are never logged), and what changed
# right after each key: microphone mute, camera device, touchpad setting, MSI Center's mode record.
#   audit\Watch-FnKeys.ps1 -Minutes 5 [-Log path]
param(
    [int]$Minutes = 5,
    [string]$Log = (Join-Path (Split-Path $PSScriptRoot -Parent) '.cache\fn-watch.txt')
)

$ErrorActionPreference = 'Stop'
Add-Type -ReferencedAssemblies System.Management -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

public static class FnWatch
{
    public static readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();
    static ManagementEventWatcher watcher;
    static IntPtr hook = IntPtr.Zero;
    static HookProc proc;
    static uint hookThread;

    public static void StartWmi()
    {
        var scope = new ManagementScope(@"\\.\root\WMI");
        scope.Connect();
        watcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM MSI_Event"));
        watcher.EventArrived += (s, e) =>
        {
            uint v = Convert.ToUInt32(e.NewEvent["MSIEvt"]);
            Lines.Enqueue(string.Format("WMI MSIEvt=0x{0:X8} code={1} high=0x{2:X2}", v, v & 0xFF, (v >> 8) & 0xFF));
        };
        watcher.Start();
    }

    public static void StopWmi() { if (watcher != null) watcher.Stop(); }

    // Only keys outside the typing range: F13-F24, browser/volume/media/launch keys, OEM 0xFF,
    // Windows keys and the lock keys (Caps 0x14, Num 0x90, Scroll 0x91).
    static bool Special(uint vk) { return (vk >= 0x7C && vk <= 0x87) || (vk >= 0xA6 && vk <= 0xB7) || vk == 0xFF || vk == 0x5B || vk == 0x5C || vk == 0x14 || vk == 0x90 || vk == 0x91; }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct KB { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint t, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string n);

    public static void StartKeys()
    {
        var t = new Thread(() =>
        {
            hookThread = GetCurrentThreadId();
            proc = (c, w, l) =>
            {
                if (c >= 0)
                {
                    var k = (KB)Marshal.PtrToStructure(l, typeof(KB));
                    int msg = w.ToInt32();
                    if (Special(k.vk) && (msg == 0x100 || msg == 0x104))
                        Lines.Enqueue(string.Format("KEY vk=0x{0:X2} scan=0x{1:X2} flags=0x{2:X2}", k.vk, k.scan, k.flags));
                }
                return CallNextHookEx(hook, c, w, l);
            };
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            MSG m;
            while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook);
        });
        t.IsBackground = true;
        t.Start();
    }

    public static void StopKeys() { if (hookThread != 0) PostThreadMessage(hookThread, 0x12, IntPtr.Zero, IntPtr.Zero); }

    // Core Audio: default capture endpoint mute.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { int EnumAudioEndpoints(int f, int s, out IntPtr d); int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev); }
    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr n); int UnregisterControlChangeNotify(IntPtr n); int GetChannelCount(out uint c);
        int SetMasterVolumeLevel(float l, ref Guid g); int SetMasterVolumeLevelScalar(float l, ref Guid g);
        int GetMasterVolumeLevel(out float l); int GetMasterVolumeLevelScalar(out float l);
        int SetChannelVolumeLevel(uint c, float l, ref Guid g); int SetChannelVolumeLevelScalar(uint c, float l, ref Guid g);
        int GetChannelVolumeLevel(uint c, out float l); int GetChannelVolumeLevelScalar(uint c, out float l);
        int SetMute(bool m, ref Guid g); int GetMute(out bool m);
    }

    public static string Mute(int flow)
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev; en.GetDefaultAudioEndpoint(flow, 0, out dev);
            var iid = typeof(IAudioEndpointVolume).GUID; object o;
            dev.Activate(ref iid, 1, IntPtr.Zero, out o);
            bool m; ((IAudioEndpointVolume)o).GetMute(out m);
            float v; ((IAudioEndpointVolume)o).GetMasterVolumeLevelScalar(out v);
            return (m ? "muted" : "on") + " " + Math.Round(v * 100) + "%";
        }
        catch (Exception e) { return "n/a (" + e.GetType().Name + ")"; }
    }
}
'@

function Get-State {
    $cam = (Get-PnpDevice -InstanceId 'USB\VID_30C9&PID_0042*' -ErrorAction SilentlyContinue | Select-Object -First 1).Status
    $tp = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status' -ErrorAction SilentlyContinue).Enabled
    $us = Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\MSI\MSI Center\Component\Base Module\User Scenario' -ErrorAction SilentlyContinue
    $ov = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\MSI\MSI Center\Component\Base Module\GeneralSetting' -ErrorAction SilentlyContinue).OverWolf
    $ps = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes' -ErrorAction SilentlyContinue
    'mic {0} | speaker {1} | camera {2} | touchpad {3} | msi Mode={4} OSD={5} OverWolf={6} | power overlay {7}' -f `
        [FnWatch]::Mute(1), [FnWatch]::Mute(0), $cam, $tp, $us.Mode, $us.OSD, $ov, $ps.ActiveOverlayAcPowerScheme
}

$Log = [IO.Path]::GetFullPath($Log)
New-Item -ItemType Directory -Force (Split-Path $Log) | Out-Null
function Write-Line($t) { $l = "$(Get-Date -Format 'HH:mm:ss.fff')  $t"; $l | Add-Content $Log -Encoding utf8; Write-Host $l }

Write-Line "=== watch started $(Get-Date -Format 'yyyy-MM-dd'), $Minutes min, admin=$(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))"
Write-Line "STATE $(Get-State)"
[FnWatch]::StartWmi()
[FnWatch]::StartKeys()
Write-Host 'Recording. Press each Fn key once, a few seconds apart. Ctrl+C to stop early.'
$end = (Get-Date).AddMinutes($Minutes)
$last = Get-State
try {
    while ((Get-Date) -lt $end) {
        $got = $false
        $line = $null
        while ([FnWatch]::Lines.TryDequeue([ref]$line)) { Write-Line $line; $got = $true }
        if ($got) { Start-Sleep -Milliseconds 900; while ([FnWatch]::Lines.TryDequeue([ref]$line)) { Write-Line $line } }
        $now = Get-State
        if ($now -ne $last) { Write-Line "STATE $now"; $last = $now }
        Start-Sleep -Milliseconds 150
    }
} finally {
    [FnWatch]::StopWmi(); [FnWatch]::StopKeys()
    Write-Line '=== watch ended'
}
