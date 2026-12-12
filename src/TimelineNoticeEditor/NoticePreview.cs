using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace TimelineNoticeEditor
{
    internal sealed class ImageResolver
    {
        private readonly string timeline, extra;
        internal ImageResolver(string timelinePath, string extraFolder) { timeline = Path.GetDirectoryName(timelinePath); extra = extraFolder; }
        internal string Resolve(string reference, bool icon) => Resolve(reference, icon, CancellationToken.None);
        internal string Resolve(string reference, bool icon, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(reference)) return null;
            Uri uri;
            if (Uri.TryCreate(reference, UriKind.Absolute, out uri) && !uri.IsFile) return null;
            if (reference.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            if (Path.IsPathRooted(reference)) return System.IO.File.Exists(reference) ? Path.GetFullPath(reference) : null;
            var resource = new DirectoryInfo(timeline);
            while (resource != null && !Directory.Exists(Path.Combine(resource.FullName, "images")) && !Directory.Exists(Path.Combine(resource.FullName, "icon")))
            {
                token.ThrowIfCancellationRequested();
                resource = resource.Parent;
            }
            var roots = new List<string> { timeline };
            if (resource != null) roots.Add(Path.Combine(resource.FullName, icon ? "icon" : "images"));
            if (!string.IsNullOrWhiteSpace(extra)) roots.Add(extra);
            foreach (var root in roots.Where(Directory.Exists))
            {
                token.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(Path.Combine(root, reference));
                if (System.IO.File.Exists(path)) return path;
                if (Path.GetFileName(reference) != reference) continue;
                // Hojoring resources can be nested (for example Action icons/16_Dancer).
                // Limit the directory query to the basename; still check actual names
                // for Win32 short-name matches. Never interpret input as a wildcard.
                var pattern = reference.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    reference.EndsWith(".", StringComparison.Ordinal) || reference.TrimEnd() != reference ? "*" : reference;
                var matches = Find(root, reference, pattern, token).Take(2).ToArray();
                if (matches.Length > 1) throw new InvalidDataException("AmbiguousImage");
                if (matches.Length == 1) return matches[0];
            }
            return null;
        }
        private static IEnumerable<string> Find(string root, string filename, string pattern, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(root, pattern))
            {
                token.ThrowIfCancellationRequested();
                if (string.Equals(Path.GetFileName(file), filename, StringComparison.OrdinalIgnoreCase)) yield return file;
            }
            foreach (var child in Directory.EnumerateDirectories(root))
            {
                token.ThrowIfCancellationRequested();
                if ((System.IO.File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var file in Find(child, filename, pattern, token)) yield return file;
            }
        }
        internal async Task<Tuple<BitmapSource, string>> LoadAsync(string reference, bool icon, bool allowRemote, CancellationToken token, long maxDecodedBytes = 256L * 1024 * 1024)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                try { return await LoadCoreAsync(reference, icon, allowRemote, deadline.Token, maxDecodedBytes).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException("FileProblem"); }
            }
        }

        private async Task<Tuple<BitmapSource, string>> LoadCoreAsync(string reference, bool icon, bool allowRemote, CancellationToken token, long maxDecodedBytes)
        {
            Uri uri;
            if (Uri.TryCreate(reference, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
            {
                if (!allowRemote) throw new InvalidOperationException("RemoteConsent");
                if (uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) throw new InvalidDataException("HttpsOnly");
                using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) })
                using (var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400) throw new InvalidDataException("HttpsOnly");
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > 20 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[81920]; int n;
                        while ((n = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0) { output.Write(buffer, 0, n); if (output.Length > 20 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge"); }
                        return Tuple.Create(Decode(output.GetBuffer(), maxDecodedBytes, (int)output.Length), reference);
                    }
                }
            }
            return await Task.Run(() =>
            {
                var path = Resolve(reference, icon, token);
                token.ThrowIfCancellationRequested();
                if (path == null) return Tuple.Create<BitmapSource, string>(null, reference);
                byte[] data;
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > 20 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
                    data = new byte[stream.Length];
                    for (int offset = 0; offset < data.Length;)
                    {
                        token.ThrowIfCancellationRequested();
                        var read = stream.Read(data, offset, Math.Min(data.Length - offset, 256 * 1024));
                        if (read == 0) throw new EndOfStreamException();
                        offset += read;
                    }
                }
                token.ThrowIfCancellationRequested();
                return Tuple.Create(Decode(data, maxDecodedBytes), path);
            }, token).ConfigureAwait(false);
        }
        private static BitmapSource Decode(byte[] data, long maxDecodedBytes, int length = -1)
        {
            if (length < 0) length = data.Length;
            // Inspect metadata before requesting a fully cached raster.
            using (var header = new MemoryStream(data, 0, length, false))
            {
                var info = BitmapDecoder.Create(header, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None).Frames[0];
                if ((long)info.PixelWidth * info.PixelHeight > 32 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
                if (PreviewBudget.Bytes(info) * 2 > maxDecodedBytes) throw new InvalidDataException("PreviewBudgetFull");
            }
            using (var stream = new MemoryStream(data, 0, length, false))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                if ((long)frame.PixelWidth * frame.PixelHeight > 32 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
                if (PreviewBudget.Bytes(frame) * 2 > maxDecodedBytes) throw new InvalidDataException("PreviewBudgetFull");
                // Detach from the decoder and its encoded stream; account for both
                // the decoded frame and this copy until the load is consumed.
                var result = new WriteableBitmap(frame); result.Freeze(); return result;
            }
        }
    }

    internal static class NoticePreview
    {
        internal static long RenderBytes(BitmapSource image, double scale)
        {
            var width = Math.Ceiling((image?.PixelWidth ?? 280) * scale + 6);
            var height = Math.Ceiling((image?.PixelHeight ?? 80) * scale + 6);
            if (double.IsNaN(scale) || scale <= 0 || width > 8000 || height > 8000 || width * height > 32 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
            return checked((long)width * (long)height * 4);
        }
        internal static BitmapSource Render(BitmapSource image, double scale, string missing)
        {
            RenderBytes(image, scale);
            var visual = new DrawingVisual();
            double width = image?.PixelWidth ?? 280, height = image?.PixelHeight ?? 80;
            {
                width = width * scale + 6; height = height * scale + 6;
                if (width > 8000 || height > 8000 || width * height > 32 * 1024 * 1024) throw new InvalidDataException("ImageTooLarge");
                using (var dc = visual.RenderOpen())
                {
                    if (image != null) dc.DrawImage(image, new Rect(3, 3, width - 6, height - 6));
                    else { dc.DrawRectangle(Brushes.DimGray, null, new Rect(0, 0, width, height)); dc.DrawText(new FormattedText(missing, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Yu Gothic UI"), 14, Brushes.White, 1), new Point(8, 8)); }
                }
            }
            var result = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width)), Math.Max(1, (int)Math.Ceiling(height)), 96, 96, PixelFormats.Pbgra32);
            result.Render(visual); result.Freeze(); return result;
        }
        private static Brush ColorBrush(string text, Color fallback) { try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(text)); } catch { return new SolidColorBrush(fallback); } }
    }
}
