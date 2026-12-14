using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;

internal static class FlowsealUpdateTests
{
    static Assembly app;

    static object Call(string type, string name, params object[] args)
    {
        try
        {
            return app.GetType("ZapretDesktop." + type).GetMethod(name,
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }

    static void Main(string[] args)
    {
        app = Assembly.LoadFrom(args[0]);
        object[] unpack = { args[1], null };
        string work = Path.Combine(Path.GetTempPath(), "zapret-flowseal-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("UNIFIED_APPDATA", Path.Combine(work, "app data"));
        try
        {
            string v2 = (string)Call("BundleSetup", "Unpack", unpack);
            string root = Path.Combine(work, "App with spaces");
            Call("BundleSetup", "Apply", args[2], root, "1.10.4");
            string oldArgs = (string)Call("StrategyLauncher", "Arguments", root, "general.bat");
            Check(oldArgs.Contains("--dpi-desync"), "Classic strategy should still parse");
            string userList = Path.Combine(root, "lists", "list-general-user.txt");
            string updateFlag = Path.Combine(root, "utils", "check_updates.enabled");
            string customStrategy = Path.Combine(root, "general (private legacy).bat");
            File.Copy(Path.Combine(root, "general.bat"), customStrategy);
            File.WriteAllText(userList, "kept.example");
            File.Delete(updateFlag);
            File.WriteAllText(Path.Combine(root, "utils", "game_filter.enabled"), "mode=tcp\r\ntcp=2000-2100\r\nudp=80");
            oldArgs = (string)Call("StrategyLauncher", "Arguments", root, "general.bat");
            try
            {
                Call("BundleSetup", "ApplyAndVerify", v2, root, "2.0.0",
                    (Action)delegate { throw new IOException("simulated service startup failure"); });
                throw new Exception("rollback should rethrow");
            }
            catch (IOException ex) { Check(ex.Message == "simulated service startup failure", ex.Message); }
            Check((string)Call("BundleSetup", "CurrentTag", root) == "1.10.4", "rollback retains release tag");
            Check(File.Exists(Path.Combine(root, "bin", "winws.exe")), "rollback restores classic executable");
            Check(!File.Exists(Path.Combine(root, "bin", "winws2.exe")), "rollback removes added executable");
            Check((string)Call("StrategyLauncher", "Arguments", root, "general.bat") == oldArgs, "rollback restores classic strategy");

            Call("BundleSetup", "Apply", v2, root, "2.0.0");
            Check((string)Call("BundleSetup", "CurrentTag", root) == "2.0.0", "migration records release tag");
            Check(!File.Exists(Path.Combine(root, "bin", "winws.exe")), "classic executable no longer selected");
            Check(File.Exists(customStrategy), "custom classic strategy remains available for rollback");
            Check(File.ReadAllText(userList) == "kept.example", "migration preserves user list");
            Check(!File.Exists(updateFlag), "migration respects disabled auto-update check");

            var strategies = ((IEnumerable)Call("MainForm", "DiscoverStrategies", root)).Cast<object>().ToArray();
            int expected = Directory.GetFiles(v2, "general*.bat").Length;
            Check(expected == strategies.Length, "only new compatible strategies should be offered");
            foreach (string config in Directory.GetFiles(v2, "general*.bat"))
            {
                string cmd = (string)Call("StrategyLauncher", "Arguments", root, Path.GetFileName(config));
                Check(cmd.Contains("zapret-antidpi.lua") && cmd.Contains("--template=i") && cmd.Contains("2000-2100"), "launcher reads Lua and game ports");
                Check(!cmd.Contains("%YoutubeWS") && !cmd.Contains("%LUA%"), "variables fully expanded");
            }

            string yt = Path.Combine(root, "utils", "youtube_ws.enabled");
            foreach (string mode in new[] { "ws-fake", "ws-disorder", "ws-disorder2", "disabled" })
            {
                File.WriteAllText(yt, "mode=" + mode);
                string cmd = (string)Call("StrategyLauncher", "Arguments", root, "general.bat");
                Check(cmd.Contains("GooglevideoWS") == (mode != "disabled"), mode);
                Check(cmd.Contains("--blob=gz:0x00000000") == (mode == "ws-fake"), mode + " blob settings");
            }

            Call("BundleSetup", "Apply", v2, root, "2.0.0");
            Check(File.ReadAllText(yt) == "mode=disabled", "repeat update retains YouTube setting");

            string clean = Path.Combine(work, "Clean install");
            Call("BundleSetup", "Apply", v2, clean, "2.0.0");
            Check((bool)Call("BundleSetup", "Valid", clean), "fresh v2 installation");
            Check(File.Exists(Path.Combine(clean, "utils", "test zapret.ps1")), "upstream diagnostics are available");
            Check(((string)Call("StrategyLauncher", "Arguments", clean, "general.bat")).Contains("GooglevideoWS"),
                "clean install uses upstream YouTube WS default");
            Console.WriteLine("Passed classic-to-2.0 migration, rollback, clean install, retained preferences, all {0} strategies and all 4 YouTube WS modes.", expected);
        }
        finally
        {
            Call("BundleSetup", "DeleteStage", unpack[1]);
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }
}
