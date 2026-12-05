using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Hemou.Infrastructure.Knowledge.Parsing;

internal sealed class WindowsJobObject : IDisposable
{
    private const uint JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectCpuRateControlInformation = 15;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint JobObjectLimitJobMemory = 0x00000200;
    private const uint JobObjectCpuRateControlEnable = 0x00000001;
    private const uint JobObjectCpuRateControlHardCap = 0x00000004;

    private IntPtr _handle;

    private WindowsJobObject(IntPtr handle)
    {
        _handle = handle;
    }

    public static WindowsJobObject? TryCreateAndAssign(
        Process process,
        long memoryLimitBytes,
        double cpuLimitCores)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        return TryCreateAndAssignWindows(process, memoryLimitBytes, cpuLimitCores);
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    [SupportedOSPlatform("windows")]
    private static WindowsJobObject? TryCreateAndAssignWindows(
        Process process,
        long memoryLimitBytes,
        double cpuLimitCores)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
            return null;

        try
        {
            var info = new JobObjectExtendedLimitInfo
            {
                BasicLimitInformation = new JobObjectBasicLimitInfo
                {
                    LimitFlags = JobObjectLimitKillOnJobClose | JobObjectLimitJobMemory
                },
                JobMemoryLimit = (UIntPtr)Math.Max(64L * 1024 * 1024, memoryLimitBytes)
            };

            var infoSize = Marshal.SizeOf<JobObjectExtendedLimitInfo>();
            var infoPtr = Marshal.AllocHGlobal(infoSize);
            try
            {
                Marshal.StructureToPtr(info, infoPtr, false);
                SetInformationJobObject(job, JobObjectExtendedLimitInformation, infoPtr, (uint)infoSize);
            }
            finally
            {
                Marshal.FreeHGlobal(infoPtr);
            }

            if (cpuLimitCores > 0 && Environment.ProcessorCount > 0)
            {
                var cpuPercent = Math.Clamp((int)Math.Round((cpuLimitCores / Environment.ProcessorCount) * 10_000.0), 100, 10_000);
                var cpuInfo = new JobObjectCpuRateControlInfo
                {
                    ControlFlags = JobObjectCpuRateControlEnable | JobObjectCpuRateControlHardCap,
                    CpuRate = (uint)cpuPercent
                };
                var cpuSize = Marshal.SizeOf<JobObjectCpuRateControlInfo>();
                var cpuPtr = Marshal.AllocHGlobal(cpuSize);
                try
                {
                    Marshal.StructureToPtr(cpuInfo, cpuPtr, false);
                    SetInformationJobObject(job, JobObjectCpuRateControlInformation, cpuPtr, (uint)cpuSize);
                }
                finally
                {
                    Marshal.FreeHGlobal(cpuPtr);
                }
            }

            if (!AssignProcessToJobObject(job, process.Handle))
            {
                CloseHandle(job);
                return null;
            }

            return new WindowsJobObject(job);
        }
        catch
        {
            CloseHandle(job);
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob,
        uint jobObjectInfoClass,
        IntPtr lpJobObjectInfo,
        uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInfo
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInfo
    {
        public JobObjectBasicLimitInfo BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectCpuRateControlInfo
    {
        public uint ControlFlags;
        public uint CpuRate;
    }
}
