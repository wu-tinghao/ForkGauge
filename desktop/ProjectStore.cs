using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Data = System.Collections.Generic.Dictionary<string,object>;

namespace ForkGauge {
    partial class Desk {
        // A snapshot describes the set of available receipts on a local day.
        // It is never a daily bill or an increment to add to another snapshot.
        sealed class ProjectDay {
            public string Day;
            public long? Total, Single;
            public long Verified, Singles, Blocked, Duplicates;
            public long LocalItems, Characters, BodyTokens, Reuses, Joined;
        }
        sealed class ProjectState {
            public int Version = 1;
            public string Key, Directory;
            public bool Paused;
            public long LocalItems, Characters, BodyTokens, Unmetered, Reuses, Joined;
            public List<ProjectDay> History = new List<ProjectDay>();
        }
        sealed class ProjectBook {
            public int Version = 2;
            public string Current;
            public bool Pinned;
            public long Stamp;
            public List<ProjectState> Items = new List<ProjectState>();
        }
        ProjectBook book = new ProjectBook();
        ProjectState grant;
        FileStream grantFile;
        bool storeDirty;
        string saveNote = "";
        const int MaxProjects = 128;
        const int StoreLimit = 32 * 1024 * 1024;
        static readonly byte[] GrantPurpose = Encoding.UTF8.GetBytes("ForkGauge-local-project-1");
        static readonly byte[] BookPurpose = Encoding.UTF8.GetBytes("ForkGauge-local-projects-2");
        IEnumerable<ProjectState> Allowed {
            get { return book.Items.Where(item => item.Directory != null); }
        }
        static bool UsableFolder(string path) {
            try {
                if (String.IsNullOrEmpty(path) || !LocalFile(path)) return false;
                var drive = new DriveInfo(Path.GetPathRoot(path));
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) return false;
                for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                    if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                return true;
            } catch { return false; }
        }
        static string StorePath(string name) {
            string root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!UsableFolder(root)) throw new IOException();
            string dir = Path.Combine(root, "ForkGauge");
            if (!UsableFolder(dir)) throw new IOException();
            string file = Path.Combine(dir, name);
            if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            return file;
        }
        static string ProjectPath() { return StorePath("Projects-2.dat"); }
        static bool ValidScope(string key) {
            return key != null && key.Length == 64 && key.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');
        }
        static bool ValidCounters(ProjectState item) {
            return item != null && item.Version == 1 && ValidScope(item.Key) && item.History != null &&
                new[] {item.LocalItems,item.Characters,item.BodyTokens,item.Unmetered,item.Reuses,item.Joined}.All(n => n >= 0);
        }
        static T ReadProtected<T>(string file, byte[] purpose, int limit) {
            using (var stream = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            using (var reader = new BinaryReader(stream)) {
                if (stream.Length < 1 || stream.Length > limit) throw new InvalidDataException();
                var data = reader.ReadBytes((int)stream.Length);
                if (data.Length != stream.Length) throw new EndOfStreamException();
                var bytes = ProtectedData.Unprotect(data,purpose,DataProtectionScope.CurrentUser);
                return new JavaScriptSerializer { MaxJsonLength = limit }.Deserialize<T>(Encoding.UTF8.GetString(bytes));
            }
        }
        // The alpha.11 file is read only when choosing an explicitly listed
        // directory. Its grant is never activated or overwritten by alpha.12.
        static ProjectState PriorCounters() {
            var path = StorePath("Project-1.dat");
            if (!File.Exists(path)) return null;
            var old = ReadProtected<ProjectState>(path,GrantPurpose,65536);
            if (old != null && old.Key == null) return null;
            if (!ValidCounters(old) || String.IsNullOrEmpty(old.Directory)) throw new InvalidDataException();
            return old;
        }
        void ReleaseGrant() {
            if (grantFile != null) grantFile.Dispose();
            grantFile = null;
        }
        void OpenBook() {
            string file = ProjectPath();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            grantFile = File.Open(StorePath("Projects-2.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var saved = File.Exists(file) ? ReadProtected<ProjectBook>(ProjectPath(),BookPurpose,StoreLimit) : new ProjectBook();
            if (saved == null || saved.Version != 2 || saved.Items == null || saved.Stamp < 0 ||
                saved.Items.Any(x => !ValidCounters(x) || x.Directory != null && !UsableFolder(x.Directory) ||
                    x.History.Any(d => d == null || String.IsNullOrEmpty(d.Day) || d.Total < 0 || d.Single < 0)) ||
                saved.Items.Select(x=>x.Key).Distinct().Count() != saved.Items.Count) throw new InvalidDataException();
            var items = saved.Items.Where(p=>p.Directory != null).ToArray();
            if (items.Length > MaxProjects || (items.Length == 0 ? saved.Current != null :
                !items.Any(x=>x.Key == saved.Current))) throw new InvalidDataException();
            book = saved;
            storeDirty = false;
            saveNote = "";
        }
        void WriteBook(ProjectBook next) {
            if (grantFile == null) throw new IOException();
            var file = ProjectPath();
            if (!String.Equals(Path.GetDirectoryName(grantFile.Name),Path.GetDirectoryName(file),
                StringComparison.OrdinalIgnoreCase)) throw new IOException();
            var json = new JavaScriptSerializer { MaxJsonLength = StoreLimit }.Serialize(next);
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(json),BookPurpose,DataProtectionScope.CurrentUser);
            if (bytes.Length > StoreLimit) throw new InvalidDataException();
            // The lock lives in a separate file so replacing the ciphertext is
            // atomic even for an interrupted save. Never truncate a good book.
            string pending = StorePath("pending-" + Guid.NewGuid().ToString("N") + ".dat");
            using (var stream = File.Open(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                stream.Write(bytes,0,bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(pending,file,null);
            else File.Move(pending,file);
            storeDirty = false;
            saveNote = "";
        }
        void SaveProject() {
            if (grant == null || grantFile == null) return;
            try { WriteBook(book); }
            catch {
                storeDirty = true;
                saveNote = "本机保存失败，保留了上次成功记录。当前变更重启后可能丢失，请检查保存权限。";
            }
        }
        static bool RecordDay(ProjectState item, Data row, string day, bool localChange = false) {
            long? total = Number(row,"total"), single = Number(row,"singleTotal");
            var last = item.History.LastOrDefault(d => d.Day == day);
            // No missing or provisional reading may erase a confirmed value.
            bool partial = !total.HasValue && !single.HasValue || last != null &&
                ((last.Total.HasValue && !total.HasValue) ||
                ((Number(row,"blocked") > last.Blocked || Number(row,"verified") < last.Verified) && total < last.Total));
            if (partial && !localChange) return false;
            if (partial && last != null) {
                last.LocalItems=item.LocalItems; last.Characters=item.Characters; last.BodyTokens=item.BodyTokens;
                last.Reuses=item.Reuses; last.Joined=item.Joined;
                return true;
            }
            var next = new ProjectDay {
                Day=day, Total=total, Single=single, Verified=Number(row,"verified") ?? 0,
                Singles=Number(row,"singles") ?? 0, Blocked=Number(row,"blocked") ?? 0,
                Duplicates=Number(row,"duplicates") ?? 0, LocalItems=item.LocalItems,
                Characters=item.Characters, BodyTokens=item.BodyTokens, Reuses=item.Reuses, Joined=item.Joined
            };
            if (last != null) {
                if (last.Total == next.Total && last.Single == next.Single && last.Verified == next.Verified &&
                    last.Singles == next.Singles && last.Blocked == next.Blocked && last.Duplicates == next.Duplicates &&
                    last.LocalItems == next.LocalItems && last.BodyTokens == next.BodyTokens && last.Characters == next.Characters &&
                    last.Reuses == next.Reuses && last.Joined == next.Joined) return false;
                item.History[item.History.IndexOf(last)] = next;
            } else item.History.Add(next);
            return true;
        }
        static string Today() { return DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); }
        void SaveCredit(ProjectState owner) {
            RecordDay(owner,owner == grant ? projectStats : null,Today(),true);
            SaveProject();
            UpdateProjectText();
        }
    }
}
