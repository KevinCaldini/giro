using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using WinPdf = Windows.Data.Pdf;
using WinImg = Windows.Graphics.Imaging;
using WinStorage = Windows.Storage;
using WinStreams = Windows.Storage.Streams;

namespace Giro
{
    public sealed class FriendlyException : Exception { public FriendlyException(string m) : base(m) { } }

    public static partial class Converter
    {
        static readonly CultureInfo BR = new CultureInfo("pt-BR");

        // ================= entrada =================
        public static Task<List<string>> Run(List<string> files, Target t, IProgress<string> progress)
        {
            var tcs = new TaskCompletionSource<List<string>>();
            var th = new Thread(() =>
            {
                try
                {
                    var outs = new List<string>();
                    if (t.Id == "merge") outs.Add(Merge(files, progress));
                    else if (t.Id == "zip") outs.Add(ZipFiles(files, progress));
                    else
                        for (int i = 0; i < files.Count; i++)
                        {
                            if (files.Count > 1) progress.Report($"Arquivo {i + 1} de {files.Count}");
                            outs.AddRange(ConvertOne(files[i], t, progress));
                        }
                    tcs.SetResult(outs);
                }
                catch (Exception ex) { tcs.SetException(ex); }
            }) { IsBackground = true, Name = "Giro conversão" };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            return tcs.Task;
        }

