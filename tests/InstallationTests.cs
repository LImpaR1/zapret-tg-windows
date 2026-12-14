using System;using System.IO;using System.Reflection;using System.Linq;using System.Collections.Generic;using Microsoft.Win32;
class InstallationTests{
static BindingFlags f=BindingFlags.Static|BindingFlags.NonPublic;static Type install,bundle;
static object Call(Type t,string name,params object[] args){return t.GetMethod(name,f).Invoke(null,args);}
static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
static object Prop(object value,string name){return value.GetType().InvokeMember(name,BindingFlags.GetProperty,null,value,null);}
[STAThread]static int Main(string[] args){
 string home=Path.Combine(Path.GetTempPath(),"zapret-install-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);Environment.SetEnvironmentVariable("UNIFIED_APPDATA",home);string run="InstallTest-"+Guid.NewGuid().ToString("N");Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME",run);
 try{
 var app=Assembly.LoadFrom(args[0]);install=app.GetType("ZapretDesktop.DesktopInstallation");bundle=app.GetType("ZapretDesktop.BundleSetup");Check(install!=null,"installation component exists");
 string root=Path.Combine(home,"chosen folder","Zapret + TG"),menu=Path.Combine(home,"Start Menu");Directory.CreateDirectory(Path.Combine(root,"bin"));Directory.CreateDirectory(Path.Combine(root,"lists"));File.WriteAllText(Path.Combine(root,"bin","winws.exe"),"test fixture");File.WriteAllText(Path.Combine(root,"general.bat"),"test fixture");File.WriteAllText(Path.Combine(root,".unified-owned"),"ZapretTGUnified");File.WriteAllText(Path.Combine(root,"lists","list-general-user.txt"),"keep.example");
 using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.SetValue(run,"\""+Path.GetFullPath(args[0])+"\"");
 Call(install,"InstallApplication",Path.GetFullPath(args[0]),root,menu);
 string installed=Path.Combine(root,"ZapretTG.exe");Check(File.Exists(installed),"EXE installed in selected folder with spaces");Check((string)Call(install,"InstalledRoot")==root,"installation path remembered");
 string shortcut=Path.Combine(menu,"Zapret + TG","Zapret + TG.lnk");Check(File.Exists(shortcut),"Start Menu shortcut created");
 object shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));object link=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{shortcut});Check(String.Equals((string)Prop(link,"TargetPath"),installed,StringComparison.OrdinalIgnoreCase)&&String.Equals((string)Prop(link,"WorkingDirectory"),root,StringComparison.OrdinalIgnoreCase),"shortcut targets installed EXE, not source launcher");
 using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))Check(Convert.ToString(key.GetValue(run))=="\""+installed+"\" --tray","existing application autostart migrated to installed EXE");
 Call(install,"InstallApplication",Path.GetFullPath(args[0]),root,menu);Check(File.ReadAllText(Path.Combine(root,"lists","list-general-user.txt"))=="keep.example","repeat installation retains user lists");Check(Directory.GetFiles(Path.GetDirectoryName(shortcut),"*.lnk").Length==1,"repeat installation does not duplicate shortcuts");
 Exception threadError=null;var worker=new System.Threading.Thread(delegate(){try{Call(install,"InstallApplication",Path.GetFullPath(args[0]),root,menu);}catch(Exception ex){threadError=ex;}});worker.SetApartmentState(System.Threading.ApartmentState.MTA);worker.Start();worker.Join();Check(threadError==null,"installation shortcut creation works from setup background worker");
 string migrated=Path.Combine(home,"migrated root");Call(bundle,"Apply",root,migrated,"copied");Check(!File.Exists(Path.Combine(migrated,"utils","check_updates.enabled")),"moving existing installation preserves disabled update preference");
 string other=Path.Combine(home,"wrong stale root");Directory.CreateDirectory(Path.Combine(other,"bin"));File.WriteAllText(Path.Combine(other,"bin","winws.exe"),"stale");File.WriteAllText(Path.Combine(other,"general.bat"),"stale");File.WriteAllText(Path.Combine(home,"bundle-root.txt"),other);
 Check((string)Call(bundle,"ResolveInstalledRoot",root)==root,"installed root takes precedence over stale global pointer");
 string stage=Path.Combine(home,"release");Directory.CreateDirectory(Path.Combine(stage,"bin"));File.WriteAllText(Path.Combine(stage,"bin","winws.exe"),"new engine");File.WriteAllText(Path.Combine(stage,"general.bat"),"new strategy");File.WriteAllText(Path.Combine(stage,"ZapretTG.exe"),"must not replace GUI");
 long originalLength=new FileInfo(installed).Length;Call(bundle,"Apply",stage,root,"test-v2");Check(File.ReadAllText(Path.Combine(root,"bin","winws.exe"))=="new engine"&&(string)Call(bundle,"CurrentTag",root)=="test-v2","Zapret update changes chosen root and its version");Check(new FileInfo(installed).Length==originalLength,"Zapret update preserves installed application EXE");
 app.GetType("ZapretDesktop.MainForm").GetMethod("WriteUpdatePreference",f).Invoke(null,new object[]{root,true});Check(File.Exists(Path.Combine(root,"utils","check_updates.enabled")),"update checkbox stored in installed root");
 Check(File.ReadAllText(Path.Combine(other,"bin","winws.exe"))=="stale","update leaves unrelated stale folder untouched");
 Console.WriteLine("ALL INSTALLATION TESTS PASSED");return 0;
 }catch(Exception ex){Console.WriteLine(ex);return 1;}finally{using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.DeleteValue(run,false);}
}}
