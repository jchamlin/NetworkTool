using System.Text;
using NetworkTool;
using System.Runtime.InteropServices;
using System.Diagnostics;

sealed class Fake : IStore
{
    public Inventory Data = new();
    public int Reads;
    public Inventory Read() { Reads++; return Data; }
    public Item Add(Kind k, string name)
    {
        var key = new Key(k, Guid.NewGuid());
        return Data.Items[key] = new Item(key, name) { HasAlias = true, Category = 1 };
    }
    public void Update(Item old, Change change) { old.Name = change.Name; }
    public string Delete(Item x) { Data.Items.Remove(x.Key); return ""; }
}
static class Test
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowText(IntPtr h, string text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message);
    }
    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetColorMode(SystemColorMode.System);
        Control.CheckForIllegalCrossThreadCalls = true;
        int result = 1;
        void Run(object? sender, EventArgs e)
        {
            Application.Idle -= Run;
            try { result = Execute(args); } finally { Application.ExitThread(); }
        }
        Application.Idle += Run;
        Application.Run();
        return result;
    }
    static int Execute(string[] args)
    {
        // Generate the README preview entirely from fictional records.
        if (args.Contains("--preview"))
        {
            var demo = new Fake();
            var lan = demo.Add(Kind.Network, "Studio LAN");
            lan.Description = "Office network";
            lan.NlmListed = true;
            lan.Created = new DateTime(2026, 3, 5, 9, 15, 0);
            lan.Last = new DateTime(2026, 12, 12, 10, 32, 0);
            lan.Type = "Ethernet";
            lan.Signatures.Add(new Signature("Example", "02-00-00-00-00-01", "studio.example", "Network 2"));
            var wired = demo.Add(Kind.Adapter, "Ethernet 10G");
            var wifi = demo.Add(Kind.Adapter, "Wi-Fi");
            var usb = demo.Add(Kind.Adapter, "USB Ethernet");
            wifi.Type = "Wi-Fi";
            foreach (var item in new[] { wired, wifi, usb })
            {
                item.ShellListed = true;
                item.Installed = true;
            }
            demo.Data.Link(lan.Key.Id, wired.Key.Id, null, true);
            demo.Data.Link(lan.Key.Id, wifi.Key.Id, lan.Last.Value.AddHours(-2));
            demo.Data.Link(lan.Key.Id, usb.Key.Id, lan.Last.Value.AddDays(-3));
            demo.Data.Link(demo.Add(Kind.Network, "Guest Wi-Fi").Key.Id, wifi.Key.Id, lan.Created);
            demo.Data.Link(demo.Add(Kind.Network, "Workshop").Key.Id, usb.Key.Id, lan.Created);
            demo.Add(Kind.Network, "Phone hotspot");
            foreach (var item in demo.Data.Items.Values) WindowsStore.Describe(item, true);
            using var view = new Browser(demo);
            foreach (var bar in view.Controls.OfType<ToolStrip>())
                foreach (var label in bar.Items.OfType<ToolStripLabel>()) label.Text = "DESKTOP";
            view.Show();
            WaitFor(() => view.Tree.Nodes.Count != 0 && view.Tree.Enabled);
            view.Tree.ExpandAll();
            Capture(view, "sample-view");
            view.Close();
            return 0;
        }
        if (args.Contains("--inspect"))
        {
            // The integration test only reads live data. The form receives an in-memory copy.
            try
            {
                var data = new WindowsStore().Read();
                Console.WriteLine("Live network inventory:");
                Console.WriteLine(string.Join("\n", data.Warnings));
                foreach (var x in data.Sorted())
                {
                    Console.WriteLine($"{x.Name} | {x.Status} | {x.Visibility} | properties {x.HasProperties} | {x.Sources.Count} sources | {x.Last} | {x.Hidden}");
                    if (!x.Adapter) foreach (var row in data.Related(x)) Console.WriteLine("  " + row.Target.Name + " " + row.Use.When);
                }
                var memory = new Fake { Data = data };
                using var view = new Browser(memory);
                view.Show();
                WaitFor(() => view.Tree.Nodes.Count != 0);
                Assert(view.Tree.Nodes.Count > 0 && data.LiveKnown, "Loaded live data");
                Assert(data.Warnings.Count == 0, "No data source warnings");
                if (args.Contains("--images"))
                {
                    Capture(view, "network");
                    view.Tree.SelectedNode = view.Tree.Nodes[0].Nodes[0].Nodes[0];
                    Capture(view, "adapter");
                    view.Switch(1); Capture(view, "registry");
                    var hidden = view.Tree.Nodes[0].Nodes[0].Nodes.Cast<TreeNode>().FirstOrDefault(t => data.Items[(Key)t.Tag!].Visibility == "Hidden");
                    if (hidden != null) { view.Tree.SelectedNode = hidden; Capture(view, "hidden"); }
                }
                view.Close();
                return 0;
            }
            catch (Exception e) { Console.WriteLine(e); return 1; }
        }
        try
        {
            var f = new Fake(); var n = f.Add(Kind.Network, "Office LAN");
            var a = f.Add(Kind.Adapter, "Ethernet 10G");
            var w = f.Add(Kind.Adapter, "Wi-Fi");
            a.Hardware = "Realtek PCIe 10GbE Family Controller"; a.Device = "PCI\\SAMPLE"; a.ShellListed = true;
            w.Flags = 9; w.Hardware = "Microsoft Wi-Fi Direct Virtual Adapter";
            n.Signatures.Add(new("Example", "01-02-03-04-05-06", "office.example", "Network 4"));
            n.Sources.Add(new("Profile", "Profile path", [("ProfileName", "Office LAN")]));
            n.Last = DateTime.Now; n.Created = DateTime.Now.AddYears(-1);
            var date = DateTime.Now.AddDays(-1);
            f.Data.Link(n.Key.Id, w.Key.Id, date);
            f.Data.Link(n.Key.Id, w.Key.Id, date.AddDays(-1));
            f.Data.Link(n.Key.Id, Guid.NewGuid(), date);
            f.Data.Link(n.Key.Id, a.Key.Id, null, true);
            foreach (var item in f.Data.Items.Values) WindowsStore.Describe(item, true);
            Assert(f.Data.Links.Count == 2 && f.Data.Latest(w) == date, "Most recent matching pair and orphan handling");
            Assert(f.Data.Related(n).Count() == 2 && f.Data.Related(a).Single().Target == n, "Two-way navigation data");
            Assert(a.HasProperties && w.Visibility == "Hidden" && w.Why.Contains("NCF_HIDDEN"), "Driver hidden flags and native Properties availability");
            Assert(WindowsStore.DeletePaths(n).Count == 2 && WindowsStore.DeletePaths(n)[1].EndsWith(n.Key.GuidText), "Only matching signatures and selected profile in delete plan");
            Assert(WindowsStore.Date(new byte[16]) == null, "Invalid registry timestamp");
            using var wifi = new MemoryStream(Encoding.UTF8.GetBytes("<WLANProfile><name>Office</name><SSIDConfig><SSID><name>Test</name></SSID><nonBroadcast>true</nonBroadcast></SSIDConfig><MSM/></WLANProfile>"));
            Assert(WindowsStore.WifiHeader(wifi) == ("Office", "Test", true), "Wireless broadcast setting");
            bool invalid = false;
            try { Inventory.Validate(a, "Wi-Fi", f.Data); } catch (ArgumentException) { invalid = true; }
            Assert(invalid, "Duplicate name rejected");
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.Unicode, true))
            {
                writer.Write(0x67655250); writer.Write(1);
                writer.Write(Encoding.Unicode.GetBytes("[SOFTWARE\\Policies\\Microsoft\\Windows NT\\CurrentVersion\\NetworkList\0;Test\0;"));
                writer.Write(4); writer.Write((ushort)';'); writer.Write(4); writer.Write((ushort)';'); writer.Write(123); writer.Write((ushort)']');
            }
            stream.Position = 0;
            Assert(WindowsStore.ParsePolicy(stream, "test").Single().Values.Single().Value == "123", "Local policy record parsing");
            using var ui = new Browser(f);
            ui.Show(); WaitFor(() => ui.Tree.Nodes.Count != 0);
            Assert(ui.Tree.Nodes[0].Nodes.Count == 2 && ui.Links.Items.Count == 2, "Network tree & associations");
            ui.Switch(1); Assert(ui.Details.Items[0].SubItems[1].Text == n.Name, "Registry section");
            ui.Switch(2); Assert(ui.Details.Items[0].Text == "Result", "Empty local policy section");
            ui.Switch(3); Assert(ui.Details.Items[0].Text == "Result", "Empty group policy section");
            ui.Switch(0);
            var rect = ui.Links.Items[0].Bounds;
            typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(ui.Links, [new MouseEventArgs(MouseButtons.Left, 1, rect.Left + 10, rect.Top + 4, 0)]);
            Assert(ui.Links.Items.Count == 1 && ui.Links.Items[0].Text == n.Name, "Adapter to profile");
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var key = typeof(Browser).GetMethod("ProcessCmdKey", flags)!;
            void Press(Keys code) => key.Invoke(ui, [new Message(), code]);
            Press(Keys.Alt | Keys.Left);
            Assert(ui.Tree.SelectedNode!.Text == n.Name, "Back navigation");
            Press(Keys.F2); Application.DoEvents();
            Assert(ui.Tree.SelectedNode.IsEditing, "F2 starts in-place rename");
            var box = SendMessage(ui.Tree.Handle, 0x110f, IntPtr.Zero, IntPtr.Zero);
            Assert(box != IntPtr.Zero && SetWindowText(box, "New LAN"), "Explorer label editor accepted a name");
            ui.Tree.SelectedNode.EndEdit(false);
            WaitFor(() => ui.Tree.Enabled && ui.Tree.SelectedNode?.Text == "New LAN");
            Console.WriteLine($"Selected {ui.Tree.SelectedNode?.Text} / Stored {n.Name} / Reads {f.Reads}");
            Assert(n.Name == "New LAN" && ui.Tree.SelectedNode?.Text == n.Name, "In-memory rename");
            int before = f.Reads; Press(Keys.F5); WaitFor(() => f.Reads > before && ui.Tree.Enabled);
            Assert(ui.Tree.SelectedNode!.Text == "New LAN", "F5 reread and retained selection");
            void ConfirmDelete(bool accept)
            {
                bool responded = false;
                using var timer = new System.Windows.Forms.Timer { Interval = 65 };
                timer.Tick += (_, _) =>
                {
                    var h = FindWindow("#32770", "Delete network “New LAN”?");
                    if (h == IntPtr.Zero) return;
                    GetWindowThreadProcessId(h, out int pid);
                    if (pid != Environment.ProcessId) return;
                    timer.Stop(); responded = true;
                    SendMessage(h, 0x111, (IntPtr)(accept ? 6 : 7), IntPtr.Zero);
                };
                timer.Start(); Press(Keys.Delete);
                Assert(responded, "Delete requested confirmation");
            }
            ConfirmDelete(false);
            Assert(f.Data.Items.ContainsKey(n.Key), "No preserves the selected item");
            ConfirmDelete(true); WaitFor(() => ui.Tree.Enabled && !f.Data.Items.ContainsKey(n.Key));
            Assert(ui.Tree.Nodes[0].Nodes[1].Nodes.Count == 0, "In-memory profile removal");
            ui.Close();
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
    static void WaitFor(Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(20); if (sw.Elapsed.TotalSeconds > 15) throw new TimeoutException(); } while (!done());
    }
    static void Capture(Browser form, string name)
    {
        Application.DoEvents(); form.Refresh(); Application.DoEvents();
        using var img = new Bitmap(form.Width, form.Height); form.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size));
        img.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"));
    }
}
