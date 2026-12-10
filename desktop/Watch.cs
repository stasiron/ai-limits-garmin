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

        // Watches currently connected. Reads GarminDevice.xml once per connection.
        public static List<WatchDevice> Find()
        {
            var found = new List<WatchDevice>();
            foreach (var garmin in GarminFolders())
            {
                if (!Cache.TryGetValue(garmin, out var w))
                {
                    w = Identify(garmin);
                    if (w == null) continue;
                    Cache[garmin] = w;
                }
                found.Add(w);
            }
            return found;
        }

        static IEnumerable<string> GarminFolders()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                string p = null;
                try { if (d.IsReady && d.DriveType == DriveType.Removable && File.Exists(Path.Combine(d.RootDirectory.FullName, "GARMIN", "GarminDevice.xml"))) p = Path.Combine(d.RootDirectory.FullName, "GARMIN"); }
                catch { }
                if (p != null) yield return p;
            }
            var mtp = new List<string>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic computer = shell.NameSpace(17); // "This PC"
                foreach (dynamic dev in computer.Items())
                {
                    string path = dev.Path;
                    if (path == null || path.IndexOf(GarminVid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (dynamic storage in dev.GetFolder.Items())
                    {
                        dynamic g = Child(storage, "GARMIN");
                        if (g != null) mtp.Add((string)g.Path);
                    }
                }
            }
            catch { }
            foreach (var p in mtp) yield return p;
        }

        static WatchDevice Identify(string garmin)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "ailimits-watch");
            Directory.CreateDirectory(tmp);
            var local = Path.Combine(tmp, "GarminDevice.xml");
            try
            {
                if (File.Exists(local)) File.Delete(local);
                dynamic folder = Folder(garmin);
                dynamic xml = folder == null ? null : Child(folder, "GarminDevice.xml");
                if (xml == null) return null;
                ShellCopy((object)xml, tmp, "GarminDevice.xml");
                var s = File.ReadAllText(local);
                var pn = Regex.Match(s, @"<PartNumber>\s*([^<\s]+)\s*</PartNumber>").Groups[1].Value;
                var name = Regex.Match(s, @"<Description>\s*([^<]+?)\s*</Description>").Groups[1].Value;
                var model = ModelFor(pn);
                if (model != null)
                {
                    var dev = (Dictionary<string, object>)((Dictionary<string, object>)Index()["devices"])[model];
                    name = (string)dev["name"];
                }
                return new WatchDevice { GarminPath = garmin, PartNumber = pn, Model = model, Name = name.Length > 0 ? name : "Garmin" };
            }
            catch { return null; }
            finally { try { File.Delete(local); } catch { } }
        }

        // ---------------- install ----------------

        // Copies the app/face for this model and/or its settings (pairing code) to the watch.
        public static void Install(WatchDevice w, IEnumerable<Kind> kinds, bool programs, string pairCode, string server)
        {
            if (w.Model == null) throw new Exception("Ten model zegarka nie jest obsługiwany.");
            var tmp = Path.Combine(Path.GetTempPath(), "ailimits-install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                dynamic apps = Child(Folder(w.GarminPath), "APPS") ?? throw new Exception("Na zegarku brak folderu GARMIN\\APPS.");
                dynamic settings = Child(apps.GetFolder, "SETTINGS");
                if (settings == null) { ShellNewFolder((object)apps, "SETTINGS"); settings = Child(apps.GetFolder, "SETTINGS"); }
                if (settings == null) throw new Exception("Nie udało się utworzyć folderu SETTINGS na zegarku.");

                foreach (var k in kinds)
                {
                    if (!Supports(w.Model, k)) continue;
                    var name = FileName(k);
                    var set = Path.Combine(tmp, name + ".SET");
                    File.WriteAllBytes(set, SettingsFile(k, pairCode, server));
                    ShellCopy(set, (object)settings, name + ".SET");
                    if (programs)
                    {
                        var prg = Path.Combine(tmp, name + ".PRG");
                        using (var z = OpenBundle())
                        {
                            var e = z.GetEntry((k == Kind.App ? "garmin/" : "face/") + w.Model + ".prg") ?? throw new Exception("Brak pliku dla " + w.Model);
                            e.ExtractToFile(prg, true);
                        }
                        ShellCopy(prg, (object)apps, name + ".PRG");
                    }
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

        static dynamic Folder(string parsingPath)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic f = shell.NameSpace(parsingPath);
            if (f != null) return f;
            // MTP paths are not always accepted by NameSpace: walk from the device instead.
            var item = ItemFromPath(parsingPath);
            return item?.GetFolder;
        }

        static dynamic ItemFromPath(string parsingPath)
        {
            int cut = parsingPath.LastIndexOf('\\');
            if (cut <= 0) return null;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            dynamic parent = shell.NameSpace(parsingPath.Substring(0, cut)) ?? ItemFromPath(parsingPath.Substring(0, cut))?.GetFolder;
            if (parent == null) return null;
            foreach (dynamic it in parent.Items()) if (string.Equals((string)it.Path, parsingPath, StringComparison.OrdinalIgnoreCase)) return it;
            return null;
        }

        // Child of a shell folder (or folder item) by name; tolerant of hidden extensions.
        static dynamic Child(dynamic folderOrItem, string name)
        {
            if (folderOrItem == null) return null;
            dynamic folder;
            try { folder = folderOrItem.GetFolder; } catch { folder = folderOrItem; }
            if (folder == null) folder = folderOrItem;
            var bare = Path.GetFileNameWithoutExtension(name);
            foreach (dynamic it in folder.Items())
            {
                string n = it.Name;
                string p = it.Path ?? "";
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) || p.EndsWith("\\" + name, StringComparison.OrdinalIgnoreCase)) return it;
            }
            if (bare != name)
                foreach (dynamic it in folder.Items())
                    if (string.Equals((string)it.Name, bare, StringComparison.OrdinalIgnoreCase) && !(bool)it.IsFolder) return it;
            return null;
        }

        const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_NOCONFIRMMKDIR = 0x200, FOF_NOERRORUI = 0x400;

        // Synchronous copy through IFileOperation: works for MTP devices and drives alike and
        // replaces an existing file without asking.
        static void ShellCopy(object src, object destFolder, string newName)
        {
            var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            try
            {
                op.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI);
                op.CopyItem(ShellItem(src), ShellItem(destFolder), newName, IntPtr.Zero);
                op.PerformOperations();
                if (op.GetAnyOperationsAborted()) throw new Exception("Kopiowanie przerwane.");
            }
            finally { Marshal.ReleaseComObject(op); }
        }

        static void ShellNewFolder(object parent, string name)
        {
            var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            try
            {
                op.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOCONFIRMMKDIR | FOF_NOERRORUI);
                op.NewItem(ShellItem(parent), 0x10 /* FILE_ATTRIBUTE_DIRECTORY */, name, null, IntPtr.Zero);
                op.PerformOperations();
            }
            finally { Marshal.ReleaseComObject(op); }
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

        public static void Forget(string key) => Cache.Remove(key);
    }
}
