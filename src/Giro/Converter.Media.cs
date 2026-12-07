using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using MP = Windows.Media.MediaProperties;
using WinStorage = Windows.Storage;

namespace Giro
{
    /// <summary>Transcrever, legendas, comprimir, ZIP, limpar dados de fotos e melhorar áudio.</summary>
    public static partial class Converter
    {
        static string OutPathNamed(string src, string suffix, string ext)
        {
            var dir = Path.GetDirectoryName(src);
            var name = Path.GetFileNameWithoutExtension(src) + suffix;
            var p = Path.Combine(dir, name + "." + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, $"{name} ({i}).{ext}");
            return p;
        }

        static string Size(long b) => b >= 1024 * 1024 ? $"{b / 1024.0 / 1024.0:0.#} MB" : $"{Math.Max(1, b / 1024)} KB";

        // =====================================================================
        // decodificar áudio para WAV PCM 16 bits
        // =====================================================================

        /// <summary>Extrai o áudio (de áudio ou vídeo) para um WAV temporário.</summary>
        static string DecodeToWav(string file, uint rate, uint channels)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            var tmp = TempFile("wav");
            if (ext is ".ogg" or ".opus")
            {
                try { DecodeOpus(file, tmp, (int)rate, (int)channels); return tmp; }
                catch (Exception ex) { Log.Write("opus: " + ex.Message); TryDelete(tmp); if (ext == ".opus") throw new FriendlyException("Não consegui ler esse áudio."); }
            }
            try
            {
                var src = Wait(WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)));
                var folder = Wait(WinStorage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(tmp)));
                var dst = Wait(folder.CreateFileAsync(Path.GetFileName(tmp), WinStorage.CreationCollisionOption.ReplaceExisting));
                var profile = MP.MediaEncodingProfile.CreateWav(MP.AudioEncodingQuality.High);
                profile.Audio = MP.AudioEncodingProperties.CreatePcm(rate, channels, 16);
                var tr = new Windows.Media.Transcoding.MediaTranscoder();
                var prep = Wait(tr.PrepareFileTranscodeAsync(src, dst, profile));
                if (!prep.CanTranscode)
                {
                    if (prep.FailureReason == Windows.Media.Transcoding.TranscodeFailureReason.CodecNotFound)
                        throw new FriendlyException(ext == ".ogg" ? "O Windows não lê esse OGG. Instale \"Extensões de Mídia da Web\" na Microsoft Store (grátis)." : "O Windows não tem o codec desse arquivo. Na Microsoft Store, instale \"Extensões de Vídeo HEVC\" ou \"VP9\".");
                    throw new FriendlyException("Esse arquivo não tem áudio, ou o Windows não conseguiu ler.");
                }
                prep.TranscodeAsync().AsTask().GetAwaiter().GetResult();
                return tmp;
            }
            catch { TryDelete(tmp); throw; }
        }

        static void DecodeOpus(string file, string wavOut, int rate, int channels)
        {
            using var fs = File.OpenRead(file);
            var dec = Concentus.OpusCodecFactory.CreateDecoder(rate, channels);
            var ogg = new Concentus.Oggfile.OpusOggReadStream(dec, fs);
            using var outFs = File.Create(wavOut);
            using var bw = new BinaryWriter(outFs);
            WriteWavHeader(bw, rate, channels, 0);
            long n = 0;
            while (ogg.HasNextPacket)
            {
                short[] pkt = ogg.DecodeNextPacket();
                if (pkt == null) continue;
                foreach (var s in pkt) bw.Write(s);
                n += pkt.Length;
            }
            if (n == 0) throw new InvalidDataException("sem áudio opus");
            outFs.Position = 0;
            WriteWavHeader(bw, rate, channels, n * 2);
        }

        static void WriteWavHeader(BinaryWriter bw, int rate, int channels, long dataBytes)
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write((int)(36 + dataBytes)); bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt ")); bw.Write(16); bw.Write((short)1); bw.Write((short)channels);
            bw.Write(rate); bw.Write(rate * channels * 2); bw.Write((short)(channels * 2)); bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write((int)dataBytes);
        }

        /// <summary>Lê um WAV PCM 16 bits. Devolve um vetor por canal.</summary>
        static (short[][] ch, int rate) ReadWav(string path)
        {
            using var fs = File.OpenRead(path);
            using var br = new BinaryReader(fs);
            if (Encoding.ASCII.GetString(br.ReadBytes(4)) != "RIFF") throw new InvalidDataException("wav");
            br.ReadInt32(); br.ReadBytes(4);
            int channels = 1, rate = 16000, bits = 16;
            while (fs.Position + 8 <= fs.Length)
            {
                var id = Encoding.ASCII.GetString(br.ReadBytes(4));
                long size = br.ReadUInt32();
                if (id == "fmt ")
                {
                    long start = fs.Position;
                    br.ReadInt16(); channels = br.ReadInt16(); rate = br.ReadInt32(); br.ReadInt32(); br.ReadInt16(); bits = br.ReadInt16();
                    fs.Position = start + size + (size & 1);
                }
                else if (id == "data")
                {
                    if (bits != 16) throw new InvalidDataException("wav bits");
                    long avail = fs.Length - fs.Position;
                    if (size == 0 || size > avail) size = avail;
                    long frames = size / (2 * channels);
                    var ch = new short[channels][];
                    for (int c = 0; c < channels; c++) ch[c] = new short[frames];
                    var buf = new byte[64 * 1024 * channels * 2 / channels];
                    long f = 0;
                    int frameBytes = 2 * channels;
                    var block = new byte[frameBytes * 8192];
                    while (f < frames)
                    {
                        int want = (int)Math.Min(8192, frames - f);
                        int got = fs.Read(block, 0, want * frameBytes);
                        if (got <= 0) break;
                        int fr = got / frameBytes;
                        for (int i = 0; i < fr; i++)
                            for (int c = 0; c < channels; c++)
                                ch[c][f + i] = (short)(block[i * frameBytes + c * 2] | block[i * frameBytes + c * 2 + 1] << 8);
                        f += fr;
                        if (got % frameBytes != 0) break;
                    }
                    return (ch, rate);
                }
                else fs.Position += size + (size & 1);
            }
            throw new InvalidDataException("wav sem dados");
        }

        static void WriteWav(string path, short[][] ch, int rate)
        {
            using var fs = File.Create(path);
            using var bw = new BinaryWriter(new BufferedStream(fs, 1 << 16));
            int channels = ch.Length; long frames = ch[0].Length;
            WriteWavHeader(bw, rate, channels, frames * channels * 2);
            for (long i = 0; i < frames; i++)
                for (int c = 0; c < channels; c++) bw.Write(ch[c][i]);
        }

        // =====================================================================
        // transcrever e legendar (Whisper, roda no próprio PC)
        // =====================================================================

        const string ModelName = "ggml-small-q5_1.bin";
        const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + ModelName;
        static string ModelPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Giro", "modelos", ModelName);

        /// <summary>Na primeira vez, baixa o "cérebro" que reconhece a fala (cerca de 190 MB). Depois funciona sem internet.</summary>
        static string EnsureModel(IProgress<string> progress)
        {
            var path = ModelPath;
            if (File.Exists(path) && new FileInfo(path).Length > 100_000_000) return path;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".baixando";
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Giro/" + Updater.CurrentText);
                using var resp = http.GetAsync(ModelUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 190_000_000;
                using (var src = resp.Content.ReadAsStream())
                using (var dst = File.Create(tmp))
                {
                    var buf = new byte[1 << 16]; long done = 0; int lastPct = -1, n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n); done += n;
                        int pct = (int)(done * 100 / total);
                        if (pct != lastPct) { lastPct = pct; progress.Report($"Baixando o reconhecimento de voz (só na 1ª vez): {pct}%"); }
                    }
                }
                File.Move(tmp, path, true);
                Log.Write("modelo de voz baixado");
                return path;
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                Log.Write("modelo de voz: " + ex.Message);
                throw new FriendlyException("Na primeira vez o Giro precisa de internet para baixar o reconhecimento de voz (cerca de 190 MB). Conecte e tente de novo.");
            }
        }

        sealed class Seg { public TimeSpan Start, End; public string Text; }

        static string Transcribe(string file, bool srt, IProgress<string> progress)
        {
            var model = EnsureModel(progress);
            progress.Report("Preparando o áudio");
            var wav = DecodeToWav(file, 16000, 1);
            var segs = new List<Seg>();
            try
            {
                progress.Report("Ouvindo...");
                RunWhisper(model, wav, segs, progress).GetAwaiter().GetResult();
            }
            finally { TryDelete(wav); }
            segs.RemoveAll(s => string.IsNullOrWhiteSpace(s.Text) || IsNoise(s.Text));
            if (segs.Count == 0) throw new FriendlyException("Não encontrei fala nesse arquivo.");

            if (!srt)
            {
                var sb = new StringBuilder();
                TimeSpan last = TimeSpan.Zero;
                foreach (var s in segs)
                {
                    if (sb.Length > 0) sb.Append((s.Start - last).TotalSeconds > 1.5 ? Environment.NewLine + Environment.NewLine : " ");
                    sb.Append(s.Text.Trim());
                    last = s.End;
                }
                return WriteText(OutPath(file, "txt"), sb.ToString());
            }

            var o = OutPath(file, "srt");
            var outSb = new StringBuilder();
            int idx = 1;
            foreach (var s in segs)
                foreach (var (a, b, text) in SplitCue(s))
                {
                    outSb.Append(idx++).Append("\r\n");
                    outSb.Append(SrtTime(a)).Append(" --> ").Append(SrtTime(b)).Append("\r\n");
                    outSb.Append(text).Append("\r\n\r\n");
                }
            File.WriteAllText(o, outSb.ToString(), new UTF8Encoding(false));
            return o;
        }

        static async Task RunWhisper(string model, string wav, List<Seg> segs, IProgress<string> progress)
        {
            using var factory = Whisper.net.WhisperFactory.FromPath(model);
            using var proc = factory.CreateBuilder()
                .WithLanguage("pt")
                .WithThreads(Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1)))
                .WithProgressHandler(p => progress.Report($"Transcrevendo: {p}%"))
                .Build();
            using var fs = File.OpenRead(wav);
            await foreach (var r in proc.ProcessAsync(fs))
                segs.Add(new Seg { Start = r.Start, End = r.End, Text = r.Text });
        }

        static bool IsNoise(string t)
        {
            t = t.Trim();
            return (t.StartsWith("[") && t.EndsWith("]")) || (t.StartsWith("(") && t.EndsWith(")")) || t == "...";
        }

        /// <summary>Divide falas longas em legendas de até 2 linhas, com o tempo dividido pelo tamanho do texto.</summary>
        static IEnumerable<(TimeSpan, TimeSpan, string)> SplitCue(Seg s)
        {
            const int Line = 42;
            var words = s.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var chunks = new List<string>();
            var cur = new StringBuilder();
            foreach (var w in words)
            {
                if (cur.Length > 0 && cur.Length + 1 + w.Length > Line * 2) { chunks.Add(cur.ToString()); cur.Clear(); }
                if (cur.Length > 0) cur.Append(' ');
                cur.Append(w);
            }
            if (cur.Length > 0) chunks.Add(cur.ToString());
            double total = chunks.Sum(c => c.Length), dur = Math.Max(0.5, (s.End - s.Start).TotalSeconds), acc = 0;
            foreach (var c in chunks)
            {
                var a = s.Start + TimeSpan.FromSeconds(dur * acc / total);
                acc += c.Length;
                var b = s.Start + TimeSpan.FromSeconds(dur * acc / total);
                yield return (a, b, TwoLines(c, Line));
            }
        }

        static string TwoLines(string t, int max)
        {
            if (t.Length <= max) return t;
            int mid = t.Length / 2, best = -1;
            for (int d = 0; d < mid; d++)
            {
                if (mid + d < t.Length && t[mid + d] == ' ') { best = mid + d; break; }
                if (mid - d > 0 && t[mid - d] == ' ') { best = mid - d; break; }
            }
            return best < 0 ? t : t.Substring(0, best) + "\r\n" + t.Substring(best + 1);
        }

        static string SrtTime(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";

        // =====================================================================
        // comprimir
        // =====================================================================

        static string Compress(string file, IProgress<string> progress)
        {
            long before = new FileInfo(file).Length;
            var cat = Formats.CategoryOf(file);
            var ext = Formats.NormExt(file);
            string o;
            switch (cat)
            {
                case Category.Pdf: o = CompressPdf(file, progress); break;
                case Category.Image: o = CompressImage(file); break;
                case Category.Video: o = CompressVideo(file, progress); break;
                case Category.Audio:
                    if (ext is "ogg" or "opus") throw new FriendlyException("Esse áudio já é bem compacto.");
                    o = TranscodeTo(file, OutPathNamed(file, " (menor)", "mp3"), MP.MediaEncodingProfile.CreateMp3(MP.AudioEncodingQuality.Medium), progress);
                    break;
                default:
                    if (ext is "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" or "docm" or "xlsm" or "ppsx" or "dotx") { o = CompressOffice(file, progress); break; }
                    return ZipFiles(new List<string> { file }, progress);
            }
            long after = new FileInfo(o).Length;
            if (after >= before * 0.97)
            {
                TryDelete(o);
                throw new FriendlyException($"Esse arquivo já está bem compacto ({Size(before)}). Não deu para diminuir mais.");
            }
            Log.Write($"comprimir: {Size(before)} -> {Size(after)}");
            return o;
        }

        static string CompressPdf(string file, IProgress<string> progress)
        {
            var doc = LoadWinPdf(file);
            var b = new PdfDocumentBuilder();
            for (uint i = 0; i < doc.PageCount; i++)
            {
                progress.Report($"Página {i + 1} de {doc.PageCount}");
                double wPt, hPt;
                using (var p = doc.GetPage(i)) { wPt = p.Size.Width * 0.75; hPt = p.Size.Height * 0.75; } // DIP -> pontos
                var img = RenderPage(doc, i, 150.0 / 96.0);
                var enc = new JpegBitmapEncoder { QualityLevel = 70 };
                enc.Frames.Add(BitmapFrame.Create(Flatten(img)));
                using var ms = new MemoryStream(); enc.Save(ms);
                var page = b.AddPage(wPt, hPt);
                page.AddJpeg(ms.ToArray(), new PdfRectangle(0, 0, wPt, hPt));
            }
            var o = OutPathNamed(file, " (menor)", "pdf");
            File.WriteAllBytes(o, b.Build());
            return o;
        }

        static BitmapSource Fit(BitmapSource src, int max)
        {
            if (src.PixelWidth <= max && src.PixelHeight <= max) return src;
            double s = Math.Min((double)max / src.PixelWidth, (double)max / src.PixelHeight);
            var tb = new TransformedBitmap(src, new ScaleTransform(s, s)); tb.Freeze();
            return tb;
        }

        static string CompressImage(string file)
        {
            var src = Fit(LoadImage(file), 2560);
            var ext = Formats.NormExt(file);
            bool keepPng = HasAlpha(src) && ext is "png" or "gif" or "ico" or "webp" or "tiff";
            var o = OutPathNamed(file, " (menor)", keepPng ? "png" : "jpg");
            BitmapEncoder enc = keepPng ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 75 };
            enc.Frames.Add(BitmapFrame.Create(keepPng ? src : Flatten(src)));
            using (var fs = File.Create(o)) enc.Save(fs);
            return o;
        }

        static (uint w, uint h) VideoSize(string file)
        {
            try
            {
                var sf = Wait(WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)));
                var vp = Wait(sf.Properties.GetVideoPropertiesAsync());
                uint w = vp.Width, h = vp.Height;
                if (vp.Orientation is WinStorage.FileProperties.VideoOrientation.Rotate90 or WinStorage.FileProperties.VideoOrientation.Rotate270) (w, h) = (h, w);
                return (w, h);
            }
            catch { return (0, 0); }
        }

        static (uint num, uint den) VideoFrameRate(string file)
        {
            try
            {
                var sf = Wait(WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)));
                var props = Wait(sf.Properties.RetrievePropertiesAsync(new[] { "System.Video.FrameRate" }));
                if (props.TryGetValue("System.Video.FrameRate", out var v) && v != null)
                {
                    uint fr = Convert.ToUInt32(v); // quadros por 1000 segundos
                    if (fr > 1000 && fr < 241000) return (fr, 1000);
                }
            }
            catch { }
            return (30, 1);
        }

        /// <summary>Perfis em ordem de preferência: o primeiro que o Windows aceitar é usado.</summary>
        static IEnumerable<MP.MediaEncodingProfile> SmallVideoProfiles(string file)
        {
            var (w, h) = VideoSize(file);
            var (fn, fd) = VideoFrameRate(file);
            if (w > 0 && h > 0)
            {
                double s = Math.Min(1.0, 720.0 / Math.Min(w, h)); // o lado menor fica em no máximo 720
                uint nw = (uint)(Math.Round(w * s / 2) * 2), nh = (uint)(Math.Round(h * s / 2) * 2);
                uint br = (uint)Math.Clamp(nw * nh * 2.2, 400_000, 2_500_000);
                foreach (var q in new[] { MP.VideoEncodingQuality.HD720p, MP.VideoEncodingQuality.Auto })
                {
                    var p = MP.MediaEncodingProfile.CreateMp4(q);
                    p.Video.Width = nw; p.Video.Height = nh; p.Video.Bitrate = br;
                    p.Video.FrameRate.Numerator = fn; p.Video.FrameRate.Denominator = fd;
                    p.Video.PixelAspectRatio.Numerator = 1; p.Video.PixelAspectRatio.Denominator = 1;
                    p.Audio = MP.AudioEncodingProperties.CreateAac(44100, 2, 128_000);
                    yield return p;
                }
            }
            var auto = MP.MediaEncodingProfile.CreateMp4(MP.VideoEncodingQuality.Auto);
            yield return auto;
            yield return MP.MediaEncodingProfile.CreateMp4(MP.VideoEncodingQuality.HD720p);
        }

        static string CompressVideo(string file, IProgress<string> progress)
            => TranscodeTo(file, OutPathNamed(file, " (menor)", "mp4"), SmallVideoProfiles(file), progress);

        static string TranscodeTo(string file, string outPath, MP.MediaEncodingProfile profile, IProgress<string> progress)
            => TranscodeTo(file, outPath, new[] { profile }, progress);

        static string TranscodeTo(string file, string outPath, IEnumerable<MP.MediaEncodingProfile> profiles, IProgress<string> progress)
        {
            var src = Wait(WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(file)));
            var folder = Wait(WinStorage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(outPath)));
            var dst = Wait(folder.CreateFileAsync(Path.GetFileName(outPath), WinStorage.CreationCollisionOption.FailIfExists));
            bool ok = false;
            try
            {
                Windows.Media.Transcoding.PrepareTranscodeResult prep = null;
                var reasons = new List<string>();
                int n = 0;
                foreach (var profile in profiles)
                {
                    n++;
                    foreach (bool hw in new[] { true, false })
                    {
                        var tr = new Windows.Media.Transcoding.MediaTranscoder { HardwareAccelerationEnabled = hw };
                        try { prep = Wait(tr.PrepareFileTranscodeAsync(src, dst, profile)); }
                        catch (Exception ex) { reasons.Add($"perfil {n} hw={hw}: {ex.Message}"); prep = null; continue; }
                        if (prep.CanTranscode) break;
                        reasons.Add($"perfil {n} hw={hw}: {prep.FailureReason}");
                    }
                    if (prep != null && prep.CanTranscode) break;
                }
                if (prep == null || !prep.CanTranscode)
                {
                    Log.Write($"mídia '{Path.GetExtension(file)}': " + string.Join("; ", reasons));
                    throw new FriendlyException(reasons.Any(r => r.EndsWith("CodecNotFound"))
                        ? "O Windows não tem o codec desse arquivo. Na Microsoft Store, instale \"Extensões de Vídeo HEVC\" ou \"VP9\"."
                        : "O Windows não conseguiu ler esse arquivo de mídia.");
                }
                try
                {
                    prep.TranscodeAsync().AsTask(new Progress<double>(v => progress.Report($"{Math.Clamp((int)v, 0, 100)}%"))).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Log.Write($"mídia '{Path.GetExtension(file)}' falhou no meio: {ex.Message}");
                    throw new FriendlyException("O Windows não conseguiu converter esse arquivo de mídia.");
                }
                ok = true;
                return outPath;
            }
            finally { if (!ok) { try { Wait(dst.DeleteAsync()); } catch { } } }
        }

        /// <summary>Word, Excel e PowerPoint são "pastas zipadas": diminui as fotos de dentro e compacta melhor.</summary>
        static string CompressOffice(string file, IProgress<string> progress)
        {
            var o = OutPathNamed(file, " (menor)", Path.GetExtension(file).TrimStart('.'));
            using (var input = ZipFile.OpenRead(file))
            using (var outFs = File.Create(o))
            using (var output = new ZipArchive(outFs, ZipArchiveMode.Create))
            {
                int i = 0, total = input.Entries.Count;
                foreach (var e in input.Entries)
                {
                    progress.Report($"{++i * 100 / Math.Max(1, total)}%");
                    // o "mimetype" do OpenDocument precisa ficar sem compressão e em primeiro
                    var level = e.FullName == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.SmallestSize;
                    var ne = output.CreateEntry(e.FullName, level);
                    ne.LastWriteTime = e.LastWriteTime;
                    byte[] data;
                    using (var s = e.Open()) { using var ms = new MemoryStream(); s.CopyTo(ms); data = ms.ToArray(); }
                    var x = Path.GetExtension(e.FullName).ToLowerInvariant();
                    if (data.Length > 100_000 && x is ".jpg" or ".jpeg" or ".png")
                    {
                        try { var smaller = ShrinkImageBytes(data, x == ".png"); if (smaller.Length < data.Length) data = smaller; } catch { }
                    }
                    using var w = ne.Open();
                    w.Write(data, 0, data.Length);
                }
            }
            return o;
        }

        static byte[] ShrinkImageBytes(byte[] data, bool png)
        {
            BitmapSource src;
            using (var ms = new MemoryStream(data)) { var f = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]; f.Freeze(); src = f; }
            src = Fit(src, 1600);
            BitmapEncoder enc = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 75 };
            enc.Frames.Add(BitmapFrame.Create(png ? src : Flatten(src)));
            using var outMs = new MemoryStream(); enc.Save(outMs);
            return outMs.ToArray();
        }

        // =====================================================================
        // WEBP (o Windows lê, mas não salva: usa o ImageSharp)
        // =====================================================================

        static string ImageToWebp(string file)
        {
            var src = new FormatConvertedBitmap(LoadImage(file), PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);
            using var img = SixLabors.ImageSharp.Image.LoadPixelData<SixLabors.ImageSharp.PixelFormats.Bgra32>(px, w, h);
            var o = OutPath(file, "webp");
            using (var fs = File.Create(o))
                SixLabors.ImageSharp.ImageExtensions.SaveAsWebp(img, fs, new SixLabors.ImageSharp.Formats.Webp.WebpEncoder { Quality = 85 });
            return o;
        }

        static BitmapSource LoadWithImageSharp(string file)
        {
            try
            {
                using var img = SixLabors.ImageSharp.Image.Load(file);
                using var ms = new MemoryStream();
                SixLabors.ImageSharp.ImageExtensions.SaveAsPng(img, ms);
                ms.Position = 0;
                var f = BitmapFrame.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                f.Freeze();
                return f;
            }
            catch { return null; }
        }

        // =====================================================================
        // ZIP
        // =====================================================================

        static string ZipFiles(List<string> files, IProgress<string> progress)
        {
            var dir = Path.GetDirectoryName(files[0]);
            var name = files.Count == 1 ? Path.GetFileNameWithoutExtension(files[0]) : "Arquivos";
            var o = Path.Combine(dir, name + ".zip");
            for (int i = 2; File.Exists(o); i++) o = Path.Combine(dir, $"{name} ({i}).zip");
            using var fs = File.Create(o);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Count; i++)
            {
                if (files.Count > 1) progress.Report($"Arquivo {i + 1} de {files.Count}");
                var entry = Path.GetFileName(files[i]);
                var b = Path.GetFileNameWithoutExtension(entry); var x = Path.GetExtension(entry);
                for (int k = 2; !used.Add(entry); k++) entry = $"{b} ({k}){x}";
                zip.CreateEntryFromFile(files[i], entry, CompressionLevel.SmallestSize);
            }
            return o;
        }

        // =====================================================================
        // limpar dados das fotos (localização, celular, data...)
        // =====================================================================

        static string CleanImage(string file)
        {
            var ext = Formats.NormExt(file);
            var bytes = File.ReadAllBytes(file);
            if (ext == "jpg" && bytes.Length > 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
            {
                if (JpegOrientation(bytes) <= 1)
                {
                    var o = OutPathNamed(file, " (sem dados)", "jpg");
                    File.WriteAllBytes(o, StripJpeg(bytes));
                    return o;
                }
                // foto "deitada" pelo celular: gira de verdade e salva sem os dados
                var o2 = OutPathNamed(file, " (sem dados)", "jpg");
                var enc = new JpegBitmapEncoder { QualityLevel = 95 };
                enc.Frames.Add(BitmapFrame.Create(Flatten(LoadImage(file))));
                using (var fs = File.Create(o2)) enc.Save(fs);
                return o2;
            }
            if (ext == "png" && bytes.Length > 8 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
            {
                var o = OutPathNamed(file, " (sem dados)", "png");
                File.WriteAllBytes(o, StripPng(bytes));
                return o;
            }
            // HEIC, WEBP, TIFF e outros: salva a imagem de novo, sem nenhum dado junto
            var src = LoadImage(file);
            string fmt = ext switch { "tiff" => "tiff", "bmp" => "bmp", "gif" => "gif", "png" => "png", _ => HasAlpha(src) ? "png" : "jpg" };
            var outPath = OutPathNamed(file, " (sem dados)", fmt == "tiff" ? "tif" : fmt);
            if (fmt == "jpg")
            {
                var enc = new JpegBitmapEncoder { QualityLevel = 95 };
                enc.Frames.Add(BitmapFrame.Create(Flatten(src)));
                using var fs = File.Create(outPath); enc.Save(fs);
            }
            else SaveImage(src, outPath, fmt);
            return outPath;
        }

        /// <summary>Lê a orientação do EXIF (1 = normal).</summary>
        static int JpegOrientation(byte[] b)
        {
            int i = 2;
            while (i + 4 < b.Length && b[i] == 0xFF)
            {
                int m = b[i + 1], len = b[i + 2] << 8 | b[i + 3];
                if (m == 0xDA) break;
                if (m == 0xE1 && len > 14 && Encoding.ASCII.GetString(b, i + 4, 4) == "Exif")
                {
                    int t = i + 10; // início do TIFF
                    bool le = b[t] == 'I';
                    int U16(int p) => le ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1];
                    int U32(int p) => le ? b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24 : b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3];
                    try
                    {
                        int ifd = t + U32(t + 4), n = U16(ifd);
                        for (int k = 0; k < n; k++)
                        {
                            int e = ifd + 2 + k * 12;
                            if (U16(e) == 0x0112) return U16(e + 8);
                        }
                    }
                    catch { }
                    return 1;
                }
                i += 2 + len;
            }
            return 1;
        }

        /// <summary>Tira EXIF, XMP, IPTC e comentários do JPEG sem mexer na imagem (sem perder qualidade).</summary>
        static byte[] StripJpeg(byte[] b)
        {
            using var o = new MemoryStream(b.Length);
            o.WriteByte(0xFF); o.WriteByte(0xD8);
            int i = 2;
            while (i + 4 <= b.Length)
            {
                if (b[i] != 0xFF) break;
                int m = b[i + 1];
                if (m == 0xFF) { i++; continue; }
                if (m == 0xDA) break; // começo da imagem em si: copia o resto
                int len = b[i + 2] << 8 | b[i + 3];
                bool keep = true;
                if (m == 0xE1 || m == 0xED || m == 0xFE) keep = false;                // EXIF/XMP, IPTC, comentário
                else if (m >= 0xE3 && m <= 0xEF && m != 0xEE) keep = false;          // outros blocos de fabricante
                else if (m == 0xE2 && !(len > 14 && Encoding.ASCII.GetString(b, i + 4, 11) == "ICC_PROFILE")) keep = false; // mantém só o perfil de cor
                if (keep) o.Write(b, i, 2 + len);
                i += 2 + len;
            }
            if (i < b.Length) o.Write(b, i, b.Length - i);
            return o.ToArray();
        }

        static byte[] StripPng(byte[] b)
        {
            using var o = new MemoryStream(b.Length);
            o.Write(b, 0, 8);
            int i = 8;
            var drop = new HashSet<string> { "tEXt", "zTXt", "iTXt", "eXIf", "tIME" };
            while (i + 12 <= b.Length)
            {
                int len = b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];
                var type = Encoding.ASCII.GetString(b, i + 4, 4);
                if (len < 0 || i + 12 + len > b.Length) { o.Write(b, i, b.Length - i); break; }
                if (!drop.Contains(type)) o.Write(b, i, 12 + len);
                i += 12 + len;
                if (type == "IEND") break;
            }
            return o.ToArray();
        }

        // =====================================================================
        // melhorar áudio: tira chiado constante e iguala o volume
        // =====================================================================

        static string Enhance(string file, IProgress<string> progress)
        {
            var cat = Formats.CategoryOf(file);
            progress.Report("Preparando o áudio");
            var wav = DecodeToWav(file, 48000, 2);
            var outWav = TempFile("wav");
            try
            {
                var (ch, rate) = ReadWav(wav);
                TryDelete(wav);
                if (ch[0].Length < rate / 4) throw new FriendlyException("O áudio é curto demais.");
                // se os dois canais forem iguais (gravação mono), processa um só
                bool mono = ch.Length == 1 || SameChannels(ch[0], ch[1]);
                var work = mono ? new[] { ch[0] } : ch;
                for (int c = 0; c < work.Length; c++)
                {
                    progress.Report(work.Length > 1 ? $"Tirando o chiado ({c + 1} de 2)" : "Tirando o chiado");
                    HighPass(work[c], rate, 80);
                    Denoise(work[c], rate);
                }
                progress.Report("Igualando o volume");
                Level(work, rate);
                WriteWav(outWav, work, rate);
                work = null; ch = null;

                if (cat == Category.Video) return RemuxVideo(file, outWav, progress);

                var ext = Formats.NormExt(file);
                string outExt = ext is "mp3" or "m4a" or "wav" or "wma" or "flac" ? ext : "m4a";
                var o = OutPathNamed(file, " (melhorado)", outExt);
                if (outExt == "wav") { File.Copy(outWav, o); return o; }
                var profile = outExt switch
                {
                    "mp3" => MP.MediaEncodingProfile.CreateMp3(MP.AudioEncodingQuality.High),
                    "wma" => MP.MediaEncodingProfile.CreateWma(MP.AudioEncodingQuality.High),
                    "flac" => MP.MediaEncodingProfile.CreateFlac(MP.AudioEncodingQuality.High),
                    _ => MP.MediaEncodingProfile.CreateM4a(MP.AudioEncodingQuality.High),
                };
                if (mono && profile.Audio != null) profile.Audio.ChannelCount = 1;
                return TranscodeTo(outWav, o, profile, progress);
            }
            finally { TryDelete(wav); TryDelete(outWav); }
        }

        static bool SameChannels(short[] a, short[] b)
        {
            long diff = 0, n = Math.Min(a.Length, b.Length);
            for (long i = 0; i < n; i += 7) diff += Math.Abs(a[i] - b[i]);
            return diff / Math.Max(1, n / 7) < 2;
        }

        /// <summary>Troca o som do vídeo pelo som melhorado.</summary>
        static string RemuxVideo(string video, string wav, IProgress<string> progress)
        {
            var o = OutPathNamed(video, " (áudio melhorado)", "mp4");
            try
            {
                progress.Report("Montando o vídeo");
                var comp = new Windows.Media.Editing.MediaComposition();
                var vf = Wait(WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(video)));
                var clip = Wait(Windows.Media.Editing.MediaClip.CreateFromFileAsync(vf));
                clip.Volume = 0;
                comp.Clips.Add(clip);
                var af = Wait(WinStorage.StorageFile.GetFileFromPathAsync(wav));
                comp.BackgroundAudioTracks.Add(Wait(Windows.Media.Editing.BackgroundAudioTrack.CreateFromFileAsync(af)));
                var (w, h) = VideoSize(video);
                var profile = MP.MediaEncodingProfile.CreateMp4(MP.VideoEncodingQuality.Auto);
                if (w > 0 && h > 0) { profile.Video.Width = w; profile.Video.Height = h; }
                var folder = Wait(WinStorage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(o)));
                var dst = Wait(folder.CreateFileAsync(Path.GetFileName(o), WinStorage.CreationCollisionOption.FailIfExists));
                var op = comp.RenderToFileAsync(dst, Windows.Media.Editing.MediaTrimmingPreference.Precise, profile);
                var res = op.AsTask(new Progress<double>(v => progress.Report($"Montando o vídeo: {Math.Clamp((int)v, 0, 100)}%"))).GetAwaiter().GetResult();
                if (res != Windows.Media.Transcoding.TranscodeFailureReason.None) throw new InvalidOperationException(res.ToString());
                return o;
            }
            catch (Exception ex)
            {
                // se o Windows não conseguir montar o vídeo, entrega só o som melhorado
                Log.Write("melhorar vídeo: " + ex.Message);
                TryDelete(o);
                var a = OutPathNamed(video, " (áudio melhorado)", "m4a");
                return TranscodeTo(wav, a, MP.MediaEncodingProfile.CreateM4a(MP.AudioEncodingQuality.High), progress);
            }
        }

        static void HighPass(short[] x, int rate, double hz)
        {
            // filtro de 2ª ordem (Butterworth) para tirar o ronco grave
            double w0 = 2 * Math.PI * hz / rate, cos = Math.Cos(w0), alpha = Math.Sin(w0) / Math.Sqrt(2);
            double b0 = (1 + cos) / 2, b1 = -(1 + cos), b2 = (1 + cos) / 2, a0 = 1 + alpha, a1 = -2 * cos, a2 = 1 - alpha;
            b0 /= a0; b1 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (long i = 0; i < x.Length; i++)
            {
                double xi = x[i], y = b0 * xi + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = xi; y2 = y1; y1 = y;
                x[i] = (short)Math.Clamp(Math.Round(y), short.MinValue, short.MaxValue);
            }
        }

        /// <summary>
        /// Redução de ruído por subtração espectral: aprende o "chiado" nos trechos mais silenciosos
        /// e tira essa parte de cada pedacinho do som. Funciona bem para ruído constante.
        /// </summary>
        static void Denoise(short[] x, int rate)
        {
            const int N = 1024, H = N / 2, K = N / 2 + 1;
            long frames = (x.Length - N) / H + 1;
            if (frames < 8) return;
            var win = new double[N];
            for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)); // raiz de Hann (reconstrução perfeita com 50%)

            // 1) energia de cada pedaço, para achar os mais silenciosos
            var energy = new double[frames];
            for (long f = 0; f < frames; f++)
            {
                double e = 0; long o = f * H;
                for (int i = 0; i < N; i += 4) { double v = x[o + i]; e += v * v; }
                energy[f] = e;
            }
            var sorted = (double[])energy.Clone(); Array.Sort(sorted);
            double thr = sorted[Math.Max(0, (int)(frames * 0.10) - 1)];
            if (sorted[frames - 1] <= 0) return;

            // 2) espectro médio do ruído
            var noise = new double[K]; int count = 0;
            var re = new double[N]; var im = new double[N];
            for (long f = 0; f < frames && count < 400; f++)
            {
                if (energy[f] > thr) continue;
                long o = f * H;
                for (int i = 0; i < N; i++) { re[i] = x[o + i] * win[i]; im[i] = 0; }
                Fft(re, im, false);
                for (int k = 0; k < K; k++) noise[k] += Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                count++;
            }
            if (count == 0) return;
            for (int k = 0; k < K; k++) noise[k] /= count;

            // 3) tira o ruído de cada pedaço e remonta (sobreposição de 50%)
            const double Over = 1.6, Floor = 0.12;
            var gPrev = new double[K]; for (int k = 0; k < K; k++) gPrev[k] = 1;
            var g = new double[K];
            var acc = new double[N];
            long writePos = 0;
            for (long f = 0; f < frames; f++)
            {
                long o = f * H;
                for (int i = 0; i < N; i++) { re[i] = x[o + i] * win[i]; im[i] = 0; }
                Fft(re, im, false);
                for (int k = 0; k < K; k++)
                {
                    double mag = Math.Sqrt(re[k] * re[k] + im[k] * im[k]) + 1e-9;
                    double gk = Math.Max(Floor, 1 - Over * noise[k] / mag);
                    g[k] = 0.55 * gk + 0.45 * gPrev[k]; // suaviza no tempo (evita "barulhinho de água")
                }
                for (int k = 0; k < K; k++)
                {
                    double gs = (g[Math.Max(0, k - 1)] + g[k] + g[Math.Min(K - 1, k + 1)]) / 3; // suaviza entre frequências
                    gPrev[k] = g[k];
                    re[k] *= gs; im[k] *= gs;
                    if (k > 0 && k < N / 2) { re[N - k] = re[k]; im[N - k] = -im[k]; }
                }
                Fft(re, im, true);
                for (int i = 0; i < N; i++) acc[i] += re[i] * win[i];
                // os primeiros H já estão prontos: grava no lugar
                for (int i = 0; i < H; i++) x[o + i] = (short)Math.Clamp(Math.Round(acc[i]), short.MinValue, short.MaxValue);
                Array.Copy(acc, H, acc, 0, N - H);
                Array.Clear(acc, N - H, H);
                writePos = o + H;
            }
            // resto do último pedaço
            for (int i = 0; i < H && writePos + i < x.Length; i++) x[writePos + i] = (short)Math.Clamp(Math.Round(acc[i]), short.MinValue, short.MaxValue);
        }

        static void Fft(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }

        /// <summary>Iguala o volume: partes baixas sobem, partes altas descem, sem estourar.</summary>
        static void Level(short[][] ch, int rate)
        {
            long n = ch[0].Length;
            int block = rate / 10; // 100 ms
            long blocks = (n + block - 1) / block;
            var rms = new double[blocks];
            for (long bI = 0; bI < blocks; bI++)
            {
                double s = 0; long a = bI * block, e = Math.Min(n, a + block);
                foreach (var c in ch) for (long i = a; i < e; i++) { double v = c[i] / 32768.0; s += v * v; }
                rms[bI] = Math.Sqrt(s / Math.Max(1, (e - a) * ch.Length));
            }
            // volume "de fala" de cada momento: média de ~400 ms
            const double Target = 0.1;            // cerca de -20 dBFS
            const double Gate = 0.004;            // abaixo disso é silêncio: não aumenta
            var gain = new double[blocks];
            double gCur = 1;
            for (long bI = 0; bI < blocks; bI++)
            {
                double s = 0; int c = 0;
                for (long k = Math.Max(0, bI - 2); k <= Math.Min(blocks - 1, bI + 1); k++) { s += rms[k] * rms[k]; c++; }
                double level = Math.Sqrt(s / c);
                double want = level < Gate ? Math.Min(gCur, 1.0) : Math.Clamp(Target / level, 0.3, 10.0);
                gCur = want < gCur ? 0.5 * gCur + 0.5 * want : 0.85 * gCur + 0.15 * want; // abaixa rápido, sobe devagar
                gain[bI] = gCur;
            }
            for (long i = 0; i < n; i++)
            {
                long bI = i / block;
                double t = (double)(i % block) / block;
                double gg = bI + 1 < blocks ? gain[bI] * (1 - t) + gain[bI + 1] * t : gain[bI];
                foreach (var c in ch)
                {
                    double v = c[i] / 32768.0 * gg;
                    double av = Math.Abs(v);
                    if (av > 0.8) v = Math.Sign(v) * (0.8 + 0.19 * Math.Tanh((av - 0.8) / 0.19)); // limitador suave
                    c[i] = (short)Math.Round(v * 32767);
                }
            }
        }
    }
}
