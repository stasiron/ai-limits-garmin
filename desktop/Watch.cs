using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AiLimits
{
    // A Garmin watch connected by USB. Newer watches (e.g. Forerunner 965) appear as MTP devices,
    // older ones as a drive letter; both are reached through the Windows shell.
    public class WatchDevice
    {
        public string Name;         // "Forerunner 965"
        public string Model;        // Connect IQ device id ("fr965") or null when unsupported
        public string PartNumber;   // "006-B4315-00"
        public string GarminPath;   // shell parsing path of the watch's GARMIN folder
        public string Key => GarminPath;
    }

    // Watch apps for every supported model are embedded in the exe (desktop/watch-bundle.zip,
    // made by tools/build-watch-bundle.py). Installing = copying the model's .prg into
    // GARMIN\APPS plus a settings file (.SET) with the pairing code into GARMIN\APPS\SETTINGS:
    // side-loaded apps read their settings from there, so nothing is compiled on this PC.
    public static class Watch
    {
        const string GarminVid = "vid_091e";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static readonly Dictionary<string, WatchDevice> Cache = new Dictionary<string, WatchDevice>();

        public enum Kind { App, Face }

        // ---------------- bundle ----------------

        static Dictionary<string, object> _index;

        static ZipArchive OpenBundle()
        {
            var s = typeof(Watch).Assembly.GetManifestResourceStream("watch-bundle.zip");
            if (s == null) throw new Exception("Brak pakietu z aplikacjami zegarka w tym pliku .exe.");
            return new ZipArchive(s, ZipArchiveMode.Read);
        }

        static Dictionary<string, object> Index()
        {
            if (_index != null) return _index;
            using (var z = OpenBundle())
            using (var r = new StreamReader(z.GetEntry("index.json").Open(), Encoding.UTF8))
                return _index = Json.Deserialize<Dictionary<string, object>>(r.ReadToEnd());
        }

        public static bool Supports(string model, Kind k) =>
            model != null && (Index()["devices"] as Dictionary<string, object>)?.TryGetValue(model, out var d) == true &&
            (d as Dictionary<string, object>)?[k == Kind.App ? "app" : "face"] is bool b && b;

        static string FileName(Kind k) =>
            (string)((Dictionary<string, object>)Index()["files"])[k == Kind.App ? "garmin" : "face"];

        static string ModelFor(string partNumber)
        {
            var parts = (Dictionary<string, object>)Index()["parts"];
            return partNumber != null && parts.TryGetValue(partNumber.ToUpperInvariant(), out var m) ? (string)m : null;
        }

        // ---------------- discovery ----------------

        static readonly Dictionary<string, DateTime> Failed = new Dictionary<string, DateTime>();
        static readonly TimeSpan RetryFailed = TimeSpan.FromSeconds(15);

        // Watches currently connected. Must run on an STA thread (shell COM); MainForm calls it
        // off the UI thread. GarminDevice.xml is read once per connection; a watch that could not
        // be identified (e.g. still locked) is retried at most every 15 s.
        public static List<WatchDevice> Find()
        {
            var found = new List<WatchDevice>();
            foreach (var g in GarminFolders())
            {
                WatchDevice w;
                lock (Cache)
                {
                    if (Cache.TryGetValue(g.Key, out w)) { found.Add(w); continue; }
                    if (Failed.TryGetValue(g.Key, out var t) && DateTime.UtcNow - t < RetryFailed) continue;
                }
                w = Identify(g.Key, g.Value);
                lock (Cache)
                {
                    if (w == null) { Failed[g.Key] = DateTime.UtcNow; continue; }
                    Failed.Remove(g.Key);
                    Cache[g.Key] = w;
                }
                found.Add(w);
            }
            return found;
        }

        // Connected GARMIN folders: key = stable path string, value = what the shell copies from/to
        // (a plain path for drive-letter watches, a live shell FolderItem for MTP watches).
        // Fresh objects every call: shell COM objects must not outlive the thread that made them.
        static List<KeyValuePair<string, object>> GarminFolders()
        {
            var res = new List<KeyValuePair<string, object>>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    var g = Path.Combine(d.RootDirectory.FullName, "GARMIN");
                    if (d.IsReady && d.DriveType == DriveType.Removable && File.Exists(Path.Combine(g, "GarminDevice.xml")))
                        res.Add(new KeyValuePair<string, object>(g, g));
                }
                catch { }
            }
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic dev in shell.NameSpace(17).Items()) // "This PC"
                {
                    string path = dev.Path;
                    if (path == null || path.IndexOf(GarminVid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (dynamic storage in dev.GetFolder.Items())
                    {
                        dynamic g = Child(storage, "GARMIN");
                        if (g != null) res.Add(new KeyValuePair<string, object>((string)g.Path, (object)g));
                    }
                }
            }
            catch { }
            return res;
        }

        static WatchDevice Identify(string key, object garmin)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "ailimits-watch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var xml = Child(garmin, "GarminDevice.xml");
                if (xml == null) return null;
                ShellCopy(Target(xml), tmp, "GarminDevice.xml");
                var s = File.ReadAllText(Path.Combine(tmp, "GarminDevice.xml"));
                var pn = Regex.Match(s, @"<PartNumber>\s*([^<\s]+)\s*</PartNumber>").Groups[1].Value;
                var name = Regex.Match(s, @"<Description>\s*([^<]+?)\s*</Description>").Groups[1].Value;
                var model = ModelFor(pn);
                if (model != null)
                {
                    var dev = (Dictionary<string, object>)((Dictionary<string, object>)Index()["devices"])[model];
                    name = (string)dev["name"];
                }
                return new WatchDevice { GarminPath = key, PartNumber = pn, Model = model, Name = name.Length > 0 ? name : "Garmin" };
            }
            catch { return null; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // ---------------- install ----------------

        // Copies the app/face for this model and/or its settings (pairing code) to the watch.
        // Must run on an STA thread. Everything is prepared locally first, then for each kind the
        // program goes before its settings, so a failure never leaves settings without a program.
        public static void Install(WatchDevice w, IEnumerable<Kind> kinds, bool programs, string pairCode, string server)
        {
            if (w.Model == null) throw new Exception("Ten model zegarka nie jest obsługiwany.");
            var tmp = Path.Combine(Path.GetTempPath(), "ailimits-install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var files = new List<(string prg, string set, string name)>();
                using (var z = OpenBundle())
                    foreach (var k in kinds)
                    {
                        if (!Supports(w.Model, k)) continue;
                        var name = FileName(k);
                        var set = Path.Combine(tmp, name + ".SET");
                        File.WriteAllBytes(set, SettingsFile(k, pairCode, server));
                        string prg = null;
                        if (programs)
                        {
                            prg = Path.Combine(tmp, name + ".PRG");
                            var e = z.GetEntry((k == Kind.App ? "garmin/" : "face/") + w.Model + ".prg") ?? throw new Exception("Brak pliku aplikacji dla " + w.Model + ".");
                            e.ExtractToFile(prg, true);
                        }
                        files.Add((prg, set, name));
                    }
                if (files.Count == 0) return;

                var garmin = GarminFolders().FirstOrDefault(g => g.Key == w.GarminPath).Value
                    ?? throw new Exception("Zegarek został odłączony.");
                var apps = Child(garmin, "APPS") ?? throw new Exception("Na zegarku brak folderu GARMIN\\APPS.");
                var settings = Child(apps, "SETTINGS");
                if (settings == null)
                {
                    ShellNewFolder(Target(apps), "SETTINGS");
                    // MTP listings can lag behind a new folder: look again for a moment.
                    for (int i = 0; i < 10 && settings == null; i++) { System.Threading.Thread.Sleep(300); settings = Child(apps, "SETTINGS"); }
                }
                if (settings == null) throw new Exception("Nie udało się utworzyć folderu SETTINGS na zegarku.");

                foreach (var f in files)
                {
                    if (f.prg != null) ShellCopy(f.prg, Target(apps), f.name + ".PRG");
                    ShellCopy(f.set, Target(settings), f.name + ".SET");
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        // Connect IQ settings file, the format the simulator writes for side-loaded apps:
        //   ABCDABCD, u32 size, string table (u16 len incl. NUL, bytes, NUL)...
        //   DA7ADA7A, u32 size, 0x0B dict(u32 count), entries of (0x03 string-ref u32 | 0x01 number u32).
        public static byte[] SettingsFile(Kind k, string pairCode, string server)
        {
            var props = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("interval", 30),
                new KeyValuePair<string, object>("server", server),
            };
            if (k == Kind.Face) props.Add(new KeyValuePair<string, object>("window", 0));
            props.Add(new KeyValuePair<string, object>("pairCode", pairCode));

            var strings = new MemoryStream();
            var offsets = new Dictionary<string, int>();
            int Str(string s)
            {
                if (offsets.TryGetValue(s, out var o)) return o;
                o = (int)strings.Length;
                var b = Encoding.UTF8.GetBytes(s);
                BE16(strings, b.Length + 1);
                strings.Write(b, 0, b.Length);
                strings.WriteByte(0);
                return offsets[s] = o;
            }
            var data = new MemoryStream();
            data.WriteByte(0x0B); BE32(data, props.Count);
            foreach (var p in props)
            {
                data.WriteByte(0x03); BE32(data, Str(p.Key));
                if (p.Value is int n) { data.WriteByte(0x01); BE32(data, n); }
                else { data.WriteByte(0x03); BE32(data, Str((string)p.Value)); }
            }
            var o2 = new MemoryStream();
            BE32(o2, unchecked((int)0xABCDABCD)); BE32(o2, (int)strings.Length); strings.WriteTo(o2);
            BE32(o2, unchecked((int)0xDA7ADA7A)); BE32(o2, (int)data.Length); data.WriteTo(o2);
            return o2.ToArray();
        }

        static void BE16(Stream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void BE32(Stream s, int v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }

        // ---------------- shell helpers ----------------

        // Folder view of a path string or a shell FolderItem.
        static dynamic AsFolder(object o)
        {
            if (o is string p)
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                return shell.NameSpace(p);
            }
            dynamic d = o;
            try { return d.GetFolder; } catch { return d; }
        }

        // What a copy should use: the plain path for files on a drive (reliable parsing name),
        // the FolderItem itself for MTP items (which have no usable parsing name).
        static object Target(object o)
        {
            if (o is string) return o;
            string p = ((dynamic)o).Path;
            return p != null && Regex.IsMatch(p, @"^[A-Za-z]:\\") ? p : o;
        }

        // Child of a folder (path or FolderItem) by name; tolerant of hidden extensions.
        static object Child(object parent, string name)
        {
            if (parent == null) return null;
            if (parent is string dir)
            {
                var p = Path.Combine(dir, name);
                return File.Exists(p) || Directory.Exists(p) ? p : null;
            }
            dynamic folder = AsFolder(parent);
            if (folder == null) return null;
            var bare = Path.GetFileNameWithoutExtension(name);
            object byBare = null;
            foreach (dynamic it in folder.Items())
            {
                string n = it.Name;
                string p = it.Path ?? "";
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || p.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase)) return it;
                if (byBare == null && bare != name && string.Equals(n, bare, StringComparison.OrdinalIgnoreCase) && !(bool)it.IsFolder) byBare = it;
            }
            return byBare;
        }

        const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_NOCONFIRMMKDIR = 0x200, FOF_NOERRORUI = 0x400;

        // Synchronous copy through IFileOperation: works for MTP devices and drives alike and
        // replaces an existing file without asking.
        static void ShellCopy(object src, object destFolder, string newName)
        {
            var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            IShellItem si = null, di = null;
            try
            {
                op.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI);
                si = ShellItem(src);
                di = ShellItem(destFolder);
                op.CopyItem(si, di, newName, IntPtr.Zero);
                op.PerformOperations();
                if (op.GetAnyOperationsAborted()) throw new Exception("Kopiowanie przerwane.");
            }
            finally { Release(si); Release(di); Marshal.ReleaseComObject(op); }
        }

        static void ShellNewFolder(object parent, string name)
        {
            var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            IShellItem pi = null;
            try
            {
                op.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI);
                pi = ShellItem(parent);
                op.NewItem(pi, 0x10 /* FILE_ATTRIBUTE_DIRECTORY */, name, null, IntPtr.Zero);
                op.PerformOperations();
                if (op.GetAnyOperationsAborted()) throw new Exception("Tworzenie folderu przerwane.");
            }
            finally { Release(pi); Marshal.ReleaseComObject(op); }
        }

        // A local path, or a shell FolderItem: MTP items (watch storage) have no parsing path that
        // SHCreateItemFromParsingName accepts, so those go through their ID list instead.
        static IShellItem ShellItem(object o)
        {
            var iid = typeof(IShellItem).GUID;
            IShellItem item;
            int hr;
            if (o is string path)
            {
                hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
                if (hr != 0) throw new Exception("Nie znaleziono: " + path + " (0x" + hr.ToString("X8") + ")");
                return item;
            }
            hr = SHGetIDListFromObject(o, out var pidl);
            if (hr != 0) throw new Exception("Nie można odczytać elementu zegarka (0x" + hr.ToString("X8") + ")");
            try
            {
                hr = SHCreateItemFromIDList(pidl, ref iid, out item);
                if (hr != 0) throw new Exception("Nie można otworzyć elementu zegarka (0x" + hr.ToString("X8") + ")");
                return item;
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }

        [DllImport("shell32.dll")]
        static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object punk, out IntPtr ppidl);

        [DllImport("shell32.dll")]
        static extern int SHCreateItemFromIDList(IntPtr pidl, ref Guid riid, out IShellItem ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            uint Advise(IntPtr pfops);
            void Unadvise(uint dwCookie);
            void SetOperationFlags(uint dwOperationFlags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
            void SetProgressDialog(IntPtr popd);
            void SetProperties(IntPtr pproparray);
            void SetOwnerWindow(IntPtr hwndOwner);
            void ApplyPropertiesToItem(IShellItem psiItem);
            void ApplyPropertiesToItems([MarshalAs(UnmanagedType.Interface)] object punkItems);
            void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            void RenameItems([MarshalAs(UnmanagedType.Interface)] object pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            void MoveItems([MarshalAs(UnmanagedType.Interface)] object punkItems, IShellItem psiDestinationFolder);
            void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszCopyName, IntPtr pfopsItem);
            void CopyItems([MarshalAs(UnmanagedType.Interface)] object punkItems, IShellItem psiDestinationFolder);
            void DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
            void DeleteItems([MarshalAs(UnmanagedType.Interface)] object punkItems);
            void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, IntPtr pfopsItem);
            void PerformOperations();
            [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
        }

        static void Release(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

        public static void Forget(string key) { lock (Cache) { Cache.Remove(key); Failed.Remove(key); } }
    }
}
