using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.ComponentModel;
using System.Web.Script.Serialization;

namespace ZapretDesktop {
internal sealed partial class MainForm {
    bool bundleCheckBusy;
    bool startupBundleChecked;
    void CheckBundleAtStartup(){if(startupBundleChecked)return;startupBundleChecked=true;StartBundleCheck(false);}
    void StartBundleCheck(bool manual)
    {
        if (bundleCheckBusy || (!manual && !File.Exists(Path.Combine(root, "utils", "check_updates.enabled")))) return;
        bundleCheckBusy = true;
        updateStatusLabel.Text = "Проверяю новую версию Flowseal на GitHub…";
        var worker = new BackgroundWorker();
        worker.DoWork += delegate(object sender, DoWorkEventArgs e)
        {
            string embedded = BundleSetup.EmbeddedTag();
            if (BundleSetup.EmbeddedIsNewer(root, embedded))
            {
                e.Result = new[] { embedded, BundleSetup.ExtractEmbeddedArchive() };
                return;
            }
            Release release = BundleSetup.Latest();
            e.Result = String.Equals(BundleSetup.CurrentTag(root), release.Tag, StringComparison.OrdinalIgnoreCase)
                ? null : new[] { release.Tag, BundleSetup.Download(release) };
        };
        worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            worker.Dispose();
            if (e.Error != null)
            {
                bundleCheckBusy = false;
                if (IsDisposed) return;
                updateStatusLabel.Text = "Не удалось получить обновление.";
                Log("Обновление Zapret: " + e.Error.Message);
                if (manual) MessageBox.Show(this, e.Error.Message, "Ошибка обновления");
                return;
            }

            var update = (string[])e.Result;
            if (update == null || IsDisposed)
            {
                bundleCheckBusy = false;
                if (update != null) BundleSetup.DeleteDownload(update[1]);
                if (!IsDisposed)
                {
                    updateStatusLabel.Text = "Установлена последняя версия Zapret.";
                    if (manual) MessageBox.Show(this, updateStatusLabel.Text, "Проверка обновлений", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }
            ApplyBundleArchive(update[1], update[0]);
        };
        worker.RunWorkerAsync();
    }

    void ApplyBundleArchive(string archive, string tag)
    {
        string report = Path.Combine(NativeProxy.Data, "update-result-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,
                "--update-data \"" + root + "\" \"" + archive + "\" \"" + tag + "\" \"" + report + "\"");
            start.UseShellExecute = true;
            start.Verb = "runas";
            var process = System.Diagnostics.Process.Start(start);
            updateStatusLabel.Text = "Устанавливаю Zapret " + tag + "…";
            var watch = new System.Windows.Forms.Timer();
            watch.Interval = 500;
            watch.Tick += delegate
            {
                if (!process.HasExited) return;
                watch.Stop();
                watch.Dispose();
                int code = process.ExitCode;
                process.Dispose();
                bundleCheckBusy = false;
                BundleSetup.DeleteDownload(archive);
                string text = File.Exists(report) ? File.ReadAllText(report) : "Не получен результат обновления.";
                BundleSetup.DeleteDownload(report);
                if (IsDisposed) return;
                updateStatusLabel.Text = code == 0 ? "Установлен Zapret " + tag + "." : "Не удалось установить обновление.";
                if (code == 0)
                {
                    var previous = strategyBox.SelectedItem as Strategy;
                    strategies.Clear();
                    strategies.AddRange(DiscoverStrategies(root));
                    strategyBox.Items.Clear();
                    foreach (var item in strategies) strategyBox.Items.Add(item);
                    var selected = previous == null ? null : strategies.Find(item =>
                        String.Equals(item.FileName, previous.FileName, StringComparison.OrdinalIgnoreCase));
                    if (selected != null) strategyBox.SelectedItem = selected;
                    else if (strategyBox.Items.Count > 0) strategyBox.SelectedIndex = 0;
                    RefreshStatus();
                }
                MessageBox.Show(this, text, code == 0 ? "Zapret обновлён" : "Ошибка обновления");
            };
            watch.Start();
        }
        catch (Exception ex)
        {
            bundleCheckBusy = false;
            BundleSetup.DeleteDownload(archive);
            updateStatusLabel.Text = "Обновление отменено или не выполнено.";
            MessageBox.Show(this, ex.Message, "Обновление Zapret");
        }
    }
}
}
