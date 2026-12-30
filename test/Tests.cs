using System; using System.Collections.Generic; using System.IO; using System.Threading; using System.Web.Script.Serialization; using Terminus;
public static class Tests
{
    static int bad; static string key, root, game, share, folderAt, badAt; static Random rnd = new Random(7);
    static readonly Feed.Realm Here = new Feed.Realm { host = "127.0.0.1" };
    static void Check(string n, bool ok) { Console.WriteLine((ok ? "pass " : "FAIL ") + n); if (!ok) bad++; }
    static string Error(Action a) { try { a(); return null; } catch (Exception e) { return e.GetType().Name + " " + e.Message; } }
    static void Put(string dir, string path, string text) { string f = Path.Combine(dir, path); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }
    static string Read(string path) { string f = Path.Combine(game, path); return File.Exists(f) ? File.ReadAllText(f) : null; }
    static Installer New(string at) { return new Installer(game, at, Here, key) { Pause = 20 }; }
    static Installer Update(string at) { var i = New(at); i.Install(i.Missing()); return i; }
    // Waits until the folder program shows what is in the folder now.
    static void Settle(string has, string hasNot) { for (int n = 0; n < 60; n++) { Thread.Sleep(1000); string l = null; try { l = Feed.Text(folderAt + "/list"); } catch (Exception) { } if (l != null && l.Contains(has) && (hasNot == null || !l.Contains(hasNot)) && Whole(l)) return; } Check("the folder program notices " + has, false); }
    // The folder program may show a batch of new files in two halves: wait for all of them.
    static bool Whole(string l) { var f = Directory.GetFiles(share, "*", SearchOption.AllDirectories); var got = Feed.Parse(l).files; return f.Length == got.Count && got.TrueForAll(d => new FileInfo(Path.Combine(share, d.path)).Length == d.size); }
    static string Sha(string text) { return Feed.Hash(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))); }

    static string Sign(byte[] b) { using (var k = new System.Security.Cryptography.RSACryptoServiceProvider()) { k.PersistKeyInCsp = false; k.FromXmlString(File.ReadAllText(AppDomain.CurrentDomain.BaseDirectory + "key.xml")); return Convert.ToBase64String(k.SignData(b, "SHA256")); } }

    [STAThread] public static int Main(string[] a)
    {
        key = Feed.Parse(File.ReadAllText(a[3])).key; root = a[0]; badAt = "http://127.0.0.1:" + a[1]; folderAt = "http://127.0.0.1:" + a[2]; share = Path.Combine(root, "share"); game = Path.Combine(root, "game"); Directory.CreateDirectory(Path.Combine(game, "Data"));
        if (a[4] == "files") Files(); else if (a[4] == "copying") Copying(); else if (a[4] == "window") Screen(a); else { Bad(); Rest(a); }
        Console.WriteLine(bad == 0 ? a[4] + ": ALL PASSED" : a[4] + ": " + bad + " FAILED"); return bad;
    }

    // ---- the real folder program
    static void Files()
    {
        string odd = @"Interface\AddOns\My Addon!\caf" + (char)0xE9 + " #1 & 100%+.lua";
        Put(share, @"Data\patch-W.mpq", "W one"); Put(share, @"Data\patch-9.mpq", "server nine"); Put(share, odd, "odd"); Put(share, @"Data\empty.txt", ""); Put(share, "Wow.exe", "program"); Put(share, @"Data\tool.exe", "program"); Put(share, "d3d9.dll", "library"); Put(share, @"WTF\x.ini", "settings"); Put(game, "Wow.exe", "own program"); Put(share, "notes.txt", "First notes");
        Put(game, @"Data\patch-9.mpq", "the player's nine");
        Settle("patch-W", null); var i = Update(folderAt);
        Check("new files arrive", Read(@"Data\patch-W.mpq") == "W one" && Read(@"Data\empty.txt") == "" && Read(odd) == "odd"); Check("patch notes", i.Notes == "First notes");
        Check("every kind of file arrives, anywhere", Read("Wow.exe") == "program" && Read(@"Data\tool.exe") == "program" && Read("d3d9.dll") == "library" && Read(@"WTF\x.ini") == "settings" && Read(@"Terminus-backup\original\Wow.exe") == "own program"); Check("nothing missing after", New(folderAt).Missing().Count == 0);
        Check("the player's own file is kept", Read(@"Terminus-backup\original\Data\patch-9.mpq") == "the player's nine" && Read(@"Data\patch-9.mpq") == "server nine");

        Put(share, @"Data\patch-W.mpq", "W two!"); File.Delete(Path.Combine(share, @"Data\patch-9.mpq")); File.Delete(Path.Combine(share, odd)); Put(share, @"Interface\AddOns\New\New.toc", "toc");
        Settle("New.toc", "patch-9"); i = Update(folderAt);
        Check("changed, new and removed files", Read(@"Data\patch-W.mpq") == "W two!" && Read(@"Interface\AddOns\New\New.toc") == "toc" && Read(odd) == null); Check("a removed file gives the player's own back", Read(@"Data\patch-9.mpq") == "the player's nine");
        Put(share, @"Data\patch-W.mpq", "W three"); Settle(Sha("W three"), null); Put(game, @"Terminus-backup\last\Data\x.mpq", "old copy"); Put(game, @"Terminus-backup\last.txt", "x"); Put(game, @"Terminus-backup\undone.txt", "x"); Update(folderAt); Check("copies of the old undo button are cleared", !Directory.Exists(Path.Combine(game, @"Terminus-backup\last")) && Read(@"Terminus-backup\last.txt") == null && Read(@"Terminus-backup\undone.txt") == null);
        Check("newest files", Read(@"Data\patch-W.mpq") == "W three" && Read(@"Interface\AddOns\New\New.toc") == "toc" && Read(@"Data\patch-9.mpq") == "the player's nine" && Read(odd) == null);
        Put(game, @"Data\patch-W.mpq", "damaged"); i = Update(folderAt); Check("a changed file is repaired", Read(@"Data\patch-W.mpq") == "W three");
        Put(game, @"Data\patch-X.mpq", ""); string x = New(folderAt).Extras(); Check("other patches are named", x.Contains("patch-X") && !x.Contains("patch-W"));
    }

    // ---- the real window, off screen, with a folder that does not exist yet
    static T At<T>(Launcher l, string n) where T : class { return l.Window.FindName(n) as T; }
    static string Now(Launcher l) { return At<System.Windows.Controls.Button>(l, "Play").Content + (At<System.Windows.Controls.Button>(l, "Play").IsEnabled ? "" : " (off)") + " | " + At<System.Windows.Controls.TextBlock>(l, "Message").Text; }
    static Launcher Open(string app) { var l = new Launcher(app, true); l.Window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; l.Window.Left = l.Window.Top = -9000; l.Window.ShowInTaskbar = false; l.Window.ShowActivated = false; l.Window.Show(); return l; }
    static bool Until(Launcher l, Func<bool> ok) { for (int n = 0; n < 300; n++) { var f = new System.Windows.Threading.DispatcherFrame(); var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; t.Tick += delegate { t.Stop(); f.Continue = false; }; t.Start(); System.Windows.Threading.Dispatcher.PushFrame(f); if (ok()) return true; } Console.WriteLine("     it says: " + Now(l)); return false; }
    static void Press(Launcher l, string n) { At<System.Windows.Controls.Button>(l, n).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
    static void Shot(Launcher l, string f) { var b = new System.Windows.Media.Imaging.RenderTargetBitmap(1120, 630, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); b.Render(l.Window); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using (var s = File.Create(f)) e.Save(s); }
    static void Screen(string[] a)
    {
        string home = Environment.GetEnvironmentVariable("TERMINUS_HOME"), feed = Environment.GetEnvironmentVariable("TERMINUS_FEED"), real = Environment.GetEnvironmentVariable("TERMINUS_WOW"), shots = Environment.GetEnvironmentVariable("TERMINUS_SHOTS"), app = Path.Combine(root, "app"); game = home; Directory.CreateDirectory(app); new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        var l = Open(app); Check("repo not reachable: Try again", Until(l, () => Now(l).StartsWith("Try again | Terminus could not be reached")));
        Action<string, string> say = (upd, k) => File.WriteAllText(Path.Combine(root, "store", "feed.json"), new JavaScriptSerializer().Serialize(new { updates = upd, key = k, server = Here }));
        say("http://127.0.0.1:1", key); Press(l, "Play"); Check("update server down, no game: Try again", Until(l, () => Now(l).StartsWith("Try again | The update server does not answer. Try again"))); l.Window.Close();
        Put(share, @"Data\enUS\locale-enUS.MPQ", "locale"); Put(share, @"Data\patch-W.mpq", "W one"); using (var big = File.Create(Path.Combine(share, "Data", "common.MPQ"))) big.SetLength(520000000); Settle("common.MPQ", null); say(folderAt, key);
        l = Open(app); Check("asks before the big first download, names the folder", Until(l, () => Now(l).StartsWith("Install | Terminus needs 520 MB") && Now(l).Contains(home))); Check("nothing made before the yes", !Directory.Exists(home)); if (shots != null) Shot(l, Path.Combine(shots, "install.png"));
        Press(l, "Play"); Check("no Wow.exe on the server: says so", Until(l, () => Now(l).StartsWith("Try again | All files are here, but"))); Check("the files are in the Terminus folder", Read(@"Data\patch-W.mpq") == "W one" && new FileInfo(Path.Combine(home, "Data", "common.MPQ")).Length == 520000000); l.Window.Close();
        File.Copy(real, Path.Combine(share, "Wow.exe")); Settle("Wow.exe", null); l = Open(app); Check("Wow.exe arrives, ready to play", Until(l, () => Now(l) == "Play | ")); l.Window.Close();
        foreach (string f in new[] { "files.txt" }) Check("backup list " + f, File.Exists(Path.Combine(home, "Terminus-backup", f)));
        Directory.Delete(home, true); l = Open(app); Check("folder gone: asks to install again", Until(l, () => Now(l).StartsWith("Install |"))); Press(l, "Play"); Check("whole install at once", Until(l, () => Now(l) == "Play | ")); Check("no undo button", l.Window.FindName("Undo") == null); Check("Discord button", (string)At<System.Windows.Controls.Button>(l, "Discord").Content == "Discord"); if (shots != null) Shot(l, Path.Combine(shots, "play.png")); l.Window.Close();
        Put(share, @"Data\patch-W.mpq", "W two!"); Settle(Sha("W two!"), null); l = Open(app); Check("next time it finds the folder and only updates", Until(l, () => Now(l) == "Play | " && Read(@"Data\patch-W.mpq") == "W two!")); l.Window.Close();
        // the player chooses a folder
        string other = Path.Combine(root, "My Drive"), own = Path.Combine(root, "own game"); Directory.CreateDirectory(other); File.WriteAllText(home + ".ini", "GameFolder=" + own + "\r\n");
        l = Open(app); Check("folder from a launcher before 0.4 is not used", Until(l, () => Now(l) == "Play | ") && At<System.Windows.Controls.TextBlock>(l, "Folder").Text == home);
        l.UseFolder(other); Check("no change while it is checking", !At<System.Windows.Controls.Button>(l, "Change").IsEnabled); Check("new place: asks, in its own Terminus folder", Until(l, () => Now(l).StartsWith("Install |") && Now(l).Contains(other + @"\Terminus."))); Check("nothing made there before the yes", !Directory.Exists(other + @"\Terminus")); if (shots != null) Shot(l, Path.Combine(shots, "folder.png"));
        Press(l, "Play"); l.UseFolder(own); Check("picking another folder during the download does nothing", At<System.Windows.Controls.TextBlock>(l, "Folder").Text == other + @"\Terminus"); Check("installs into the chosen folder", Until(l, () => Now(l) == "Play | ") && File.ReadAllText(other + @"\Terminus\Data\patch-W.mpq") == "W two!"); Check("the old folder is left as it is", File.Exists(Path.Combine(home, "Wow.exe"))); l.Window.Close();
        Directory.Move(other + @"\Terminus", own); l = Open(app); Check("remembers the folder", Until(l, () => Now(l).StartsWith("Install |") && Now(l).Contains(other + @"\Terminus.")));
        l.UseFolder(own); Check("a folder with the game in it is used as it is, nothing downloaded again", Until(l, () => Now(l) == "Play | ") && At<System.Windows.Controls.TextBlock>(l, "Folder").Text == own && !Directory.Exists(own + @"\Terminus")); l.Window.Close();
        l = Open(app); Check("and remembered", Until(l, () => Now(l) == "Play | ") && At<System.Windows.Controls.TextBlock>(l, "Folder").Text == own); l.Window.Close();
        File.Delete(Path.Combine(root, "store", "feed.json")); l = Open(app); l.UseFolder(other); Check("no internet, then another folder: Try again", Until(l, () => Now(l).StartsWith("Try again | Terminus could not be reached"))); l.UseFolder(own + "2"); Check("and once more", Until(l, () => Now(l).StartsWith("Try again | Terminus could not be reached"))); l.UseFolder(own); Until(l, () => Now(l).StartsWith("Play")); l.Window.Close();
        Check("which folder it takes", Game.Inside(@"Q:\") == @"Q:\Terminus" && Game.Inside(@"Q:\Games") == @"Q:\Games\Terminus" && Game.Inside(@"Q:\terminus") == @"Q:\terminus" && Game.Inside(own) == own);
        say("http://127.0.0.1:1", key); l = Open(app); Check("update server down, game there: can play", Until(l, () => Now(l).StartsWith("Play | The update server does not answer. You can still play."))); l.Window.Close();
    }

    static void Copying()
    {
        Put(share, @"Data\patch-W.mpq", "W three"); Settle(Sha("W three"), null); Update(folderAt);
        using (File.Open(Path.Combine(game, @"Data\patch-W.mpq"), FileMode.Open, FileAccess.Read, FileShare.Read)) { Put(share, @"Data\patch-W.mpq", "W four"); Settle(Sha("W four"), null); Check("game open: stops with an error", Error(() => Update(folderAt)) != null); }
        Update(folderAt); Check("and goes on afterwards", Read(@"Data\patch-W.mpq") == "W four");
        using (File.Open(Path.Combine(share, @"Data\half.mpq"), FileMode.Create, FileAccess.Write, FileShare.Read)) { Thread.Sleep(25000); Check("a file still being copied is not offered", !Feed.Text(folderAt + "/list").Contains("half.mpq")); }
        foreach (string p in new[] { "nope", "..%2f..%2fbin/Terminus.exe", "Data%5c..%5c..%5cx" }) Check("not in the folder: " + p, (Error(() => Feed.Text(folderAt + "/" + p)) ?? "").StartsWith("WebException"));

    }

    static void Bad()
    {
        string store = Path.Combine(root, "store"); var items = new Dictionary<string, byte[]>(); game = Path.Combine(root, "game2");
        Action<string, bool> make = (kind, more) => { if (!more) items.Clear(); var b = new byte[600000]; rnd.NextBytes(b); File.WriteAllBytes(Path.Combine(store, kind + ".mpq"), b); items["Data/" + kind + ".mpq"] = b; var l = new List<object>(); foreach (var k in items) l.Add(new { path = k.Key, size = k.Value.Length, sha256 = Feed.Hash(new MemoryStream(k.Value)) }); File.WriteAllText(Path.Combine(store, "list.json"), new JavaScriptSerializer().Serialize(new { files = l })); File.WriteAllText(Path.Combine(store, "list.sig"), Sign(File.ReadAllBytes(Path.Combine(store, "list.json")))); };
        foreach (string k in new[] { "plain", "cut", "busy", "dirty", "norange" }) { make(k, false); string e = Error(() => Update(badAt)); Check(k + ": arrives whole " + e, e == null && New(badAt).Missing().Count == 0 && Directory.GetFiles(Path.Combine(game, "Data"), "*.part").Length == 0); }
        foreach (string k in new[] { "rot", "gone" }) { make("good" + k, false); make(k, true); Put(game, "Data\\" + k + ".mpq", "mine"); string e = Error(() => Update(badAt)); Check(k + ": refused, no game file touched (" + e + ")", e != null && Read("Data\\" + k + ".mpq") == "mine" && Read("Data\\good" + k + ".mpq") == null); }
        { make("resume", false); var i2 = New(badAt); var need = i2.Missing(); var half = new byte[400000]; Array.Copy(items["Data/resume.mpq"], half, half.Length); File.WriteAllBytes(Path.Combine(game, "Data", "resume.mpq." + need[0].sha256.Substring(0, 8) + ".part"), half); Check("resume counts what is there", i2.ToFetch(need) == 200000); long first = -1; i2.Progress = (d, all) => { if (first < 0) first = d; }; i2.Install(need); Check("resume goes on where it stopped", first > 400000 && New(badAt).Missing().Count == 0); }

    }

    static void Rest(string[] a)
    {
        string list = Path.Combine(root, "store", "list.json"), sig = Path.Combine(root, "store", "list.sig"), good = File.ReadAllText(sig), text = File.ReadAllText(list), mine = key; Func<bool> refused = () => (Error(() => New(badAt)) ?? "").Contains("not signed");
        Check("signed list accepted", !refused()); File.WriteAllText(list, text.Replace("Data/", "Date/")); Check("changed list refused", refused()); File.WriteAllText(list, text);
        File.WriteAllText(sig, ""); Check("list without signature refused", refused()); File.WriteAllText(sig, "rubbish"); Check("rubbish signature refused", refused()); File.WriteAllText(sig, good);
        using (var other = new System.Security.Cryptography.RSACryptoServiceProvider(2048)) { other.PersistKeyInCsp = false; key = other.ToXmlString(false); Check("signature of another key refused", refused()); } key = ""; Check("no key: refused", refused()); key = mine;
        foreach (string p in new[] { "../x.mpq", "Data/../../x.mpq", "Data/..", "C:/x.mpq", "Data\\x.mpq", "/x", null }) Check("outside the game refused " + p, !Feed.Inside(p));
        foreach (string p in new[] { "Wow.exe", "d3d9.dll", "WTF/Config.wtf", "Data/Luxvelum/fogdata.bin", "Data/a..b.mpq", ".hidden" }) Check("allowed " + p, Feed.Inside(p));
        foreach (string bg in new[] { "http://example.com", "", "ftp://127.0.0.1", "http://127.0.0.1.evil.com" }) Check("address refused '" + bg + "'", (Error(() => New(bg)) ?? "").StartsWith("InvalidData"));
        {   // where the game goes
            string c = Path.Combine(root, "c"), d = Path.Combine(root, "d"); Directory.CreateDirectory(c); Directory.CreateDirectory(d);
            Func<long, long, string> home = (x, y) => Game.Home(new[] { new KeyValuePair<string, long>(c, x), new KeyValuePair<string, long>(d, y) });
            Check("Windows drive first", home(Game.Room, Game.Room * 9) == c + @"\Games\Terminus"); Check("no room there: the emptiest", home(5, 9) == d + @"\Games\Terminus" && home(9, 5) == c + @"\Games\Terminus"); Check("no drive at all", Game.Home(new KeyValuePair<string, long>[0]) == @"C:\Games\Terminus");
            Directory.CreateDirectory(d + @"\Games\Terminus"); Check("an existing Terminus folder wins", home(Game.Room, 1) == d + @"\Games\Terminus");
        }
        {   // online means the game answers, not that the port is open
            Func<byte[], bool, byte[], bool> online = (says, hangUp, hello) =>
            {
                var t = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); t.Start(); var open = new List<System.Net.Sockets.TcpClient>();
                var th = new Thread(() => { try { while (true) { var c = t.AcceptTcpClient(); open.Add(c); if (hello != null) { var b = new byte[hello.Length]; if (c.GetStream().Read(b, 0, b.Length) != b.Length) continue; } if (says != null) c.GetStream().Write(says, 0, says.Length); if (hangUp) c.Close(); } } catch (Exception) { } }) { IsBackground = true }; th.Start();
                bool r = Game.Online("127.0.0.1", ((System.Net.IPEndPoint)t.LocalEndpoint).Port, hello); t.Stop(); return r;
            };
            Check("world that speaks: online", online(new byte[] { 0, 42 }, false, null)); Check("login that answers: online", online(new byte[] { 0, 0, 4 }, false, Game.Hello));
            Check("open port that hangs up: offline", !online(null, true, null) && !online(null, true, Game.Hello)); Check("open port that says nothing: offline", !online(null, false, null)); Check("closed port: offline", !Game.Online("127.0.0.1", 9, null));
        }
        Check("launcher.json is readable", Feed.Parse(File.ReadAllText(a[3])).updates != "");
    }
}
