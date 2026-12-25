using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using DesktopTidy.Core;

namespace DesktopTidy.UI
{
    internal sealed class RecoveryForm : Form
    {
        private readonly NotesStore notes;
        private readonly Font bodyFont = new Font("Microsoft YaHei UI", 10F);
        private readonly ListBox history = new ListBox { Dock = DockStyle.Fill, Tag = "surface", BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
        private readonly ListBox entries = new ListBox { Dock = DockStyle.Fill, Tag = "surface", BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, DisplayMember = "Title" };
        private readonly Label status = new Label { Dock = DockStyle.Bottom, Tag = "muted", Height = 64, Padding = new Padding(14, 10, 14, 10), AutoEllipsis = true };
        internal bool Restored { get; private set; }
        internal RecoveryForm(NotesStore notes)
        {
            this.notes = notes; Font = bodyFont; Text = "数据备份与恢复"; Icon = AppBrand.Icon; Width = 780; Height = 540;
            MinimumSize = new Size(640, 420); StartPosition = FormStartPosition.CenterScreen;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Tag = "surface", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 10, 12, 4), WrapContents = true };
            Add(buttons, "导出完整备份", true, Export); Add(buttons, "恢复备份并退出", false, Restore);
            Add(buttons, "找回选中便签（另存）", false, RestoreNote); Add(buttons, "导出脱敏诊断", false, ExportDiagnostics);
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 300, SplitterWidth = 6, BorderStyle = BorderStyle.None };
            split.Panel1.Padding = new Padding(12, 10, 4, 6); split.Panel2.Padding = new Padding(4, 10, 12, 6);
            split.Panel1.Controls.Add(history); split.Panel2.Controls.Add(entries);
            Controls.Add(split); Controls.Add(status); Controls.Add(buttons);
            Theme theme = Theme.Read(); theme.Apply(this);
            split.BackColor = theme.Background; split.Panel1.BackColor = theme.Background; split.Panel2.BackColor = theme.Background;
            status.Text = "左侧选择历史，右侧选择要找回的便签。恢复整份备份会覆盖便签、独立草稿和布局并退出；注册表偏好不包含在备份中。";
            history.SelectedIndexChanged += delegate { LoadHistory(); };
            if (Directory.Exists(notes.HistoryDirectory))
                foreach (string file in Directory.GetFiles(notes.HistoryDirectory, "*.json").OrderByDescending(Path.GetFileName)) history.Items.Add(new HistoryEntry(file));
            string previous = Path.Combine(notes.DataDirectory, "notes.json.bak");
            if (File.Exists(previous)) history.Items.Insert(0, new HistoryEntry(previous));
            if (history.Items.Count > 0) history.SelectedIndex = 0;
        }
        private sealed class HistoryEntry
        {
            internal readonly string Path;
            internal HistoryEntry(string path) { Path = path; }
            public override string ToString() { return System.IO.Path.GetFileName(Path); }
        }
        private void Add(Control parent, string text, bool primary, Action action)
        {
            var button = new RoundedButton { Text = text, Secondary = !primary, Font = bodyFont, Height = 36, Width = TextRenderer.MeasureText(text, bodyFont).Width + 28, Margin = new Padding(0, 0, 8, 6) };
            button.Click += delegate
            {
                try { action(); }
                catch (Exception error) { Program.Report(error); WorkspaceDialog.Notice(this, "操作未完成", error.Message, bodyFont); }
            };
            parent.Controls.Add(button);
        }
        private void LoadHistory()
        {
            entries.Items.Clear(); var selected = history.SelectedItem as HistoryEntry;
            if (selected == null) return;
            try { foreach (var note in NotesStore.Parse(AtomicFile.Read(selected.Path, DraftStore.Maximum))) entries.Items.Add(note); }
            catch (Exception error) { Program.Report(error); status.Text = "历史读取失败：" + error.Message; }
        }
        private void RestoreNote()
        {
            var note = entries.SelectedItem as WorkspaceNote; if (note == null) { status.Text = "请选中要找回的便签。"; return; }
            string error;
            if (!notes.Change("saveNote", "", note.Title, note.Text, note.IsTodo, out error)) throw new IOException(error);
            status.Text = "已另存为新便签，未覆盖现有内容；完成和置顶状态请重新设置。";
        }
        private void Export()
        {
            using (var dialog = new SaveFileDialog { Filter = "Desktop Tidy 备份 (*.json)|*.json", FileName = "DesktopTidy-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json" })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    new RecoveryStore(notes.DataDirectory).Export(dialog.FileName);
                    status.Text = "备份已导出（明文，含便签、草稿及路径，请妥善保管）。已有同名文件不会覆盖。";
                }
        }
        private void Restore()
        {
            using (var dialog = new OpenFileDialog { Filter = "Desktop Tidy 备份 (*.json)|*.json" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (!WorkspaceDialog.Confirm(this, "确认恢复", "将覆盖当前便签、独立草稿及布局，然后退出。\n恢复前会自动保留安全副本，是否继续？", "恢复并退出", bodyFont)) return;
                string safety = new RecoveryStore(notes.DataDirectory).Restore(dialog.FileName);
                WorkspaceDialog.Notice(this, "桌面整理", "恢复完成，请重新启动应用。\n恢复前副本：" + safety, bodyFont);
                Restored = true; Close();
            }
        }
        private void ExportDiagnostics()
        {
            using (var dialog = new SaveFileDialog { Filter = "诊断文本 (*.txt)|*.txt", FileName = "DesktopTidy-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" })
                if (dialog.ShowDialog(this) == DialogResult.OK) { Diagnostics.Export(dialog.FileName); status.Text = "诊断已导出，不包含便签、路径或原始异常日志。"; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) bodyFont.Dispose();
            base.Dispose(disposing);
        }
    }
}
