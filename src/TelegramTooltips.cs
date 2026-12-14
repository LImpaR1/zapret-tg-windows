using System;using System.Collections.Generic;using System.Drawing;using System.IO;using System.Windows.Forms;using System.Web.Script.Serialization;
namespace ZapretDesktop {
internal sealed partial class MainForm {
    ToolTip telegramTips;
    void ApplyTelegramTooltips(string language){
        if(telegramTips==null){
            telegramTips=new ToolTip{OwnerDraw=true,InitialDelay=450,ReshowDelay=150,AutoPopDelay=20000,ShowAlways=true};
            telegramTips.Popup+=delegate(object sender,PopupEventArgs e){string text=telegramTips.GetToolTip(e.AssociatedControl);using(var font=new Font("Segoe UI",9.5F)){Size measured=TextRenderer.MeasureText(text,font,new Size(320,1000),TextFormatFlags.WordBreak);e.ToolTipSize=new Size(Math.Min(344,measured.Width+24),measured.Height+20);}};
            telegramTips.Draw+=delegate(object sender,DrawToolTipEventArgs e){e.Graphics.Clear(Color.FromArgb(43,43,43));using(var pen=new Pen(Color.FromArgb(58,58,58)))e.Graphics.DrawRectangle(pen,0,0,e.Bounds.Width-1,e.Bounds.Height-1);using(var font=new Font("Segoe UI",9.5F))TextRenderer.DrawText(e.Graphics,e.ToolTipText,font,Rectangle.Inflate(e.Bounds,-10,-8),Color.White,TextFormatFlags.WordBreak);};
            FormClosed+=delegate{telegramTips.Dispose();};
        }
        var words=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(NativeProxy.RuntimePath,"Lib","site-packages","ui","i18n",language+".json")));
        words["tip.autostart"]=language=="en"?"Start Zapret + TG when you sign in to Windows. Moving the EXE may require saving this option again. This is separate from the Zapret engine service.":"Запускать объединённое приложение при входе в Windows. При переносе EXE сохраните эту настройку заново. Автозапуск службы Zapret настраивается отдельно.";
        var keys=new Dictionary<string,string>{{"host","tip.host"},{"port","tip.port"},{"secret","tip.secret"},{"dc_ip","tip.dc"},{"cfproxy_user_domain","tip.cfproxy_domain"},{"cfproxy_worker_domain","tip.cfworker_domain"},{"buf_kb","tip.buf_kb"},{"pool_size","tip.pool"},{"log_max_mb","tip.log_mb"},{"cfproxy","tip.cfproxy"},{"h2","tip.h2"},{"cfproxy_user_domain_enabled","tip.cfproxy_user_domain_cb"},{"cfproxy_worker_enabled","tip.cfworker_domain"},{"verbose","tip.verbose"},{"no_secure","tip.no_secure"},{"autostart","tip.autostart"},{"check_updates","tip.check_updates"}};
        foreach(var item in tgInputs){if(keys.ContainsKey(item.Key)&&words.ContainsKey(keys[item.Key])){telegramTips.SetToolTip(item.Value,words[keys[item.Key]]);telegramTips.SetToolTip(item.Value.Parent,words[keys[item.Key]]);}}
        foreach(var item in tgNumbers)if(words.ContainsKey(keys[item.Key])){telegramTips.SetToolTip(item.Value,words[keys[item.Key]]);telegramTips.SetToolTip(item.Value.Parent,words[keys[item.Key]]);}
        foreach(var item in tgFlags)if(keys.ContainsKey(item.Key)&&words.ContainsKey(keys[item.Key]))telegramTips.SetToolTip(item.Value,words[keys[item.Key]]);
        AssignLabelTips(telegramSettings,keys,words);
        telegramTips.SetToolTip(tgCfTest,"Проверить доступность Cloudflare для Telegram DC. До 45 секунд; повторное нажатие отменяет проверку.");
        telegramTips.SetToolTip(tgWorkerTest,"Проверить подключение через указанные Cloudflare Worker домены.");
    }
    void AssignLabelTips(Control parent,Dictionary<string,string> keys,Dictionary<string,string> words){
        foreach(Control child in parent.Controls){string tag=child.Tag as string;if(tag!=null&&tag.StartsWith("label.")){string field=tag.Substring(6);if(field=="dc_hint")field="dc_ip";if(keys.ContainsKey(field)&&words.ContainsKey(keys[field]))telegramTips.SetToolTip(child,words[keys[field]]);}AssignLabelTips(child,keys,words);}
    }
}
}
