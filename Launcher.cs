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
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

[assembly: AssemblyTitle("Terminus launcher")]
[assembly: AssemblyProduct("Terminus")]
[assembly: AssemblyVersion("0.5.1.0")]

namespace Terminus
{
    // Everything that touches the game folder, kept apart from the window.
    public static class Game
    {
        public const int Build = 12340;

        // Unless the player chose a folder, the game lives in \Games\Terminus: on the drive that already has it, else on the Windows drive, else, when that has no room, on the emptiest one.
        public static string Home(IList<KeyValuePair<string, long>> drives)
        {
            string best = null; long room = 0;
            foreach (var d in drives) if (Directory.Exists(Path.Combine(d.Key, @"Games\Terminus"))) return Path.Combine(d.Key, @"Games\Terminus");
            foreach (var d in drives) { if (d.Value > room) { best = d.Key; room = d.Value; } if (room >= Room) break; }
            return Path.Combine(best ?? @"C:\", @"Games\Terminus");
        }
        public const long Room = 50000000000;

        public static string Home()
        {
#if TEST
            return Environment.GetEnvironmentVariable("TERMINUS_HOME");
#else
            string windows = Path.GetPathRoot(Environment.SystemDirectory); var all = new List<KeyValuePair<string, long>>();
            foreach (DriveInfo d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady) all.Insert(d.Name.Equals(windows, StringComparison.OrdinalIgnoreCase) ? 0 : all.Count, new KeyValuePair<string, long>(d.Name, d.AvailableFreeSpace)); } catch (Exception) { /* unplugged */ }
            return Home(all);
#endif
        }

        // The folder the player chose is remembered here. (GameFolder in the same file is from launchers before 0.4 and is not used.)
        static string Saved
        {
            get
            {
#if TEST
                return Environment.GetEnvironmentVariable("TERMINUS_HOME") + ".ini";
#else
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terminus", "launcher.ini");
#endif
            }
        }
        public static string Chosen() { try { string f = Settings.Get(Settings.Read(Saved), "InstallFolder", ""); return Path.IsPathRooted(f) ? f : null; } catch (Exception) { return null; } }
        public static void Choose(string folder) { Directory.CreateDirectory(Path.GetDirectoryName(Saved)); File.WriteAllText(Saved, "InstallFolder=" + folder + "\r\n"); }

        // A folder with the game in it is used as it is. Anywhere else the game gets its own Terminus folder, so its files never land between other things.
        public static string Inside(string picked)
        {
            bool game = File.Exists(Path.Combine(picked, "Wow.exe")) || Directory.Exists(Path.Combine(picked, "Terminus-backup")) || Path.GetFileName(picked.TrimEnd('\\')).Equals("Terminus", StringComparison.OrdinalIgnoreCase);
            return game ? picked : Path.Combine(picked, "Terminus");
        }

        // Null when the folder holds a usable client, otherwise what is wrong with it.
        public static string Problem(string folder)
        {
            string exe = Path.Combine(folder, "Wow.exe");
            if (!File.Exists(exe)) return "The game is not installed yet.";
            if (FileVersionInfo.GetVersionInfo(exe).FilePrivatePart != Build) return "The Wow.exe in " + folder + " is not version 3.3.5a (build 12340).";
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

        // What the game itself says first to a login server, for an account called LAUNCHER. The world server speaks first.
        public static readonly byte[] Hello = Convert.FromBase64String("AAgmAFdvVwADAwU0MDY4eABuaVcAU1VuZQAAAAB/AAABCExBVU5DSEVS");

        // An open port is not enough: Windows on the server keeps it open while the game behind it is off. Only an answer counts.
        public static bool Online(string host, int port, byte[] hello)
        {
            for (int n = 0; n < 2; n++)
                using (var c = new TcpClient())
                    try
                    {
                        if (!c.BeginConnect(host, port, null, null).AsyncWaitHandle.WaitOne(5000) || !c.Connected) continue;
                        var s = c.GetStream(); s.ReadTimeout = 5000;
                        if (hello != null) s.Write(hello, 0, hello.Length);
                        if (s.ReadByte() >= 0) return true;
                    }
                    catch (Exception) { /* no answer */ }
            return false;
        }
    }

