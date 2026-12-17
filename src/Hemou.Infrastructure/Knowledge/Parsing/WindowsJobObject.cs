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
            bool memoryOk;
            try
            {
                Marshal.StructureToPtr(info, infoPtr, false);
                memoryOk = SetInformationJobObject(job, JobObjectExtendedLimitInformation, infoPtr, (uint)infoSize);
            }
            finally
            {
                Marshal.FreeHGlobal(infoPtr);
            }

            if (!memoryOk)
            {
                CloseHandle(job);
                return null;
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
                bool cpuOk;
                try
                {
                    Marshal.StructureToPtr(cpuInfo, cpuPtr, false);
                    cpuOk = SetInformationJobObject(job, JobObjectCpuRateControlInformation, cpuPtr, (uint)cpuSize);
                }
                finally
                {
                    Marshal.FreeHGlobal(cpuPtr);
                }

                if (!cpuOk)
                {
                    CloseHandle(job);
                    return null;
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
}
