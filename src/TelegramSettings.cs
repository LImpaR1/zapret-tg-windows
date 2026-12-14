using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace ZapretDesktop {
internal sealed partial class MainForm {
    Action selectMainTelegramPage;
    Action selectMainDiagnosticsPage;
    Panel diagnosticsContainer,diagnosticsHome;
    Panel telegramContainer,telegramSettings,telegramJournal,telegramVersion;
    Label tgState,tgNotice,tgVersionHeading,tgVersionText;
    string tgInstalledVersion = "";
    bool tgUpdateBusy;
    void SaveApplicationAutostart(){
        if(tgConfig==null){tgFlags["autostart"].Checked=false;MessageBox.Show(this,"Прокси ещё запускается. Повторите позже.","Автозапуск приложения");return;}
        bool enabled=tgFlags["autostart"].Checked;tgFlags["autostart"].Enabled=false;
        try{TgRequest("set-autostart",new{enabled=enabled},delegate(Dictionary<string,object> reply){tgFlags["autostart"].Enabled=true;if(Convert.ToBoolean(reply["ok"]))tgConfig["autostart"]=enabled;else{tgFlags["autostart"].Checked=Convert.ToBoolean(tgConfig["autostart"]);MessageBox.Show(this,TgValue(reply,"message"),"Не удалось сохранить автозапуск",MessageBoxButtons.OK,MessageBoxIcon.Warning);}});}
        catch(Exception ex){tgFlags["autostart"].Enabled=true;tgFlags["autostart"].Checked=Convert.ToBoolean(tgConfig["autostart"]);MessageBox.Show(this,ex.Message,"Не удалось сохранить автозапуск");}
    }
    internal static string TelegramUpdateAdvice(Dictionary<string,object> update){
        string error=Convert.ToString(update.ContainsKey("error")?update["error"]:"");
        if(!String.IsNullOrEmpty(error))return "GitHub недоступен. Повторите проверку позже. "+error;
        if(!update.ContainsKey("has_update")||!Convert.ToBoolean(update["has_update"]))return "Установлена актуальная версия.";
        return "Доступна TG WS Proxy "+Convert.ToString(update["latest"])+". Для её установки нужна совместимая новая версия Zapret + TG.\r\n\r\nОригинальный релиз обновляет отдельное приложение целиком. Его EXE нельзя загрузить как встроенное ядро. Замена Python-модулей в работающем процессе без согласования зависимостей и интерфейса небезопасна. Текущий прокси оставлен без изменений.";
    }
    void UpdateEmbeddedTelegram(){
        if(tgUpdateBusy)return;tgUpdateBusy=true;updateStatusLabel.Text="Проверяю версию TG WS Proxy…";
        TgRequest("check-version",null,delegate(Dictionary<string,object> reply){tgUpdateBusy=false;if(reply.ContainsKey("update"))tgUpdateData=(Dictionary<string,object>)reply["update"];string message=tgUpdateData==null?"Не удалось получить версию. Повторите позже.":TelegramUpdateAdvice(tgUpdateData);updateStatusLabel.Text=message.Split(new[]{'\r','\n'})[0];RefreshTelegramVersion();MessageBox.Show(this,message,"Обновление TG WS Proxy",MessageBoxButtons.OK,MessageBoxIcon.Information);});
    }
    TextBox tgTestResults; Panel tgResultCard;
    TextBox tgLog;
    Button tgCfTest,tgWorkerTest,tgTestCancel;
    DarkComboBox tgLanguage,tgTheme;
    Panel interfaceCard;
    bool loadingInterface,savingInterface;
    Panel BuildInterfaceSettings(Panel flow){
        Panel ui=MakeCard(104);flow.Controls.Add(ui);interfaceCard=ui;
        Label heading=MakeLabel("Интерфейс",10.5F,true);heading.Tag="section.interface";heading.Location=new Point(16,10);ui.Controls.Add(heading);
        TgLabel(ui,"Language",16,34,false,"settings.language");Label themeLabel=TgLabel(ui,"Тема",224,34,false,"settings.theme");
        tgLanguage=new DarkComboBox();StyleComboBox(tgLanguage);tgLanguage.Items.AddRange(new object[]{"Русский","English"});ui.Controls.Add(tgLanguage);
        tgTheme=new DarkComboBox();StyleComboBox(tgTheme);tgTheme.Items.AddRange(new object[]{"Авто","Светлая","Тёмная"});ui.Controls.Add(tgTheme);
        Action arrange=delegate{int width=(ui.ClientSize.Width-42)/2;tgLanguage.SetBounds(16,56,width,32);tgTheme.SetBounds(26+width,56,width,32);themeLabel.Left=tgTheme.Left;};
        ui.Resize+=delegate{arrange();};arrange();tgLanguage.Enabled=tgTheme.Enabled=false;
        tgLanguage.SelectedIndexChanged+=delegate{SaveInterfaceSettings();};tgTheme.SelectedIndexChanged+=delegate{SaveInterfaceSettings();};return ui;
    }
    void LoadInterfaceSettings(){
        if(tgConfig==null)return;bool previous=loadingInterface;loadingInterface=true;
        try{tgLanguage.SelectedIndex=TgValue(tgConfig,"language","ru")=="en"?1:0;string theme=TgValue(tgConfig,"appearance","auto");tgTheme.SelectedIndex=theme=="light"?1:theme=="dark"?2:0;tgLanguage.Enabled=tgTheme.Enabled=!savingInterface;}finally{loadingInterface=previous;}
    }
    void SaveInterfaceSettings(){
        if(loadingInterface||savingInterface||tgConfig==null||tgLanguage.SelectedIndex<0||tgTheme.SelectedIndex<0)return;
        savingInterface=true;tgLanguage.Enabled=tgTheme.Enabled=false;
        try{TgRequest("save-interface",new{language=tgLanguage.SelectedIndex==1?"en":"ru",appearance=tgTheme.SelectedIndex==1?"light":tgTheme.SelectedIndex==2?"dark":"auto"},delegate(Dictionary<string,object> reply){savingInterface=false;if(Convert.ToBoolean(reply["ok"])){var settings=(Dictionary<string,object>)reply["config"];tgConfig["language"]=settings["language"];tgConfig["appearance"]=settings["appearance"];}else MessageBox.Show(this,TgValue(reply,"message"),"Не удалось сохранить интерфейс");LoadInterfaceSettings();ApplyTelegramPresentation();});}
        catch(Exception ex){savingInterface=false;LoadInterfaceSettings();MessageBox.Show(this,ex.Message,"Не удалось сохранить интерфейс");}
    }
    readonly Dictionary<string,TextBox> tgInputs=new Dictionary<string,TextBox>();
    readonly Dictionary<string,CheckBox> tgFlags=new Dictionary<string,CheckBox>();
    readonly Dictionary<string,TextBox> tgNumbers=new Dictionary<string,TextBox>();
    readonly Dictionary<string,Action<Dictionary<string,object>>> tgRequests=new Dictionary<string,Action<Dictionary<string,object>>>();
    Dictionary<string,object> tgConfig,tgUpdateData;
    readonly Dictionary<string,object> pendingTelegramSettings = new Dictionary<string,object>();
    bool loadingTelegramSettings, applyingTelegramSetting, tgLoaded;

    string tgActiveTest; Button tgActiveTestButton;
    Panel BuildTelegramPage(){
        telegramContainer=MakePage();
        telegramSettings=BuildInlineTelegramSettings();telegramContainer.Controls.Add(telegramSettings);
        telegramJournal=MakeTelegramSubpage("Журнал Telegram",out tgLog);telegramJournal.Visible=false;diagnosticsContainer.Controls.Add(telegramJournal);
        telegramVersion=MakePage();telegramVersion.Visible=false;telegramContainer.Controls.Add(telegramVersion);
        Panel versionFlow=MakeScrollPanel();telegramVersion.Controls.Add(versionFlow);
        Button back=TgButton(telegramVersion,"← Назад",12,6,104,()=>ShowTelegramPage(telegramSettings));back.Dock=DockStyle.Top;
        Panel versionCard=MakeCard(180);versionCard.Location=new Point(12,12);versionFlow.Controls.Add(versionCard);
        tgVersionHeading=TgLabel(versionCard,"TG WS Proxy",16,12,true);
        tgVersionText=TgLabel(versionCard,"Проверка версии ещё не выполнялась.",16,44);tgVersionText.AutoSize=false;tgVersionText.Size=new Size(390,60);
        TgButton(versionCard,"Проверить сейчас",16,116,180,CheckTelegramVersion);
        TgButton(versionCard,"Страница релиза",206,116,180,()=>OpenTgBrowser("https://github.com/Flowseal/tg-ws-proxy/releases/latest"));
        var timer=new System.Windows.Forms.Timer();timer.Interval=500;timer.Tick+=delegate{PollTelegram();};timer.Start();
        FormClosed+=delegate{timer.Stop();timer.Dispose();};
        return telegramContainer;
    }
    Label TgLabel(Control parent,string text,int x,int y,bool bold=false,string key=null){
        Label label=MakeLabel(text,bold?11F:8.5F,bold);label.Font=new Font("Segoe UI",key=="settings.title"?12.75F:bold?9.5F:9F,bold?FontStyle.Bold:FontStyle.Regular);label.Location=new Point(x,y);label.Tag=key;if(!bold)label.ForeColor=MutedColor;parent.Controls.Add(label);return label;
    }
    Button TgButton(Control parent,string text,int x,int y,int width,Action action,string key=null){
        Button button=new RoundedButton();button.Font=new Font("Segoe UI",9.5F);button.Text=text;button.Tag=key;StyleButton(button,CardAltColor,TextColor);button.SetBounds(x,y,width,28);button.Click+=delegate{try{action();}catch(Exception ex){TelegramNotice(ex.Message);}};parent.Controls.Add(button);return button;
    }
    TextBox TgInput(Panel parent,string key,int y,bool multiline=false,int height=24){
        var box=new TelegramEntryPanel();box.SetBounds(16,y,parent.Width-32,multiline?height:34);box.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;parent.Controls.Add(box);
        TextBox input=new TextBox();input.Multiline=multiline;input.BorderStyle=BorderStyle.None;input.BackColor=Color.FromArgb(30,30,30);input.ForeColor=Color.White;input.Font=new Font(key=="dc_ip"?"Consolas":"Segoe UI",9.75F);input.Dock=DockStyle.Fill;
        if(multiline){input.AcceptsReturn=true;input.ScrollBars=ScrollBars.Vertical;}box.Controls.Add(input);tgInputs[key]=input;return input;
    }    CheckBox TgCheck(Panel parent,string key,string text,int y,string translation){
        CheckBox check=new TelegramCheckBox();check.Font=new Font("Segoe UI",9.5F);check.Text=text;check.Tag=translation;check.SetBounds(16,y,parent.Width-32,26);check.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;check.ForeColor=TextColor;check.BackColor=CardColor;check.FlatStyle=FlatStyle.Flat;parent.Controls.Add(check);tgFlags[key]=check;return check;
    }
    Panel TgSection(Panel flow,string text,string key,int top,int height){Panel card=MakeCard(height);((RoundedCardPanel)card).HeaderSpace=32;card.Location=new Point(12,top);TgLabel(card,text,0,6,true,key);flow.Controls.Add(card);return card;}
    Panel BuildInlineTelegramSettings(){
        Panel page=MakePage(),scroll=MakeScrollPanel();page.Controls.Add(scroll);scroll.AutoScrollMargin=new Size(0,16);
        Panel header=MakeCard(78);header.Location=new Point(12,10);scroll.Controls.Add(header);
        Label settingsTitle=TgLabel(header,"Настройки",16,10,true,"settings.title");settingsTitle.Font=new Font("Segoe UI",9.5F,FontStyle.Bold);
        Button openTelegram=TgButton(header,"Открыть в Telegram",16,36,194,OpenEmbeddedTelegram);openTelegram.BackColor=AccentColor;
        Button copyTelegram=TgButton(header,"Скопировать ссылку",220,36,194,CopyEmbeddedTelegram);
        Action arrangeHeader=delegate{int width=(header.ClientSize.Width-42)/2;openTelegram.SetBounds(16,36,width,28);copyTelegram.SetBounds(26+width,36,width,28);};
        header.Resize+=delegate{arrangeHeader();};arrangeHeader();
        // Status remains available to the tray and error handling, outside the page.
        tgState=new Label();
        Panel mt=TgSection(scroll,"Подключение MTProto","section.mtproto",210,176);
        TgLabel(mt,"IP-адрес",16,44,false,"label.host");TgLabel(mt,"Порт",316,44,false,"label.port");
        TextBox host=TgInput(mt,"host",68);host.Parent.Width=284;host.Parent.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        TextBox port=TgInput(mt,"port",68);port.Parent.Left=316;port.Parent.Width=103;port.Parent.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        TgLabel(mt,"Ключ",16,104,false,"label.secret");TextBox secret=TgInput(mt,"secret",130);secret.Parent.Width=340;
        TgButton(mt,"↻",370,124,48,()=>{byte[] bytes=new byte[16];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);secret.Text=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();QueueTelegramSetting("secret");});
        Panel dc=TgSection(scroll,"Датацентры Telegram (DC → IP)","section.dc",400,170);
        TgLabel(dc,"По одному правилу на строку, формат: номер:IP",16,44,false,"label.dc_hint");TgInput(dc,"dc_ip",70,true,82);
        Panel cf=TgSection(scroll,"Cloudflare Proxy","section.cfproxy",584,190);
        TgCheck(cf,"cfproxy","Включить CF-прокси",40,"label.cf_enable").Width=280;
        tgCfTest=TgButton(cf,"Тест",338,40,80,()=>TestTelegramConnection(false),"button.test");
        TgCheck(cf,"h2","Мультиплексирование медиа (HTTP/2)",76,"label.h2_enable");
        TgCheck(cf,"cfproxy_user_domain_enabled","Свой домен",112,"label.cf_custom_domain");
        TextBox cfDomain=TgInput(cf,"cfproxy_user_domain",150);cfDomain.Parent.Width=342;
        TgButton(cf,"?",370,144,48,()=>{tgTestResults.Text="Свои домены Cloudflare для HTTP/2 и WS, через запятую. Без них прокси выбирает домены автоматически.";ShowTgResults();});
        Panel worker=TgSection(scroll,"Cloudflare Worker","section.cfworker",788,166);
        TgLabel(worker,"Cloudflare Worker домены (через запятую)",16,42,false,"label.cfworker_domains");
        TgCheck(worker,"cfproxy_worker_enabled","Свой домен",70,"label.cf_custom_domain").Width=280;
        tgWorkerTest=TgButton(worker,"Тест",338,70,80,()=>TestTelegramConnection(true),"button.test");
        TextBox workerDomain=TgInput(worker,"cfproxy_worker_domain",114);workerDomain.Parent.Width=342;
        TgButton(worker,"?",370,108,48,()=>{tgTestResults.Text="Домены Worker, например name.account.workers.dev. Несколько доменов указывайте через запятую. Через них прокси подключается к Telegram DC.";ShowTgResults();});
        Panel perf=TgSection(scroll,"Логи и производительность","section.logs",968,306);
        TgCheck(perf,"verbose","Подробное логирование (verbose)",42,"label.verbose");
        TgCheck(perf,"no_secure","Выключить TLS для CF-прокси и CF-worker",78,"label.no_secure");
        string[] numberKeys={"buf_kb","pool_size","log_max_mb"};string[] numberLabels={"Буфер, КБ (по умолчанию 256)","Пул WebSocket-сессий (по умолчанию 4)","Макс. размер лога, МБ (по умолчанию 5)"};
        for(int i=0;i<3;i++){
            int y=118+i*58;TgLabel(perf,numberLabels[i],16,y,false,"label."+numberKeys[i]);
            var box=new TelegramEntryPanel();box.SetBounds(16,y+22,390,32);box.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;perf.Controls.Add(box);
            var n=new TextBox();n.Dock=DockStyle.Fill;n.Font=new Font("Segoe UI",9.75F);n.BackColor=Color.FromArgb(30,30,30);n.ForeColor=TextColor;n.BorderStyle=BorderStyle.None;
            n.KeyPress+=delegate(object sender,KeyPressEventArgs e){if(!Char.IsControl(e.KeyChar)&&!Char.IsDigit(e.KeyChar)&&e.KeyChar!='.'&&e.KeyChar!=',')e.Handled=true;};
            box.Controls.Add(n);tgNumbers[numberKeys[i]]=n;
        }
        Panel results=MakeCard(160);results.Location=new Point(12,1288);scroll.Controls.Add(results);
        tgResultCard=results;tgTestResults=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None,BackColor=CardAltColor,ForeColor=TextColor,Text="Результаты проверок и подсказки появятся здесь."};TgLabel(results,"Проверка подключения",16,12,true);tgTestCancel=TgButton(results,"Отменить",310,8,100,()=>{if(tgActiveTest!=null)NativeProxy.Request("cancel-test",new{id=tgActiveTest});});tgTestCancel.Visible=false;tgTestResults.AccessibleName="Результаты проверки Cloudflare";tgTestResults.SetBounds(16,46,390,102);tgTestResults.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;results.Controls.Add(tgTestResults);
        Panel footer = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(16, 5, 16, 3), BackColor = BackgroundColor };
        page.Controls.Add(footer);
        tgNotice = TgLabel(footer, "Настройки сохраняются автоматически.", 0, 0);
        tgNotice.AutoSize = false;
        tgNotice.Dock = DockStyle.Fill;
        tgNotice.TextAlign = ContentAlignment.MiddleLeft;
        tgNotice.UseMnemonic = false;
        tgNotice.AccessibleName = "Результат применения настроек Telegram";

        int sectionOffset=header.Bottom+14-mt.Top;
        foreach(Control section in scroll.Controls)if(section!=header)section.Top+=sectionOffset;
        foreach (var item in tgFlags.Where(pair => pair.Key != "autostart"))
        {
            string key = item.Key;
            item.Value.CheckedChanged += delegate
            {
                if (loadingTelegramSettings) return;
                SyncTelegramControls();
                QueueTelegramSetting(key);
            };
        }
        foreach (var item in tgInputs.Concat(tgNumbers))
        {
            string key = item.Key;
            TextBox field = item.Value;
            field.Leave += delegate { QueueTelegramSetting(key); };
            field.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter || (field.Multiline && !e.Control)) return;
                e.SuppressKeyPress = true;
                QueueTelegramSetting(key);
            };
        }
        return page;
    }
    Panel MakeTelegramSubpage(string title,out TextBox text){
        Panel page=MakePage();Button back=TgButton(page,"← Назад",12,6,100,CloseTelegramLog);back.Dock=DockStyle.Top;
        text=new TextBox();text.Dock=DockStyle.Fill;text.Multiline=true;text.ReadOnly=true;text.ScrollBars=ScrollBars.Vertical;text.BackColor=CardAltColor;text.ForeColor=TextColor;text.Font=new Font("Consolas",8.5F);text.BorderStyle=BorderStyle.None;page.Controls.Add(text);text.BringToFront();return page;
    }
    void ShowTelegramPage(Panel selected){foreach(Control page in telegramContainer.Controls)page.Visible=page==selected;selected.BringToFront();}
    void OpenTelegramSettings(){if(selectMainTelegramPage!=null)selectMainTelegramPage();ShowTelegramPage(telegramSettings);}
    void TelegramNotice(string text){if(tgNotice!=null)tgNotice.Text=text;if(tgState!=null&&!telegramSettings.Visible)tgState.Text=text;}
    string TgValue(Dictionary<string,object> values,string key,string fallback=""){return values!=null&&values.ContainsKey(key)?Convert.ToString(values[key],System.Globalization.CultureInfo.InvariantCulture):fallback;}
    string TgList(object value){var list=value as IEnumerable;if(value is string)return (string)value;if(list==null)return "";return String.Join(", ",list.Cast<object>().Select(Convert.ToString));}
    void LoadTelegramSettings()
    {
        if (tgConfig == null) return;
        loadingTelegramSettings = true;
        try
        {
            foreach (string key in tgInputs.Keys.Concat(tgNumbers.Keys).Concat(tgFlags.Keys))
                ShowSavedTelegramSetting(key);
        }
        finally { loadingTelegramSettings = false; }
        LoadInterfaceSettings();
        SyncTelegramControls();
        ApplyTelegramPresentation();
    }

    object SavedTelegramSetting(string key)
    {
        object value;
        tgConfig.TryGetValue(key, out value);
        if (tgFlags.ContainsKey(key)) return value != null && Convert.ToBoolean(value);
        if (key == "dc_ip") return TgList(value).Replace(", ", Environment.NewLine);
        if (key.Contains("domain")) return TgList(value);
        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    object DisplayedTelegramSetting(string key)
    {
        CheckBox flag;
        if (tgFlags.TryGetValue(key, out flag)) return flag.Checked;
        TextBox field;
        if (tgNumbers.TryGetValue(key, out field)) return field.Text.Trim().Replace(',', '.');
        return tgInputs[key].Text.Trim();
    }

    void ShowSavedTelegramSetting(string key)
    {
        object value = SavedTelegramSetting(key);
        CheckBox flag;
        TextBox field;
        if (tgFlags.TryGetValue(key, out flag)) flag.Checked = (bool)value;
        else if (tgNumbers.TryGetValue(key, out field)) field.Text = (string)value;
        else tgInputs[key].Text = (string)value;
    }
    void SyncTelegramControls(){
        if(!tgFlags.ContainsKey("cfproxy_worker_enabled"))return;
        tgInputs["cfproxy_user_domain"].Enabled=tgFlags["cfproxy_user_domain_enabled"].Checked;
        tgInputs["cfproxy_worker_domain"].Enabled=tgFlags["cfproxy_worker_enabled"].Checked;
        tgFlags["h2"].Enabled=tgFlags["cfproxy"].Checked&&!tgFlags["no_secure"].Checked;
        tgCfTest.Enabled=tgFlags["cfproxy"].Checked;
        tgWorkerTest.Enabled=tgFlags["cfproxy_worker_enabled"].Checked;
    }
    void QueueTelegramSetting(string key)
    {
        if (!tgLoaded || loadingTelegramSettings || NativeProxy.Error.Length > 0) return;
        pendingTelegramSettings[key] = DisplayedTelegramSetting(key);
        ApplyNextTelegramSetting();
    }

    void ApplyNextTelegramSetting()
    {
        if (applyingTelegramSetting) return;
        while (pendingTelegramSettings.Count > 0)
        {
            var change = pendingTelegramSettings.First();
            pendingTelegramSettings.Remove(change.Key);
            if (Equals(SavedTelegramSetting(change.Key), change.Value)) continue;

            applyingTelegramSetting = true;
            TelegramNotice("Применяю настройку…");
            try
            {
                TgRequest("apply-setting", new { key = change.Key, value = change.Value },
                    reply => FinishTelegramSetting(change, reply));
                return;
            }
            catch (Exception ex)
            {
                applyingTelegramSetting = false;
                TelegramNotice(ex.Message);
            }
        }
    }

    void FinishTelegramSetting(KeyValuePair<string,object> change, Dictionary<string,object> reply)
    {
        applyingTelegramSetting = false;
        object config;
        if (reply.TryGetValue("config", out config))
        {
            var saved = (Dictionary<string,object>)config;
            if (saved.ContainsKey(change.Key)) tgConfig[change.Key] = saved[change.Key];
        }

        // Preserve edits entered while the proxy was applying the previous value.
        if (!pendingTelegramSettings.ContainsKey(change.Key) &&
            Equals(DisplayedTelegramSetting(change.Key), change.Value))
        {
            loadingTelegramSettings = true;
            try { ShowSavedTelegramSetting(change.Key); }
            finally { loadingTelegramSettings = false; }
            SyncTelegramControls();
        }

        TelegramNotice(FriendlyTelegramError(TgValue(reply, "message")));
        ApplyNextTelegramSetting();
    }

    void TgRequest(string action,object values,Action<Dictionary<string,object>> callback){string id=NativeProxy.Request(action,values);tgRequests[id]=callback;}
    static string ReadTelegramShared(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
    }

    internal static string FriendlyTelegramError(string error){
        if(String.IsNullOrWhiteSpace(error))return "";
        if(error.Contains("10048")||error.IndexOf("Порт уже используется",StringComparison.OrdinalIgnoreCase)>=0||error.IndexOf("address already in use",StringComparison.OrdinalIgnoreCase)>=0)return "Порт занят другой программой. Укажите свободный порт и сохраните настройки.";
        if(error.Contains("10013"))return "Windows запретила использовать этот порт. Выберите другой порт.";
        return error;
    }
    void PollTelegram(){
        try{
            if(NativeProxy.Error.Length>0){tgState.Text="Не удалось запустить встроенный прокси. "+FriendlyTelegramError(NativeProxy.Error);if(trayIcon!=null)trayIcon.Text="Zapret + TG: ошибка прокси";TelegramNotice(tgState.Text);if(tgActiveTest!=null){tgTestResults.Text=NativeProxy.Error;tgActiveTest=null;tgTestCancel.Visible=false;tgCfTest.Text=tgWorkerTest.Text="Тест";SyncTelegramControls();}applyingTelegramSetting=false;pendingTelegramSettings.Clear();tgUpdateBusy=false;return;}
            var json=new JavaScriptSerializer();string statusPath=Path.Combine(NativeProxy.Session,"status.json");
            if(File.Exists(statusPath)){var data=json.Deserialize<Dictionary<string,object>>(ReadTelegramShared(statusPath));bool running=(bool)data["running"];string installedVersion=TgValue(data,"version");if(installedVersion!=tgInstalledVersion){tgInstalledVersion=installedVersion;RefreshTelegramVersion();}tgState.Text=(running?"TG WS Proxy включён":"TG WS Proxy не запущен")+" · "+data["host"]+":"+data["port"]+"\r\n"+FriendlyTelegramError(Convert.ToString(data["error"]));if(trayIcon!=null)trayIcon.Text=running?"Zapret + TG: прокси работает":"Zapret + TG: прокси не запущен";if(tgActiveTest!=null&&data.ContainsKey("tests")){var progress=(Dictionary<string,object>)data["tests"];if(progress.ContainsKey(tgActiveTest))tgTestResults.Text=Convert.ToString(progress[tgActiveTest]);}if(!tgLoaded&&data.ContainsKey("config")){tgConfig=(Dictionary<string,object>)data["config"];tgLoaded=true;LoadTelegramSettings();}if(data.ContainsKey("update")){tgUpdateData=(Dictionary<string,object>)data["update"];RefreshTelegramVersion();}}
            foreach(var request in tgRequests.ToArray()){string path=Path.Combine(NativeProxy.Session,"reply-"+request.Key+".json");if(!File.Exists(path))continue;var reply=json.Deserialize<Dictionary<string,object>>(ReadTelegramShared(path));File.Delete(path);tgRequests.Remove(request.Key);request.Value(reply);}
            if(telegramJournal.Visible)RefreshTelegramLog();
        }catch(IOException){}catch(Exception ex){TelegramNotice(ex.Message);}
    }
    internal static string TelegramProxyLink(string host,string port,string secret){
        int number;System.Net.IPAddress address;
        if(!System.Net.IPAddress.TryParse(host.Trim(),out address)||!Int32.TryParse(port,out number)||number<1||number>65535||!System.Text.RegularExpressions.Regex.IsMatch(secret.Trim(),"\\A[0-9a-fA-F]{32}\\z"))throw new ArgumentException("Проверьте IP-адрес, порт (1–65535) и ключ (32 шестнадцатеричных символа).");
        host=address.ToString();if(host=="0.0.0.0"||host=="::")host="127.0.0.1";
        return "tg://proxy?server="+Uri.EscapeDataString(host)+"&port="+number+"&secret=dd"+secret.Trim();
    }
    string CurrentTelegramLink(){if(tgConfig==null)throw new InvalidOperationException("Дождитесь запуска прокси.");if(applyingTelegramSetting||pendingTelegramSettings.Count>0)throw new InvalidOperationException("Дождитесь применения настройки.");return TelegramProxyLink(TgValue(tgConfig,"host"),TgValue(tgConfig,"port"),TgValue(tgConfig,"secret"));}
    void OpenEmbeddedTelegram(){System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CurrentTelegramLink()){UseShellExecute=true});}
    void CopyEmbeddedTelegram(){Clipboard.SetText(CurrentTelegramLink());TelegramNotice("Ссылка скопирована.");}
    void OpenTelegramLog(){if(selectMainDiagnosticsPage!=null)selectMainDiagnosticsPage();diagnosticsHome.Visible=false;telegramJournal.Visible=true;telegramJournal.BringToFront();RefreshTelegramLog();}
    void CloseTelegramLog(){telegramJournal.Visible=false;diagnosticsHome.Visible=true;diagnosticsHome.BringToFront();if(selectMainDiagnosticsPage!=null)selectMainDiagnosticsPage();}
    void RefreshTelegramLog(){string path=Path.Combine(NativeProxy.Data,"telegram.log");if(!File.Exists(path)){tgLog.Text="Журнал пока пуст.";return;}using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(stream.Length>128*1024)stream.Seek(-128*1024,SeekOrigin.End);using(var reader=new StreamReader(stream,Encoding.UTF8)){string text=reader.ReadToEnd();if(tgLog.Text!=text){tgLog.Text=text;tgLog.SelectionStart=tgLog.TextLength;tgLog.ScrollToCaret();}}}}
    void OpenTelegramVersion(){ShowTelegramPage(telegramVersion);CheckTelegramVersion();}
    void CheckTelegramVersion(){tgVersionText.Text="Проверка обновлений…";TgRequest("check-version",null,delegate(Dictionary<string,object> reply){if(reply.ContainsKey("update"))tgUpdateData=(Dictionary<string,object>)reply["update"];RefreshTelegramVersion();});}
    void RefreshTelegramVersion()
    {
        string version = tgInstalledVersion.Length == 0 ? "" : "v" + tgInstalledVersion.TrimStart('v');
        tgVersionHeading.Text = version.Length == 0 ? "TG WS Proxy" : "TG WS Proxy · " + version;
        if (tgUpdateData == null) return;

        string error = TgValue(tgUpdateData, "error");
        string latest = TgValue(tgUpdateData, "latest");
        if (error.Length > 0) tgVersionText.Text = "GitHub недоступен. " + error;
        else if (latest.Length == 0) tgVersionText.Text = "Проверка версии ещё не выполнялась.";
        else
        {
            bool updateAvailable = tgUpdateData.ContainsKey("has_update") && Convert.ToBoolean(tgUpdateData["has_update"]);
            string stable = "v" + latest.TrimStart('v');
            tgVersionText.Text = version.Length == 0 ? "На GitHub " + stable : "Установлена " + version + " · на GitHub " + stable;
            if (updateAvailable) tgVersionText.Text += " · доступно обновление";
        }
    }
    void TestTelegramConnection(bool worker){
        if(tgActiveTest!=null){NativeProxy.Request("cancel-test",new {id=tgActiveTest});tgTestResults.Text="Отмена проверки…";return;}
        Button button=worker?tgWorkerTest:tgCfTest;tgActiveTestButton=button;tgTestCancel.Visible=true;tgCfTest.Enabled=tgWorkerTest.Enabled=false;button.Enabled=true;button.Text="Отмена";
        tgTestResults.Text="Проверка соединений… Не более 45 секунд.";ShowTgResults();
        var values=new Dictionary<string,object>{{"domains",worker?tgInputs["cfproxy_worker_domain"].Text:tgFlags["cfproxy_user_domain_enabled"].Checked?tgInputs["cfproxy_user_domain"].Text:""},{"no_secure",tgFlags["no_secure"].Checked}};
        string id=NativeProxy.Request(worker?"test-worker":"test-cf",values);tgActiveTest=id;
        tgRequests[id]=delegate(Dictionary<string,object> reply){tgActiveTest=null;tgTestCancel.Visible=false;button.Text="Тест";SyncTelegramControls();tgTestResults.Text=TgValue(reply,"message").Replace("\r\n","\n").Replace("\n",Environment.NewLine);};
    }    void ShowTgResults(){var scroll=tgResultCard.Parent as HiddenScrollPanel;if(scroll!=null)scroll.Reveal(tgResultCard);}
    void OpenTgBrowser(string url){System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
    void ApplyTelegramPresentation(){
        if(tgConfig==null)return;
        bool previous=loadingInterface;loadingInterface=true;
        try{ApplyUnifiedTelegramTheme(TgValue(tgConfig,"appearance","auto"));
        string lang=TgValue(tgConfig,"language","ru");try{var path=Path.Combine(NativeProxy.RuntimePath,"Lib","site-packages","ui","i18n",lang+".json");var words=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(path));TranslateTelegram(telegramSettings,words);TranslateTelegram(interfaceCard,words);ApplyTelegramTooltips(lang);int selected=tgTheme.SelectedIndex;tgTheme.Items.Clear();tgTheme.Items.AddRange(new object[]{words["appearance.auto"],words["appearance.light"],words["appearance.dark"]});tgTheme.SelectedIndex=selected;}catch{}
        }finally{loadingInterface=previous;}
    }
    void TranslateTelegram(Control control,Dictionary<string,string> words){string key=control.Tag as string;if(key!=null&&words.ContainsKey(key))control.Text=words[key];foreach(Control child in control.Controls)TranslateTelegram(child,words);}
    bool? unifiedLightTheme;
    void ApplyUnifiedTelegramTheme(string mode){
        bool light=mode=="light";
        if(mode=="auto")try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))light=key!=null&&Convert.ToInt32(key.GetValue("AppsUseLightTheme",0))!=0;}catch{}
        if(unifiedLightTheme==light)return;unifiedLightTheme=light;
        Color oldMuted=MutedColor,oldAccent=AccentColor;
        BackgroundColor=light?Color.FromArgb(243,243,243):Color.FromArgb(30,30,30);
        CardColor=light?Color.White:Color.FromArgb(43,43,43);
        CardAltColor=light?Color.FromArgb(236,236,236):Color.FromArgb(30,30,30);
        BorderColor=light?Color.FromArgb(210,210,210):Color.FromArgb(58,58,58);
        TextColor=light?Color.FromArgb(30,30,30):Color.White;
        MutedColor=light?Color.FromArgb(100,100,100):Color.FromArgb(170,170,170);
        ApplyTelegramColors(this,oldMuted,oldAccent);
        if(IsHandleCreated){int value=light?0:1;DwmSetWindowAttribute(Handle,20,ref value,sizeof(int));int rgb=BackgroundColor.R|(BackgroundColor.G<<8)|(BackgroundColor.B<<16);DwmSetWindowAttribute(Handle,35,ref rgb,sizeof(int));}
        Invalidate(true);
    }
    void ApplyTelegramColors(Control control,Color oldMuted,Color oldAccent){
        var entry=control as TelegramEntryPanel;var toggle=control as TelegramCheckBox;var card=control as RoundedCardPanel;var combo=control as DarkComboBox;var button=control as Button;var check=control as DarkCheckBox;
        if(entry!=null){entry.FieldColor=unifiedLightTheme==true?Color.White:Color.FromArgb(30,30,30);entry.LineColor=BorderColor;entry.Invalidate();}
        else if(toggle!=null){toggle.FieldColor=CardAltColor;toggle.LineColor=BorderColor;toggle.ForeColor=TextColor;toggle.Invalidate();}
        else if(check!=null){check.SurfaceColor=CardAltColor;check.AccentColor=AccentColor;check.BorderColor=BorderColor;check.TextColor=TextColor;check.Invalidate();}
        else if(combo!=null){StyleComboBox(combo);if(combo==tgLanguage||combo==tgTheme){combo.DrawArrowPanel=true;combo.Font=new Font("Segoe UI",9F);}combo.Invalidate();}
        else if(card!=null){card.BackColor=CardColor;card.BorderColor=BorderColor;}
        else if(button!=null){bool green=button.BackColor.G>button.BackColor.R+60&&button.BackColor.G>button.BackColor.B+30;bool accent=button.BackColor==oldAccent;if(!green){button.BackColor=accent?AccentColor:CardAltColor;button.ForeColor=TextColor;}}
        else if(control is TextBoxBase||control is NumericUpDown){control.BackColor=control.Parent is TelegramEntryPanel?(unifiedLightTheme==true?Color.White:Color.FromArgb(30,30,30)):CardAltColor;control.ForeColor=TextColor;}
        else if(control is Label){control.ForeColor=control.ForeColor==oldMuted?MutedColor:TextColor;control.BackColor=Color.Transparent;}
        else if(control is CheckBox){control.BackColor=CardColor;control.ForeColor=TextColor;}
        else {control.BackColor=control.Parent is RoundedCardPanel?CardColor:BackgroundColor;control.ForeColor=TextColor;}
        foreach(Control child in control.Controls)ApplyTelegramColors(child,oldMuted,oldAccent);
    }
}
}