        public static string FriendlyError(Exception ex)
        {
            while (ex is AggregateException a && a.InnerException != null) ex = a.InnerException;
            if (ex is FriendlyException) return ex.Message;
            if (ex is IOException && ex.Message.Contains("being used", StringComparison.OrdinalIgnoreCase)) return "O arquivo está aberto em outro programa. Feche e tente de novo.";
            if (ex is UnauthorizedAccessException) return "Sem permissão para salvar nessa pasta.";
            if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase)) return "Esse PDF tem senha. Tire a senha e tente de novo.";
            if (ex is COMException) return "O Office não conseguiu abrir esse arquivo.";
            return "Erro: " + ex.Message;
        }

        static List<string> ConvertOne(string file, Target t, IProgress<string> progress)
        {
            var cat = Formats.CategoryOf(file);
            var ext = Formats.NormExt(file);
            bool img = t.Id is "png" or "jpg" or "bmp" or "gif" or "tiff";
            switch (t.Id)
            {
                case "compress": return new() { Compress(file, progress) };
                case "clean": return new() { CleanImage(file) };
                case "enhance": return new() { Enhance(file, progress) };
                case "srt": return new() { Transcribe(file, true, progress) };
                case "txt" when cat is Category.Video or Category.Audio: return new() { Transcribe(file, false, progress) };
            }
            switch (cat)
            {
                case Category.Pdf:
                    if (img) return PdfToImages(file, t, progress);
                    if (t.Id == "docx") return new() { PdfToDocx(file, progress) };
                    if (t.Id == "xlsx") return new() { PdfToXlsx(file, progress) };
                    if (t.Id == "txt") return new() { WriteText(OutPath(file, "txt"), PdfText(file, progress)) };
                    if (t.Id == "html") return new() { WriteHtml(OutPath(file, "html"), Path.GetFileNameWithoutExtension(file), PdfText(file, progress)) };
                    break;
                case Category.Image:
                    if (img) return new() { ImageToImage(file, t) };
                    if (t.Id == "ico") return new() { ImageToIco(file) };
                    if (t.Id == "pdf") { var o = OutPath(file, "pdf"); File.WriteAllBytes(o, ImagesPdf(new[] { file })); return new() { o }; }
                    if (t.Id == "txt") { progress.Report("Lendo o texto da imagem"); return new() { WriteText(OutPath(file, "txt"), OcrFile(file)) }; }
                    if (t.Id == "docx") { progress.Report("Lendo o texto da imagem"); return new() { WriteDocx(OutPath(file, "docx"), TextParagraphs(OcrFile(file))) }; }
                    break;
                case Category.Word:
                    if (t.Id == "txt" && ext == "docx" && !Office.Word) return new() { WriteText(OutPath(file, "txt"), DocxText(file)) };
                    if (img) return ViaPdf(file, t, progress, f => OfficeWord(file, f, "pdf"));
                    return new() { OfficeWord(file, OutPath(file, t.Ext), t.Id) };
                case Category.Excel:
                    if (ext == "csv" && t.Id == "xlsx") return new() { CsvToXlsx(file) };
                    if (ext == "xlsx" && (t.Id == "csv" || t.Id == "txt") && !Office.Excel) return XlsxToCsv(file, t.Id == "txt");
                    if (img) return ViaPdf(file, t, progress, f => OfficeExcel(file, f, "pdf"));
                    return new() { OfficeExcel(file, OutPath(file, t.Ext), t.Id) };
                case Category.Slides:
                    if (t.Id is "png" or "jpg") return OfficePptImages(file, t, progress);
                    if (img) return ViaPdf(file, t, progress, f => OfficePpt(file, f, "pdf"));
                    return new() { OfficePpt(file, OutPath(file, t.Ext), t.Id) };
                case Category.Video:
                case Category.Audio:
                    return new() { Transcode(file, t, progress) };
                case Category.Text:
                    if (ext == "html")
                    {
                        if (t.Id == "txt") return new() { WriteText(OutPath(file, "txt"), HtmlToText(File.ReadAllText(file))) };
                        if (img) return ViaPdf(file, t, progress, f => OfficeWord(file, f, "pdf"));
                        return new() { OfficeWord(file, OutPath(file, t.Ext), t.Id) };
                    }
                    var text = ReadTextFile(file);
                    if (t.Id == "pdf") { var o = OutPath(file, "pdf"); File.WriteAllBytes(o, TextPdf(text)); return new() { o }; }
                    if (t.Id == "docx") return new() { WriteDocx(OutPath(file, "docx"), TextParagraphs(text)) };
                    if (t.Id == "html") return new() { WriteHtml(OutPath(file, "html"), Path.GetFileNameWithoutExtension(file), text) };
                    if (t.Id == "txt") return new() { WriteText(OutPath(file, "txt"), text) };
                    if (img)
                    {
                        var tmp = TempFile("pdf");
                        File.WriteAllBytes(tmp, TextPdf(text));
                        try { return PdfToImages(tmp, t, progress, baseName: file); } finally { TryDelete(tmp); }
                    }
                    break;
            }
            throw new FriendlyException("Essa conversão não está disponível para esse arquivo.");
        }

        // ================= caminhos =================
        static string OutPath(string src, string ext)
        {
            var dir = Path.GetDirectoryName(src);
            var name = Path.GetFileNameWithoutExtension(src);
            var p = Path.Combine(dir, name + "." + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, $"{name} ({i}).{ext}");
            return p;
        }

        static string OutFolder(string src, string suffix)
        {
            var dir = Path.GetDirectoryName(src);
            var name = Path.GetFileNameWithoutExtension(src);
            var p = Path.Combine(dir, $"{name} ({suffix})");
            for (int i = 2; Directory.Exists(p) || File.Exists(p); i++) p = Path.Combine(dir, $"{name} ({suffix} {i})");
            Directory.CreateDirectory(p);
            return p;
        }

        static string TempFile(string ext) => Path.Combine(Path.GetTempPath(), "giro-" + Guid.NewGuid().ToString("N") + "." + ext);
        static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); else if (Directory.Exists(p)) Directory.Delete(p, true); } catch { } }

        static List<string> ViaPdf(string file, Target t, IProgress<string> progress, Action<string> makePdf)
        {
            var tmp = TempFile("pdf");
            progress.Report("Gerando as páginas");
            makePdf(tmp);
            try { return PdfToImages(tmp, t, progress, baseName: file); } finally { TryDelete(tmp); }
        }

        // ================= vídeo e áudio (Media Foundation do próprio Windows, sem baixar nada) =================
        static string Transcode(string file, Target t, IProgress<string> progress)
        {
            progress.Report("Preparando");
            var src = Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)));
            var outPath = OutPath(file, t.Ext);
            var folder = Wait(Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(outPath)));
            var dst = Wait(folder.CreateFileAsync(Path.GetFileName(outPath), Windows.Storage.CreationCollisionOption.FailIfExists));
            bool ok = false;
            try
            {
                var tr = new Windows.Media.Transcoding.MediaTranscoder { HardwareAccelerationEnabled = true };
                Windows.Media.Transcoding.PrepareTranscodeResult prep = null;
                foreach (var profile in Profiles(t.Id))
                {
                    prep = Wait(tr.PrepareFileTranscodeAsync(src, dst, profile));
                    if (prep.CanTranscode) break;
                }
                if (prep == null || !prep.CanTranscode)
                {
                    var reason = prep?.FailureReason ?? Windows.Media.Transcoding.TranscodeFailureReason.Unknown;
                    if (reason == Windows.Media.Transcoding.TranscodeFailureReason.CodecNotFound)
                        throw new FriendlyException(Path.GetExtension(file).ToLowerInvariant() == ".webm"
                            ? "O Windows não tem o leitor de WEBM. Instale \"Extensões de Vídeo VP9\" na Microsoft Store (grátis)."
                            : "O Windows não tem o codec desse vídeo. Na Microsoft Store, instale \"Extensões de Vídeo HEVC\" ou \"VP9\".");
                    throw new FriendlyException("O Windows não conseguiu ler esse arquivo de mídia.");
                }
                var p = new Progress<double>(v => progress.Report($"{Math.Clamp((int)v, 0, 100)}%"));
                prep.TranscodeAsync().AsTask(p).GetAwaiter().GetResult();
                ok = true;
                return outPath;
            }
            finally
            {
                if (!ok) { try { Wait(dst.DeleteAsync()); } catch { } }
            }
        }

        static IEnumerable<Windows.Media.MediaProperties.MediaEncodingProfile> Profiles(string id)
        {
            var Q = Windows.Media.MediaProperties.VideoEncodingQuality.Auto;
            var A = Windows.Media.MediaProperties.AudioEncodingQuality.High;
            switch (id)
            {
                case "mp4":
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Q);
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.HD1080p);
                    break;
                case "wmv":
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateWmv(Q);
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateWmv(Windows.Media.MediaProperties.VideoEncodingQuality.HD1080p);
                    break;
                case "avi":
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateAvi(Q);
                    yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateAvi(Windows.Media.MediaProperties.VideoEncodingQuality.HD1080p);
                    break;
                case "mp3": yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp3(A); break;
                case "m4a": yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(A); break;
                case "wav": yield return Windows.Media.MediaProperties.MediaEncodingProfile.CreateWav(A); break;
            }
        }

        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op) => op.AsTask().GetAwaiter().GetResult();
        static void Wait(Windows.Foundation.IAsyncAction op) => op.AsTask().GetAwaiter().GetResult();

        // ================= PDF: páginas e imagens =================
        public static int PdfPageCount(string path)
        {
            try { using var d = PdfDocument.Open(path); return d.NumberOfPages; } catch { return 0; }
        }

        static WinPdf.PdfDocument LoadWinPdf(string path)
        {
            try
            {
                var sf = Wait(WinStorage.StorageFile.GetFileFromPathAsync(path));
                return Wait(WinPdf.PdfDocument.LoadFromFileAsync(sf));
            }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x8007052B) || ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
            { throw new FriendlyException("Esse PDF tem senha. Tire a senha e tente de novo."); }
        }

        /// <summary>Renderiza uma página do PDF (fundo branco) como imagem WPF.</summary>
        static BitmapSource RenderPage(WinPdf.PdfDocument doc, uint index, double scale)
        {
            using var page = doc.GetPage(index);
            using var stream = new WinStreams.InMemoryRandomAccessStream();
            var opts = new WinPdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, Math.Min(8000, page.Size.Width * scale)) };
            Wait(page.RenderToStreamAsync(stream, opts));
            stream.Seek(0);
            using var net = stream.AsStreamForRead();
            var ms = new MemoryStream(); net.CopyTo(ms); ms.Position = 0;
            var frame = BitmapFrame.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }

        static List<string> PdfToImages(string file, Target t, IProgress<string> progress, string baseName = null)
        {
            baseName ??= file;
            var doc = LoadWinPdf(file);
            uint n = doc.PageCount;
            var outs = new List<string>();
            if (t.Id == "tiff")
            {
                var enc = new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw };
                for (uint i = 0; i < n; i++) { progress.Report($"Página {i + 1} de {n}"); enc.Frames.Add(BitmapFrame.Create(Flatten(RenderPage(doc, i, 2)))); }
                var o = OutPath(baseName, "tif");
                using (var fs = File.Create(o)) enc.Save(fs);
                return new() { o };
            }
            if (n == 1)
            {
                progress.Report("Página 1 de 1");
                var o = OutPath(baseName, t.Ext);
                SaveImage(RenderPage(doc, 0, 2), o, t.Id);
                return new() { o };
            }
            var folder = OutFolder(baseName, "páginas");
            var name = Path.GetFileNameWithoutExtension(baseName);
            int digits = n.ToString().Length;
            for (uint i = 0; i < n; i++)
            {
                progress.Report($"Página {i + 1} de {n}");
                var o = Path.Combine(folder, $"{name} - página {(i + 1).ToString().PadLeft(Math.Max(2, digits), '0')}.{t.Ext}");
                SaveImage(RenderPage(doc, i, 2), o, t.Id);
                outs.Add(o);
            }
            return outs;
        }

        // ================= PDF: texto =================
        sealed class Chunk { public string Text; public double Left, Right; }
        sealed class Line
        {
            public double Top, Bottom, Left, Right, Size; public bool Bold;
            public List<Chunk> Chunks = new();
            public string Text(string sep = "    ") => string.Join(sep, Chunks.Select(c => c.Text));
        }

        static List<Line> PageLines(Page page)
        {
            var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
            var lines = new List<(double baseY, double h, List<Word> words)>();
            foreach (var w in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
            {
                double h = Math.Max(1, w.BoundingBox.Height);
                var hit = lines.FindIndex(l => Math.Abs(l.baseY - w.BoundingBox.Bottom) < Math.Max(2, 0.45 * Math.Min(h, l.h)));
                if (hit >= 0) lines[hit].words.Add(w);
                else lines.Add((w.BoundingBox.Bottom, h, new List<Word> { w }));
            }
            var result = new List<Line>();
            foreach (var (baseY, _, ws) in lines.OrderByDescending(l => l.baseY))
            {
                ws.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
                var letters = ws.SelectMany(w => w.Letters).ToList();
                double size = letters.Count > 0 ? letters.Average(l => l.PointSize > 0 ? l.PointSize : l.GlyphRectangle.Height) : 10;
                if (size <= 0) size = 10;
                var line = new Line
                {
                    Top = ws.Max(w => w.BoundingBox.Top), Bottom = ws.Min(w => w.BoundingBox.Bottom),
                    Left = ws[0].BoundingBox.Left, Right = ws.Max(w => w.BoundingBox.Right), Size = size,
                    Bold = letters.Count > 0 && letters.Count(l => (l.FontName ?? "").Contains("Bold", StringComparison.OrdinalIgnoreCase)) > letters.Count / 2
                };
                double colGap = Math.Max(size * 1.6, 8);
                Chunk cur = null;
                foreach (var w in ws)
                {
                    if (cur != null && w.BoundingBox.Left - cur.Right < colGap) { cur.Text += " " + w.Text; cur.Right = w.BoundingBox.Right; }
                    else { cur = new Chunk { Text = w.Text, Left = w.BoundingBox.Left, Right = w.BoundingBox.Right }; line.Chunks.Add(cur); }
                }
                result.Add(line);
            }
            return result;
        }

        static string PdfText(string file, IProgress<string> progress)
        {
            var sb = new StringBuilder();
            int letters = 0;
            using (var doc = OpenPdfPig(file))
            {
                int n = doc.NumberOfPages;
                foreach (var page in doc.GetPages())
                {
                    progress.Report($"Página {page.Number} de {n}");
                    letters += page.Letters.Count;
                    double? prevBottom = null;
                    foreach (var l in PageLines(page))
                    {
                        if (prevBottom.HasValue && prevBottom.Value - l.Top > l.Size * 0.9) sb.AppendLine();
                        sb.AppendLine(l.Text());
                        prevBottom = l.Bottom;
                    }
                    if (page.Number < n) sb.AppendLine().AppendLine();
                }
            }
            if (letters == 0) return OcrPdf(file, progress); // PDF escaneado
            return sb.ToString();
        }

        static PdfDocument OpenPdfPig(string file)
        {
            try { return PdfDocument.Open(file); }
            catch (Exception ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
            { throw new FriendlyException("Esse PDF tem senha. Tire a senha e tente de novo."); }
        }

        sealed class Para { public string Text; public double Size; public bool Bold; public bool PageBreak; }

        static List<Para> PdfParagraphs(string file, IProgress<string> progress, out bool scanned)
        {
            var paras = new List<Para>();
            int letters = 0;
            using var doc = OpenPdfPig(file);
            int n = doc.NumberOfPages;
            foreach (var page in doc.GetPages())
            {
                progress.Report($"Página {page.Number} de {n}");
                letters += page.Letters.Count;
                if (page.Number > 1) paras.Add(new Para { PageBreak = true });
                var lines = PageLines(page);
                Para cur = null; Line prev = null;
                foreach (var l in lines)
                {
                    string text = l.Text("  ");
                    bool newPara = cur == null || prev == null
                        || prev.Bottom - l.Top > Math.Max(l.Size, prev.Size) * 0.75
                        || Math.Abs(l.Size - prev.Size) > prev.Size * 0.15
                        || l.Bold != prev.Bold
                        || l.Chunks.Count > 1 || prev.Chunks.Count > 1;
                    if (newPara)
                    {
                        cur = new Para { Text = text, Size = l.Size, Bold = l.Bold };
                        paras.Add(cur);
                    }
                    else
                    {
                        if (cur.Text.EndsWith("-") && text.Length > 0 && char.IsLower(text[0])) cur.Text = cur.Text[..^1] + text;
                        else cur.Text += " " + text;
                    }
                    prev = l;
                }
            }
            scanned = letters == 0;
            return paras;
        }

        static string PdfToDocx(string file, IProgress<string> progress)
        {
            var o = OutPath(file, "docx");
            if (Office.Word)
            {
                try { progress.Report("Abrindo no Word"); return OfficeWord(file, o, "docx"); }
                catch { TryDelete(o); }
            }
            var paras = PdfParagraphs(file, progress, out bool scanned);
            if (scanned) paras = TextParagraphs(OcrPdf(file, progress));
            return WriteDocx(o, paras);
        }

        static List<Para> TextParagraphs(string text)
        {
            var list = new List<Para>();
            foreach (var block in Regex.Split(text.Replace("\r\n", "\n"), "\n"))
                list.Add(new Para { Text = block, Size = 11 });
            return list;
        }

        static string WriteDocx(string path, List<Para> paras)
        {
            var body = paras.Where(p => !p.PageBreak && !string.IsNullOrWhiteSpace(p.Text)).Select(p => p.Size).DefaultIfEmpty(11).ToList();
            double bodySize = body.GroupBy(s => Math.Round(s)).OrderByDescending(g => g.Count()).First().Key;
            if (bodySize <= 0) bodySize = 11;
            using (var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
            {
                var main = doc.AddMainDocumentPart();
                var styles = main.AddNewPart<StyleDefinitionsPart>();
                styles.Styles = new W.Styles(new W.DocDefaults(
                    new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri" }, new W.FontSize { Val = "22" }, new W.Languages { Val = "pt-BR" })),
                    new W.ParagraphPropertiesDefault(new W.ParagraphPropertiesBaseStyle(new W.SpacingBetweenLines { After = "120", Line = "264", LineRule = W.LineSpacingRuleValues.Auto }))));
                var b = new W.Body();
                foreach (var p in paras)
                {
                    if (p.PageBreak) { b.Append(new W.Paragraph(new W.Run(new W.Break { Type = W.BreakValues.Page }))); continue; }
                    var rp = new W.RunProperties();
                    double scaled = Math.Clamp(Math.Round(p.Size / bodySize * 11 * 2) / 2, 7, 40);
                    bool heading = p.Size > bodySize * 1.2;
                    if (p.Bold || heading) rp.Append(new W.Bold());
                    rp.Append(new W.FontSize { Val = ((int)(scaled * 2)).ToString() });
                    var run = new W.Run(rp, new W.Text(Clean(p.Text)) { Space = SpaceProcessingModeValues.Preserve });
                    var para = new W.Paragraph(run);
                    if (heading) para.PrependChild(new W.ParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = "200", After = "120" }));
                    b.Append(para);
                }
                b.Append(new W.SectionProperties(new W.PageSize { Width = 11906, Height = 16838 }, new W.PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134, Header = 708, Footer = 708, Gutter = 0 }));
                main.Document = new W.Document(b);
                main.Document.Save();
            }
            return path;
        }

        static string Clean(string s) => new string((s ?? "").Where(c => c == '\t' || c >= 0x20 && c != 0xFFFE && c != 0xFFFF && !char.IsSurrogate(c) || char.IsSurrogate(c)).ToArray());

        // ---------- PDF -> Excel ----------
        static string PdfToXlsx(string file, IProgress<string> progress)
        {
            var sheets = new List<(string name, List<List<string>> rows)>();
            int letters = 0;
            using (var doc = OpenPdfPig(file))
            {
                int n = doc.NumberOfPages;
                foreach (var page in doc.GetPages())
                {
                    progress.Report($"Página {page.Number} de {n}");
                    letters += page.Letters.Count;
                    var lines = PageLines(page);
                    // colunas: posições de início dos blocos, agrupadas
                    var anchors = new List<double>();
                    foreach (var x in lines.SelectMany(l => l.Chunks).Select(c => c.Left).OrderBy(x => x))
                        if (anchors.Count == 0 || x - anchors[^1] > 12) anchors.Add(x);
                    var rows = new List<List<string>>();
                    foreach (var l in lines)
                    {
                        var row = new List<string>(new string[anchors.Count]);
                        foreach (var c in l.Chunks)
                        {
                            int col = 0;
                            for (int i = 0; i < anchors.Count; i++) if (anchors[i] <= c.Left + 6) col = i;
                            row[col] = row[col] == null ? c.Text : row[col] + " " + c.Text;
                        }
                        rows.Add(row);
                    }
                    // tira colunas sempre vazias
                    var used = Enumerable.Range(0, anchors.Count).Where(i => rows.Any(r => !string.IsNullOrEmpty(r[i]))).ToList();
                    rows = rows.Select(r => used.Select(i => r[i]).ToList()).ToList();
                    sheets.Add(($"Página {page.Number}", rows));
                }
            }
            if (letters == 0) throw new FriendlyException("Esse PDF é escaneado (só imagem), então não tem tabela para extrair. Tente converter para Texto.");
            var o = OutPath(file, "xlsx");
            WriteXlsx(o, sheets);
            return o;
        }

        static readonly Regex NumBR = new(@"^-?(R\$\s?)?\d{1,3}(\.\d{3})*(,\d+)?%?$|^-?(R\$\s?)?\d+(,\d+)?%?$", RegexOptions.Compiled);

        static bool TryNumber(string s, out double v)
        {
            v = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (!NumBR.IsMatch(s)) return false;
            bool pct = s.EndsWith("%");
            var t = s.Replace("R$", "").Replace(" ", "").TrimEnd('%').Replace(".", "").Replace(",", ".");
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            if (pct) v /= 100;
            if (s.Length > 1 && s[0] == '0' && !s.Contains(',') && s.Length > 1) return false; // códigos tipo 00123
            return true;
        }

        static void WriteXlsx(string path, List<(string name, List<List<string>> rows)> sheets)
        {
            using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new S.Workbook();
            var sheetList = wb.Workbook.AppendChild(new S.Sheets());
            uint id = 1;
            var names = new HashSet<string>();
            foreach (var (name, rows) in sheets)
            {
                var ws = wb.AddNewPart<WorksheetPart>();
                var data = new S.SheetData();
                int maxCols = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
                var widths = new double[maxCols];
                uint r = 1;
                foreach (var row in rows)
                {
                    var xr = new S.Row { RowIndex = r };
                    for (int c = 0; c < row.Count; c++)
                    {
                        var val = row[c];
                        if (string.IsNullOrEmpty(val)) continue;
                        var cell = new S.Cell { CellReference = ColName(c) + r };
                        if (TryNumber(val, out double d)) cell.CellValue = new S.CellValue(d.ToString(CultureInfo.InvariantCulture));
                        else { cell.DataType = S.CellValues.InlineString; cell.InlineString = new S.InlineString(new S.Text(Clean(val))); }
                        xr.Append(cell);
                        widths[c] = Math.Max(widths[c], Math.Min(60, val.Length + 2));
                    }
                    data.Append(xr);
                    r++;
                }
                var cols = new S.Columns();
                for (int c = 0; c < maxCols; c++) cols.Append(new S.Column { Min = (uint)c + 1, Max = (uint)c + 1, Width = Math.Max(8, widths[c]), CustomWidth = true });
                ws.Worksheet = maxCols > 0 ? new S.Worksheet(cols, data) : new S.Worksheet(data);
                var nm = SafeSheetName(name, names);
                sheetList.Append(new S.Sheet { Id = wb.GetIdOfPart(ws), SheetId = id++, Name = nm });
            }
            wb.Workbook.Save();
        }

        static string SafeSheetName(string n, HashSet<string> used)
        {
            n = Regex.Replace(n ?? "Planilha", @"[\[\]\*\?/\\:]", " ").Trim();
            if (n.Length == 0) n = "Planilha";
            if (n.Length > 31) n = n[..31];
            var b = n; int i = 2;
            while (!used.Add(n.ToLowerInvariant())) { var suf = $" ({i++})"; n = (b.Length + suf.Length > 31 ? b[..(31 - suf.Length)] : b) + suf; }
            return n;
        }

        static string ColName(int i) { var s = ""; i++; while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; } return s; }

        // ================= OCR (leitor de texto do próprio Windows) =================
        static Windows.Media.Ocr.OcrEngine Engine()
        {
            var e = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (e == null)
                foreach (var tag in new[] { "pt-BR", "pt-PT", "en-US" })
                {
                    var lang = new Windows.Globalization.Language(tag);
                    if (Windows.Media.Ocr.OcrEngine.IsLanguageSupported(lang)) { e = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(lang); if (e != null) break; }
                }
            if (e == null) throw new FriendlyException("O leitor de texto do Windows não está instalado. Em Configurações > Hora e idioma > Idioma, adicione o recurso de OCR do Português.");
            return e;
        }

        static string OcrStream(WinStreams.IRandomAccessStream stream)
        {
            var dec = Wait(WinImg.BitmapDecoder.CreateAsync(stream));
            uint max = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
            uint w = dec.OrientedPixelWidth, h = dec.OrientedPixelHeight;
            var tr = new WinImg.BitmapTransform();
            if (w > max || h > max)
            {
                double s = Math.Min((double)max / w, (double)max / h);
                tr.ScaledWidth = (uint)(dec.PixelWidth * s); tr.ScaledHeight = (uint)(dec.PixelHeight * s);
                tr.InterpolationMode = WinImg.BitmapInterpolationMode.Fant;
            }
            using var sb = Wait(dec.GetSoftwareBitmapAsync(WinImg.BitmapPixelFormat.Bgra8, WinImg.BitmapAlphaMode.Premultiplied, tr, WinImg.ExifOrientationMode.RespectExifOrientation, WinImg.ColorManagementMode.DoNotColorManage));
            var res = Wait(Engine().RecognizeAsync(sb));
            return string.Join(Environment.NewLine, res.Lines.Select(l => l.Text));
        }

        static string OcrFile(string file)
        {
            var sf = Wait(WinStorage.StorageFile.GetFileFromPathAsync(file));
            using var stream = Wait(sf.OpenAsync(WinStorage.FileAccessMode.Read));
            var text = OcrStream(stream);
            if (string.IsNullOrWhiteSpace(text)) throw new FriendlyException("Não encontrei nenhum texto nessa imagem.");
            return text;
        }

        static string OcrPdf(string file, IProgress<string> progress)
        {
            var doc = LoadWinPdf(file);
            var sb = new StringBuilder();
            for (uint i = 0; i < doc.PageCount; i++)
            {
                progress.Report($"Lendo página {i + 1} de {doc.PageCount} (escaneada)");
                using var page = doc.GetPage(i);
                using var stream = new WinStreams.InMemoryRandomAccessStream();
                Wait(page.RenderToStreamAsync(stream, new WinPdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Min(3000, page.Size.Width * 2.5) }));
                stream.Seek(0);
                sb.AppendLine(OcrStream(stream)).AppendLine();
            }
            var text = sb.ToString();
            if (string.IsNullOrWhiteSpace(text)) throw new FriendlyException("Não encontrei nenhum texto nesse PDF.");
            return text;
        }

        // ================= imagens =================
        static BitmapSource LoadImage(string file)
        {
            BitmapFrame frame;
            using (var fs = File.OpenRead(file))
            {
                try { frame = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
                catch (NotSupportedException) { throw new FriendlyException("O Windows não sabe abrir esse tipo de imagem. Para WEBP/HEIC, instale as Extensões de Imagem da Microsoft Store."); }
            }
            BitmapSource src = frame;
            try
            {
                if (frame.Metadata is BitmapMetadata md && md.ContainsQuery("System.Photo.Orientation") && md.GetQuery("System.Photo.Orientation") is ushort o && o > 1)
                {
                    var tg = new TransformGroup();
                    if (o == 2 || o == 4 || o == 5 || o == 7) tg.Children.Add(new ScaleTransform(-1, 1));
                    int angle = o switch { 3 => 180, 4 => 180, 5 => 90, 6 => 90, 7 => 270, 8 => 270, _ => 0 };
                    if (angle != 0) tg.Children.Add(new RotateTransform(angle));
                    src = new TransformedBitmap(src, tg);
                }
            }
            catch { }
            src.Freeze();
            return src;
        }

        /// <summary>Coloca a imagem sobre fundo branco (para formatos sem transparência).</summary>
        static BitmapSource Flatten(BitmapSource src)
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            conv.CopyPixels(px, stride, 0);
            var outPx = new byte[w * 3 * h];
            int o = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                int a = px[i + 3];
                outPx[o++] = (byte)((px[i] * a + 255 * (255 - a)) / 255);
                outPx[o++] = (byte)((px[i + 1] * a + 255 * (255 - a)) / 255);
                outPx[o++] = (byte)((px[i + 2] * a + 255 * (255 - a)) / 255);
            }
            var r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, outPx, w * 3);
            r.Freeze();
            return r;
        }

        static bool HasAlpha(BitmapSource s) => s.Format == PixelFormats.Bgra32 || s.Format == PixelFormats.Pbgra32 || s.Format == PixelFormats.Prgba64 || s.Format == PixelFormats.Rgba64 || s.Format == PixelFormats.Rgba128Float || s.Format == PixelFormats.Prgba128Float || s.Format.Masks.Count == 4;

        static void SaveImage(BitmapSource src, string path, string fmt)
        {
            BitmapEncoder enc = fmt switch
            {
                "png" => new PngBitmapEncoder(),
                "jpg" => new JpegBitmapEncoder { QualityLevel = 92 },
                "bmp" => new BmpBitmapEncoder(),
                "gif" => new GifBitmapEncoder(),
                "tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
                _ => new PngBitmapEncoder()
            };
            var frame = fmt is "jpg" or "bmp" ? Flatten(src) : src;
            enc.Frames.Add(BitmapFrame.Create(frame));
            var tmp = path + ".part";
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, path, true);
        }

        static string ImageToImage(string file, Target t)
        {
            var o = OutPath(file, t.Ext);
            SaveImage(LoadImage(file), o, t.Id);
            return o;
        }

        static BitmapSource SquareIcon(BitmapSource src, int size)
        {
            double s = Math.Min((double)size / src.PixelWidth, (double)size / src.PixelHeight);
            var scaled = new TransformedBitmap(src, new ScaleTransform(s, s));
            var conv = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = Math.Min(size, conv.PixelWidth), h = Math.Min(size, conv.PixelHeight);
            var px = new byte[w * 4 * h];
            conv.CopyPixels(new System.Windows.Int32Rect(0, 0, w, h), px, w * 4, 0);
            var sq = new byte[size * 4 * size];
            int ox = (size - w) / 2, oy = (size - h) / 2;
            for (int y = 0; y < h; y++) Buffer.BlockCopy(px, y * w * 4, sq, ((y + oy) * size + ox) * 4, w * 4);
            var r = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, sq, size * 4);
            r.Freeze();
            return r;
        }

        static string ImageToIco(string file)
        {
            var src = LoadImage(file);
            var sizes = new[] { 256, 128, 64, 48, 32, 24, 16 };
            var pngs = sizes.Select(sz =>
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(SquareIcon(src, sz)));
                using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
            }).ToList();
            var o = OutPath(file, "ico");
            using var fs = File.Create(o);
            using var bw = new BinaryWriter(fs);
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                bw.Write((byte)0); bw.Write((byte)0); bw.Write((short)1); bw.Write((short)32);
                bw.Write(pngs[i].Length); bw.Write(offset); offset += pngs[i].Length;
            }
            foreach (var p in pngs) bw.Write(p);
            return o;
        }

        // ================= montar PDFs =================
        static (byte[] data, bool png, int w, int h) ImageForPdf(string file)
        {
            var src = LoadImage(file);
            // imagens enormes são reduzidas para no máximo ~300 dpi numa A4
            double max = 3500;
            if (src.PixelWidth > max || src.PixelHeight > max)
            {
                double s = Math.Min(max / src.PixelWidth, max / src.PixelHeight);
                var tb = new TransformedBitmap(src, new ScaleTransform(s, s)); tb.Freeze(); src = tb;
            }
            bool alpha = HasAlpha(src) && Formats.NormExt(file) is "png" or "gif" or "ico" or "webp" or "tiff";
            BitmapEncoder enc = alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(alpha ? (BitmapSource)new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0) : Flatten(src)));
            using var ms = new MemoryStream(); enc.Save(ms);
            return (ms.ToArray(), alpha, src.PixelWidth, src.PixelHeight);
        }

        static byte[] ImagesPdf(IEnumerable<string> files)
        {
            var b = new PdfDocumentBuilder();
            foreach (var f in files)
            {
                var (data, png, w, h) = ImageForPdf(f);
                bool land = w > h;
                var page = b.AddPage(PageSize.A4, !land);
                double pw = page.PageSize.Width, ph = page.PageSize.Height, m = 28;
                double s = Math.Min((pw - 2 * m) / w, (ph - 2 * m) / h);
                double dw = w * s, dh = h * s;
                var rect = new PdfRectangle((pw - dw) / 2, (ph - dh) / 2, (pw + dw) / 2, (ph + dh) / 2);
                if (png) page.AddPng(data, rect); else page.AddJpeg(data, rect);
            }
            return b.Build();
        }

        static string Merge(List<string> files, IProgress<string> progress)
        {
            var parts = new List<byte[]>();
            for (int i = 0; i < files.Count; i++)
            {
                progress.Report($"Arquivo {i + 1} de {files.Count}");
                var f = files[i];
                if (Formats.CategoryOf(f) == Category.Pdf) parts.Add(File.ReadAllBytes(f));
                else parts.Add(ImagesPdf(new[] { f }));
            }
            progress.Report("Juntando as páginas");
            var o = Path.Combine(Path.GetDirectoryName(files[0]), "Arquivos juntos.pdf");
            for (int i = 2; File.Exists(o); i++) o = Path.Combine(Path.GetDirectoryName(files[0]), $"Arquivos juntos ({i}).pdf");
            File.WriteAllBytes(o, PdfMerger.Merge(parts));
            return o;
        }

        // ---------- texto -> PDF ----------
        static byte[] TextPdf(string text)
        {
            var b = new PdfDocumentBuilder();
            PdfDocumentBuilder.AddedFont font = null;
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            foreach (var name in new[] { "segoeui.ttf", "arial.ttf", "calibri.ttf" })
            {
                try { var p = Path.Combine(fonts, name); if (File.Exists(p)) { font = b.AddTrueTypeFont(File.ReadAllBytes(p)); break; } } catch { }
            }
            bool std = font == null;
            if (std) font = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
            const double size = 11, lead = 15.5, margin = 56;
            PdfPageBuilder page = null; double y = 0, width = 0;
            void NewPage() { page = b.AddPage(PageSize.A4); width = page.PageSize.Width - 2 * margin; y = page.PageSize.Height - margin - size; }
            double Measure(string s)
            {
                if (s.Length == 0) return 0;
                try { var l = page.MeasureText(s, size, new PdfPoint(0, 0), font); return l.Count == 0 ? 0 : l[^1].EndBaseLine.X - l[0].StartBaseLine.X; }
                catch { return s.Length * size * 0.5; }
            }
            string Safe(string s)
            {
                var sb = new StringBuilder();
                foreach (var c in s.Replace("\t", "    "))
                {
                    if (c < 0x20) continue;
                    if (std && c > 0xFF) { sb.Append('?'); continue; }
                    if (char.IsSurrogate(c)) { sb.Append('?'); continue; }
                    sb.Append(c);
                }
                return sb.ToString();
            }
            void Put(string s)
            {
                if (y < margin) NewPage();
                if (s.Length > 0)
                {
                    try { page.AddText(s, size, new PdfPoint(margin, y), font); }
                    catch { try { page.AddText(new string(s.Select(ch => ch < 0x7F ? ch : '?').ToArray()), size, new PdfPoint(margin, y), font); } catch { } }
                }
                y -= lead;
            }
            NewPage();
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                var line = Safe(raw);
                if (line.Length == 0) { Put(""); continue; }
                // quebra de linha por palavras
                var words = line.Split(' ');
                var cur = "";
                foreach (var w in words)
                {
                    var trial = cur.Length == 0 ? w : cur + " " + w;
                    if (Measure(trial) <= width) { cur = trial; continue; }
                    if (cur.Length > 0) Put(cur);
                    cur = w;
                    while (Measure(cur) > width && cur.Length > 1)
                    {
                        int k = cur.Length - 1;
                        while (k > 1 && Measure(cur[..k]) > width) k--;
                        Put(cur[..k]); cur = cur[k..];
                    }
                }
                Put(cur);
            }
            return b.Build();
        }

        // ================= texto simples =================
        static string ReadTextFile(string file)
        {
            var bytes = File.ReadAllBytes(file);
            try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿'); }
            catch { return Encoding.Latin1.GetString(bytes); }
        }

        static string WriteText(string path, string text) { File.WriteAllText(path, text ?? "", new UTF8Encoding(true)); return path; }

        static string WriteHtml(string path, string title, string text)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(title)).Append("</title>\n");
            sb.Append("<style>body{font-family:'Segoe UI',Arial,sans-serif;max-width:820px;margin:40px auto;padding:0 20px;line-height:1.55;color:#222}p{margin:0 0 .8em}</style></head><body>\n");
            foreach (var block in Regex.Split((text ?? "").Replace("\r\n", "\n"), "\n\\s*\n"))
            {
                if (string.IsNullOrWhiteSpace(block)) continue;
                sb.Append("<p>").Append(WebUtility.HtmlEncode(block.Trim()).Replace("\n", "<br>\n")).Append("</p>\n");
            }
            sb.Append("</body></html>\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }

        static string HtmlToText(string html)
        {
            html = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            html = Regex.Replace(html, "<(br|/p|/div|/h[1-6]|/li|/tr)[^>]*>", "\n", RegexOptions.IgnoreCase);
            html = Regex.Replace(html, "<[^>]+>", "");
            html = WebUtility.HtmlDecode(html);
            return Regex.Replace(html, "\n{3,}", "\n\n").Trim();
        }

        static string DocxText(string file)
        {
            using var doc = WordprocessingDocument.Open(file, false);
            var body = doc.MainDocumentPart?.Document?.Body;
            if (body == null) return "";
            var sb = new StringBuilder();
            foreach (var p in body.Descendants<W.Paragraph>())
            {
                foreach (var el in p.Descendants())
                {
                    if (el is W.Text t) sb.Append(t.Text);
                    else if (el is W.TabChar) sb.Append('\t');
                    else if (el is W.Break) sb.Append('\n');
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // ================= planilhas sem Office =================
        static List<string> XlsxToCsv(string file, bool tabs)
        {
            var outs = new List<string>();
            using var doc = SpreadsheetDocument.Open(file, false);
            var wb = doc.WorkbookPart;
            var sst = wb.SharedStringTablePart?.SharedStringTable;
            var strings = sst?.Elements<S.SharedStringItem>().Select(i => i.InnerText).ToList() ?? new List<string>();
            var formats = wb.WorkbookStylesPart?.Stylesheet?.CellFormats?.Elements<S.CellFormat>().ToList();
            var custom = wb.WorkbookStylesPart?.Stylesheet?.NumberingFormats?.Elements<S.NumberingFormat>().ToDictionary(n => n.NumberFormatId.Value, n => n.FormatCode?.Value ?? "") ?? new Dictionary<uint, string>();
            var sheets = wb.Workbook.Sheets.Elements<S.Sheet>().ToList();
            char sep = tabs ? '\t' : ';';
            foreach (var sh in sheets)
            {
                var ws = (WorksheetPart)wb.GetPartById(sh.Id);
                var sb = new StringBuilder();
                foreach (var row in ws.Worksheet.Descendants<S.Row>())
                {
                    var cells = new SortedDictionary<int, string>();
                    foreach (var c in row.Elements<S.Cell>())
                    {
                        int col = ColIndex(c.CellReference?.Value);
                        string v = c.CellValue?.Text ?? c.InnerText ?? "";
                        var dt = c.DataType?.Value;
                        if (dt == S.CellValues.SharedString && int.TryParse(v, out int si) && si < strings.Count) v = strings[si];
                        else if (dt == S.CellValues.InlineString) v = c.InlineString?.InnerText ?? "";
                        else if (dt == S.CellValues.Boolean) v = v == "1" ? "VERDADEIRO" : "FALSO";
                        else if (dt == null || dt == S.CellValues.Number)
                        {
                            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                            {
                                bool isDate = false;
                                if (c.StyleIndex != null && formats != null && c.StyleIndex.Value < formats.Count)
                                {
                                    uint nf = formats[(int)c.StyleIndex.Value].NumberFormatId?.Value ?? 0;
                                    isDate = (nf >= 14 && nf <= 22) || (nf >= 45 && nf <= 47) || (custom.TryGetValue(nf, out var code) && Regex.IsMatch(Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]", ""), "[dmyhs]", RegexOptions.IgnoreCase));
                                }
                                if (isDate && d > 0 && d < 2958465)
                                {
                                    var dtv = DateTime.FromOADate(d);
                                    v = dtv.TimeOfDay == TimeSpan.Zero ? dtv.ToString("dd/MM/yyyy") : dtv.ToString("dd/MM/yyyy HH:mm");
                                }
                                else v = tabs ? d.ToString(CultureInfo.InvariantCulture) : d.ToString("0.###############", BR);
                            }
                        }
                        cells[col] = v;
                    }
                    int max = cells.Count == 0 ? -1 : cells.Keys.Max();
                    for (int i = 0; i <= max; i++)
                    {
                        if (i > 0) sb.Append(sep);
                        cells.TryGetValue(i, out var v);
                        sb.Append(Quote(v ?? "", sep));
                    }
                    sb.Append("\r\n");
                }
                string ext = tabs ? "txt" : "csv";
                var o = sheets.Count == 1 ? OutPath(file, ext) : OutPath(Path.Combine(Path.GetDirectoryName(file), $"{Path.GetFileNameWithoutExtension(file)} - {Regex.Replace(sh.Name?.Value ?? "Aba", @"[\\/:*?""<>|]", "_")}.x"), ext);
                File.WriteAllText(o, sb.ToString(), new UTF8Encoding(true));
                outs.Add(o);
            }
            return outs;
        }

        static string Quote(string v, char sep) => v.IndexOfAny(new[] { sep, '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

        static int ColIndex(string reference)
        {
            if (string.IsNullOrEmpty(reference)) return 0;
            int n = 0;
            foreach (var ch in reference) { if (!char.IsLetter(ch)) break; n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); }
            return Math.Max(0, n - 1);
        }

        static string CsvToXlsx(string file)
        {
            var text = ReadTextFile(file);
            var first = text.Split('\n')[0];
            char sep = new[] { ';', ',', '\t', '|' }.OrderByDescending(c => first.Count(x => x == c)).First();
            var rows = ParseCsv(text, sep);
            var o = OutPath(file, "xlsx");
            // com vírgula como separador, os números vêm no formato americano (1234.56)
            if (sep != ';') rows = rows.Select(r => r.Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && Regex.IsMatch(v.Trim(), @"^-?\d+(\.\d+)?$") ? d.ToString(BR) : v).ToList()).ToList();
            WriteXlsx(o, new() { (Path.GetFileNameWithoutExtension(file), rows) });
            return o;
        }

        static List<List<string>> ParseCsv(string text, char sep)
        {
            var rows = new List<List<string>>();
            var row = new List<string>(); var cur = new StringBuilder(); bool q = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (q)
                {
                    if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cur.Append('"'); i++; } else q = false; }
                    else cur.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == sep) { row.Add(cur.ToString()); cur.Clear(); }
                else if (c == '\n') { row.Add(cur.ToString().TrimEnd('\r')); cur.Clear(); rows.Add(row); row = new List<string>(); }
                else cur.Append(c);
            }
            if (cur.Length > 0 || row.Count > 0) { row.Add(cur.ToString().TrimEnd('\r')); rows.Add(row); }
            return rows;
        }

        // ================= Microsoft Office =================
        static bool Running(string proc) { try { return Process.GetProcessesByName(proc).Length > 0; } catch { return false; } }

        static string OfficeWord(string file, string outPath, string fmt)
        {
            if (!Office.Word) throw new FriendlyException("Essa conversão precisa do Microsoft Word instalado.");
            bool wasRunning = Running("WINWORD");
            dynamic app = null, doc = null;
            try
            {
                app = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application"));
                try { app.DisplayAlerts = 0; } catch { }
                doc = app.Documents.Open(FileName: file, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false, OpenAndRepair: false, NoEncodingDialog: true);
                if (fmt == "pdf") doc.ExportAsFixedFormat(OutputFileName: outPath, ExportFormat: 17);
                else
                {
                    int code = fmt switch { "docx" => 16, "doc" => 0, "rtf" => 6, "txt" => 7, "html" => 10, "odt" => 23, _ => 16 };
                    if (fmt == "txt") doc.SaveAs2(FileName: outPath, FileFormat: code, AddToRecentFiles: false, Encoding: 65001);
                    else doc.SaveAs2(FileName: outPath, FileFormat: code, AddToRecentFiles: false);
                }
                return outPath;
            }
            finally
            {
                try { doc?.Close(SaveChanges: 0); } catch { }
                try { if (!wasRunning) app?.Quit(SaveChanges: 0); } catch { }
                try { if (doc != null) Marshal.FinalReleaseComObject(doc); } catch { }
                try { if (app != null) Marshal.FinalReleaseComObject(app); } catch { }
            }
        }

        static string OfficeExcel(string file, string outPath, string fmt)
        {
            if (!Office.Excel) throw new FriendlyException("Essa conversão precisa do Microsoft Excel instalado.");
            bool wasRunning = Running("EXCEL");
            dynamic app = null, wb = null;
            try
            {
                app = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application"));
                try { app.DisplayAlerts = false; app.ScreenUpdating = false; } catch { }
                wb = app.Workbooks.Open(Filename: file, UpdateLinks: 0, ReadOnly: true, AddToMru: false, Local: true);
                if (fmt == "pdf") wb.ExportAsFixedFormat(Type: 0, Filename: outPath);
                else
                {
                    int code = fmt switch { "xlsx" => 51, "xls" => 56, "ods" => 60, "csv" => 6, "html" => 44, "txt" => 42, _ => 51 };
                    wb.SaveAs(Filename: outPath, FileFormat: code, Local: true);
                }
                return outPath;
            }
            finally
            {
                try { wb?.Close(SaveChanges: false); } catch { }
                try { if (!wasRunning) app?.Quit(); } catch { }
                try { if (wb != null) Marshal.FinalReleaseComObject(wb); } catch { }
                try { if (app != null) Marshal.FinalReleaseComObject(app); } catch { }
            }
        }

        static string OfficePpt(string file, string outPath, string fmt)
        {
            if (!Office.PowerPoint) throw new FriendlyException("Essa conversão precisa do PowerPoint instalado.");
            bool wasRunning = Running("POWERPNT");
            dynamic app = null, pres = null;
            try
            {
                app = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application"));
                pres = app.Presentations.Open(FileName: file, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                int code = fmt switch { "pdf" => 32, "pptx" => 24, "ppt" => 1, "odp" => 35, "png" => 18, "jpg" => 17, _ => 32 };
                pres.SaveAs(FileName: outPath, FileFormat: code);
                return outPath;
            }
            finally
            {
                try { pres?.Close(); } catch { }
                try { if (!wasRunning) app?.Quit(); } catch { }
                try { if (pres != null) Marshal.FinalReleaseComObject(pres); } catch { }
                try { if (app != null) Marshal.FinalReleaseComObject(app); } catch { }
            }
        }

        static List<string> OfficePptImages(string file, Target t, IProgress<string> progress)
        {
            progress.Report("Exportando os slides");
            var folder = OutFolder(file, "slides");
            Directory.Delete(folder);
            OfficePpt(file, folder, t.Id);
            var outs = Directory.Exists(folder) ? Directory.GetFiles(folder).OrderBy(f => f).ToList() : new List<string>();
            if (outs.Count == 0) throw new FriendlyException("O PowerPoint não gerou as imagens.");
            return outs;
        }
    }
}
