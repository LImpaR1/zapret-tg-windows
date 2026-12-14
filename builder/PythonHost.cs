using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class PythonHost
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr library, string symbol);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PythonMain(int count, IntPtr values);

    public static int Main(string[] args)
    {
        string home = AppDomain.CurrentDomain.BaseDirectory;
        IntPtr dll = LoadLibrary(Path.Combine(home, "python312.dll"));
        if (dll == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var main = (PythonMain)Marshal.GetDelegateForFunctionPointer(GetProcAddress(dll, "Py_Main"), typeof(PythonMain));
        string[] command = new string[args.Length + 1];
        command[0] = Assembly.GetExecutingAssembly().Location;
        args.CopyTo(command, 1);
        var strings = new IntPtr[command.Length];
        IntPtr argv = Marshal.AllocHGlobal((strings.Length + 1) * IntPtr.Size);
        try
        {
            for (int i = 0; i < strings.Length; i++)
            {
                strings[i] = Marshal.StringToHGlobalUni(command[i]);
                Marshal.WriteIntPtr(argv, i * IntPtr.Size, strings[i]);
            }
            Marshal.WriteIntPtr(argv, strings.Length * IntPtr.Size, IntPtr.Zero);
            return main(strings.Length, argv);
        }
        finally
        {
            foreach (IntPtr value in strings) Marshal.FreeHGlobal(value);
            Marshal.FreeHGlobal(argv);
        }
    }
}
