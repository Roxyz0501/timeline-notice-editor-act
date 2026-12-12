using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using TimelineNoticeEditor;

internal static partial class Program
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong Reads, Writes, Other, ReadBytes, WrittenBytes, OtherBytes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

    // Optional, synthetic measurements. Never time sample creation or impose a CI timing threshold.
    private static void MeasureTimeline()
    {
        var folder = Path.Combine(artifacts, "resources", "timeline");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Combine(artifacts, "resources", "images"));
        var xml = new StringBuilder("<timeline>\r\n<default target-element='ImageNotice' target-attr='left' value='43'/>\r\n");
        for (int i = 0; i < 2000; ++i)
            xml.Append("<a time='").Append(i).Append("' text='Phase ").Append(i)
                .Append(" 通知'><i-notice image='sample.png' left='1' top='2' scale='1'/></a>\r\n");
        var text = xml.Append("</timeline>").ToString();
        var file = Path.Combine(folder, "bench.xml");
        File.WriteAllText(file, text);
        using (var image = new Bitmap(512, 256)) image.Save(Path.Combine(folder, "sample.png"), System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine("Synthetic XML bytes=" + new FileInfo(file).Length + " notices=2000");
        Measure("open x10", () => {
            for (int i = 0; i < 10; i++) Check(Document(file).Notices.Count == 2000, "load");
        });
        var doc = Document(file);
        for (int i = 0; i < 2000; i += 20) doc.Notices[i].Set("left", -34);
        Measure("render 100 edits", () => Check(doc.Render().Length == text.Length + 200, "length"));
        Measure("save 100 edits", () => doc.Save(), () => File.WriteAllText(file, text));
        File.WriteAllText(file, text);
        using (var editor = new EditorControl(new PluginSettings { Language = "ja", TimelineFolder = folder }))
        {
            Check(editor.Open(file), "open editor"); DrainPreviews(editor);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var filter = (TextBox)typeof(EditorControl).GetField("filter", flags).GetValue(editor);
            var list = (CheckedListBox)typeof(EditorControl).GetField("notices", flags).GetValue(editor);
            var x = (NumericUpDown)typeof(EditorControl).GetField("left", flags).GetValue(editor);
            var copies = editor.CanvasCopies;
            Measure("filter x20", () => {
                for (int i = 0; i < 10; ++i) { filter.Text = "phase 0"; filter.Text = ""; }
                Check(list.SelectedIndex == 0 && list.Items.Count == 2000, "filter");
            });
            Console.WriteLine("canvas copies per 20 filters=" + (editor.CanvasCopies - copies) / 6);
            list.SelectedIndex = 1999; DrainPreviews(editor);
            Measure("move last x500", () => { for (int i = 0; i < 500; i++) x.Value = i; });
        }
        for (int i = 0; i < 12; i++)
        {
            var sub = Directory.CreateDirectory(Path.Combine(folder, i.ToString())).FullName;
            for (int j = 0; j < 60; j++) File.WriteAllText(Path.Combine(sub, j + ".png"), "");
        }
        var resolver = new ImageResolver(file, "");
        Measure("missing image x20", () => {
            for (int i = 0; i < 20; i++) Check(resolver.Resolve("absent.png", false) == null, "missing");
        });
    }

    private static void Measure(string name, Action action, Action setup = null)
    {
        setup?.Invoke(); action();
        using (var process = Process.GetCurrentProcess())
        {
            var stopwatch = new Stopwatch();
            for (int run = 0; run < 5; ++run)
            {
                setup?.Invoke();
                IoCounters start, end;
                var cpu = process.TotalProcessorTime;
                if (!GetProcessIoCounters(process.Handle, out start)) throw new InvalidOperationException();
                var allocation = GC.GetAllocatedBytesForCurrentThread();
                stopwatch.Restart(); action(); stopwatch.Stop();
                allocation = GC.GetAllocatedBytesForCurrentThread() - allocation;
                if (!GetProcessIoCounters(process.Handle, out end)) throw new InvalidOperationException();
                Console.WriteLine("{0} | ms={1:F3} cpu={2:F3} alloc={3} read={4}/{5} write={6}/{7}", name,
                    stopwatch.Elapsed.TotalMilliseconds, (process.TotalProcessorTime - cpu).TotalMilliseconds,
                    allocation, end.Reads - start.Reads, end.ReadBytes - start.ReadBytes,
                    end.Writes - start.Writes, end.WrittenBytes - start.WrittenBytes);
            }
        }
    }
}
