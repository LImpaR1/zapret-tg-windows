using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace ZapretDesktop {
// SCM starts the common executable without the GUI or Telegram runtime.
internal sealed class ZapretService:ServiceBase {
    readonly string root; Process engine; System.Threading.Timer watcher;
    internal ZapretService(string folder){root=Path.GetFullPath(folder);ServiceName="zapret_unified";CanShutdown=true;AutoLog=false;}
    protected override void OnStart(string[] args){
        try{
            if(LegacyService.Running())throw new InvalidOperationException("Работает прежний Zapret. Одновременный перехват трафика двумя движками запрещён.");
            using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret_unified")){
                string strategy=Convert.ToString(key.GetValue("zapret-discord-youtube",""))+".bat";
                StrategyLauncher.Start(root,strategy);
            }
            var processes=RuntimeInfo.FindEngineProcesses(root);
            engine=processes.FirstOrDefault();
            foreach(var process in processes.Skip(1))process.Dispose();
            if(engine==null)throw new IOException("Движок Zapret завершился после запуска.");
            watcher=new System.Threading.Timer(delegate{try{if(engine!=null&&engine.HasExited){ExitCode=1067;Stop();}}catch{}},null,2000,2000);
        }catch(Exception ex){Directory.CreateDirectory(Path.Combine(root,".app-logs"));File.WriteAllText(Path.Combine(root,".app-logs","service-error.txt"),DateTime.Now+" "+ex);throw;}
    }
    protected override void OnStop(){
        if(watcher!=null){watcher.Dispose();watcher=null;}
        foreach(var process in RuntimeInfo.FindEngineProcesses(root))using(process){if(!process.HasExited){process.Kill();process.WaitForExit(5000);}}
        if(engine!=null){engine.Dispose();engine=null;}
        LegacyService.ReleaseDriver(root);
    }
    protected override void OnShutdown(){OnStop();base.OnShutdown();}
}
}
