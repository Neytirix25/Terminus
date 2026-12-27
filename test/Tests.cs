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
    static void Settle(string has, string hasNot) { for (int n = 0; n < 60; n++) { Thread.Sleep(1000); string l = null; try { l = Feed.Text(folderAt + "/list"); } catch (Exception) { } if (l != null && l.Contains(has) && (hasNot == null || !l.Contains(hasNot))) return; } Check("the folder program notices " + has, false); }
    static string Sha(string text) { return Feed.Hash(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))); }

    static string Sign(byte[] b) { using (var k = new System.Security.Cryptography.RSACryptoServiceProvider()) { k.PersistKeyInCsp = false; k.FromXmlString(File.ReadAllText(AppDomain.CurrentDomain.BaseDirectory + "key.xml")); return Convert.ToBase64String(k.SignData(b, "SHA256")); } }

    [STAThread] public static int Main(string[] a)
    {
        key = Feed.Parse(File.ReadAllText(a[3])).key; root = a[0]; badAt = "http://127.0.0.1:" + a[1]; folderAt = "http://127.0.0.1:" + a[2]; share = Path.Combine(root, "share"); game = Path.Combine(root, "game"); Directory.CreateDirectory(Path.Combine(game, "Data"));
        if (a[4] == "undo") Undo(); else if (a[4] == "copying") Copying(); else { Bad(); Rest(a); }
        Console.WriteLine(bad == 0 ? a[4] + ": ALL PASSED" : a[4] + ": " + bad + " FAILED"); return bad;
    }

    // ---- the real folder program
    static void Undo()
    {
        string odd = @"Interface\AddOns\My Addon!\caf" + (char)0xE9 + " #1 & 100%+.lua";
        Put(share, @"Data\patch-W.mpq", "W one"); Put(share, @"Data\patch-9.mpq", "server nine"); Put(share, odd, "odd"); Put(share, @"Data\empty.txt", ""); Put(share, "Wow.exe", "program"); Put(share, @"Data\tool.exe", "program"); Put(share, "d3d9.dll", "library"); Put(share, @"WTF\x.ini", "settings"); Put(game, "Wow.exe", "own program"); Put(share, "notes.txt", "First notes");
        Put(game, @"Data\patch-9.mpq", "the player's nine");
        Settle("patch-W", null); var i = Update(folderAt);
        Check("new files arrive", Read(@"Data\patch-W.mpq") == "W one" && Read(@"Data\empty.txt") == "" && Read(odd) == "odd"); Check("patch notes", i.Notes == "First notes");
        Check("every kind of file arrives, anywhere", Read("Wow.exe") == "program" && Read(@"Data\tool.exe") == "program" && Read("d3d9.dll") == "library" && Read(@"WTF\x.ini") == "settings" && Read(@"Terminus-backup\original\Wow.exe") == "own program"); Check("nothing missing after", New(folderAt).Missing().Count == 0);
        Check("the player's own file is kept", Read(@"Terminus-backup\original\Data\patch-9.mpq") == "the player's nine" && Read(@"Data\patch-9.mpq") == "server nine");
        i = New(folderAt); Check("can undo", i.CanUndo && !i.Undone); i.Undo(); Check("undo: everything as before", Read("Wow.exe") == "own program" && Read("d3d9.dll") == null && Read(@"Data\patch-9.mpq") == "the player's nine" && Read(@"Data\patch-W.mpq") == null && Read(odd) == null);
        i = New(folderAt); Check("undone stays undone", i.Undone && !i.CanUndo); i.Again(); i = Update(folderAt); Check("update again", !i.Undone && Read(@"Data\patch-W.mpq") == "W one" && Read(@"Data\patch-9.mpq") == "server nine");

        Put(share, @"Data\patch-W.mpq", "W two!"); File.Delete(Path.Combine(share, @"Data\patch-9.mpq")); File.Delete(Path.Combine(share, odd)); Put(share, @"Interface\AddOns\New\New.toc", "toc");
        Settle("New.toc", "patch-9"); i = Update(folderAt);
        Check("changed, new and removed files", Read(@"Data\patch-W.mpq") == "W two!" && Read(@"Interface\AddOns\New\New.toc") == "toc" && Read(odd) == null); Check("a removed file gives the player's own back", Read(@"Data\patch-9.mpq") == "the player's nine");
        New(folderAt).Undo(); Check("undo goes back one update", Read(@"Data\patch-W.mpq") == "W one" && Read(@"Data\patch-9.mpq") == "server nine" && Read(odd) == "odd" && Read(@"Interface\AddOns\New\New.toc") == null);
        Put(share, @"Data\patch-W.mpq", "W three"); Settle(Sha("W three"), null); i = New(folderAt); Check("a newer update arrives after an undo", !i.Undone); i.Install(i.Missing());
        Check("newest files", Read(@"Data\patch-W.mpq") == "W three" && Read(@"Interface\AddOns\New\New.toc") == "toc" && Read(@"Data\patch-9.mpq") == "the player's nine" && Read(odd) == null);
        Put(game, @"Data\patch-W.mpq", "damaged"); i = Update(folderAt); Check("a changed file is repaired", Read(@"Data\patch-W.mpq") == "W three"); New(folderAt).Undo(); Check("undo after a repair is still the update before", Read(@"Data\patch-W.mpq") == "W one"); New(folderAt).Again(); Update(folderAt);
        Put(game, @"Data\patch-X.mpq", ""); string x = New(folderAt).Extras(); Check("other patches are named", x.Contains("patch-X") && !x.Contains("patch-W"));
    }

    static void Copying()
    {
        Put(share, @"Data\patch-W.mpq", "W three"); Settle(Sha("W three"), null); Update(folderAt);
        using (File.Open(Path.Combine(game, @"Data\patch-W.mpq"), FileMode.Open, FileAccess.Read, FileShare.Read)) { Put(share, @"Data\patch-W.mpq", "W four"); Settle(Sha("W four"), null); Check("game open: stops with an error", Error(() => Update(folderAt)) != null); }
        Update(folderAt); Check("and goes on afterwards", Read(@"Data\patch-W.mpq") == "W four"); New(folderAt).Undo(); Check("undo still works after that", Read(@"Data\patch-W.mpq") == "W three");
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
        {   // finding the game: a small made-up drive with a copy of the real Wow.exe
            string disk = Path.Combine(root, "disk"), real = Environment.GetEnvironmentVariable("TERMINUS_WOW"); Action<string> put = d => { Put(Path.Combine(disk, d), @"Data\enUS\locale-enUS.MPQ", ""); File.Copy(real, Path.Combine(disk, d, "Wow.exe")); };
            if (!string.IsNullOrEmpty(real) && File.Exists(real))
            {
                put("Games\\Old Stuff\\Wrath"); put("Windows\\Wow"); var one = Finder.Games(new[] { null, Path.Combine(disk, "missing"), disk, disk }, 30); Check("finds the one real game", one.Count == 1 && one[0].EndsWith("Old Stuff\\Wrath"));
                put("HD"); Put(Path.Combine(disk, "HD"), @"Terminus-backup\files.txt", ""); put("Another"); var three = Finder.Games(new[] { disk }, 30); Check("a game with Terminus in it wins", three.Count == 3 && Finder.Best(three).EndsWith("HD"));
            }
            else Console.WriteLine("skipped finding the game: TERMINUS_WOW does not name a 3.3.5a Wow.exe");
        }
        Check("launcher.json is readable", Feed.Parse(File.ReadAllText(a[3])).updates != "");
    }
}
