using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

[assembly: AssemblyTitle("Terminus launcher")]
[assembly: AssemblyProduct("Terminus")]
[assembly: AssemblyVersion("0.3.0.0")]

namespace Terminus
{
    // Everything that touches the game folder, kept apart from the window.
    public static class Game
    {
        public const int Build = 12340;

        // Null when the folder holds a usable client, otherwise what is wrong with it.
        public static string Problem(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return "Choose your game folder first.";
            string exe = Path.Combine(folder, "Wow.exe");
            if (!File.Exists(exe)) return "There is no Wow.exe in that folder.";
            if (FileVersionInfo.GetVersionInfo(exe).FilePrivatePart != Build) return "That game is not version 3.3.5a (build 12340).";
            if (Languages(folder).Count == 0) return "The game's Data folder is incomplete.";
            return null;
        }

        public static List<string> Languages(string folder)
        {
            var found = new List<string>();
            string data = Path.Combine(folder, "Data");
            if (!Directory.Exists(data)) return found;
            foreach (string d in Directory.GetDirectories(data))
            {
                string name = Path.GetFileName(d);
                if (Regex.IsMatch(name, "^[a-z]{2}[A-Z]{2}$") && File.Exists(Path.Combine(d, "locale-" + name + ".MPQ"))) found.Add(d);
            }
            return found;
        }

        // Points the game at the server. The player's original file is kept once as realmlist.wtf.bak.
        public static void SetServer(string folder, string host)
        {
            string line = "set realmlist " + host;
            foreach (string dir in Languages(folder))
            {
                string file = Path.Combine(dir, "realmlist.wtf");
                if (File.Exists(file))
                {
                    if (File.ReadAllText(file).Trim() == line) continue;
                    if (!File.Exists(file + ".bak")) File.Copy(file, file + ".bak");
                    File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
                }
                File.WriteAllText(file, line + "\r\n", Encoding.ASCII);
            }
        }

        public static bool Reachable(string host, int port)
        {
            using (var c = new TcpClient())
            {
                try
                {
                    IAsyncResult r = c.BeginConnect(host, port, null, null);
                    if (!r.AsyncWaitHandle.WaitOne(3000)) return false;
                    c.EndConnect(r);
                    return true;
                }
                catch (Exception) { return false; }
            }
        }
    }

    // Simple "Name=value" files.
    // Looks for the player's own 3.3.5a game, so that nobody has to know where it is. Only reads folder names.
    public static class Finder
    {
        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Windows", "ProgramData", "Recovery", "node_modules", "Terminus-backup", "WindowsApps", "WinSxS", "AppData", "Interface", "WTF", "Cache" };

        // The likely places first, then every built-in drive.
        public static List<string> Roots()
        {
            var r = new List<string>();
            foreach (string key in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Blizzard Entertainment\World of Warcraft", @"HKEY_LOCAL_MACHINE\SOFTWARE\Blizzard Entertainment\World of Warcraft" })
                try { r.Add(Microsoft.Win32.Registry.GetValue(key, "InstallPath", null) as string); } catch (Exception) { /* not there */ }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            r.Add(Path.Combine(home, "Downloads")); r.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); r.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            foreach (DriveInfo d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady) r.Add(d.RootDirectory.FullName); } catch (Exception) { /* unplugged */ }
            return r;
        }

        // Nearest folders first, five levels deep, and never longer than the time given.
        public static List<string> Games(IEnumerable<string> roots, int seconds)
        {
            var found = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var clock = Stopwatch.StartNew();
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                var level = new List<string> { root };
                for (int depth = 0; depth <= 5 && level.Count > 0; depth++)
                {
                    var next = new List<string>();
                    foreach (string dir in level)
                    {
                        if (clock.Elapsed.TotalSeconds > seconds) return found;
                        try
                        {
                            if (!seen.Add(Path.GetFullPath(dir).TrimEnd('\\'))) continue;
                            if (Game.Problem(dir) == null) { found.Add(Path.GetFullPath(dir)); continue; }
                            foreach (DirectoryInfo sub in new DirectoryInfo(dir).GetDirectories())
                                if (!Skip.Contains(sub.Name) && !sub.Name.StartsWith("$") && !sub.Name.StartsWith(".") && (sub.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0) next.Add(sub.FullName);
                        }
                        catch (Exception) { /* a folder we may not read */ }
                    }
                    level = next;
                }
            }
            return found;
        }

