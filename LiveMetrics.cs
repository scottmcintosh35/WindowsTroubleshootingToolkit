using System;
using System.Runtime.InteropServices;

namespace WindowsTroubleshootingToolkit;

internal record Reading(double? Cpu, double? Memory, double? Disk, ulong Total, ulong Available, TimeSpan Uptime)
{
    public static string Percent(double? n) => n.HasValue ? $"{n:0}%" : "—";
    public string Capacity => Total == 0 ? "Unavailable" : $"{(Total - Available) / 1073741824d:0.#} of {Total / 1073741824d:0.#} GiB";
    public string Elapsed => $"{Uptime.Days}d {Uptime.Hours:00}h {Uptime.Minutes:00}m";
}

// One sampler per open window. Both CPU and disk need two observations.
internal sealed class LiveMetrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        internal uint Length, Load;
        internal ulong Total, Available, PageTotal, PageFree, VirtualTotal, VirtualFree, ExtendedFree;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct CounterValue
    {
        [FieldOffset(0)] internal uint Status;
        [FieldOffset(8)] internal double Value;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryInfo info);
    [DllImport("pdh.dll")] private static extern uint PdhOpenQueryW(IntPtr source, UIntPtr data, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr data, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue result);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);

    private IntPtr _query, _counter;
    private ulong _previousTotal, _previousIdle;
    private bool _initialized;

    private double? DiskActivity()
    {
        if (!_initialized)
        {
            _initialized = true;
            if (PdhOpenQueryW(IntPtr.Zero, 0, out var query) != 0) return null;
            _query = query;
            if (PdhAddEnglishCounterW(query, @"\PhysicalDisk(_Total)\% Idle Time", 0, out var counter) != 0) return null;
            _counter = counter;
        }
        if (_counter == IntPtr.Zero || PdhCollectQueryData(_query) != 0 ||
            PdhGetFormattedCounterValue(_counter, 0x200, IntPtr.Zero, out var sample) != 0 ||
            sample.Status > 1 || !double.IsFinite(sample.Value)) return null;
        return Math.Clamp(100 - sample.Value, 0, 100);
    }

    internal Reading Sample()
    {
        double? cpu = null, disk = null;
        var info = new MemoryInfo { Length = (uint)Marshal.SizeOf<MemoryInfo>() };
        if (GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            ulong total = kernel + user;
            if (_previousTotal != 0 && total > _previousTotal && idle >= _previousIdle)
                cpu = Math.Clamp(100 - 100d * (idle - _previousIdle) / (total - _previousTotal), 0, 100);
            _previousTotal = total;
            _previousIdle = idle;
        }
        if (!GlobalMemoryStatusEx(ref info)) info = default;
        try { disk = DiskActivity(); }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { }
        return new(cpu, info.Total == 0 ? null : 100d * (info.Total - info.Available) / info.Total,
            disk, info.Total, info.Available, TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _counter = IntPtr.Zero;
    }
}
