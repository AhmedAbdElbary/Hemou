using System.Runtime.InteropServices;

namespace Hemou.Infrastructure.Knowledge.Parsing;

[StructLayout(LayoutKind.Sequential)]
internal struct JobObjectExtendedLimitInfo
{
    public JobObjectBasicLimitInfo BasicLimitInformation;
    public IoCounters IoInfo;
    public UIntPtr ProcessMemoryLimit;
    public UIntPtr JobMemoryLimit;
    public UIntPtr PeakProcessMemoryUsed;
    public UIntPtr PeakJobMemoryUsed;
}
