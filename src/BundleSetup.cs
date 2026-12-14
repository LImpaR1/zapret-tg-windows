using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.ComponentModel;
using System.Drawing;

namespace ZapretDesktop {
internal sealed class Release {internal string Tag;internal string Url;internal string Digest;}
internal static class BundleSetup {
    internal static readonly string State=Path.Combine(NativeProxy.Data,"bundle-root.txt");
    internal static readonly string[] EngineNames = { "winws2.exe", "winws.exe" };

    internal static string EnginePath(string root)
    {
        string bin = Path.Combine(root, "bin");
        string modern = Path.Combine(bin, EngineNames[0]);
        return File.Exists(modern) ? modern : Path.Combine(bin, EngineNames[1]);
    }

    internal static bool Valid(string root)
    {
        string engine = EnginePath(root);
        if (!File.Exists(engine) || Directory.GetFiles(root, "general*.bat").Length == 0) return false;
        if (Path.GetFileName(engine) == EngineNames[1]) return true;
        string lua = Path.Combine(root, "lua");
        return new[] { "blobs.lua", "zapret-lib.lua", "zapret-antidpi.lua" }
            .All(name => File.Exists(Path.Combine(lua, name)));
    }
    internal static string CurrentTag(string root){string path=Path.Combine(root,".unified-release");if(File.Exists(path)){string tag=File.ReadAllText(path).Trim();if(tag!="manual"&&tag.Length>0)return tag;}path=Path.Combine(root,".service","version.txt");return File.Exists(path)?File.ReadAllText(path).Trim():MainForm.ReadBundleVersion(root);}
    internal static string EmbeddedTag()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("flowseal.version"))
        {
            if (stream == null) return "";
            using (var reader = new StreamReader(stream)) return reader.ReadToEnd().Trim();
        }
    }

    internal static bool EmbeddedIsNewer(string root, string tag)
    {
        Version installed, packaged;
        return !String.IsNullOrEmpty(tag) &&
            Version.TryParse(tag.TrimStart('v', 'V'), out packaged) &&
            Version.TryParse(CurrentTag(root).TrimStart('v', 'V'), out installed) && packaged > installed;
    }

    internal static string ExtractEmbeddedArchive()
    {
        string path = Path.Combine(Path.GetTempPath(), "unified-release-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("flowseal.zip"))
            {
                if (stream == null) throw new IOException("В приложении отсутствует встроенный ZIP Zapret.");
                using (var file = File.Create(path)) stream.CopyTo(file);
            }
            return path;
        }
        catch
        {
            DeleteDownload(path);
            throw;
        }
    }

    internal static Release Latest(){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        string json;
        var req=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest");
        req.UserAgent="ZapretTGUnified/1.0";req.Timeout=20000;req.ReadWriteTimeout=20000;
        using(var response=req.GetResponse())using(var reader=new StreamReader(response.GetResponseStream()))json=reader.ReadToEnd();
        var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
        foreach(Dictionary<string,object> asset in (System.Collections.IEnumerable)data["assets"]){
            string name=(string)asset["name"];
            if(!name.Equals("zapret-discord-youtube-" + data["tag_name"] + ".zip",StringComparison.OrdinalIgnoreCase))continue;
            string url=(string)asset["browser_download_url"];
            if(!url.StartsWith("https://github.com/Flowseal/zapret-discord-youtube/releases/download/",StringComparison.OrdinalIgnoreCase))continue;
            object digest;
            asset.TryGetValue("digest", out digest);
            return new Release{Tag=(string)data["tag_name"],Url=url,Digest=digest as string};
        }
        throw new IOException("В последнем релизе Flowseal не найден ZIP-архив Zapret.");
    }
    internal static string Download(Release release){
        string path=Path.Combine(Path.GetTempPath(),"unified-release-"+Guid.NewGuid().ToString("N")+".zip");
        try
        {
            var req=(HttpWebRequest)WebRequest.Create(release.Url);
            req.UserAgent="ZapretTGUnified/1.0";req.Timeout=30000;req.ReadWriteTimeout=30000;
            using(var response=req.GetResponse())
            using(var input=response.GetResponseStream())
            using(var output=File.Create(path))input.CopyTo(output);

            if (!String.IsNullOrEmpty(release.Digest))
            {
                using (var input = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    string actual = "sha256:" + BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                    if (!String.Equals(actual, release.Digest, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Контрольная сумма архива Flowseal не совпадает.");
                }
            }
            return path;
        }
        catch
        {
            DeleteDownload(path);
            throw;
        }
    }

    internal static void DeleteDownload(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal static void DeleteStage(string stage)
    {
        if (stage == null) return;
        string folder = Path.GetFullPath(stage);
        string temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
        if (!String.Equals(Path.GetDirectoryName(folder), temporary, StringComparison.OrdinalIgnoreCase) ||
            !Regex.IsMatch(Path.GetFileName(folder), @"^unified-(stage|rollback)-[0-9a-f]{32}$")) return;
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal static string Unpack(string archive, out string stage)
    {
        stage = Path.Combine(Path.GetTempPath(), "unified-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        using (var zip = ZipFile.OpenRead(archive))
        {
            long size = 0;
            foreach (var entry in zip.Entries)
            {
                size += entry.Length;
                if (size > 1024L * 1024 * 1024) throw new IOException("Слишком большой архив.");
                string target = Path.GetFullPath(Path.Combine(stage, entry.FullName));
                if (!target.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains(":"))
                    throw new IOException("Архив содержит недопустимый путь.");
                if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new IOException("Ссылки в архиве не поддерживаются.");
                if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target, false);
            }
        }
        if (Valid(stage)) return stage;
        foreach (string child in Directory.GetDirectories(stage))
            if (Valid(child)) return child;
        throw new IOException("В архиве отсутствуют стратегии general*.bat или файлы движка Zapret.");
    }

    internal static void Apply(string source, string target, string tag)
    {
        ApplyAndVerify(source, target, tag, null);
    }

    internal static void ApplyAndVerify(string source, string target, string tag, Action verify)
    {
        if (!Valid(source)) throw new IOException("В выбранной папке отсутствуют стратегии или файлы движка Zapret.");
        Directory.CreateDirectory(target);
        bool firstInstall = !File.Exists(Path.Combine(target, ".unified-owned"));
        if (firstInstall && Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException("Выберите пустую папку для установки приложения.");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string rollback = Path.Combine(Path.GetTempPath(), "unified-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rollback);
        Action<string> remember = delegate(string destination)
        {
            if (files.ContainsKey(destination)) return;
            string backup = null;
            if (File.Exists(destination))
            {
                backup = Path.Combine(rollback, files.Count.ToString());
                File.Copy(destination, backup);
            }
            files.Add(destination, backup);
        };

        bool rollbackComplete = true;
        try
        {
            bool isModern = Path.GetFileName(EnginePath(source)) == EngineNames[0];
            source = Path.GetFullPath(source).TrimEnd('\\', '/');
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(source.Length + 1);
                string destination = Path.Combine(target, relative);
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Ссылки не поддерживаются.");
                if (relative.Equals("Zapret.exe", StringComparison.OrdinalIgnoreCase) ||
                    relative.Equals("ZapretTG.exe", StringComparison.OrdinalIgnoreCase) ||
                    relative.Equals(DesktopInstallation.Marker, StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith(".unified-", StringComparison.OrdinalIgnoreCase) ||
                    relative.Equals(".zapret-tg-root", StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith("app\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (!firstInstall && PreserveLocalFile(relative, destination)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                remember(destination);
                if (!isModern && Path.GetDirectoryName(relative) == "" &&
                    Regex.IsMatch(relative, @"^general.*\.bat$", RegexOptions.IgnoreCase))
                {
                    string text = Regex.Replace(File.ReadAllText(file), @"service\.bat", "unified-service.cmd", RegexOptions.IgnoreCase);
                    File.WriteAllText(destination, text, new UTF8Encoding(false));
                }
                else File.Copy(file, destination, true);
            }

            string previousEngine = Path.Combine(target, "bin", EngineNames[isModern ? 1 : 0]);
            if (File.Exists(previousEngine))
            {
                remember(previousEngine);
                File.Delete(previousEngine);
            }

            if (!isModern)
            {
                NativeProxy.Extract();
                string helper = Path.Combine(target, "unified-service.cmd");
                remember(helper);
                File.Copy(Path.Combine(NativeProxy.RuntimePath, "unified-service.cmd"), helper, true);
            }
            string lists = Path.Combine(target, "lists");
            foreach (string name in UserLists) remember(Path.Combine(lists, name));
            EnsureUserLists(target);

            if (firstInstall && !File.Exists(Path.Combine(source, ".unified-owned")))
            {
                string flag = Path.Combine(target, "utils", "check_updates.enabled");
                if (!File.Exists(flag))
                {
                    remember(flag);
                    Directory.CreateDirectory(Path.GetDirectoryName(flag));
                    File.WriteAllText(flag, "");
                }
            }

            string owner = Path.Combine(target, ".unified-owned");
            string version = Path.Combine(target, ".unified-release");
            remember(owner);
            remember(version);
            File.WriteAllText(owner, "ZapretTGUnified");
            File.WriteAllText(version, tag);
            if (verify != null) verify();
        }
        catch
        {
            rollbackComplete = false;
            foreach (var entry in files.Reverse())
            {
                if (entry.Value != null) File.Copy(entry.Value, entry.Key, true);
                else File.Delete(entry.Key);
            }
            rollbackComplete = true;
            throw;
        }
        finally
        {
            if (rollbackComplete) DeleteStage(rollback);
        }
    }

    private static readonly string[] UserLists = {
        "list-general-user.txt", "list-exclude-user.txt", "ipset-exclude-user.txt"
    };

    private static bool PreserveLocalFile(string relative, string destination)
    {
        string name = Path.GetFileName(relative);
        if (relative.StartsWith("utils\\", StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(".enabled", StringComparison.OrdinalIgnoreCase))
            return File.Exists(destination) || name.Equals("check_updates.enabled", StringComparison.OrdinalIgnoreCase);
        if (relative.StartsWith("lists\\", StringComparison.OrdinalIgnoreCase))
            return File.Exists(destination) && (UserLists.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                name.Equals("ipset-all.txt", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ipset-all.txt.backup", StringComparison.OrdinalIgnoreCase));
        return relative.StartsWith(".app-backups\\", StringComparison.OrdinalIgnoreCase);
    }
    internal static string EnsureInstalled(){
        Directory.CreateDirectory(NativeProxy.Data);
        string existing=ResolveInstalledRoot(Path.GetDirectoryName(Application.ExecutablePath));
        if(existing!=null&&DesktopInstallation.Owned(existing)&&DesktopInstallation.Same(Application.ExecutablePath,Path.Combine(existing,"ZapretTG.exe"))){EnsureUserLists(existing);DesktopInstallation.InstallApplication(Application.ExecutablePath,existing,DesktopInstallation.ProgramsFolder);return existing;}
        using(var setup=new SetupDialog(existing))return setup.ShowDialog()==DialogResult.OK?setup.InstalledRoot:null;
    }
    internal static string ResolveInstalledRoot(string executableDirectory){
        if(DesktopInstallation.Owned(executableDirectory)&&Valid(executableDirectory))return Path.GetFullPath(executableDirectory);
        var candidates=new List<string>();
        foreach(string pointer in new[]{State,Path.Combine(executableDirectory,".zapret-tg-root")}){
            try{if(File.Exists(pointer))candidates.Add(File.ReadAllText(pointer).Trim().Trim('\uFEFF'));}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        candidates.Add(Path.Combine(executableDirectory,"ZapretTG_data"));
        if(File.Exists(Path.Combine(executableDirectory,".unified-owned")))candidates.Add(executableDirectory);
        foreach(string candidate in candidates){try{if(Directory.Exists(candidate)&&Valid(candidate))return Path.GetFullPath(candidate);}catch(IOException){}catch(UnauthorizedAccessException){}}
        return null;
    }
    internal static void Remember(string root){
        Directory.CreateDirectory(NativeProxy.Data);File.WriteAllText(State,Path.GetFullPath(root));
        try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),".zapret-tg-root"),Path.GetFullPath(root));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static void EnsureUserLists(string root){
        string lists=Path.Combine(root,"lists");Directory.CreateDirectory(lists);
        foreach(string name in UserLists){
            string path=Path.Combine(lists,name);
            if(!File.Exists(path))File.WriteAllText(path,name.StartsWith("ipset")?"203.0.113.113/32\r\n":"domain.example.abc\r\n",new UTF8Encoding(false));
        }
    }
}
internal sealed class SetupDialog:Form {
    TextBox path=new TextBox();Label status=new Label();Button download=new Button(),zip=new Button(),folder=new Button(),browse=new Button();
    internal string InstalledRoot;
    readonly string existing;
    internal SetupDialog(string existingRoot=null){
        existing=existingRoot;
        Text="Zapret + TG · Установка файлов";Size=new Size(620,260);StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
        var intro=new Label{Text="Выберите папку установки приложения и файлов Zapret.\r\nЯрлык в «Пуске» будет открывать установленную копию.",Location=new Point(16,16),Size=new Size(580,40)};Controls.Add(intro);
        bool bound=existing!=null&&(RuntimeInfo.Read(existing).ServiceInstalled||RuntimeInfo.Read(existing).IsRunning);
        path.Text=bound?existing:DesktopInstallation.DefaultFolder();path.SetBounds(16,64,470,26);Controls.Add(path);
        browse.Text="Выбрать…";browse.SetBounds(496,62,100,28);browse.Click+=delegate{using(var dialog=new FolderBrowserDialog())if(dialog.ShowDialog()==DialogResult.OK)path.Text=dialog.SelectedPath;};Controls.Add(browse);
        download.Text=existing!=null||BundleSetup.EmbeddedTag().Length>0?"Установить":"Скачать и установить";download.SetBounds(16,108,180,32);download.Click+=delegate{Install(null,false);};Controls.Add(download);
        zip.Text="Указать ZIP";zip.SetBounds(206,108,180,32);zip.Click+=delegate{using(var dialog=new OpenFileDialog{Filter="ZIP-архив|*.zip"})if(dialog.ShowDialog()==DialogResult.OK)Install(dialog.FileName,false);};Controls.Add(zip);
        folder.Text="Указать готовую папку";folder.SetBounds(396,108,200,32);folder.Click+=delegate{using(var dialog=new FolderBrowserDialog())if(dialog.ShowDialog()==DialogResult.OK)Install(dialog.SelectedPath,true);};Controls.Add(folder);
        status.SetBounds(16,152,580,65);
        string packaged = BundleSetup.EmbeddedTag();
        status.Text = existing != null
            ? "Найденные файлы и пользовательские списки будут сохранены. При активной службе оставьте текущую папку."
            : packaged.Length > 0
                ? "Встроен Zapret " + packaged + ". Для установки файлы скачивать не нужно."
                : "При отсутствии интернета можно указать архив или готовую папку. Выберите папку, доступную для записи.";
        Controls.Add(status);
    }
    void Install(string source,bool isFolder){
        string target=Path.GetFullPath(path.Text);download.Enabled=zip.Enabled=folder.Enabled=browse.Enabled=path.Enabled=false;status.Text="Загрузка и установка…";
        var worker=new BackgroundWorker();worker.DoWork+=delegate{
            string tag="manual";
            if(existing!=null&&!DesktopInstallation.Same(existing,target)&&(RuntimeInfo.Read(existing).ServiceInstalled||RuntimeInfo.Read(existing).IsRunning))throw new IOException("Чтобы изменить папку, сначала остановите Zapret и удалите его автозапуск через «Управление». Либо оставьте текущую папку установки. Работающая служба не была изменена.");
            if(source==null&&existing!=null){source=existing;isFolder=true;tag=BundleSetup.CurrentTag(existing);}
            if(source==null&&BundleSetup.Valid(target)&&File.Exists(Path.Combine(target,".unified-owned"))){source=target;isFolder=true;tag=BundleSetup.CurrentTag(target);}
            string downloaded = null, stage = null;
            try
            {
                if(source==null)
                {
                    tag = BundleSetup.EmbeddedTag();
                    if (tag.Length > 0) downloaded = source = BundleSetup.ExtractEmbeddedArchive();
                    else
                    {
                        Release release = BundleSetup.Latest();
                        tag = release.Tag;
                        downloaded = source = BundleSetup.Download(release);
                    }
                }
                string unpacked=isFolder?source:BundleSetup.Unpack(source, out stage);
                if(tag=="manual" && !String.IsNullOrEmpty(MainForm.ReadBundleVersion(unpacked)))tag=MainForm.ReadBundleVersion(unpacked);
                if(!DesktopInstallation.Same(unpacked,target))BundleSetup.Apply(unpacked,target,tag);
                DesktopInstallation.InstallApplication(Application.ExecutablePath,target,DesktopInstallation.ProgramsFolder);
            }
            finally
            {
                BundleSetup.DeleteStage(stage);
                if(downloaded!=null)BundleSetup.DeleteDownload(downloaded);
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){worker.Dispose();download.Enabled=zip.Enabled=folder.Enabled=browse.Enabled=path.Enabled=true;if(e.Error!=null){status.Text="Не удалось установить: "+e.Error.Message+"\r\nПопробуйте ZIP или готовую папку.";return;}InstalledRoot=target;DialogResult=DialogResult.OK;Close();};worker.RunWorkerAsync();
    }
}
internal static class UnifiedEntry {
    static System.Threading.Mutex instance;
    static string InstanceName {get{return Environment.GetEnvironmentVariable("UNIFIED_INSTANCE_NAME")??"ZapretTGUnified_Main";}}
    internal static int WindowMessage {get{return RegisterWindowMessage(Environment.GetEnvironmentVariable("UNIFIED_INSTANCE_NAME")==null?"ZapretTGUnified.ShowWindow":InstanceName+".ShowWindow");}}
    internal static void Release(){if(instance!=null){try{instance.ReleaseMutex();}catch(ApplicationException){}instance.Dispose();instance=null;}}
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern int RegisterWindowMessage(string name);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(uint process);
    internal static bool Acquire(){bool fresh;instance=new System.Threading.Mutex(true,"Local\\"+InstanceName,out fresh);if(!fresh){AllowSetForegroundWindow(0xffffffff);PostMessage(new IntPtr(0xffff),WindowMessage,IntPtr.Zero,IntPtr.Zero);}return fresh;}
    internal static bool Handle(string[] args){
        if(args.Length==0||args[0]!="--update-data")return false;
        if(args.Length!=5){Environment.ExitCode=2;return true;}
        string root=Path.GetFullPath(args[1]),report=args[4];
        string stage = null;
        try
        {
            if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("Подтвердите запрос Windows на обновление Zapret.");
            using (var updateLock = new Mutex(false, "Local\\ZapretTGUnified_Update"))
            {
                if (!updateLock.WaitOne(0)) throw new IOException("Zapret уже обновляется.");
                try
                {
                    if (!File.Exists(Path.Combine(root, ".unified-owned")))
                        throw new IOException("Папка не принадлежит объединённому приложению.");
                    string staged = BundleSetup.Unpack(args[2], out stage);
                    RuntimeInfo before = RuntimeInfo.Read(root);
                    if (before.ServiceInstalledElsewhere)
                        throw new IOException("Служба Zapret относится к другой папке.");
                    if (Path.GetFileName(BundleSetup.EnginePath(staged)) == BundleSetup.EngineNames[0])
                    {
                        BundleSetup.EnsureUserLists(staged);
                        StrategyLauncher.VerifyModernEngine(staged);
                    }
                    AdminActions.StopEngine(root, false);
                    try
                    {
                        BundleSetup.ApplyAndVerify(staged, root, args[3], delegate
                        {
                            if (before.ServiceInstalled)
                                AdminActions.UpdateServiceStrategy(root, before.ServiceStrategy, before.IsService);
                        });
                    }
                    catch (Exception failure)
                    {
                        if (before.ServiceInstalled)
                        {
                            try { AdminActions.UpdateServiceStrategy(root, before.ServiceStrategy, before.IsService); }
                            catch (Exception restore)
                            {
                                throw new IOException(failure.Message + " Службу не удалось восстановить: " + restore.Message, failure);
                            }
                        }
                        throw;
                    }
                    File.WriteAllText(report, "Установлен Zapret " + args[3] + ". Пользовательские списки сохранены. " +
                        (before.IsService ? "Служба Zapret запущена." : "Вы можете включить нужную стратегию."));
                }
                finally { updateLock.ReleaseMutex(); }
            }
        }
        catch (Exception ex) { Environment.ExitCode = 1; File.WriteAllText(report, "Ошибка: " + ex.Message); }
        finally { BundleSetup.DeleteStage(stage); }
        return true;
    }
}
}
