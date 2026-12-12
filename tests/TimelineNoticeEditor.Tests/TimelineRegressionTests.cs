using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TimelineNoticeEditor;

internal static partial class Program
{
    private static void TimelineRegression()
    {
        const string xml = "<?xml version='1.0' encoding='utf-16'?>\r\n<timeline xmlns:p='urn:local'>\r" +
            "<default target-element='imagenotice' target-attr='left' value='20'/>" +
            "<default target-element='ImageNotice' target-attr='left' value='bad'/>" +
            "<default target-element='ImageNotice' target-attr='top' value='23'/>" +
            "<default target-element='ImageNotice' target-attr='Top' value='99'/>\n" +
            "<s name='日本語'><default target-element='ImageNotice' target-attr='top' value='99'/>" +
            "<a text='🕐'><i-notice note='a > b' left = \"12\" top='2'></i-notice><p:i-notice/>" +
            "<!-- <i-notice/> --><![CDATA[<i-notice/>]]>\r\n<v-notice left='12'/><i-notice\r scale='1'/></a></s></timeline>";
        var path = Write("mixed/edits.xml", xml, Encoding.Unicode);
        var bytes = File.ReadAllBytes(path);
        var doc = Document(path);
        var first = doc.Notices[0]; var last = doc.Notices[2];
        Check(doc.Notices.Count == 3 && first.Line == 4 && last.Line == 5, "mixed line endings and same-line notices");
        Check(doc.Default(first, "left", -5) == -5 && doc.Default(first, "top", -5) == 23, "last direct default wins, including invalid values, with exact attribute case");
        var label = first.ToString();
        first.Set("left", 7); first.Set("top", 8); last.Set("scale", 1.5);
        first.Set("left", 12);
        Check(doc.Dirty && first.ToString() == "* " + label, "partial revert keeps row dirty");
        first.Set("top", 2);
        Check(doc.Dirty && first.ToString() == label, "clean row with another edit pending");
        last.Reset(); last.Reset();
        Check(!doc.Dirty && doc.Render() == xml, "reset and repeat reset restore original text");
        last.Set("scale", 0.75); doc.Notices[1].Set("left", -42); first.Set("left", 820.125);
        var expected = xml.Replace("left = \"12\"", "left = \"820.125\"").Replace("<p:i-notice/>", "<p:i-notice left=\"-42\"/>").Replace("scale='1'", "scale='0.75'");
        Check(doc.Render() == expected, "non-source edit order, mixed namespace, quoted angle, paired tag, and CDATA");
        var backup = doc.Save();
        Check(File.ReadAllBytes(backup).SequenceEqual(bytes) && File.ReadAllBytes(path).SequenceEqual(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(expected))), "exact UTF-16 saved bytes and original backup");
        var metadata = Path.Combine(Path.GetDirectoryName(backup), "source-path.txt");
        File.SetLastWriteTimeUtc(metadata, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var timestamp = File.GetLastWriteTimeUtc(metadata);
        doc = Document(path); doc.Notices[1].Set("top", 7);
        var nextBackup = doc.Save();
        Check(nextBackup != backup && File.ReadAllText(nextBackup) == expected && File.GetLastWriteTimeUtc(metadata) == timestamp, "each save creates a distinct backup without rewriting identical path metadata");
        Throws(() => Document(Write("mismatch.xml", "<?xml version='1.0' encoding='utf-16'?><timeline/>")), "mismatched declared encoding rejected");
        TimelineWriteConflicts();
        TimelineFiltering();
    }

