using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Studio.Desktop;

internal static class Measurements
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, FaultCount;
        public nuint PeakWorking, Working, PeakPaged, Paged, PeakNonPaged, NonPaged, PageFile,
            PeakPageFile, PrivateCommit, PrivateWorking;
        public ulong SharedCommit;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(nint handle, ref Counters counters, uint size);

    public static object Sample(int[] browsers)
    {
        long bytes = 0;
        int measured = 0;
        var ids = browsers.Append(Environment.ProcessId).Distinct().ToArray();
        foreach (int pid in ids)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var c = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
                if (!GetProcessMemoryInfo(process.Handle, ref c, c.Size) || c.PrivateWorking == 0) continue;
                bytes += (long)c.PrivateWorking;
                measured++;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return new { processes = ids.Length, measured, privateMiB = Math.Round(bytes / 1048576d, 2),
            complete = measured == ids.Length && browsers.Length > 0 };
    }
}
