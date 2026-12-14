using System;using System.Diagnostics;using System.IO;using System.Linq;using System.Text;using System.Text.RegularExpressions;using System.Runtime.InteropServices;using Microsoft.Win32;using System.ComponentModel;
namespace ZapretDesktop {
internal static class StrategyLauncher {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup {public int cb;public string reserved,desktop,title;public int x,y,width,height,xc,yc,fill,flags;public short show,reserved2;public IntPtr data,input,output,error;}
    [StructLayout(LayoutKind.Sequential)]struct ProcessInfo{public IntPtr process,thread;public int processId,threadId;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string app,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo info);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint timeout);
    [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr handle,out uint code);
    private static readonly Regex EngineCommand = new Regex(@"(?:^|\s)""?(?:%BIN%|%~dp0bin\\)?(winws2?\.exe)""?(?=\s|$)", RegexOptions.IgnoreCase);

    internal static string EngineForStrategy(string file)
    {
        foreach (string raw in File.ReadLines(file))
        {
            string line = raw.Trim();
            if (line.StartsWith("::") || line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)) continue;
            Match match = EngineCommand.Match(line);
            if (match.Success) return match.Groups[1].Value;
        }
        return null;
    }

    internal static string Arguments(string root, string filename)
    {
        string binary;
        return ReadArguments(root, filename, out binary);
    }

    private static string ReadArguments(string root, string filename, out string binary)
    {
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        string file = Path.GetFullPath(Path.Combine(root, filename));
        if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Некорректный путь стратегии.");

        var command = new StringBuilder();
        binary = null;
        foreach (string raw in File.ReadLines(file))
        {
            string line = raw.Trim();
            if (binary == null)
            {
                if (line.StartsWith("::") || line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)) continue;
                Match match = EngineCommand.Match(line);
                if (!match.Success) continue;
                binary = Path.Combine(root, "bin", match.Groups[1].Value);
                line = line.Substring(match.Index + match.Length).TrimStart();
            }
            if (line.Length == 0) continue;
            bool continuation = line.EndsWith("^");
            if (continuation) line = line.Substring(0, line.Length - 1).TrimEnd();
            command.Append(line).Append(' ');
            if (!continuation) break;
        }
        if (binary == null) throw new IOException("В стратегии не найдена команда winws.exe или winws2.exe.");
        if (!File.Exists(binary)) throw new FileNotFoundException("Не найден движок для выбранной стратегии.", binary);

        string settings = Path.Combine(root, "utils", "game_filter.enabled");
        string[] lines = File.Exists(settings) ? File.ReadAllLines(settings) : new string[0];
        string mode = ReadSetting(lines, "mode", lines.Any(line => line.Trim() == "all") ? "all" : "disabled");
        string tcp = ReadSetting(lines, "tcp", "1024-65535");
        string udp = ReadSetting(lines, "udp", "1024-65535");
        string result = command.ToString();
        if (result.Contains("%YoutubeWSOptions%") || result.Contains("%YoutubeWSProfile%"))
            result = ExpandYoutubeSettings(root, result);
        result = result.Replace("%BIN%", Path.Combine(root, "bin") + "\\")
                       .Replace("%LISTS%", Path.Combine(root, "lists") + "\\")
                       .Replace("%LUA%", Path.Combine(root, "lua") + "\\")
                       .Replace("%GameFilterTCP%", mode == "all" || mode == "tcp" ? tcp : "12")
                       .Replace("%GameFilterUDP%", mode == "all" || mode == "udp" ? udp : "12")
                       .Replace("%~dp0", root + "\\").Trim();

        var decoded = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < result.Length; i++)
        {
            char ch = result[i];
            if (ch == '"') quoted = !quoted;
            if (!quoted && ch == '^' && i + 1 < result.Length) ch = result[++i];
            decoded.Append(ch);
        }
        result = decoded.ToString();
        if (Regex.IsMatch(result, @"%[A-Za-z_][A-Za-z0-9_]*%"))
            throw new IOException("В стратегии есть неизвестные переменные.");
        foreach (Match match in Regex.Matches(result, "\"([^\"]+)\""))
        {
            string path = match.Groups[1].Value;
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if ((extension == ".bin" || extension == ".txt" || extension == ".lua") && !File.Exists(path))
                throw new FileNotFoundException("В стратегии отсутствует файл: " + path, path);
        }
        return result;
    }

    private static string ReadSetting(string[] lines, string key, string fallback)
    {
        foreach (string line in lines)
        {
            string[] parts = line.Split(new[] { '=' }, 2);
            if (parts.Length == 2 && String.Equals(parts[0].Trim(), key, StringComparison.OrdinalIgnoreCase))
                return parts[1].Trim();
        }
        return fallback;
    }

    private static string ExpandYoutubeSettings(string root, string arguments)
    {
        const string optionsToken = "%YoutubeWSOptions%";
        const string profileToken = "%YoutubeWSProfile%";
        string settings = Path.Combine(root, "utils", "youtube_ws.enabled");
        string mode = File.Exists(settings) ? ReadSetting(File.ReadAllLines(settings), "mode", "disabled") : "ws-disorder";
        if (!new[] { "ws-fake", "ws-disorder", "ws-disorder2" }.Contains(mode, StringComparer.OrdinalIgnoreCase))
            return arguments.Replace(optionsToken, "").Replace(profileToken, "");

        // Read Flowseal's mode definitions from this release so the options match its Lua files.
        string service = File.ReadAllText(Path.Combine(root, "service.bat"));
        Match definition = Regex.Match(service, @"(?im)^call :youtube_ws_mode " + Regex.Escape(mode) + @" ""([^""]*)""(?: ""([^""]*)"")?\r?$");
        Match options = Regex.Match(service, @"(?im)^set ""YoutubeWSOptions=(.+)""\r?$");
        Match profile = Regex.Match(service, @"(?im)^set ""YoutubeWSProfile=(.+)""\r?$");
        if (!definition.Success || !options.Success || !profile.Success)
            throw new IOException("Не удалось прочитать настройки YouTube WS из service.bat.");
        string optionValue = options.Groups[1].Value.Replace(@"..\lua\", "%LUA%");
        if (definition.Groups[2].Success) optionValue += " " + definition.Groups[2].Value;
        string profileValue = profile.Groups[1].Value.Replace("%YoutubeWSActions%", definition.Groups[1].Value);
        return arguments.Replace(optionsToken, optionValue).Replace(profileToken, profileValue);
    }
    internal static void VerifyModernEngine(string root)
    {
        string binary;
        string arguments = ReadArguments(root, "general.bat", out binary);
        var start = new ProcessStartInfo(binary, "--dry-run " + arguments)
        {
            WorkingDirectory = Path.GetDirectoryName(binary),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (Process process = Process.Start(start))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(20000))
            {
                process.Kill();
                throw new IOException("Проверка нового движка Zapret превысила 20 секунд.");
            }
            if (process.ExitCode == 0) return;
            string detail = (errors.Result + Environment.NewLine + output.Result).Trim();
            if (detail.Length > 1200) detail = detail.Substring(detail.Length - 1200);
            throw new IOException("Новый движок Zapret не прошёл проверку. " + detail);
        }
    }

    internal static void Start(string root,string filename){
        string binary;string arguments=ReadArguments(root,filename,out binary);string directory=Path.Combine(root,".app-logs");Directory.CreateDirectory(directory);string log=Path.Combine(directory,"winws-start.log");
        using(var output=new FileStream(log,FileMode.Create,FileAccess.Write,FileShare.ReadWrite)){
            IntPtr handle=output.SafeFileHandle.DangerousGetHandle();if(!SetHandleInformation(handle,1,1))throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup=new Startup();startup.cb=Marshal.SizeOf(startup);startup.flags=0x100;startup.output=startup.error=handle;ProcessInfo process;
            if(!CreateProcess(binary,new StringBuilder("\""+binary+"\" "+arguments),IntPtr.Zero,IntPtr.Zero,true,0x08000000,IntPtr.Zero,Path.Combine(root,"bin"),ref startup,out process))throw new Win32Exception(Marshal.GetLastWin32Error());
            try{if(WaitForSingleObject(process.process,750)==0){uint code;GetExitCodeProcess(process.process,out code);throw new IOException(Path.GetFileName(binary)+" завершился с кодом "+code+". "+ReadLog(log));}}finally{CloseHandle(process.thread);CloseHandle(process.process);}
        }
    }
    internal static string ReadLog(string log){try{using(var stream=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){if(stream.Length>1000)stream.Seek(-1000,SeekOrigin.End);using(var reader=new StreamReader(stream))return reader.ReadToEnd();}}catch{return "Подробности: "+log;}}
}
}
