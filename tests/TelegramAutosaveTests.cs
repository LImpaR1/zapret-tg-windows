using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class TelegramAutosaveTests
{
    static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static Dictionary<string, object> Read(string path)
    {
        if (!File.Exists(path)) return null;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            return Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    static void WaitFor(Func<bool> condition, string message)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(18))
        {
            Application.DoEvents();
            try { if (condition()) return; } catch (IOException) { }
            Thread.Sleep(35);
        }
        throw new TimeoutException(message);
    }

    static int AvailablePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    static bool Connect(int port)
    {
        try
        {
            using (var client = new TcpClient())
            {
                client.Connect(IPAddress.Loopback, port);
                return true;
            }
        }
        catch (SocketException) { return false; }
    }

    static IEnumerable<Control> Controls(Control parent)
    {
        yield return parent;
        foreach (Control child in parent.Controls)
            foreach (Control control in Controls(child)) yield return control;
    }

    [STAThread]
    static int Main(string[] args)
    {
        string home = Path.Combine(Path.GetTempPath(), "tga-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        Directory.CreateDirectory(home);
        string config = Path.Combine(home, "telegram.json");
        Environment.SetEnvironmentVariable("UNIFIED_APPDATA", home);
        Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME", "TGAutosaveTest-" + Guid.NewGuid().ToString("N"));
        int originalPort = AvailablePort();
        File.WriteAllText(config, Json.Serialize(new
        {
            host = "127.0.0.1",
            port = originalPort,
            secret = "00112233445566778899aabbccddeeff",
            check_updates = false,
            verbose = false,
            no_secure = false
        }));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var app = Assembly.LoadFrom(args[0]);
        var proxy = app.GetType("ZapretDesktop.NativeProxy");
        proxy.GetMethod("Start", Static).Invoke(null, null);
        string session = (string)proxy.GetField("Session", Static).GetValue(null);
        string status = Path.Combine(session, "status.json");
        Directory.CreateDirectory(Path.Combine(home, "fixture-Zapret"));
        var type = app.GetType("ZapretDesktop.MainForm");
        try
        {
            using (var form = (Form)Activator.CreateInstance(type, Instance, null, new object[] { Path.Combine(home, "fixture-Zapret"), false }, null))
            {
                form.Opacity = 0;
                form.ShowInTaskbar = false;
                form.Show();
                type.GetMethod("OpenTelegramSettings", Instance).Invoke(form, null);
                WaitFor(() => (bool)type.GetField("tgLoaded", Instance).GetValue(form) && Connect(originalPort), "Initial proxy did not start");
                var inputs = (Dictionary<string, TextBox>)type.GetField("tgInputs", Instance).GetValue(form);
                var flags = (Dictionary<string, CheckBox>)type.GetField("tgFlags", Instance).GetValue(form);
                var page = (Control)type.GetField("telegramSettings", Instance).GetValue(form);
                var notice = (Label)type.GetField("tgNotice", Instance).GetValue(form);
                var leave = typeof(Control).GetMethod("OnLeave", Instance);
                Check(!Controls(page).OfType<Button>().Any(b => Equals(b.Tag, "button.save") || Equals(b.Tag, "button.cancel")), "Settings page has no Save/Cancel footer actions");

                flags["verbose"].Checked = true;
                WaitFor(() => (bool)Read(config)["verbose"] && notice.Text == "Настройка сохранена.", "Live setting was not applied");
                Check(Connect(originalPort), "Logging toggle saves immediately without restarting the listener");

                inputs["port"].Text = "70000";
                leave.Invoke(inputs["port"], new object[] { EventArgs.Empty });
                WaitFor(() => inputs["port"].Text == originalPort.ToString() && notice.Text.Contains("65535"), "Invalid port was not rejected by the form");
                Check(Convert.ToInt32(Read(config)["port"]) == originalPort && Connect(originalPort), "Invalid input restores the last saved port");

                flags["no_secure"].Checked = true;
                flags["cfproxy"].Checked = !flags["cfproxy"].Checked;
                bool expectedCf = flags["cfproxy"].Checked;
                WaitFor(() => (bool)Read(config)["no_secure"] && (bool)Read(config)["cfproxy"] == expectedCf &&
                    !(bool)type.GetField("applyingTelegramSetting", Instance).GetValue(form), "Queued checkboxes were not both saved");
                Check(notice.Text.Contains("Движок Telegram запущен.") && Connect(originalPort), "Rapid checkbox edits persist and automatically restart the proxy");

                var busy = new TcpListener(IPAddress.Loopback, 0);
                busy.Start();
                int busyPort = ((IPEndPoint)busy.LocalEndpoint).Port;
                try
                {
                    inputs["port"].Text = busyPort.ToString();
                    leave.Invoke(inputs["port"], new object[] { EventArgs.Empty });
                    WaitFor(() => inputs["port"].Text == originalPort.ToString() && !notice.Text.Contains("запущен"), "Occupied port was not rejected");
                    Check(Convert.ToInt32(Read(config)["port"]) == originalPort && Connect(originalPort), "Occupied port leaves the previous listener running");
                }
                finally { busy.Stop(); }

                int newPort = AvailablePort();
                inputs["port"].Text = newPort.ToString(CultureInfo.InvariantCulture);
                var keyDown = typeof(Control).GetMethod("OnKeyDown", Instance);
                keyDown.Invoke(inputs["port"], new object[] { new KeyEventArgs(Keys.Enter) });
                WaitFor(() => Convert.ToInt32(Read(config)["port"]) == newPort && notice.Text.Contains("Движок Telegram запущен."), "Changed port did not apply on Enter");
                Check(Connect(newPort) && !Connect(originalPort), "Enter saves the new port and moves the listener");

                proxy.GetMethod("Send", Static).Invoke(null, new object[] { "stop" });
                WaitFor(() => !(bool)Read(status)["running"], "Manual stop did not complete");
                flags["no_secure"].Checked = false;
                WaitFor(() => !(bool)Read(config)["no_secure"] && notice.Text == "Настройка сохранена.", "Stopped engine setting was not stored");
                Check(!(bool)Read(status)["running"] && !Connect(newPort), "Manual stop remains in effect when changing settings");
            }
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
        finally { proxy.GetMethod("Shutdown", Static).Invoke(null, null); }
    }
}
