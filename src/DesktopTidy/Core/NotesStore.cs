using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Text;

namespace DesktopTidy.Core
{
    [DataContract]
    internal sealed class WorkspaceNote
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public string Text { get; set; }
        [DataMember] public bool IsTodo { get; set; }
        [DataMember] public bool Completed { get; set; }
        [DataMember] public bool IsPinned { get; set; }
        [DataMember] public string Updated { get; set; }
        [DataMember] public string FilePath { get; set; }
        [DataMember] public bool IsExternal { get; set; }
    }

    internal sealed class NotesStore
    {
        internal event Action Changed;
        internal const int MaxNotes = 200;
        internal const int MaxText = 50000;
        private const int MaxFileBytes = 256 * 1024;
        private static readonly string[] ReservedDeviceNames = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        private readonly string path;
        internal string DataDirectory { get { return Path.GetDirectoryName(path); } }
        internal string NotesDirectory { get { return Path.Combine(DataDirectory, "notes"); } }
        internal string HistoryDirectory { get { return path + ".history"; } }
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(List<WorkspaceNote>));
        private List<WorkspaceNote> notes = new List<WorkspaceNote>();
        internal IEnumerable<WorkspaceNote> Notes { get { return notes.AsReadOnly(); } }
        internal string LoadError { get; private set; }

        internal NotesStore() : this(Path.Combine(Diagnostics.DataDirectory, "notes.json")) { }
        internal NotesStore(string path)
        {
            this.path = path;
            try
            {
                if (File.Exists(path))
                {
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("便签索引文件过大");
                        var loaded = (List<WorkspaceNote>)serializer.ReadObject(stream);
                        Validate(loaded); notes = loaded;
                    }
                }
                SyncFilesOnLoad();
            }
            catch (Exception error)
            {
                if (!Expected(error)) throw;
                LoadError = "便签读取失败，原文件已保留，请检查 " + path + "：" + error.Message;
            }
        }
        private static bool Expected(Exception error)
        {
            return error is InvalidDataException || error is IOException || error is UnauthorizedAccessException || error is SecurityException ||
                error is SerializationException || error is ArgumentException || error is InvalidOperationException || error is NotSupportedException;
        }
        internal static void Validate(List<WorkspaceNote> values)
        {
            if (values == null || values.Count > MaxNotes) throw new InvalidDataException("便签数量无效（最多 200 条）");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var note in values)
            {
                Guid id;
                if (note == null || !Guid.TryParseExact(note.Id, "N", out id) || !ids.Add(note.Id) ||
                    note.Title == null || note.Title.Length > 80 || note.Text == null || note.Text.Length > MaxText ||
                    (string.IsNullOrWhiteSpace(note.Title) && string.IsNullOrWhiteSpace(note.Text) && string.IsNullOrEmpty(note.FilePath)) ||
                    (!note.IsTodo && note.Completed) || note.Updated == null)
                    throw new InvalidDataException("便签内容无效");
            }
        }
        internal static List<WorkspaceNote> Parse(string content)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(content)))
            {
                var values = (List<WorkspaceNote>)new DataContractJsonSerializer(typeof(List<WorkspaceNote>)).ReadObject(stream);
                Validate(values); return values;
            }
        }
        internal bool IsManagedNoteFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return false;
            try
            {
                string full = Path.GetFullPath(filePath);
                string root = Path.GetFullPath(NotesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) { if (!Expected(ex)) throw; return false; }
        }
        private static string NextRevision(string existingUpdated)
        {
            DateTime updated = DateTime.UtcNow, previousUpdate;
            if (!string.IsNullOrEmpty(existingUpdated) && DateTime.TryParseExact(existingUpdated, "o", CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out previousUpdate) && updated <= previousUpdate)
            {
                if (previousUpdate == DateTime.MaxValue) return null;
                updated = previousUpdate.AddTicks(1);
            }
            return updated.ToString("o", CultureInfo.InvariantCulture);
        }
        private static string ReadPlainTextFile(string filePath)
        {
            var info = new FileInfo(filePath);
            if (!info.Exists) throw new FileNotFoundException("找不到关联文本文件。", filePath);
            if (info.Length > MaxFileBytes) throw new InvalidDataException("文本文件超过 256 KB 限制，暂不支持作为便签打开。");
            byte[] bytes = File.ReadAllBytes(filePath);
            int probe = Math.Min(bytes.Length, 4096);
            for (int i = 0; i < probe; i++)
                if (bytes[i] == 0) throw new InvalidDataException("不支持图片、可执行程序等二进制文件，请选择纯文本文件。");
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            }
            catch (DecoderFallbackException)
            {
                text = Encoding.Default.GetString(bytes);
            }
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length > MaxText) throw new InvalidDataException("文本内容超过 " + MaxText + " 字符限制。");
            return text;
        }
        private static string SanitizeFileStem(string title, string text)
        {
            string raw = !string.IsNullOrWhiteSpace(title) ? title : string.Empty;
            if (raw.Length == 0 && !string.IsNullOrWhiteSpace(text))
            {
                int newline = text.IndexOf('\n');
                raw = (newline >= 0 ? text.Substring(0, newline) : text).Trim();
            }
            var invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
            var clean = new StringBuilder();
            foreach (char ch in raw)
            {
                if (invalid.Contains(ch) || char.IsControl(ch)) continue;
                clean.Append(ch);
                if (clean.Length >= 48) break;
            }
            string stem = clean.ToString().Trim().Trim('.');
            if (stem.Length == 0) stem = "便签-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            foreach (string reserved in ReservedDeviceNames)
                if (string.Equals(stem, reserved, StringComparison.OrdinalIgnoreCase)) { stem = "_" + stem; break; }
            return stem;
        }
        private static string ResolveManagedTxtPath(string notesDir, string title, string text, string currentPath, HashSet<string> usedPaths)
        {
            Directory.CreateDirectory(notesDir);
            string stem = SanitizeFileStem(title, text);
            string desired = Path.Combine(notesDir, stem + ".txt");
            if (!string.IsNullOrEmpty(currentPath))
            {
                string fullCurrent = Path.GetFullPath(currentPath);
                if (string.Equals(fullCurrent, desired, StringComparison.OrdinalIgnoreCase)) return fullCurrent;
                // Keep manual title changes reflected in the filename while avoiding clobbering another note.
            }
            string candidate = desired;
            for (int index = 2; index < 1000; index++)
            {
                bool taken = (usedPaths != null && usedPaths.Contains(candidate)) ||
                    (File.Exists(candidate) && (string.IsNullOrEmpty(currentPath) || !string.Equals(Path.GetFullPath(currentPath), candidate, StringComparison.OrdinalIgnoreCase)));
                if (!taken) break;
                candidate = Path.Combine(notesDir, stem + " (" + index + ").txt");
            }
            return candidate;
        }
        private void SyncFilesOnLoad()
        {
            bool changed = false;
            var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var note in notes)
                if (!string.IsNullOrEmpty(note.FilePath)) usedPaths.Add(Path.GetFullPath(note.FilePath));
            // Migrate legacy notes (without a backing .txt file) and pull disk edits made outside the app.
            for (int i = notes.Count - 1; i >= 0; i--)
            {
                var note = notes[i];
                if (string.IsNullOrEmpty(note.FilePath))
                {
                    string target = ResolveManagedTxtPath(NotesDirectory, note.Title, note.Text, null, usedPaths);
                    AtomicFile.Write(target, note.Text ?? string.Empty);
                    note.FilePath = target;
                    note.IsExternal = false;
                    usedPaths.Add(target);
                    changed = true;
                    continue;
                }
                if (File.Exists(note.FilePath))
                {
                    try
                    {
                        string diskText = ReadPlainTextFile(note.FilePath).Trim();
                        if (!string.Equals(diskText, note.Text ?? string.Empty, StringComparison.Ordinal) &&
                            (!string.IsNullOrWhiteSpace(note.Title) || !string.IsNullOrWhiteSpace(diskText)))
                        {
                            string nextRev = NextRevision(note.Updated);
                            if (nextRev != null) { note.Text = diskText; note.Updated = nextRev; changed = true; }
                        }
                    }
                    catch (Exception ex) { if (!Expected(ex)) throw; }
                }
                else if (!note.IsExternal && IsManagedNoteFile(note.FilePath))
                {
                    // A managed .txt explicitly deleted outside the app is removed from the active list.
                    notes.RemoveAt(i);
                    changed = true;
                }
            }
            // Pick up any user-created .txt files placed directly inside DataDirectory\notes\.
            if (Directory.Exists(NotesDirectory))
            {
                foreach (string file in Directory.GetFiles(NotesDirectory, "*.txt"))
                {
                    string full = Path.GetFullPath(file);
                    if (usedPaths.Contains(full) || notes.Count >= MaxNotes) continue;
                    try
                    {
                        string content = ReadPlainTextFile(full).Trim();
                        string title = Path.GetFileNameWithoutExtension(full);
                        if (title.Length > 80) title = title.Substring(0, 80);
                        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(content)) continue;
                        notes.Add(new WorkspaceNote
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Title = title,
                            Text = content,
                            IsTodo = false,
                            Completed = false,
                            IsPinned = false,
                            Updated = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                            FilePath = full,
                            IsExternal = false
                        });
                        usedPaths.Add(full);
                        changed = true;
                    }
                    catch (Exception ex) { if (!Expected(ex)) throw; }
                }
            }
            if (changed) SaveIndex(notes, false);
        }
        internal bool SyncFromDisk()
        {
            if (LoadError != null) return false;
            var snapshot = notes.ConvertAll(delegate(WorkspaceNote item)
            {
                return new WorkspaceNote
                {
                    Id = item.Id, Title = item.Title, Text = item.Text, IsTodo = item.IsTodo,
                    Completed = item.Completed, IsPinned = item.IsPinned, Updated = item.Updated,
                    FilePath = item.FilePath, IsExternal = item.IsExternal
                };
            });
            var currentCount = notes.Count;
            var previousRevisions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var n in notes) previousRevisions[n.Id] = n.Updated;
            try
            {
                SyncFilesOnLoad();
                if (notes.Count != currentCount) { if (Changed != null) Changed(); return true; }
                foreach (var n in notes)
                {
                    string oldRev;
                    if (!previousRevisions.TryGetValue(n.Id, out oldRev) || oldRev != n.Updated)
                    { if (Changed != null) Changed(); return true; }
                }
                return false;
            }
            catch (Exception error)
            {
                if (!Expected(error)) throw;
                notes = snapshot;
                return false;
            }
        }
        private void SaveHistory(bool deleting)
        {
            Directory.CreateDirectory(HistoryDirectory);
            string daily = Path.Combine(HistoryDirectory, DateTime.UtcNow.ToString("yyyyMMdd") + "-daily.json");
            if (!File.Exists(daily)) File.Copy(path, daily);
            if (deleting) File.Copy(path, Path.Combine(HistoryDirectory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-delete-" + Guid.NewGuid().ToString("N") + ".json"));
            var files = new DirectoryInfo(HistoryDirectory).GetFiles("*.json");
            Array.Sort(files, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
            for (int i = 30; i < files.Length; i++) files[i].Delete();
        }
        private void SaveIndex(List<WorkspaceNote> next, bool deleting)
        {
            Validate(next);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { serializer.WriteObject(stream, next); stream.Flush(true); }
            if (File.Exists(path))
            {
                SaveHistory(deleting);
                File.Replace(temporary, path, path + ".bak");
            }
            else File.Move(temporary, path);
            notes = next;
        }
        internal WorkspaceNote Find(string id) { return notes.Find(note => note.Id == id); }
        internal bool OpenExternalFile(string filePath, out WorkspaceNote opened, out string error)
        {
            opened = null; error = LoadError;
            if (error != null) return false;
            try
            {
                string full = Path.GetFullPath(filePath);
                foreach (var note in notes)
                {
                    if (!string.IsNullOrEmpty(note.FilePath) && string.Equals(Path.GetFullPath(note.FilePath), full, StringComparison.OrdinalIgnoreCase))
                    {
                        SyncFromDisk();
                        opened = Find(note.Id) ?? note;
                        return true;
                    }
                }
                if (notes.Count >= MaxNotes) { error = "便签已达上限（最多 200 条）。"; return false; }
                string content = ReadPlainTextFile(full);
                string title = Path.GetFileName(full);
                if (title.Length > 80) title = title.Substring(0, 80);
                var next = new List<WorkspaceNote>(notes);
                var created = new WorkspaceNote
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Title = title,
                    Text = content.Trim(),
                    IsTodo = false,
                    Completed = false,
                    IsPinned = false,
                    Updated = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    FilePath = full,
                    IsExternal = !IsManagedNoteFile(full)
                };
                next.Add(created);
                SaveIndex(next, false);
                opened = created;
                if (Changed != null) Changed();
                return true;
            }
            catch (Exception failure)
            {
                if (!Expected(failure)) throw;
                error = "打开文本文件失败：" + failure.Message;
                return false;
            }
        }
        internal bool Change(string command, string id, string title, string text, bool todo, out string error)
        { return Change(command, id, title, text, todo, null, out error); }
        internal bool Change(string command, string id, string title, string text, bool todo, string revision, out string error)
        {
            error = LoadError;
            if (error != null) return false;
            var next = new List<WorkspaceNote>(notes);
            var existing = Find(id);
            if (command != "saveNote" && command != "deleteNote" && command != "toggleTodo" && command != "togglePin")
            { error = "不支持的便签操作"; return false; }
            if ((id.Length > 0 || command != "saveNote") && existing == null)
            { error = "便签不存在，请刷新后重试"; return false; }
            if (existing != null && revision != null && existing.Updated != revision)
            { error = "便签已在另一处更新，请重新打开编辑；当前草稿仍保留。"; return false; }
            string removedManagedFile = null;
            string writtenFile = null;
            string renamedFrom = null;
            if (command == "deleteNote")
            {
                next.Remove(existing);
                if (!existing.IsExternal && !string.IsNullOrEmpty(existing.FilePath) && IsManagedNoteFile(existing.FilePath) && File.Exists(existing.FilePath))
                    removedManagedFile = existing.FilePath;
            }
            else
            {
                if (command == "toggleTodo" && !existing.IsTodo) { error = "文本便签不能标记完成"; return false; }
                string trimmedTitle = (title ?? string.Empty).Trim();
                string trimmedText = (text ?? string.Empty).Trim();
                var changed = command == "toggleTodo" || command == "togglePin"
                    ? new WorkspaceNote {
                        Id = id, Title = existing.Title, Text = existing.Text, IsTodo = existing.IsTodo,
                        Completed = command == "toggleTodo" ? !existing.Completed : existing.Completed,
                        IsPinned = command == "togglePin" ? !existing.IsPinned : existing.IsPinned,
                        FilePath = existing.FilePath, IsExternal = existing.IsExternal }
                    : new WorkspaceNote {
                        Id = existing == null ? Guid.NewGuid().ToString("N") : id, Title = trimmedTitle, Text = trimmedText,
                        IsTodo = todo, IsPinned = existing != null && existing.IsPinned,
                        Completed = todo && existing != null && existing.Completed,
                        FilePath = existing != null ? existing.FilePath : null,
                        IsExternal = existing != null && existing.IsExternal };
                string updated = NextRevision(existing != null ? existing.Updated : null);
                if (updated == null) { error = "便签更新时间无效，请先备份并检查数据文件。"; return false; }
                changed.Updated = updated;
                if (command == "saveNote")
                {
                    if (changed.IsExternal && !string.IsNullOrEmpty(changed.FilePath))
                    {
                        writtenFile = changed.FilePath;
                    }
                    else
                    {
                        string target = ResolveManagedTxtPath(NotesDirectory, changed.Title, changed.Text, IsManagedNoteFile(changed.FilePath) ? changed.FilePath : null, null);
                        if (!string.IsNullOrEmpty(changed.FilePath) && !string.Equals(Path.GetFullPath(changed.FilePath), target, StringComparison.OrdinalIgnoreCase) &&
                            IsManagedNoteFile(changed.FilePath) && File.Exists(changed.FilePath))
                            renamedFrom = changed.FilePath;
                        changed.FilePath = target;
                        changed.IsExternal = false;
                        writtenFile = target;
                    }
                }
                if (existing == null) next.Add(changed); else next[next.IndexOf(existing)] = changed;
            }
            try
            {
                if (writtenFile != null) AtomicFile.Write(writtenFile, next[existing == null ? next.Count - 1 : next.IndexOf(existing)].Text ?? string.Empty);
                SaveIndex(next, command == "deleteNote");
                if (renamedFrom != null && File.Exists(renamedFrom)) File.Delete(renamedFrom);
                if (removedManagedFile != null && File.Exists(removedManagedFile)) File.Delete(removedManagedFile);
            }
            catch (Exception failure)
            {
                if (!Expected(failure)) throw;
                error = "便签保存失败：" + failure.Message; return false;
            }
            if (Changed != null) Changed();
            return true;
        }
        internal static void CopyNotesData(string sourceDir, string targetDir)
        {
            string srcNotes = Path.Combine(sourceDir, "notes.json"), dstNotes = Path.Combine(targetDir, "notes.json");
            string srcDir = Path.Combine(sourceDir, "notes"), dstDir = Path.Combine(targetDir, "notes");
            if (Directory.Exists(srcDir))
            {
                Directory.CreateDirectory(dstDir);
                foreach (string file in Directory.GetFiles(srcDir, "*.txt"))
                    File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), true);
            }
            string srcBak = Path.Combine(sourceDir, "notes.json.bak");
            if (File.Exists(srcBak)) File.Copy(srcBak, Path.Combine(targetDir, "notes.json.bak"), true);
            string srcHist = Path.Combine(sourceDir, "notes.json.history"), dstHist = Path.Combine(targetDir, "notes.json.history");
            if (Directory.Exists(srcHist))
            {
                Directory.CreateDirectory(dstHist);
                foreach (string file in Directory.GetFiles(srcHist, "*.json"))
                    File.Copy(file, Path.Combine(dstHist, Path.GetFileName(file)), true);
            }
            if (!File.Exists(srcNotes)) return;
            var loaded = Parse(AtomicFile.Read(srcNotes, 8 * 1024 * 1024));
            foreach (var note in loaded)
            {
                if (!note.IsExternal && !string.IsNullOrEmpty(note.FilePath))
                    note.FilePath = Path.Combine(dstDir, Path.GetFileName(note.FilePath));
            }
            Directory.CreateDirectory(targetDir);
            string temp = dstNotes + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            { new DataContractJsonSerializer(typeof(List<WorkspaceNote>)).WriteObject(stream, loaded); stream.Flush(true); }
            if (File.Exists(dstNotes)) File.Replace(temp, dstNotes, null); else File.Move(temp, dstNotes);
        }
        internal static void SyncManagedFilesFromRestore(string dataDirectory, string notesJson)
        {
            string notesDir = Path.Combine(dataDirectory, "notes");
            if (string.IsNullOrEmpty(notesJson))
            {
                if (Directory.Exists(notesDir))
                    foreach (string file in Directory.GetFiles(notesDir, "*.txt")) File.Delete(file);
                return;
            }
            var restored = Parse(notesJson);
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool updatedPaths = false;
            Directory.CreateDirectory(notesDir);
            foreach (var note in restored)
            {
                if (note.IsExternal) continue;
                string fileName = !string.IsNullOrEmpty(note.FilePath) ? Path.GetFileName(note.FilePath) : null;
                string target = !string.IsNullOrEmpty(fileName) ? Path.Combine(notesDir, fileName)
                    : ResolveManagedTxtPath(notesDir, note.Title, note.Text, null, keep);
                if (!string.Equals(note.FilePath, target, StringComparison.OrdinalIgnoreCase))
                { note.FilePath = target; updatedPaths = true; }
                AtomicFile.Write(target, note.Text ?? string.Empty);
                keep.Add(Path.GetFullPath(target));
            }
            foreach (string existing in Directory.GetFiles(notesDir, "*.txt"))
                if (!keep.Contains(Path.GetFullPath(existing))) File.Delete(existing);
            if (updatedPaths)
            {
                string notesPath = Path.Combine(dataDirectory, "notes.json");
                string temp = notesPath + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                { new DataContractJsonSerializer(typeof(List<WorkspaceNote>)).WriteObject(stream, restored); stream.Flush(true); }
                if (File.Exists(notesPath)) File.Replace(temp, notesPath, null); else File.Move(temp, notesPath);
            }
        }
    }
}
