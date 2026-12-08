using System;
using System.Runtime.InteropServices;
using System.Text;

namespace RivalTowerProbe
{
    /// <summary>The same fields in the same order as <c>ProbeSample</c> in the Rust library.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProbeSample
    {
        public int GameMode;
        public double StageCurrentTime;
        public byte Shakedown;
        public long PacketUid;
        public int RouteId;
        public double StageProgress;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProbeBuffer
    {
        public IntPtr Ptr;
        public int Len;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void ProbeCallback(IntPtr text, int len);

    /// <summary>
    /// The Rust library's exports. Windows resolves "rival_probe" to the copy that <see cref="Load"/> put into the
    /// process by its full path, so the 32-bit and 64-bit files can share one name in two folders.
    /// </summary>
    internal static unsafe class Native
    {
        private const string Dll = "rival_probe";

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string path);

        /// <summary>Loads the library from its full path. Returns null when it loaded, or why it did not.</summary>
        public static string? Load(string path)
        {
            if (LoadLibraryW(path) != IntPtr.Zero)
                return null;
            var error = Marshal.GetLastWin32Error();
            return $"LoadLibrary failed with Windows error {error}: {new System.ComponentModel.Win32Exception(error).Message}";
        }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int probe_init(byte* path, int len);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_pointer_bits();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_add(int a, int b);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ProbeBuffer* probe_echo(byte* text, int len);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void probe_buffer_free(ProbeBuffer* buffer);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_sample_size();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ProbeBuffer* probe_sample_offsets();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ProbeBuffer* probe_sample_read(ProbeSample* sample);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern ulong probe_push(ProbeSample* sample);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void probe_set_callback(ProbeCallback? callback);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_start(ushort port);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_stop();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ProbeBuffer* probe_status();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ProbeBuffer* probe_https_get(byte* url, int len);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_panic_caught();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int probe_panic_thread();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void probe_panic_uncaught();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void probe_fault();

        public static int Init(string logPath)
        {
            var bytes = Encoding.UTF8.GetBytes(logPath);
            fixed (byte* p = bytes)
                return probe_init(p, bytes.Length);
        }

        public static string Echo(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            fixed (byte* p = bytes)
                return Take(probe_echo(p, bytes.Length));
        }

        public static string HttpsGet(string url)
        {
            var bytes = Encoding.UTF8.GetBytes(url);
            fixed (byte* p = bytes)
                return Take(probe_https_get(p, bytes.Length));
        }

        public static string SampleOffsets() => Take(probe_sample_offsets());

        public static string SampleRead(ProbeSample sample) => Take(probe_sample_read(&sample));

        public static string Status() => Take(probe_status());

        /// <summary>.NET Framework has no PtrToStringUTF8, so the bytes are copied out and decoded here.</summary>
        public static string Text(IntPtr ptr, int len)
        {
            if (ptr == IntPtr.Zero || len <= 0)
                return "";
            var bytes = new byte[len];
            Marshal.Copy(ptr, bytes, 0, len);
            return Encoding.UTF8.GetString(bytes);
        }

        private static string Take(ProbeBuffer* buffer)
        {
            if (buffer == null)
                return "(null: Rust caught a panic)";
            try
            {
                return Text(buffer->Ptr, buffer->Len);
            }
            finally
            {
                probe_buffer_free(buffer);
            }
        }
    }
}