    // Simple "Name=value" files.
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
        public string signup = "", website = "", discord = "";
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
            using (var h = new SHA256Cng()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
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

    // Makes the game match the folder on the server. A file of the player that is in the way is kept, and comes back when ours leaves the server.
    //   Terminus-backup\files.txt  files that came from the server     original\  the player's own files
    public class Installer
    {
        readonly string game, from, home;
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
            string signature; byte[] list = Feed.Bytes(from + "/list", out signature);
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
            foreach (string f in new[] { "last.txt", "undone.txt" }) Drop(Path.Combine(home, f));        // copies the old undo button kept
            try { if (Directory.Exists(Path.Combine(home, "last"))) { foreach (string f in Directory.GetFiles(Path.Combine(home, "last"), "*", SearchOption.AllDirectories)) Drop(f); Directory.Delete(Path.Combine(home, "last"), true); } } catch (Exception) { /* next time */ }
            var gone = Gone(); if (need.Count == 0 && gone.Count == 0) return;
            long all = 0, before = 0, left = ToFetch(need), free = new DriveInfo(Path.GetPathRoot(game)).AvailableFreeSpace;
            if (free < left + (1L << 28)) throw new IOException("There is not enough room on drive " + Path.GetPathRoot(game) + " It needs " + Size(left + (1L << 28)) + " free and has " + Size(free) + ".");
            foreach (var d in need) all += d.size;
            foreach (var d in need) { Pull(d, before, all); before += d.size; }

            foreach (var d in need) { if (!ours.ContainsKey(d.path) && File.Exists(At(d.path))) Move(At(d.path), Kept("original", d.path)); Move(Part(d), At(d.path)); Own(d.path, Mark(At(d.path), d.sha256)); }
            foreach (string p in gone)
            {
                Drop(At(p)); Own(p, null);
                if (File.Exists(Kept("original", p))) File.Copy(Kept("original", p), At(p));
            }
        }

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
            var more = new List<string>(); if (!Directory.Exists(Path.Combine(game, "Data"))) return "";
            foreach (string f in Directory.GetFiles(Path.Combine(game, "Data"), "*.mpq")) if (!own.Contains(Path.GetFileName(f))) more.Add(Path.GetFileName(f));
            return more.Count == 0 ? "" : "Your game has other patches that may clash with Terminus: " + string.Join(", ", more.ToArray()) + ".";
        }
    }

    public class Launcher
    {
        public readonly Window Window;
        readonly string app;
        readonly bool justUpdated;
        string host, website = "", signup = "https://terminus-realm.web.app/account/", discord = "https://discord.gg/t2gubzyHtJ";
        int loginPort, worldPort;
        string folder = Game.Chosen() ?? Game.Home();
        bool working;
        Action install;             // set while a big download is waiting for the player's yes
        Feed feed;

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
            Find<Image>("Art").Source = Picture("art.jpg");
            Find<Image>("Wordmark").Source = Picture("wordmark.png");
            Window.Icon = Picture("icon.png");

            var server = Settings.Read(Path.Combine(appFolder, "Terminus.ini"));
            host = Settings.Get(server, "Server", "185.122.164.13");
            if (!Regex.IsMatch(host, "^[A-Za-z0-9.-]+$")) host = "185.122.164.13";
            if (!int.TryParse(Settings.Get(server, "LoginPort", "3724"), out loginPort)) loginPort = 3724;
            if (!int.TryParse(Settings.Get(server, "WorldPort", "8085"), out worldPort)) worldPort = 8085;
            website = Settings.Get(server, "Website", "");

            ShowLinks();
            Find<Button>("Site").Click += delegate { Open(website); };
            Find<Button>("Discord").Click += delegate { Open(discord); };
            Find<Button>("Join").Click += delegate { Open(signup); };
            Find<Button>("Min").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Find<Button>("Quit").Click += delegate { Window.Close(); };
            Find<Border>("DragBar").MouseLeftButtonDown += delegate { Window.DragMove(); };
            Find<Button>("Play").Click += delegate { Play(); };
            Find<Button>("Change").Click += delegate { PickFolder(); };

