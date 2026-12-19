using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MineImatorSimplyRemade.core.log;

internal static class WindowsLogConsole
{
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    private static bool _initialized;

    public static bool IsAvailable { get; private set; }

    public static void Initialize()
    {
        if (_initialized)
            return;

        _initialized = true;

        if (!OperatingSystem.IsWindows())
            return;

        if (GetConsoleWindow() != IntPtr.Zero)
        {
            IsAvailable = true;
            return;
        }

        if (!AllocConsole())
        {
            IsAvailable = GetConsoleWindow() != IntPtr.Zero;
            return;
        }

        SafeFileHandle? outputHandle = null;
        try
        {
            outputHandle = OpenConsoleOutput();
            if (outputHandle.IsInvalid || outputHandle.IsClosed)
                throw new InvalidOperationException("Could not open the allocated console screen buffer.");

            TextWriter consoleWriter = new WindowsConsoleTextWriter(outputHandle);
            Console.SetOut(consoleWriter);
            Console.SetError(consoleWriter);
            IsAvailable = true;
        }
        catch
        {
            outputHandle?.Dispose();
            FreeConsole();
        }
    }

    private static SafeFileHandle OpenConsoleOutput()
    {
        IntPtr handle = CreateFile("CONOUT$", GenericWrite, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return new SafeFileHandle(handle, ownsHandle: true);
    }

    private sealed class WindowsConsoleTextWriter(SafeFileHandle handle) : TextWriter
    {
        private readonly object _writeLock = new();

        public override Encoding Encoding => Encoding.Unicode;

        public override void Write(char value) => Write(value.ToString());

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            WriteToConsole(value);
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            if (!buffer.IsEmpty)
                WriteToConsole(buffer.ToString());
        }

        public override void WriteLine(string? value) => Write((value ?? string.Empty) + "\r\n");

        public override void WriteLine() => Write("\r\n");

        public override void Flush()
        {
        }

        private void WriteToConsole(string value)
        {
            lock (_writeLock)
            {
                try
                {
                    int offset = 0;
                    while (offset < value.Length)
                    {
                        int count = Math.Min(value.Length - offset, 16_384);
                        string chunk = value.Substring(offset, count);
                        if (!WriteConsole(handle, chunk, (uint)chunk.Length, out uint written, IntPtr.Zero) || written == 0)
                            return;

                        offset += (int)written;
                    }
                }
                catch
                {
                    // Console output must never interfere with file logging or application startup.
                }
            }
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "WriteConsoleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WriteConsole(SafeFileHandle consoleOutput, string buffer, uint charactersToWrite,
        out uint charactersWritten, IntPtr reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

}