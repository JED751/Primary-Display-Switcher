using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class TogglePrimaryDisplay
{
    private const uint QueryActivePaths = 0x00000002;
    private const uint QueryVirtualMode = 0x00000010;
    private const uint QueryVirtualRefreshRate = 0x00000040;
    private const uint PathSupportsVirtualMode = 0x00000008;
    private const uint SourceMode = 1;
    private const uint UseSuppliedConfig = 0x00000020;
    private const uint Validate = 0x00000040;
    private const uint Apply = 0x00000080;
    private const uint SaveToDatabase = 0x00000200;
    private const uint SetVirtualModeAware = 0x00008000;
    private const uint SetVirtualRefreshRateAware = 0x00020000;
    private const int InsufficientBuffer = 122;

    // LUID is two 32-bit fields in the Windows ABI.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PathSource
    {
        public long AdapterId;
        public uint Id, ModeIndex, StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PathTarget
    {
        public long AdapterId;
        public uint Id, ModeIndex, OutputTechnology, Rotation, Scaling;
        public uint RefreshNumerator, RefreshDenominator, ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Path
    {
        public PathSource Source;
        public PathTarget Target;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private unsafe struct Mode
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public long AdapterId;
        // Keep the complete native union, including target timings and desktop image modes.
        [FieldOffset(16)] public fixed byte Payload[48];
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags, ref uint pathCount, [Out] Path[] paths,
        ref uint modeCount, [Out] Mode[] modes, IntPtr topology);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(
        uint pathCount, [In] Path[] paths, uint modeCount, [In] Mode[] modes, uint flags);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 1 || (args.Length == 1 && args[0] != "--check"))
                throw new InvalidOperationException("The only supported argument is --check.");

            // Ignore a second launch while a display change is in progress.
            bool ownsMutex;
            using (var mutex = new Mutex(true, @"Local\TogglePrimaryDisplay", out ownsMutex))
            {
                if (!ownsMutex)
                    return 0;
                try
                {
                    SwapPrimary(args.Length == 1);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
            return 0;
        }
        catch (Exception error)
        {
#if CONSOLE_CHECK
            Console.Error.WriteLine(error.Message);
#else
            MessageBox.Show(error.Message, "Toggle Primary Display",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
#endif
            return 1;
        }
    }

    private static void SwapPrimary(bool checkOnly)
    {
        if (Marshal.SizeOf(typeof(PathSource)) != 20 || Marshal.SizeOf(typeof(Path)) != 72 ||
            Marshal.SizeOf(typeof(Mode)) != 64)
            throw new InvalidOperationException("The Windows display structures have an unexpected size.");

        Path[] paths;
        Mode[] modes;
        uint modeCount;
        ReadDisplayConfiguration(out paths, out modes, out modeCount);

        int first = GetSourceIndex(paths[0], modes, modeCount);
        int second = GetSourceIndex(paths[1], modes, modeCount);
        bool firstIsPrimary = modes[first].X == 0 && modes[first].Y == 0;
        bool secondIsPrimary = modes[second].X == 0 && modes[second].Y == 0;
        if (firstIsPrimary == secondIsPrimary)
            throw new InvalidOperationException("Set both monitors to Extend in Windows Display settings.");

        // Windows treats the monitor at (0, 0) as primary. Shift both coordinates
        // by the same amount so the monitors stay in the same relative positions.
        int nextPrimary = firstIsPrimary ? second : first;
        int offsetX = modes[nextPrimary].X;
        int offsetY = modes[nextPrimary].Y;
        modes[first].X -= offsetX;
        modes[first].Y -= offsetY;
        modes[second].X -= offsetX;
        modes[second].Y -= offsetY;

        const uint flags = UseSuppliedConfig | SetVirtualModeAware | SetVirtualRefreshRateAware;
        CheckResult(SetDisplayConfig(2, paths, modeCount, modes, flags | Validate),
            "Windows could not validate the new display layout");
        if (!checkOnly)
            CheckResult(SetDisplayConfig(2, paths, modeCount, modes, flags | Apply | SaveToDatabase),
                "Windows could not switch the primary display");
    }

    private static void ReadDisplayConfiguration(out Path[] paths, out Mode[] modes, out uint modeCount)
    {
        const uint flags = QueryActivePaths | QueryVirtualMode | QueryVirtualRefreshRate;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            uint pathCount;
            CheckResult(GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount),
                "Windows could not read the display configuration");
            paths = new Path[Math.Max(pathCount, 1)];
            modes = new Mode[Math.Max(modeCount, 1)];
            int result = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (result == InsufficientBuffer)
                continue; // A display was connected or disconnected during enumeration.

            CheckResult(result, "Windows could not read the active displays");
            if (pathCount != 2)
                throw new InvalidOperationException("This utility needs exactly two active displays. Windows reported " +
                    pathCount + ".");
            return;
        }
        throw new InvalidOperationException("The display configuration kept changing. Try again once it settles.");
    }

    private static int GetSourceIndex(Path path, Mode[] modes, uint modeCount)
    {
        uint index = path.Source.ModeIndex;
        if ((path.Flags & PathSupportsVirtualMode) != 0)
            index >>= 16; // A virtual-aware path stores the source mode index in the upper 16 bits.

        if (index >= modeCount || modes[index].Type != SourceMode ||
            modes[index].AdapterId != path.Source.AdapterId || modes[index].Id != path.Source.Id)
            throw new InvalidOperationException("Windows did not return a usable desktop mode for both displays.");
        return (int)index;
    }

    private static void CheckResult(int result, string operation)
    {
        if (result != 0)
            throw new InvalidOperationException(operation + ". " +
                new Win32Exception(result).Message + " (Windows error " + result + ")");
    }
}