            ShowFolder();
            CheckServers();
            Connect();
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
                catch (Exception) { Ui(delegate { if (Game.Problem(folder) != null) Offer("Try again", "Terminus could not be reached. Check your internet connection and try again.", Connect); }); return; }
                try { if (UpdateSelf(f)) return; } catch (Exception) { /* keep using this version */ }
                Ui(delegate { Apply(f); });
            });
        }

        void Apply(Feed f)
        {
            feed = f;
            if (IsWeb(f.website)) website = f.website;
            if (IsWeb(f.signup)) signup = f.signup;
            if (IsWeb(f.discord)) discord = f.discord;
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
            install = null; Find<Button>("Play").Content = "Play";
            if (working || feed == null || string.IsNullOrEmpty(feed.updates)) return;
            string target = folder; Installer i = null; List<Feed.Download> need = null; long size = 0; bool have = Game.Problem(folder) == null;
            Say("Checking game files");
            Work(delegate
            {
                try { i = new Installer(target, feed.updates, feed.server, feed.key); }
                catch (WebException) { return "The update server does not answer. " + (have ? "You can still play." : "Try again in a few minutes."); }
                i.Say = delegate(string t) { Ui(delegate { Say(t); }); };
                int shown = -1;
                i.Progress = delegate(long done, long all)
                {
                    int now = (int)(done * 1000 / Math.Max(1, all)); if (now == shown) return; shown = now;
                    Ui(delegate { Find<ProgressBar>("Bar").Visibility = Visibility.Visible; Find<ProgressBar>("Bar").Value = now; Say("Downloading: " + now / 10 + "% (" + Installer.Size(done) + " of " + Installer.Size(all) + ")"); });
                };
                need = i.Missing(); size = i.ToFetch(need);
                if (need.Count == 0 || size <= Big) { i.Install(need); need.Clear(); }
                return need.Count == 0 ? i.Extras() : "";
            }, delegate
            {
                if (i != null && !string.IsNullOrEmpty(i.Notes)) { Find<TextBlock>("NotesTitle").Text = "Patch notes"; Find<TextBlock>("NotesText").Text = i.Notes.Trim(); }
                if (Game.Problem(folder) != null && (need == null || need.Count == 0)) { Offer("Try again", i == null ? null : "All files are here, but the game cannot start: " + Game.Problem(folder), UpdateGame); return; }
                if (need == null || need.Count == 0) return;
                Offer(have ? "Update" : "Install", "Terminus needs " + Installer.Size(size) + " of game files. They go into " + folder + ". Press Change folder to put them somewhere else, or if you already have the game. You can close the launcher and go on later.",
                    delegate { Work(delegate { i.Install(need); return i.Extras(); }, delegate { Find<Button>("Play").Content = "Play"; if (Game.Problem(folder) != null) Offer("Try again", "All files are here, but the game cannot start: " + Game.Problem(folder), UpdateGame); }); });
            });
        }

        // The big button does this instead of starting the game.
        void Offer(string button, string text, Action what)
        {
            install = what; Find<Button>("Play").Content = button; Find<Button>("Play").IsEnabled = true; if (text != null) Say(text);
        }

        void Work(Func<string> job, Action done)
        {
            working = true;
            Find<Button>("Play").IsEnabled = Find<Button>("Change").IsEnabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result; bool ok = false;
                try { result = job(); ok = true; }
                catch (UnauthorizedAccessException) { result = "Windows blocked a change in " + folder + ". Close the game and try again, or choose another folder."; }
                catch (Exception e) { result = "The game files are not complete. Close the game and press Try again to go on. (" + e.Message + ")"; }
                Ui(delegate
                {
                    working = false; Find<Button>("Change").IsEnabled = true; Find<ProgressBar>("Bar").Visibility = Visibility.Collapsed; ShowFolder(); if (result != "") Say(result);
                    if (ok) done(); else Offer("Try again", null, UpdateGame);
                });
            });
        }

        void PickFolder()
        {
            var owner = new System.Windows.Forms.NativeWindow(); owner.AssignHandle(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
            try
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose where Terminus goes, or the folder that already has the game in it.", SelectedPath = folder })
                    if (d.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) UseFolder(d.SelectedPath);
            }
            finally { owner.ReleaseHandle(); }
        }

        // The old folder is left as it is.
        public void UseFolder(string picked)
        {
            if (working) return;
            folder = Game.Inside(picked);
            string note = null; try { Game.Choose(folder); } catch (Exception e) { note = "The launcher could not remember this folder: " + e.Message; }
            bool offline = feed == null && install != null;
            ShowFolder(); UpdateGame(); if (offline) Connect(); if (note != null) Say(note);
        }

        void ShowFolder()
        {
            string problem = Game.Problem(folder);
            Find<TextBlock>("Folder").Text = folder;
            Find<TextBlock>("Folder").ToolTip = folder;
            Find<Button>("Play").IsEnabled = problem == null;
            Say(problem ?? "");
        }

        void CheckServers()
        {
            string h = host; int login = loginPort, world = worldPort;
            ThreadPool.QueueUserWorkItem(delegate { Report("Login", Game.Online(h, login, Game.Hello)); });
            ThreadPool.QueueUserWorkItem(delegate { Report("World", Game.Online(h, world, null)); });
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
            if (install != null) { var go = install; install = null; Find<Button>("Play").IsEnabled = false; go(); return; }
            string problem = Game.Problem(folder);
            if (problem != null) { ShowFolder(); return; }
            try
            {
                Game.SetServer(folder, host);
                Process.Start(new ProcessStartInfo(Path.Combine(folder, "Wow.exe")) { WorkingDirectory = folder, UseShellExecute = false });
                Say("");
                Window.WindowState = WindowState.Minimized;
            }
            catch (UnauthorizedAccessException) { Say("Windows blocked a change in " + folder + ". Close the game and try again."); }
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
