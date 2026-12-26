using System;
using System.Runtime.InteropServices;

namespace XiaoXiDeltaGC
{
    internal static class EtlNative
    {
        public const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        public const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000;
        public const ulong INVALID_PROCESSTRACE_HANDLE = ulong.MaxValue;

        [StructLayout(LayoutKind.Sequential)]
        public struct EVENT_HEADER
        {
            public ushort Size, HeaderType, Flags, EventProperty;
            public uint ThreadId, ProcessId;
            public long TimeStamp;
            public Guid ProviderId;
            public ushort Id;
            public byte Version, Channel, Level, Opcode;
            public ushort Task;
            public ulong Keyword;
            public uint KernelTime, UserTime;
            public Guid ActivityId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ETW_BUFFER_CONTEXT { public ushort ProcessorIndex, LoggerId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct EVENT_RECORD
        {
            public EVENT_HEADER EventHeader;
            public ETW_BUFFER_CONTEXT BufferContext;
            public ushort ExtendedDataCount, UserDataLength;
            public IntPtr ExtendedData, UserData, UserContext;
        }

        [StructLayout(LayoutKind.Explicit, Size = 0x1C0)]
        public struct EVENT_TRACE_LOGFILEW
        {
            [FieldOffset(0x000)] public IntPtr LogFileName;
            [FieldOffset(0x01C)] public uint ProcessTraceMode;
            [FieldOffset(0x1A8)] public IntPtr EventRecordCallback;
            [FieldOffset(0x1B0)] public IntPtr BufferCallback;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void EventRecordCallback(ref EVENT_RECORD ev);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate uint BufferCallback(IntPtr logfile);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern ulong OpenTraceW(ref EVENT_TRACE_LOGFILEW logfile);
        [DllImport("advapi32.dll")]
        public static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        public static extern uint CloseTrace(ulong handle);
    }
}
