using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32.SafeHandles;

namespace NOWT.Helpers;

// Only one NOWT runs at a time. Opening it while it's already running (say, hidden in the
// tray) brings up the running copy instead of starting a second one, which would ask Riot for
// everything twice and get NOWT rate limited. Copies of versions from before this existed are
// closed when it starts, such as one left in the tray when NOWT was updated.
public static class SingleInstance
{
    // Local\ names are per Windows sign-in, so everyone signed in to the PC can run their own.
    private const string EventName = @"Local\NOWT.SingleInstance";

    private static ShowEvent _show;
    private static RegisteredWaitHandle _listening;

    // Returns true if this is the only copy running. Otherwise asks the running copy to show its
    // window and returns false: this copy should then exit.
    public static bool Claim()
    {
        SafeWaitHandle handle;
        int error;
        try
        {
            handle = CreateEventReachableByAllCopies(out error);
        }
        catch (Exception e)
        {
            // Never keeps NOWT from starting.
            Constants.Log.Error("SingleInstance: couldn't check for a running copy: {e}", e);
            return true;
        }

        if (handle.IsInvalid)
        {
            Constants.Log.Error("SingleInstance: couldn't reach the running copy ({Error})", error);
            if (error != AccessDenied)
                return true;
            MessageBox.Show(
                "NOWT is already running. Open it from its icon in the system tray, next to the clock.",
                "NOWT",
                MessageBoxButton.OK,
                MessageBoxImage.Information
            );
            return false;
        }

        if (error != AlreadyExists)
        {
            _show = new ShowEvent(handle);
            return true;
        }

        // Lets the running copy bring its window to the front: Windows only allows that to the
        // app you just opened, which is this one.
        AllowSetForegroundWindow(AnyProcess);
        SetEvent(handle);
        handle.Dispose();
        return false;
    }

    // In the running copy: calls show (on the UI thread) each time NOWT is opened again.
    public static void Listen(Action show)
    {
        if (_show is null || _listening is not null)
            return;
        _listening = ThreadPool.RegisterWaitForSingleObject(
            _show,
            (_, _) => Application.Current?.Dispatcher.InvokeAsync(show),
            null,
            Timeout.Infinite,
            false
        );
    }

    // Closes copies of NOWT that were already running when this one started. They're from
    // versions before this one: a copy of this version would have been found by Claim. Each is
    // asked to close the way Windows asks apps when you sign out, so it removes its tray icon,
    // and is stopped if it doesn't.
    public static void CloseOlderCopies() => Task.Run(CloseOlderCopiesNow);

    private static void CloseOlderCopiesNow()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var product = me.MainModule?.FileVersionInfo.ProductName;
            var unreachable = 0;
            foreach (var other in Process.GetProcessesByName(me.ProcessName))
            {
                using (other)
                {
                    if (other.Id == me.Id)
                        continue;
                    try
                    {
                        if (other.StartTime >= me.StartTime || other.MainModule?.FileVersionInfo.ProductName != product)
                            continue;
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        // Running as administrator, so this copy can't see or close it.
                        unreachable++;
                        continue;
                    }

                    try
                    {
                        AskToClose(other.Id);
                        if (!other.WaitForExit(8000))
                            other.Kill();
                        Constants.Log.Information("Closed an older copy of NOWT that was still running");
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        Constants.Log.Warning("SingleInstance: couldn't close an older copy: {e}", e.Message);
                    }
                }
            }

            if (unreachable > 0)
                Application.Current?.Dispatcher.InvokeAsync(
                    () =>
                        MessageBox.Show(
                            "An older copy of NOWT is still running in the system tray. Right-click its icon, next to the clock, and choose Exit.",
                            "NOWT",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information
                        )
                );
        }
        catch (Exception e)
        {
            Constants.Log.Error("SingleInstance: closing older copies failed: {e}", e);
        }
    }

    // Sends a process's windows what Windows sends when you sign out: NOWT closes for real then
    // rather than hiding in the tray.
    private static void AskToClose(int processId)
    {
        var windows = new List<IntPtr>();
        EnumWindows(
            (window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner == processId)
                    windows.Add(window);
                return true;
            },
            IntPtr.Zero
        );
        foreach (var window in windows)
            SendMessageTimeout(window, QueryEndSession, IntPtr.Zero, CloseApp, AbortIfHung, 3000, out _);
        foreach (var window in windows)
            SendMessageTimeout(window, EndSession, (IntPtr)1, CloseApp, AbortIfHung, 3000, out _);
    }

    // Every copy you run can open it, whether or not it runs as administrator: your account gets
    // full access, and its integrity label is medium, the level apps normally run at. (Made by a
    // copy run as administrator, it would otherwise be labelled high and shut out normal copies.)
    private static SafeWaitHandle CreateEventReachableByAllCopies(out int error)
    {
        var user = WindowsIdentity.GetCurrent().User!.Value;
        var sddl = $"D:(A;;GA;;;{user})(A;;GA;;;SY)S:(ML;;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out var descriptor, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                Descriptor = descriptor
            };
            var handle = CreateEvent(ref attributes, false, false, EventName);
            error = Marshal.GetLastWin32Error();
            return handle;
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    private sealed class ShowEvent : WaitHandle
    {
        public ShowEvent(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    private const int AccessDenied = 5;
    private const int AlreadyExists = 183;
    private const int AnyProcess = -1;
    private const uint QueryEndSession = 0x0011;
    private const uint EndSession = 0x0016;
    private static readonly IntPtr CloseApp = (IntPtr)0x1;
    private const uint AbortIfHung = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string sddl,
        uint revision,
        out IntPtr descriptor,
        IntPtr size
    );

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeWaitHandle CreateEvent(
        ref SecurityAttributes attributes,
        bool manualReset,
        bool initialState,
        string name
    );

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetEvent(SafeWaitHandle handle);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result
    );
}
