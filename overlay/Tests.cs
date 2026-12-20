using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;

static class Tests
{
    static void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
    [STAThread] static int Main(string[] args)
    {
        try {
            string profile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-profile");
            Environment.SetEnvironmentVariable("DF_OVERLAY_PROFILE_DIR", profile);
            Assembly asm = Assembly.LoadFrom(args[0]);
            Check(asm.GetName().Version.ToString(3) == args[1], "Assembly version");
            Type book = asm.GetType("DFOverlay.Handbook", true);
            IList entries = (IList)book.GetMethod("Load").Invoke(null, new object[] {"", ""});
            var field = asm.GetType("DFOverlay.Entry").GetField("Id");
            var ids = entries.Cast<object>().Select(e => (string)field.GetValue(e)).ToList();
            Check(ids.Count >= 34 && ids.Distinct().Count() == ids.Count, "Invalid sections");
            foreach (var id in new[] {"staff","uniform","routes","tencodes","df-callsigns"})
                Check(ids.Contains(id), "Missing " + id);
            var results = (IEnumerable)book.GetMethod("Search").Invoke(null, new object[] {entries,"Тен коды"});
            Check((string)field.GetValue(results.Cast<object>().First()) == "tencodes", "Search ranking");
            var parse = asm.GetType("DFOverlay.RegistryFeed").GetMethod("Parse", BindingFlags.Static | BindingFlags.NonPublic);
            string csv = "СТАТИК,ИМЯ,ПОЗЫВНОЙ\r\n";
            Check(((string)parse.Invoke(null, new object[] {csv + "123,A&B,test"})).Contains("A&amp;B"), "CSV escape");
            try { parse.Invoke(null, new object[] {csv}); throw new Exception("Empty feed accepted"); }
            catch (TargetInvocationException e) { if (!(e.InnerException is InvalidDataException)) throw; }
            var prefs = asm.GetType("DFOverlay.Preferences");
            Check((string)prefs.GetField("Folder").GetValue(null) == profile, "Profile isolation");
            var p = prefs.GetMethod("Load").Invoke(null, null);
            prefs.GetField("Weight").SetValue(p, 80);
            prefs.GetField("Pinned").SetValue(p, false);
            prefs.GetMethod("Save").Invoke(p, null);
            p = prefs.GetMethod("Load").Invoke(null, null);
            object key = prefs.GetField("Binding").GetValue(p);
            Check((int)prefs.GetField("Weight").GetValue(p) == 80 && !(bool)prefs.GetField("Pinned").GetValue(p)
                && (int)key.GetType().GetField("VirtualKey").GetValue(key) == 116, "Preferences");
            Console.WriteLine("OK: {0} entries, search, CSV and settings", entries.Count);
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
