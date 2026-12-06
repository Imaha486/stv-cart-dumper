using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace StvDumperGUI;

/// <summary>Minimal Win32 serial port (no NuGet dependency). Read-only use with a large driver buffer.</summary>
public sealed class Win32Serial : IDisposable
{
    readonly SafeFileHandle _h;

    public Win32Serial(string portName, int baud = 115200)
    {
        string path = portName.StartsWith(@"\\.\") ? portName : @"\\.\" + portName;
        _h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (_h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), portName + " を開けません");
        if (!SetupComm(_h, 1 << 20, 1 << 16)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var dcb = new DCB(); dcb.DCBlength = (uint)Marshal.SizeOf<DCB>();
        if (!GetCommState(_h, ref dcb)) throw new Win32Exception(Marshal.GetLastWin32Error());
        dcb.BaudRate = (uint)baud; dcb.ByteSize = 8; dcb.Parity = 0; dcb.StopBits = 0;
        dcb.Flags = 0x0001 /*fBinary*/ | (1u << 4) /*fDtrControl = DTR_CONTROL_ENABLE*/;
        if (!SetCommState(_h, ref dcb)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var to = new COMMTIMEOUTS { ReadIntervalTimeout = 20, ReadTotalTimeoutConstant = 200, ReadTotalTimeoutMultiplier = 0 };
        if (!SetCommTimeouts(_h, ref to)) throw new Win32Exception(Marshal.GetLastWin32Error());
        PurgeComm(_h, 0x0008 | 0x0004); // PURGE_RXCLEAR | PURGE_TXCLEAR
    }

    public int Read(byte[] buf, int offset, int count)
    {
        unsafe
        {
            fixed (byte* p = &buf[offset])
            {
                if (!ReadFile(_h, p, count, out int n, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new Win32Exception(err, "読み取りエラー（RP2040-Zero が抜けた可能性）");
                }
                return n;
            }
        }
    }

    public void Dispose() => _h.Dispose();

    public static string[] ListPorts()
    {
        var list = new List<string>();
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (k != null) foreach (var v in k.GetValueNames()) { var s = k.GetValue(v) as string; if (!string.IsNullOrEmpty(s)) list.Add(s); }
        }
        catch { }
        list.Sort((a, b) => { int ia = int.TryParse(a.Replace("COM", ""), out var x) ? x : 0; int ib = int.TryParse(b.Replace("COM", ""), out var y) ? y : 0; return ia.CompareTo(ib); });
        return list.ToArray();
    }

    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    struct DCB
    {
        public uint DCBlength, BaudRate, Flags;
        public ushort wReserved, XonLim, XoffLim;
        public byte ByteSize, Parity, StopBits, XonChar, XoffChar, ErrorChar, EofChar, EvtChar;
        public ushort wReserved1;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct COMMTIMEOUTS { public uint ReadIntervalTimeout, ReadTotalTimeoutMultiplier, ReadTotalTimeoutConstant, WriteTotalTimeoutMultiplier, WriteTotalTimeoutConstant; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetupComm(SafeFileHandle h, uint inQueue, uint outQueue);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetCommState(SafeFileHandle h, ref DCB dcb);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetCommState(SafeFileHandle h, ref DCB dcb);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetCommTimeouts(SafeFileHandle h, ref COMMTIMEOUTS t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PurgeComm(SafeFileHandle h, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool ReadFile(SafeFileHandle h, byte* buf, int n, out int read, IntPtr overlapped);
}