    private static void TimelineWriteConflicts()
    {
        string text = "<timeline><!--" + new string('a', 300000) + "--><i-notice left='1'/></timeline>";
        var path = Write("conflict/input.xml", text);
        var first = Document(path); var second = Document(path);
        first.Notices[0].Set("left", 123); second.Notices[0].Set("left", 456);
        var external = text.Replace("left='1'", "left='9'");
        File.WriteAllText(path, external);
        Throws(() => first.Save(), "same-length conflict after first comparison chunk");
        Check(File.ReadAllText(path) == external, "external tail retained");
        File.WriteAllText(path, text);
        Throws(() => first.File.Save("<timeline>"), "invalid result blocked before writing");
        Throws(() => first.File.Save("<!DOCTYPE timeline><timeline/>"), "DTD blocked on save");
        Throws(() => first.File.Save(first.Render(), (stream, bytes) => {
            stream.Write(bytes, 0, bytes.Length);
            stream.Position = bytes.Length - 2;
            stream.WriteByte(0);
        }), "verification catches last-chunk corruption");
        Check(File.ReadAllText(path) == text, "corruption rolls back to original bytes");
        using (var entered = new ManualResetEventSlim())
        using (var proceed = new ManualResetEventSlim())
        {
            var writing = Task.Run(() => first.File.Save(first.Render(), (stream, bytes) => {
                entered.Set();
                if (!proceed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                stream.Write(bytes, 0, bytes.Length);
            }));
            try
            {
                Check(entered.Wait(TimeSpan.FromSeconds(10)), "first writer holds the file lock");
                Throws(() => second.Save(), "concurrent writer denied");
            }
            finally { proceed.Set(); writing.GetAwaiter().GetResult(); }
            Throws(() => second.Save(), "stale writer still denied after lock released");
            Check(File.ReadAllText(path) == first.Render() && Directory.GetFiles(Path.GetDirectoryName(path)).Length == 1, "only first writer commits, no sidecars");
        }
    }

    private static void TimelineFiltering()
    {
        var path = Write("filters/timeline/input.xml", "<timeline><a text='Alpha'><i-notice image='one.png'/></a><a text='Beta'><i-notice image='two.png'/></a></timeline>");
        var root = Path.GetDirectoryName(path);
        var images = Directory.CreateDirectory(Path.Combine(artifacts, "filters", "images")).FullName;
        using (var bitmap = new System.Drawing.Bitmap(48, 24))
            bitmap.Save(Path.Combine(images, "one.png"), System.Drawing.Imaging.ImageFormat.Png);
        var nested = Path.GetFullPath(Write("filters/timeline/a/ONE.png", "one"));
        var duplicate = Write("filters/timeline/b/one.png", "duplicate");
        var resolver = new ImageResolver(path, "");
        Throws(() => resolver.Resolve("one.png", false), "ambiguous nested name rejected");
        File.Delete(duplicate);
        Check(resolver.Resolve("one.png", false) == nested, "case-insensitive nested lookup wins over sibling root");
        File.Delete(nested);
        Check(resolver.Resolve("one.png", false) == Path.Combine(images, "one.png"), "next lookup sees removal and falls through to sibling images");
        Throws(() => resolver.Resolve("one.png", false, new CancellationToken(true)), "cancelled local search stops");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using (var editor = new EditorControl(new PluginSettings { Language = "en", TimelineFolder = root }))
        {
            Check(editor.Open(path), "filter fixture opens");
            DrainPreviews(editor);
            var list = (CheckedListBox)typeof(EditorControl).GetField("notices", flags).GetValue(editor);
            var filter = (TextBox)typeof(EditorControl).GetField("filter", flags).GetValue(editor);
            var x = (NumericUpDown)typeof(EditorControl).GetField("left", flags).GetValue(editor);
            var selected = list.SelectedItem;
            int copies = editor.CanvasCopies, renders = editor.RenderCount, loads = editor.LoadCount;
            x.Value = 23;
            filter.Text = "* "; filter.Text = "ALPHA"; filter.Text = "";
            Check(list.SelectedItem == selected && editor.CanvasCopies == copies && editor.RenderCount == renders && editor.LoadCount == loads, "unchanged selection reuses loaded raster and canvas");
            filter.Text = "not present";
            Check(list.SelectedItem == null && !x.Enabled, "empty filter result clears selection");
            filter.Text = "Beta"; DrainPreviews(editor);
            Check(((Notice)list.SelectedItem).Context == "Beta" && editor.CanvasCopies > copies, "changed selection replaces canvas");
            filter.Text = "Alpha"; DrainPreviews(editor);
            Check(list.SelectedItem == selected && x.Value == 23, "selection returning to filtered edit sees unsaved values");
        }
        using (var editor = new EditorControl(new PluginSettings { Language = "en", TimelineFolder = root }))
        {
            editor.Open(path);
            editor.Dispose();
            Check(!editor.WorkPending && editor.PreviewBytes == 0, "shutdown drains a pending image selection");
        }
    }
}