        // A game that already has the Terminus files wins.
        public static string Best(List<string> games)
        {
            foreach (string g in games) if (File.Exists(Path.Combine(g, "Terminus-backup", "files.txt"))) return g;
            return games.Count > 0 ? games[0] : null;
        }
    }

    public static class Settings
    {
        public static Dictionary<string, string> Read(string file)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(file)) return d;
            foreach (string raw in File.ReadAllLines(file))
            {
                string l = raw.Trim();
                int eq = l.IndexOf('=');
                if (l.StartsWith("#") || eq < 1) continue;
                d[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
            }
            return d;
        }

        public static string Get(Dictionary<string, string> d, string key, string fallback)
        {
            string v;
            return d.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
        }
    }

    // What the GitHub repo says: news, the server's address, game files, and the newest launcher.
    public class Feed
    {
        public const string Repo = "Neytirix25/Terminus";
#if TEST
        public static readonly string Address = Environment.GetEnvironmentVariable("TERMINUS_FEED");
#else
        public const string Address = "https://raw.githubusercontent.com/" + Repo + "/main/launcher.json";
#endif

        public class Download { public string path = "", url = "", sha256 = "", version = ""; public long size = 0; }
        public class Realm { public string host = ""; public int loginPort = 0, worldPort = 0; }
        public class Item { public string title = "", text = ""; }
        public string signup = "", website = "";
        public string updates = "", key = "";       // the server folder with the game files, and the key its list is signed with
        public Realm server;
        public Download launcher;
        public List<Item> news = new List<Item>();
        public List<Download> files = new List<Download>();

        public static Feed Parse(string json) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Feed>(json) ?? new Feed(); }

        public static HttpWebRequest Ask(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "Terminus-launcher"; q.Timeout = 15000; q.ReadWriteTimeout = 30000;
            q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            return q;
        }

        public static byte[] Bytes(string address, out string signature)
        {
            using (var a = Ask(address).GetResponse())
            using (var m = new MemoryStream()) { a.GetResponseStream().CopyTo(m); signature = a.Headers["Signature"] ?? ""; return m.ToArray(); }
        }

        public static string Text(byte[] b) { return new StreamReader(new MemoryStream(b), Encoding.UTF8).ReadToEnd(); }
        public static string Text(string address) { string s; return Text(Bytes(address, out s)); }

        public static bool Signed(byte[] b, string signature, string key)
        {
            try { using (var k = new RSACryptoServiceProvider()) { k.PersistKeyInCsp = false; k.FromXmlString(key); return k.VerifyData(b, "SHA256", Convert.FromBase64String(signature)); } }
            catch (Exception) { return false; }
        }

        public static Feed Get(string address) { return Parse(Text(address)); }

        // Downloads may only come from our own repo.
        public static bool Trusted(string url)
        {
            return url != null && (url.StartsWith("https://github.com/" + Repo + "/", StringComparison.Ordinal) || url.StartsWith("https://raw.githubusercontent.com/" + Repo + "/", StringComparison.Ordinal))
                && !url.Contains("..") && !url.Contains("\\") && !url.Contains("%");
        }

        // Any file, as long as it stays inside the game folder.
        public static bool Inside(string path) { return !Regex.IsMatch(path ?? "..", @"(^|/)\.\.(/|\z)|[\\:]|^/"); }

        public static string Hash(string file)
        {
            using (var f = File.OpenRead(file)) return Hash(f);
        }

        public static string Hash(Stream s)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public static bool Same(string file, Download d)
        {
            return File.Exists(file) && new FileInfo(file).Length == d.size && Hash(file) == d.sha256.ToLowerInvariant();
        }

        // Saves to a side file first, so a broken download never replaces a good file.
        public static void Fetch(Download d, string target, Action<long> progress)
        {
            if (!Trusted(d.url)) throw new InvalidDataException("A download address is not ours.");
            string part = target + ".part";
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            try
            {
                using (var a = Ask(d.url).GetResponse())
                using (var from = a.GetResponseStream())
                using (var to = File.Create(part))
                {
                    var buffer = new byte[81920]; int n; long done = 0;
                    while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        to.Write(buffer, 0, n); done += n;
                        if (done > d.size) break;
                        progress(done);
                    }
                }
                if (!Same(part, d)) throw new InvalidDataException("A download was damaged.");
                if (File.Exists(target)) { File.SetAttributes(target, FileAttributes.Normal); File.Delete(target); }
                File.Move(part, target);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
    }

    // Makes the game match the folder on the server. Whatever an update replaces is kept, so the last one can be undone.
    //   Terminus-backup\files.txt  files that came from the server     last.txt  what the last update touched
    //   Terminus-backup\original   the player's own files              last      what the last update replaced
    public class Installer
    {
        readonly string game, from, home, id;
        readonly List<Feed.Download> files = new List<Feed.Download>();
        readonly Dictionary<string, string> ours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly string Notes;
        public Action<string> Say = delegate { };
        public Action<long, long> Progress = delegate { };
        public int Pause = 5000;

        public Installer(string game, string address, Feed.Realm server, string key)
        {
            this.game = Path.GetFullPath(game); home = Path.Combine(this.game, "Terminus-backup"); from = (address ?? "").TrimEnd('/');
            Uri u;
            if (!Uri.TryCreate(from, UriKind.Absolute, out u) || !(u.Scheme == "https" || (u.Scheme == "http" && server != null && u.Host == server.host))) throw new InvalidDataException("The download address is not usable.");
            // The connection is not encrypted. The signature proves the list is ours, and the list holds the fingerprint of every file.
            string signature; byte[] list = Feed.Bytes(from + "/list", out signature); id = Feed.Hash(new MemoryStream(list));
            if (!Feed.Signed(list, signature, key)) throw new InvalidDataException("The update list is not signed by Terminus.");
            foreach (var d in Feed.Parse(Feed.Text(list)).files)
            {
                if (d.path == "notes.txt") { var n = Feed.Bytes(from + "/notes.txt", out signature); if (Feed.Hash(new MemoryStream(n)) == d.sha256) Notes = Feed.Text(n); }
                else if (Feed.Inside(d.path)) files.Add(d);
                else throw new InvalidDataException("The file list is damaged.");
            }
            foreach (string l in Lines("files.txt")) ours[l.Substring(0, l.IndexOf('|'))] = l.Substring(l.IndexOf('|') + 1);
        }

        string At(string path) { return Path.Combine(game, path.Replace('/', '\\')); }
        string Kept(string set, string path) { return Path.Combine(home, set, path.Replace('/', '\\')); }
        string Part(Feed.Download d) { return At(d.path) + "." + d.sha256.Substring(0, 8) + ".part"; }
        string[] Lines(string name) { string f = Path.Combine(home, name); return File.Exists(f) ? File.ReadAllLines(f) : new string[0]; }
        void Write(string name, IEnumerable<string> lines) { Directory.CreateDirectory(home); File.WriteAllLines(Path.Combine(home, name), lines); }
        static string Mark(string file, string sha) { var i = new FileInfo(file); return i.Length + "," + i.LastWriteTimeUtc.Ticks + "," + sha; }
        static void Move(string a, string b) { Directory.CreateDirectory(Path.GetDirectoryName(b)); Drop(b); File.Move(a, b); }
        static void Drop(string f) { if (File.Exists(f)) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } }

        void Own(string path, string mark)
        {
            if (string.IsNullOrEmpty(mark)) ours.Remove(path); else ours[path] = mark;
            var all = new List<string>(); foreach (var k in ours) all.Add(k.Key + "|" + k.Value);
            Write("files.txt", all);
        }

        // Files that were checked and have not changed since are not read again.
        bool Good(Feed.Download d)
        {
            string f = At(d.path), was;
            if (!File.Exists(f) || new FileInfo(f).Length != d.size) return false;
            if (ours.TryGetValue(d.path, out was) && was == Mark(f, d.sha256)) return true;
            Say("Checking " + Path.GetFileName(f));
            if (Feed.Hash(f) != d.sha256) return false;
            if (was != null) Own(d.path, Mark(f, d.sha256));
            return true;
        }

        public List<Feed.Download> Missing() { return files.FindAll(delegate(Feed.Download d) { return !Good(d); }); }

        List<string> Gone()
        {
            var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var d in files) list.Add(d.path);
            return new List<string>(ours.Keys).FindAll(delegate(string p) { return !list.Contains(p); });
        }

        public long ToFetch(List<Feed.Download> need)
        {
            long n = 0;
            foreach (var d in need) n += d.size - (File.Exists(Part(d)) ? Math.Min(new FileInfo(Part(d)).Length, d.size) : 0);
            return n;
        }

        // Everything is downloaded and checked first. Only then are game files touched.
        public void Install(List<Feed.Download> need)
        {
            var gone = Gone(); if (need.Count == 0 && gone.Count == 0) return;
            long all = 0, before = 0, left = ToFetch(need), free = new DriveInfo(Path.GetPathRoot(game)).AvailableFreeSpace;
            if (free < left + (1L << 28)) throw new IOException("There is not enough room on drive " + Path.GetPathRoot(game) + " It needs " + Size(left + (1L << 28)) + " free and has " + Size(free) + ".");
            foreach (var d in need) all += d.size;
            foreach (var d in need) { Pull(d, before, all); before += d.size; }

            var last = new List<string>(Lines("last.txt"));
            if (last.Count == 0 || last[0] != id)       // otherwise this same update was interrupted, and goes on
            {
                if (Directory.Exists(Path.Combine(home, "last"))) { foreach (string f in Directory.GetFiles(Path.Combine(home, "last"), "*", SearchOption.AllDirectories)) Drop(f); Directory.Delete(Path.Combine(home, "last"), true); }
                last = new List<string> { id }; Write("last.txt", last);
            }
            foreach (var d in need) { Aside(d.path, last); Move(Part(d), At(d.path)); Own(d.path, Mark(At(d.path), d.sha256)); }
            foreach (string p in gone)
            {
                Aside(p, last); Drop(At(p)); Own(p, null);
                if (File.Exists(Kept("original", p))) File.Copy(Kept("original", p), At(p));
            }
        }

        // Keeps the file that is there now, once per update.
        void Aside(string path, List<string> last)
        {
            string was; ours.TryGetValue(path, out was);
            if (last.Exists(delegate(string l) { return l.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase); })) return;
            if (File.Exists(At(path)))
            {
                if (was == null) { Drop(Kept("original", path)); Directory.CreateDirectory(Path.GetDirectoryName(Kept("original", path))); File.Copy(At(path), Kept("original", path)); }
                Move(At(path), Kept("last", path));
            }
            last.Add(path + "|" + was); Write("last.txt", last);        // after the move: a file that is in use stays unrecorded and is tried again
        }

        public bool CanUndo { get { return Lines("last.txt").Length > 1; } }
        public bool Undone { get { var s = Lines("undone.txt"); return s.Length > 0 && s[0] == id; } }

        // Puts back what the last update changed. The same update is not installed again unless the player asks.
        public void Undo()
        {
            var last = new List<string>(Lines("last.txt")); Write("undone.txt", new[] { id });
            for (int i = last.Count - 1; i > 0; i--)
            {
                string path = last[i].Substring(0, last[i].IndexOf('|')), was = last[i].Substring(path.Length + 1);
                if (File.Exists(Kept("last", path))) Move(Kept("last", path), At(path)); else Drop(At(path));
                Own(path, was); last.RemoveAt(i); Write("last.txt", last);
            }
        }

        public void Again() { Drop(Path.Combine(home, "undone.txt")); }

        public static string Size(long n) { return n >= 1000000000 ? (n / 1e9).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB" : Math.Max(1, n / 1000000) + " MB"; }

        // A download that was cut off goes on where it stopped.
        void Pull(Feed.Download d, long before, long all)
        {
            string part = Part(d), folder = Path.GetDirectoryName(part); Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder, Path.GetFileName(d.path) + ".*.part")) if (!old.Equals(part, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
            string url = from + "/" + string.Join("/", Array.ConvertAll(d.path.Split('/'), Uri.EscapeDataString));
            for (int failed = 0, damaged = 0; ; )
            {
                long had = File.Exists(part) ? new FileInfo(part).Length : 0, have = had;
                if (have >= d.size && have > 0 || (d.size == 0 && File.Exists(part)))
                {
                    Say("Checking " + Path.GetFileName(d.path));
                    if (have == d.size && Feed.Hash(part) == d.sha256) return;
                    File.Delete(part); if (++damaged > 2) throw new InvalidDataException(Path.GetFileName(d.path) + " keeps arriving damaged.");
                    continue;
                }
                try
                {
                    var q = Feed.Ask(url); q.AllowAutoRedirect = false; if (have > 0) q.AddRange(have);
                    using (var a = (HttpWebResponse)q.GetResponse())
                    using (var net = a.GetResponseStream())
                    using (var to = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write))
                    {
                        if (a.StatusCode != HttpStatusCode.PartialContent) { to.SetLength(0); have = 0; }
                        to.Position = have; var b = new byte[1 << 17]; int n;
                        while (have < d.size && (n = net.Read(b, 0, (int)Math.Min(b.Length, d.size - have))) > 0)
                        {
                            to.Write(b, 0, n); have += n; Progress(before + have, all);
                        }
                    }
                    if (have < d.size) throw new WebException("The connection was lost.");
                }
                catch (Exception e)
                {
                    var w = e as WebException; var h = w == null ? null : w.Response as HttpWebResponse;
                    if (h != null && h.StatusCode == HttpStatusCode.NotFound) throw new InvalidDataException("The files on the server just changed.");
                    if (w == null && !(e.InnerException is SocketException)) throw;       // a full or broken disk
                    if (have > had) failed = 0;
                    if (++failed > 60) throw;
                    Say("The connection was lost. Trying again."); Thread.Sleep(Pause);
                }
            }
        }

        // Other patches in the game folder can clash with ours. They are named, never touched.
        public string Extras()
        {
            var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "common.MPQ", "common-2.MPQ", "expansion.MPQ", "lichking.MPQ", "patch.MPQ", "patch-2.MPQ", "patch-3.MPQ" };
            foreach (string p in ours.Keys) own.Add(Path.GetFileName(p));
            foreach (var d in files) own.Add(Path.GetFileName(d.path));
            var more = new List<string>();
            foreach (string f in Directory.GetFiles(Path.Combine(game, "Data"), "*.mpq")) if (!own.Contains(Path.GetFileName(f))) more.Add(Path.GetFileName(f));
            return more.Count == 0 ? "" : "Your game has other patches that may clash with Terminus: " + string.Join(", ", more.ToArray()) + ".";
        }
    }

    public class Launcher
    {
        public readonly Window Window;
#if TEST
        readonly string saved = Path.Combine(Environment.GetEnvironmentVariable("TERMINUS_SAVED"), "launcher.ini");
#else
        readonly string saved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terminus", "launcher.ini");
#endif
        readonly string app;
        readonly bool justUpdated;
        string host, website = "", signup = "https://terminus-realm.web.app/account/";
        int loginPort, worldPort;
        string folder;
        bool working;
        bool found;                 // the launcher picked this folder itself: change nothing in it before the player says yes
        int others;
        Action install;             // set while a big download is waiting for the player's yes
        Feed feed;
        Installer updates;          // the last look at the server's folder

        T Find<T>(string name) where T : class { return Window.FindName(name) as T; }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static BitmapImage Picture(string name)
        {
            var b = new BitmapImage();
            using (Stream s = Resource(name)) { b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = s; b.EndInit(); }
            b.Freeze();
            return b;
        }

        public Launcher(string appFolder, bool updated)
        {
            app = appFolder; justUpdated = updated;
            using (Stream s = Resource("Launcher.xaml")) Window = (Window)XamlReader.Load(s);
            Find<Image>("Land").Source = Picture("land.jpg");
            Find<Image>("King").Source = Picture("king.jpg");
            // The king steps out of the storm once, unless Windows animations are turned off.
            if (SystemParameters.ClientAreaAnimation)
            {
                Find<Image>("King").Opacity = 0;
                Window.ContentRendered += delegate
                {
                    Find<Image>("King").BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(2.2)) { BeginTime = TimeSpan.FromSeconds(0.8) });
                };
            }
            Find<Image>("Wordmark").Source = Picture("wordmark.png");
            Window.Icon = Picture("icon.png");

            var server = Settings.Read(Path.Combine(appFolder, "Terminus.ini"));
            host = Settings.Get(server, "Server", "185.122.164.13");
            if (!Regex.IsMatch(host, "^[A-Za-z0-9.-]+$")) host = "185.122.164.13";
            if (!int.TryParse(Settings.Get(server, "LoginPort", "3724"), out loginPort)) loginPort = 3724;
            if (!int.TryParse(Settings.Get(server, "WorldPort", "8085"), out worldPort)) worldPort = 8085;
            website = Settings.Get(server, "Website", "");

            folder = Settings.Get(Settings.Read(saved), "GameFolder", "");
            if (Game.Problem(folder) != null)
                foreach (string guess in new[] { appFolder, Settings.Get(server, "GameFolder", "") })
                    if (Game.Problem(guess) == null) { folder = guess; break; }

            ShowLinks();
            Find<Button>("Site").Click += delegate { Open(website); };
            Find<Button>("Join").Click += delegate { Open(signup); };
            Find<Button>("Min").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Find<Button>("Quit").Click += delegate { Window.Close(); };
            Find<Border>("DragBar").MouseLeftButtonDown += delegate { Window.DragMove(); };
            Find<Button>("Change").Click += delegate { ChooseFolder(); };
            Find<Button>("Play").Click += delegate { Play(); };
            Find<Button>("Undo").Click += delegate { Undo(); };

            ShowFolder();
            CheckServers();
            if (Game.Problem(folder) != null) FindGame(); else Connect();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { CheckServers(); };
            timer.Start();
        }

        void Say(string text) { Find<TextBlock>("Message").Text = text; }

        static bool IsWeb(string url) { Uri u; return Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https"; }
        static void Open(string url) { if (IsWeb(url)) Process.Start(new Uri(url).AbsoluteUri); }

        void ShowLinks()
        {
            Find<Button>("Site").Visibility = IsWeb(website) ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("Join").Visibility = IsWeb(signup) ? Visibility.Visible : Visibility.Collapsed;
        }

        void Ui(Action a) { Window.Dispatcher.BeginInvoke(a); }

        void FindGame()
        {
            Find<Button>("Change").IsEnabled = false; Say("Looking for your World of Warcraft 3.3.5a game");
            ThreadPool.QueueUserWorkItem(delegate
            {
                var games = new List<string>();
                try { games = Finder.Games(Finder.Roots(), 60); } catch (Exception) { /* the player can still choose */ }
                Ui(delegate
                {
                    Find<Button>("Change").IsEnabled = true;
                    string best = Finder.Best(games);
                    if (best != null) { folder = best; found = true; others = games.Count - 1; }
                    ShowFolder();
                    if (best == null) Say("No World of Warcraft 3.3.5a game was found on this PC. If you have one, choose its folder.");
                    Connect();
                });
            });
        }

        void Remember()
        {
            found = false;
            try { Directory.CreateDirectory(Path.GetDirectoryName(saved)); File.WriteAllText(saved, "GameFolder=" + folder + "\r\n"); }
            catch (Exception) { /* the choice still works for this session */ }
        }

        // Reads the repo in the background. Without it the launcher still works with what it knows.
        void Connect()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Feed f;
                try
                {
                    foreach (string old in Directory.GetFiles(app, "Terminus-old*.exe")) try { File.Delete(old); } catch (Exception) { /* still open somewhere */ }
                    f = Feed.Get(Feed.Address);
                }
                catch (Exception) { return; }
                try { if (UpdateSelf(f)) return; } catch (Exception) { /* keep using this version */ }
                Ui(delegate { Apply(f); });
            });
        }

        void Apply(Feed f)
        {
            feed = f;
            if (IsWeb(f.website)) website = f.website;
            if (IsWeb(f.signup)) signup = f.signup;
            ShowLinks();
            // 127.0.0.1 in Terminus.ini means somebody is testing on their own PC: leave that alone.
            if (host != "127.0.0.1" && f.server != null && Regex.IsMatch(f.server.host ?? "", "^[A-Za-z0-9.-]+$"))
            {
                host = f.server.host;
                if (f.server.loginPort > 0) loginPort = f.server.loginPort;
                if (f.server.worldPort > 0) worldPort = f.server.worldPort;
                CheckServers();
            }
            if (f.news != null && f.news.Count > 0)
            {
                Find<TextBlock>("NewsTitle").Text = f.news[0].title;
                Find<TextBlock>("NewsText").Text = f.news[0].text;
            }
            UpdateGame();
        }

        // True when a newer launcher has been started and this one is closing.
        bool UpdateSelf(Feed f)
        {
            Version latest;
            if (justUpdated || f.launcher == null || !Version.TryParse(f.launcher.version, out latest) || latest <= Assembly.GetExecutingAssembly().GetName().Version) return false;
            string me = Assembly.GetExecutingAssembly().Location, fresh = Path.Combine(app, "Terminus-new.exe"), old = Path.Combine(app, "Terminus-old-" + DateTime.UtcNow.Ticks + ".exe");
            Ui(delegate { Say("Updating the launcher"); });
            try
            {
                Feed.Fetch(f.launcher, fresh, delegate { });
                File.Move(me, old);
                try { File.Move(fresh, me); } catch (Exception) { File.Move(old, me); throw; }
            }
            catch (Exception) { Ui(delegate { ShowFolder(); }); throw; }
            Process.Start(new ProcessStartInfo(me, "--updated") { WorkingDirectory = app, UseShellExecute = false });
            Ui(delegate { Window.Close(); });
            return true;
        }

        // Brings Terminus's own game files up to date. Play waits until it is finished. A big download asks first.
        const long Big = 500000000;

        void UpdateGame()
        {
            install = null; updates = null; Find<Button>("Play").Content = "Play"; ShowUndo();
            if (working || feed == null || string.IsNullOrEmpty(feed.updates) || Game.Problem(folder) != null) return;
            string target = folder; Installer i = null; List<Feed.Download> need = null; long size = 0;
            Say("Checking game files");
            Work(delegate
            {
                try { i = new Installer(target, feed.updates, feed.server, feed.key); }
                catch (WebException) { return "The update server does not answer. You can still play."; }
                i.Say = delegate(string t) { Ui(delegate { Say(t); }); };
                int shown = -1;
                i.Progress = delegate(long done, long all)
                {
                    int now = (int)(done * 1000 / Math.Max(1, all)); if (now == shown) return; shown = now;
                    Ui(delegate { Find<ProgressBar>("Bar").Visibility = Visibility.Visible; Find<ProgressBar>("Bar").Value = now; Say("Downloading: " + now / 10 + "% (" + Installer.Size(done) + " of " + Installer.Size(all) + ")"); });
                };
                if (i.Undone) return "The last update is undone. Press Update again to get it back.";
                need = i.Missing(); size = i.ToFetch(need);
                if (need.Count == 0 || (size <= Big && !found)) { i.Install(need); need.Clear(); }
                return need.Count == 0 ? i.Extras() : "";
            }, delegate
            {
                updates = i; ShowUndo();
                if (i != null && !string.IsNullOrEmpty(i.Notes)) { Find<TextBlock>("NotesTitle").Text = "Patch notes"; Find<TextBlock>("NotesText").Text = i.Notes.Trim(); }
                if (need == null || need.Count == 0) return;
                Find<Button>("Play").Content = "Install";
                Say("Terminus needs " + Installer.Size(size) + " of game files in " + (found ? "the game it found" + (others > 0 ? " (there are " + others + " more: use Change to pick another)" : "") : "this folder") + ". You can close the launcher and go on later.");
                install = delegate { install = null; Remember(); Work(delegate { i.Install(need); return i.Extras(); }, delegate { Find<Button>("Play").Content = "Play"; ShowUndo(); }); };
            });
        }

        void ShowUndo()
        {
            var b = Find<Button>("Undo");
            b.Visibility = updates != null && (updates.Undone || updates.CanUndo) ? Visibility.Visible : Visibility.Collapsed;
            b.Content = updates != null && updates.Undone ? "Update again" : "Undo last update";
        }

        void Undo()
        {
            if (working || updates == null) return;
            var i = updates;
            if (i.Undone) { i.Again(); UpdateGame(); return; }
            Work(delegate { i.Undo(); return "The last update is undone. New updates will still arrive."; }, delegate { install = null; Find<Button>("Play").Content = "Play"; ShowUndo(); });
        }

        void Work(Func<string> job, Action done)
        {
            working = true;
            Find<Button>("Play").IsEnabled = Find<Button>("Change").IsEnabled = Find<Button>("Undo").IsEnabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result; bool ok = false;
                try { result = job(); ok = true; }
                catch (UnauthorizedAccessException) { result = "Windows blocked a change to the game folder. Move the game out of Program Files and try again."; }
                catch (Exception e) { result = "The game files are not complete. Close the game and open the launcher again to go on. (" + e.Message + ")"; }
                Ui(delegate
                {
                    working = false; Find<Button>("Change").IsEnabled = Find<Button>("Undo").IsEnabled = true; Find<ProgressBar>("Bar").Visibility = Visibility.Collapsed; ShowFolder(); if (result != "") Say(result);
                    if (ok) done(); else { Find<Button>("Play").Content = "Try again"; install = UpdateGame; }
                });
            });
        }

        void ShowFolder()
        {
            string problem = Game.Problem(folder);
            Find<TextBlock>("Folder").Text = string.IsNullOrEmpty(folder) ? "No game folder chosen" : folder;
            Find<TextBlock>("Folder").ToolTip = folder;
            Find<Button>("Play").IsEnabled = problem == null;
            Say(problem ?? "");
        }

        void ChooseFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog())
            {
                d.Description = "Choose the folder that has Wow.exe in it";
                d.SelectedPath = folder;
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                folder = d.SelectedPath;
            }
            if (Game.Problem(folder) == null) Remember();
            ShowFolder();
            UpdateGame();
        }

        void CheckServers()
        {
            string h = host; int login = loginPort, world = worldPort;
            ThreadPool.QueueUserWorkItem(delegate { Report("Login", Game.Reachable(h, login)); });
            ThreadPool.QueueUserWorkItem(delegate { Report("World", Game.Reachable(h, world)); });
        }

        void Report(string which, bool up)
        {
            Window.Dispatcher.BeginInvoke((Action)delegate
            {
                Find<TextBlock>(which + "Text").Text = which + " server: " + (up ? "online" : "offline");
                Find<Ellipse>(which + "Dot").Fill = new SolidColorBrush(up ? Color.FromRgb(111, 211, 138) : Color.FromRgb(232, 110, 96));
            });
        }

        void Play()
        {
            if (install != null) { install(); return; }
            string problem = Game.Problem(folder);
            if (problem != null) { ShowFolder(); return; }
            if (found) Remember();
            try
            {
                Game.SetServer(folder, host);
                Process.Start(new ProcessStartInfo(Path.Combine(folder, "Wow.exe")) { WorkingDirectory = folder, UseShellExecute = false });
                Say("");
                Window.WindowState = WindowState.Minimized;
            }
            catch (UnauthorizedAccessException) { Say("Windows blocked a change to the game folder. Move the game out of Program Files and try again."); }
            catch (Exception e) { Say("The game could not start: " + e.Message); }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var app = new Application();
            app.Run(new Launcher(AppDomain.CurrentDomain.BaseDirectory, Array.IndexOf(args, "--updated") >= 0).Window);
        }
    }
}
