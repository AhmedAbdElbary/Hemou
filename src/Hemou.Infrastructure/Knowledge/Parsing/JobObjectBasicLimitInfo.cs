using System.Runtime.InteropServices;

namespace Hemou.Infrastructure.Knowledge.Parsing;

[StructLayout(LayoutKind.Sequential)]
internal struct JobObjectBasicLimitInfo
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
