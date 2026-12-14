using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static class BuildCheck
{
    const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static object Call(Type type, string name, params object[] values)
    {
        try { return type.GetMethod(name, Methods).Invoke(null, values); }
        catch (TargetInvocationException exception) { throw exception.InnerException; }
    }

    static Dictionary<string, object> ReadState(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            return Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
    }

    static int AvailablePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string home = Path.GetFullPath(args[3]);
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("UNIFIED_APPDATA", home);
        Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME", "ZapretBuilderCheck-" + Guid.NewGuid().ToString("N"));
        var app = Assembly.LoadFrom(args[0]);
        var bundle = app.GetType("ZapretDesktop.BundleSetup", true);
        var launcher = app.GetType("ZapretDesktop.StrategyLauncher", true);
        var proxy = app.GetType("ZapretDesktop.NativeProxy", true);
        string archive = null;
        object[] unpack = { null, null };
        try
        {
            if ((string)Call(bundle, "EmbeddedTag") != args[1])
                throw new IOException("Версия встроенного Zapret отличается от выбранного ZIP.");
            archive = (string)Call(bundle, "ExtractEmbeddedArchive");
            unpack[0] = archive;
            string source = (string)Call(bundle, "Unpack", unpack);
            string engine = Path.Combine(home, "zapret");
            Call(bundle, "Apply", source, engine, args[1]);
            if (!(bool)Call(bundle, "Valid", engine))
                throw new IOException("Приложение не смогло развернуть встроенный Zapret.");
            string engineName = Path.GetFileName((string)Call(bundle, "EnginePath", engine));
            var strategies = Directory.GetFiles(engine, "general*.bat");
            foreach (string file in strategies)
            {
                if (!String.Equals((string)Call(launcher, "EngineForStrategy", file), engineName, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Стратегия использует другой движок: " + Path.GetFileName(file));
                Call(launcher, "Arguments", engine, Path.GetFileName(file));
            }
            Console.WriteLine("Встроенный Zapret {0}: проверено стратегий {1}.", args[1], strategies.Length);

            int port = AvailablePort();
            File.WriteAllText(Path.Combine(home, "telegram.json"), Json.Serialize(new
            {
                host = "127.0.0.1", port = port, secret = Guid.NewGuid().ToString("N"),
                check_updates = false, cfproxy = false, cfproxy_user_domain_enabled = true,
                cfproxy_user_domain = new[] { "local.example" }, autostart = false
            }));
            Call(proxy, "Start");
            string session = (string)proxy.GetField("Session", Methods).GetValue(null);
            string status = Path.Combine(session, "status.json");
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(15))
            {
                var error = (string)proxy.GetField("Error", Methods).GetValue(null);
                if (!String.IsNullOrEmpty(error)) throw new IOException(error);
                if (File.Exists(status))
                {
                    var state = ReadState(status);
                    if (Convert.ToString(state["version"]).TrimStart('v') != args[2].TrimStart('v'))
                        throw new IOException("Запущена другая версия TG WS Proxy.");
                    if (Convert.ToBoolean(state["running"]))
                    {
                        try
                        {
                            using (var client = new TcpClient()) client.Connect(IPAddress.Loopback, port);
                            CheckAutosave(proxy, session);
                            Console.WriteLine("TG WS Proxy {0}: запуск и автосохранение проверены.", args[2]);
                            return 0;
                        }
                        catch (SocketException) { }
                    }
                }
                Thread.Sleep(150);
            }
            throw new IOException("Встроенный TG WS Proxy не открыл тестовый порт.");
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            Call(proxy, "Shutdown");
            if (unpack[1] != null) Call(bundle, "DeleteStage", unpack[1]);
            if (archive != null) Call(bundle, "DeleteDownload", archive);
        }
    }

    static void CheckAutosave(Type proxy, string session)
    {
        string id = (string)Call(proxy, "Request", "apply-setting", new { key = "verbose", value = true });
        string reply = Path.Combine(session, "reply-" + id + ".json");
        var deadline = Stopwatch.StartNew();
        do
        {
            if (File.Exists(reply))
            {
                var result = ReadState(reply);
                if (!Convert.ToBoolean(result["ok"]))
                    throw new IOException("Ошибка применения настройки прокси: " + result["message"]);
                return;
            }
            Thread.Sleep(100);
        } while (deadline.Elapsed < TimeSpan.FromSeconds(5));
        throw new IOException("Встроенный прокси не подтвердил автосохранение.");
    }
}
