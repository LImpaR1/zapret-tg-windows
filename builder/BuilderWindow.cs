using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal sealed class BuilderWindow : Form
{
    readonly string folder = AppDomain.CurrentDomain.BaseDirectory;
    readonly TextBox log = new TextBox();
    readonly Label state = new Label();
    readonly Button build;
    bool building;
    string result;
    string Inbox { get { return Path.Combine(folder, "Входящие"); } }
    string Builds { get { return Path.Combine(folder, "Сборки"); } }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new BuilderWindow());
    }

    BuilderWindow()
    {
        Text = "Сборщик Zapret + TG";
        ClientSize = new Size(640, 430);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(29, 34, 41);
        ForeColor = Color.FromArgb(232, 236, 241);
        Font = new Font("Segoe UI", 10);

        Controls.Add(new Label {
            Text = "Сборщик Zapret + TG", Font = new Font("Segoe UI Semibold", 18),
            AutoSize = true, Location = new Point(24, 21)
        });
        Controls.Add(new Label {
            Text = "Поместите два ZIP во «Входящие» и нажмите «Собрать».",
            AutoSize = true, ForeColor = Color.FromArgb(176, 187, 200), Location = new Point(25, 62)
        });

        var input = ActionButton("Входящие", 24, 106, 130, Color.FromArgb(48, 57, 68));
        input.Click += delegate { OpenFolder(Inbox); };
        var output = ActionButton("Сборки", 164, 106, 110, Color.FromArgb(48, 57, 68));
        output.Click += delegate { OpenFolder(result ?? Builds); };
        build = ActionButton("Собрать", 284, 106, 124, Color.FromArgb(36, 104, 170));
        build.Click += delegate { StartBuild(); };
        AcceptButton = build;

        state.Text = "Ожидает сборки";
        state.SetBounds(25, 158, 591, 24);
        state.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(state);

        log.Multiline = true;
        log.ReadOnly = true;
        log.ScrollBars = ScrollBars.Vertical;
        log.BackColor = Color.FromArgb(21, 25, 31);
        log.ForeColor = ForeColor;
        log.BorderStyle = BorderStyle.FixedSingle;
        log.Font = new Font("Consolas", 9.5f);
        log.SetBounds(24, 188, 592, 218);
        log.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        log.AccessibleName = "Журнал сборки";
        log.Text = "ZIP с исходниками TG WS Proxy" + Environment.NewLine + "ZIP Windows-сборки Zapret от Flowseal";
        Controls.Add(log);
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (!building || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            state.Text = "Сборка ещё выполняется.";
        };
    }

    Button ActionButton(string caption, int left, int top, int width, Color color)
    {
        var button = new Button { Text = caption, FlatStyle = FlatStyle.Flat, BackColor = color, ForeColor = Color.White };
        button.FlatAppearance.BorderSize = 0;
        button.SetBounds(left, top, width, 34);
        Controls.Add(button);
        return button;
    }

    void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { state.Text = ex.Message; }
    }

    void StartBuild()
    {
        if (building) return;
        building = true;
        result = null;
        build.Enabled = false;
        log.Clear();
        state.Text = "Сборка выполняется…";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate { RunBuild(); };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            building = false;
            build.Enabled = true;
            if (e.Error != null)
            {
                state.Text = "Сборка не завершена. Подробности в журнале.";
                Append(e.Error.Message);
            }
            else state.Text = "Готово. EXE находится в папке «Сборки».";
        };
        worker.RunWorkerAsync();
    }

    void RunBuild()
    {
        string script = Path.Combine(folder, "assemble.py");
        Process process;
        try { process = Launch("py.exe", "-3 -u ", script); }
        catch (Win32Exception)
        {
            try { process = Launch("python.exe", "-u ", script); }
            catch (Win32Exception) { throw new IOException("Не найден Python 3 с pip."); }
        }
        using (process)
        {
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs item) { PostLine(item.Data); };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs item) { PostLine(item.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException("Сборщик завершился с кодом " + process.ExitCode + ".");
        }
    }

    Process Launch(string exe, string options, string script)
    {
        var start = new ProcessStartInfo(exe, options + "\"" + script + "\"")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.EnvironmentVariables["PYTHONUTF8"] = "1";
        return Process.Start(start);
    }

    void PostLine(string line)
    {
        if (line == null || IsDisposed) return;
        BeginInvoke((Action)delegate
        {
            const string prefix = "OUTPUT:";
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                result = line.Substring(prefix.Length);
                Append("Готовая папка  " + result);
            }
            else Append(line);
        });
    }

    void Append(string line)
    {
        if (log.TextLength > 45000) log.Text = log.Text.Substring(log.TextLength - 35000);
        log.AppendText(line + Environment.NewLine);
    }
}
