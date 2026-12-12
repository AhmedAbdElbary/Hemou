using System.Runtime.InteropServices;

namespace Hemou.Infrastructure.Knowledge.Parsing;

[StructLayout(LayoutKind.Sequential)]
internal struct JobObjectCpuRateControlInfo
{
    public uint ControlFlags;
    public uint CpuRate;
}
