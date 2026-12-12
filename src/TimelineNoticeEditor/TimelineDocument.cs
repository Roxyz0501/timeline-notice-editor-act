using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace TimelineNoticeEditor
{
    // Change only the selected start-tag attributes. Comments, scripts, whitespace and
    // unrelated attributes remain byte-for-byte equivalent in the original encoding.
    internal sealed class TimelineDocument
    {
        internal readonly SafeTextFile File;
        internal readonly List<Notice> Notices = new List<Notice>();
        private readonly Dictionary<string, double> defaults = new Dictionary<string, double>(StringComparer.Ordinal);
        // Bound retained list text even if a large parent attribute is referenced by many rows.
        private int labelCharactersLeft = 1024 * 1024;
        internal bool TryCacheLabel(int length)
        {
            if (length > 512 || length > labelCharactersLeft) return false;
            labelCharactersLeft -= length;
            return true;
        }
        private int dirtyCount;
        internal bool Dirty => dirtyCount != 0;
        internal void DirtyChanged(bool dirty) { dirtyCount += dirty ? 1 : -1; }

        internal TimelineDocument(string path, string backupDirectory = null)
        {
            File = new SafeTextFile(path, backupDirectory);
            var xml = Parse(File.Text);
            if (!string.IsNullOrWhiteSpace(xml.Declaration?.Encoding) && Encoding.GetEncoding(xml.Declaration.Encoding).CodePage != File.CodePage)
                throw new InvalidDataException("EncodingUnsupported");
            if (xml.Root?.Name.LocalName != "timeline") throw new InvalidDataException("InvalidTimeline");
            foreach (var d in xml.Root.Elements("default"))
            {
                var key = (string)d.Attribute("target-attr");
                if (key != null && string.Equals((string)d.Attribute("target-element"), "ImageNotice", StringComparison.OrdinalIgnoreCase))
                    defaults[key] = Notice.Number((string)d.Attribute("value"), double.NaN);
            }
            // Descendants are in source order. Keep only the current line offset, even for long scripts.
            int line = 1, offset = 0;
            foreach (var e in xml.Descendants().Where(e => e.Name.LocalName == "i-notice"))
            {
                var info = (IXmlLineInfo)e;
                while (line < info.LineNumber)
                {
                    char c = File.Text[offset++];
                    if (c == '\r' && offset < File.Text.Length && File.Text[offset] == '\n') offset++;
                    if (c == '\r' || c == '\n') line++;
                }
                var start = offset + info.LinePosition - 2;
                var end = start; char quote = '\0';
                for (; end < File.Text.Length; end++)
                {
                    var c = File.Text[end];
                    if (quote != '\0') { if (c == quote) quote = '\0'; }
                    else if (c == '\'' || c == '"') quote = c;
                    else if (c == '>') break;
                }
                if (start < 0 || File.Text[start] != '<' || end == File.Text.Length) throw new InvalidDataException("InvalidTimeline");
                Notices.Add(new Notice(this, e, start, end - start + 1, info.LineNumber, Notices.Count + 1));
            }
        }
        internal static XmlReader Reader(string text) => XmlReader.Create(new StringReader(text),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32 * 1024 * 1024 });
        internal static XDocument Parse(string text)
        {
            using (var reader = Reader(text))
                return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        }
        internal string Render()
        {
            if (!Dirty) return File.Text;
            var output = new StringBuilder(File.Text.Length);
            int cursor = 0;
            foreach (var n in Notices)
            {
                if (!n.Dirty) continue;
                output.Append(File.Text, cursor, n.Start - cursor);
                var tag = File.Text.Substring(n.Start, n.Length);
                foreach (var pair in n.Changes)
                {
                    tag = ReplaceAttribute(tag, pair.Key, pair.Value);
                }
                output.Append(tag);
                cursor = n.Start + n.Length;
            }
            return output.Append(File.Text, cursor, File.Text.Length - cursor).ToString();
        }
        internal string Save(string backupDirectory = null) => File.Save(Render(), backupDirectory: backupDirectory);
        private static readonly Regex AttributePattern = new Regex(@"\G\s+(?<name>[^\s=/>]+)\s*=\s*(?<q>['""])(?<value>.*?)\k<q>", RegexOptions.Singleline);
        private static string ReplaceAttribute(string tag, string name, string value)
        {
            int position = 1; while (position < tag.Length && !char.IsWhiteSpace(tag[position]) && tag[position] != '/' && tag[position] != '>') position++;
            while (position < tag.Length)
            {
                var match = AttributePattern.Match(tag, position); if (!match.Success) break;
                if (match.Groups["name"].Value == name) { var part = match.Groups["value"]; return tag.Remove(part.Index, part.Length).Insert(part.Index, value); }
                position = match.Index + match.Length;
            }
            int insert = tag.Length - (tag.EndsWith("/>", StringComparison.Ordinal) ? 2 : 1);
            return tag.Insert(insert, " " + name + "=\"" + value + "\"");
        }
        internal double Default(Notice n, string attribute, double fallback)
        {
            double value;
            return defaults.TryGetValue(attribute, out value) && !double.IsNaN(value) ? value : fallback;
        }
    }

    internal sealed class Notice
    {
        internal readonly XElement Element;
        internal readonly int Start, Length, Line, Id;
        private readonly TimelineDocument document;
        private Dictionary<string, string> changes;
        private string label;
        internal bool Dirty => changes != null;
        internal IReadOnlyDictionary<string, string> Changes => changes;
        internal Notice(TimelineDocument document, XElement e, int start, int length, int line, int id)
        {
            this.document = document; Element = e; Start = start; Length = length; Line = line; Id = id;
        }
        internal bool IsImage => Element.Name.LocalName == "i-notice";
        internal string Get(string key)
        {
            string value;
            return changes != null && changes.TryGetValue(key, out value) ? value : GetOriginal(key);
        }
        internal void Reset()
        {
            if (!Dirty) return;
            changes = null;
            document.DirtyChanged(false);
        }
        internal void Set(string key, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || Math.Abs(value) > 100000 || (key == "scale" && (value <= 0 || value > 20))) throw new ArgumentOutOfRangeException(key);
            if (!IsImage || (key != "left" && key != "top" && key != "scale")) throw new InvalidOperationException("InvalidAttribute");
            var formatted = value.ToString("0.###", CultureInfo.InvariantCulture);
            if (GetOriginal(key) == formatted)
            {
                if (changes != null && changes.Remove(key) && changes.Count == 0) Reset();
                return;
            }
            if (!Dirty)
            {
                changes = new Dictionary<string, string>();
                document.DirtyChanged(true);
            }
            changes[key] = formatted;
        }
        private string GetOriginal(string key) => (string)Element.Attribute(key) ?? "";
        internal string Section => (string)Element.Ancestors("s").FirstOrDefault()?.Attribute("name") ?? "";
        internal string Context => (string)Element.Parent?.Attribute("text") ?? (string)Element.Parent?.Attribute("notice") ?? (string)Element.Parent?.Attribute("sync") ?? "";
        internal string Time => (string)Element.Parent?.Attribute("time") ?? "";
        internal static double Number(string value, double fallback) { double n; return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : fallback; }
        public override string ToString()
        {
            var text = label;
            if (text == null)
            {
                text = "L" + Line + "  " + Section + "  " + Time + "  " + Element.Name.LocalName + "  " + Context + "  " + Get("image");
                if (document.TryCacheLabel(text.Length)) label = text;
            }
            return Dirty ? "* " + text : text;
        }
    }

    internal sealed class SafeTextFile
    {
        private const int MaxBytes = 32 * 1024 * 1024;
        internal readonly string PathName;
        internal readonly string Text;
        private readonly byte[] original;
        private readonly Encoding encoding;
        internal int CodePage => encoding.CodePage;
        private readonly bool bom;
        private readonly string backupDirectory;
        internal SafeTextFile(string path, string backupDirectory)
        {
            this.backupDirectory = backupDirectory;
            PathName = Path.GetFullPath(path);
            using (var stream = System.IO.File.OpenRead(PathName))
            {
                if (stream.Length > MaxBytes) throw new InvalidDataException("FileTooLarge");
                original = new byte[stream.Length];
                for (int offset = 0; offset < original.Length;)
                {
                    int read = stream.Read(original, offset, original.Length - offset);
                    if (read == 0) throw new EndOfStreamException();
                    offset += read;
                }
            }
            using (var reader = new StreamReader(new MemoryStream(original), new UTF8Encoding(false, true), true)) { Text = reader.ReadToEnd(); encoding = reader.CurrentEncoding; }
            var preamble = encoding.GetPreamble(); bom = preamble.Length > 0 && original.Take(preamble.Length).SequenceEqual(preamble);
        }
        private static bool Matches(Stream stream, byte[] expected, byte[] buffer)
        {
            if (stream.Length != expected.Length) return false;
            stream.Position = 0;
            for (int offset = 0; offset < expected.Length;)
            {
                int read = stream.Read(buffer, 0, Math.Min(buffer.Length, expected.Length - offset));
                if (read == 0) return false;
                for (int i = 0; i < read; i++)
                    if (buffer[i] != expected[offset + i]) return false;
                offset += read;
            }
            return true;
        }
        private string WriteBackup(string directoryOverride, byte[] buffer)
        {
            var root = directoryOverride ?? backupDirectory;
            if (string.IsNullOrWhiteSpace(root)) throw new IOException("BackupUnavailable");
            string id;
            using (var sha = System.Security.Cryptography.SHA256.Create()) id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(PathName.ToUpperInvariant()))).Replace("-", "").Substring(0, 20);
            var directory = Path.Combine(Path.GetFullPath(root), Path.GetFileName(PathName) + "-" + id);
            Directory.CreateDirectory(directory);
            var sourcePath = Path.Combine(directory, "source-path.txt");
            var pathBytes = Encoding.UTF8.GetBytes(PathName);
            bool samePath = false;
            if (System.IO.File.Exists(sourcePath))
                using (var stream = System.IO.File.OpenRead(sourcePath))
                    samePath = Matches(stream, pathBytes, buffer);
            if (!samePath) System.IO.File.WriteAllBytes(sourcePath, pathBytes);
            var path = Path.Combine(directory, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".bak");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(original, 0, original.Length); stream.Flush(true); }
            using (var stream = System.IO.File.OpenRead(path))
                if (!Matches(stream, original, buffer)) throw new IOException("BackupUnavailable");
            return path;
        }
        internal string Save(string text, Action<FileStream, byte[]> writer = null, string backupDirectory = null)
        {
            // Validate the whole result before any write, without building another editable DOM.
            using (var reader = TimelineDocument.Reader(text)) while (reader.Read()) { }
            var preamble = bom ? encoding.GetPreamble() : Array.Empty<byte>();
            int length = preamble.Length + encoding.GetByteCount(text);
            if (length > MaxBytes) throw new InvalidDataException("FileTooLarge");
            var bytes = new byte[length];
            preamble.CopyTo(bytes, 0);
            encoding.GetBytes(text, 0, text.Length, bytes, preamble.Length);
            var buffer = new byte[Math.Min(256 * 1024, Math.Max(original.Length, bytes.Length))];
            // No sidecar files are ever created in the timeline folder. A durable,
            // verified backup is required before touching the exclusively locked file.
            using (var target = new FileStream(PathName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (!Matches(target, original, buffer)) throw new IOException("ExternalChange");
                var backup = WriteBackup(backupDirectory, buffer);
                try
                {
                    target.Position = 0;
                    if (writer == null) target.Write(bytes, 0, bytes.Length); else writer(target, bytes);
                    target.SetLength(bytes.Length); target.Flush(true);
                    if (!Matches(target, bytes, buffer)) throw new IOException("SaveFailed");
                }
                catch { target.Position = 0; target.Write(original, 0, original.Length); target.SetLength(original.Length); target.Flush(true); throw; }
                return backup;
            }
        }
    }
}
