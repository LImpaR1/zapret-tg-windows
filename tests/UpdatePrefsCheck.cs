using System;using System.IO;using System.Linq;using System.Reflection;using System.Windows.Forms;using System.Collections.Generic;
class UpdatePrefsCheck{
static Type t;static string root;static BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
static Form New(){return (Form)Activator.CreateInstance(t,flags,null,new object[]{root,false},null);}
static CheckBox Flag(Form form){return (CheckBox)t.GetField("updatesCheckBox",flags).GetValue(form);}
static void Done(Form form){((NotifyIcon)t.GetField("trayIcon",flags).GetValue(form)).Dispose();form.Dispose();}
static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
static IEnumerable<Control> All(Control parent){yield return parent;foreach(Control c in parent.Controls)foreach(var x in All(c))yield return x;}
[STAThread]static int Main(string[] args){try{
root=Path.Combine(Path.GetTempPath(),"zapret-update-prefs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"bin"));File.WriteAllText(Path.Combine(root,"bin","winws.exe"),"fixture");File.WriteAllText(Path.Combine(root,"general.bat"),"fixture");
t=Assembly.LoadFrom(args[0]).GetType("ZapretDesktop.MainForm");var one=New();Flag(one).Checked=true;Check(File.Exists(Path.Combine(root,"utils","check_updates.enabled")),"checking saves immediately");Done(one);
var two=New();Check(Flag(two).Checked,"enabled state survives reopening");Flag(two).Checked=false;Check(!File.Exists(Path.Combine(root,"utils","check_updates.enabled")),"unchecking saves immediately");Done(two);
var three=New();Check(!Flag(three).Checked,"disabled state survives reopening");var card=Flag(three).Parent;
Check(card.Height==102&&card.Controls.OfType<Button>().Count()==2,"compact update card contains just two action buttons");Check(!card.Controls.OfType<Button>().Any(b=>b.Text=="Сохранить"),"Save button removed");Check(card.Controls.OfType<Label>().All(l=>l.Text=="Обновления"),"status and saved labels removed");var startup=All(three).First(c=>c.Text=="Запуск Windows").Parent;Check(startup.Top==card.Bottom+14,"following card moves up with compact Updates");var ui=All(three).First(c=>c.Text=="Интерфейс").Parent;var fakes=All(three).First(c=>c.Text=="Шаблоны поддельных пакетов").Parent;var ipset=All(three).First(c=>c.Text=="Фильтр по IP-списку").Parent;Check(fakes.Top==ipset.Bottom+14&&ui.Top==fakes.Bottom+14&&card.Top==ui.Bottom+14,"Parameters order: IP filter, fake packets, Interface, Updates, Startup");var telegram=(Control)t.GetField("telegramSettings",flags).GetValue(three);Check(!All(telegram).Any(c=>c.Text=="Интерфейс"),"Interface removed from Telegram");Done(three);return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}}
}
