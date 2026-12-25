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
[assembly: AssemblyVersion("0.2.0.0")]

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
        public const string Address = "https://raw.githubusercontent.com/" + Repo + "/main/launcher.json";

        public class Download { public string path = "", url = "", sha256 = "", version = ""; public long size = 0; }
        public class Realm { public string host = ""; public int loginPort = 0, worldPort = 0; }
        public class Item { public string title = "", text = ""; }
        public string signup = "", website = "";
        public Realm server;
        public Download launcher;
        public List<Item> news = new List<Item>();
        public List<Download> files = new List<Download>();

        public static Feed Parse(string json) { return new JavaScriptSerializer().Deserialize<Feed>(json) ?? new Feed(); }

        static HttpWebRequest Ask(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "Terminus-launcher"; q.Timeout = 15000; q.ReadWriteTimeout = 30000;
            q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            return q;
        }

        public static Feed Get(string address)
        {
            using (var a = Ask(address).GetResponse())
            using (var t = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return Parse(t.ReadToEnd());
        }

        // Downloads may only come from our own repo.
        public static bool Trusted(string url)
        {
            return url != null && (url.StartsWith("https://github.com/" + Repo + "/", StringComparison.Ordinal) || url.StartsWith("https://raw.githubusercontent.com/" + Repo + "/", StringComparison.Ordinal))
                && !url.Contains("..") && !url.Contains("\\") && !url.Contains("%");
        }

        // Only game data and addons, never programs.
        public static bool SafePath(string path)
        {
            return path != null && Regex.IsMatch(path, @"^(Data|Interface/AddOns)(/[A-Za-z0-9_][A-Za-z0-9_. -]*)+\.(mpq|lua|xml|toc|blp|tga|ttf|txt|mp3|ogg|wav)\z", RegexOptions.IgnoreCase)
                && !path.Contains("..") && !path.Contains("./") && !path.Contains(" /");
        }

        public static string Hash(string file)
        {
            using (var h = SHA256.Create())
            using (var f = File.OpenRead(file)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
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

    public class Launcher
    {
        public readonly Window Window;
        readonly string saved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terminus", "launcher.ini");
        readonly string app;
        readonly bool justUpdated;
        string host, website = "", signup = "https://terminus-realm.web.app/";
        int loginPort, worldPort;
        string folder;
        bool working;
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

        // Brings Terminus's own game files up to date. Play waits until it is finished.
        void UpdateGame()
        {
            if (working || feed == null || feed.files == null || feed.files.Count == 0 || Game.Problem(folder) != null) return;
            working = true;
            Find<Button>("Play").IsEnabled = Find<Button>("Change").IsEnabled = false;
            string target = folder; var files = feed.files;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = "";
                try
                {
                    var need = new List<Feed.Download>(); long total = 0, before = 0;
                    Ui(delegate { Say("Checking game files"); });
                    foreach (var d in files)
                    {
                        if (!Feed.SafePath(d.path)) throw new InvalidDataException("A file name in the list is not allowed.");
                        if (!Feed.Same(Path.Combine(target, d.path.Replace('/', '\\')), d)) { need.Add(d); total += d.size; }
                    }
                    foreach (var d in need)
                    {
                        long start = before; int shown = -1;
                        Feed.Fetch(d, Path.Combine(target, d.path.Replace('/', '\\')), delegate(long done)
                        {
                            int percent = (int)((start + done) * 100 / Math.Max(1, total));
                            if (percent != shown) { shown = percent; Ui(delegate { Say("Downloading game files: " + percent + "%"); }); }
                        });
                        before += d.size;
                    }
                }
                catch (UnauthorizedAccessException) { result = "Windows blocked a change to the game folder. Move the game out of Program Files and try again."; }
                catch (Exception e) { result = "The game files could not be updated. Close the game and open the launcher again. (" + e.Message + ")"; }
                Ui(delegate { working = false; Find<Button>("Change").IsEnabled = true; ShowFolder(); if (result != "") Say(result); });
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
            if (Game.Problem(folder) == null)
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(saved)); File.WriteAllText(saved, "GameFolder=" + folder + "\r\n"); }
                catch (Exception) { /* the choice still works for this session */ }
            }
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
            string problem = Game.Problem(folder);
            if (problem != null) { ShowFolder(); return; }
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
