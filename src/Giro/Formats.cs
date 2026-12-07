using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Giro
{
    public enum Category { None, Pdf, Image, Word, Excel, Slides, Text, Video, Audio }

    public sealed class Target
    {
        public string Id;          // "docx", "png"...
        public string Label;       // texto curto no círculo
        public string Name;        // nome na lista
        public string Badge;       // etiqueta colorida na lista
        public string Color;       // cor da etiqueta
        public string Icon;        // chave do ícone (Icons.cs)
        public string Ext;         // extensão de saída (sem ponto)
        public string Desc;        // o que faz (aparece embaixo do círculo)
        public Target(string id, string label, string name, string badge, string color, string icon, string ext = null)
        { Id = id; Label = label; Name = name; Badge = badge; Color = color; Icon = icon; Ext = ext ?? id; }
    }

    public enum Group { Converter, Recursos }

    public sealed class Option
    {
        public Target Target;
        public Group Group;
        public string DisplayName;                      // nome diferente na lista (ex.: "Transcrever fala")
        public string Name => DisplayName ?? Target.Name;
        public bool Compatible;
        public string Note;        // descrição curta ("Uma imagem por página") ou motivo de não ser compatível
    }

    public static class Formats
    {
        public static readonly Dictionary<string, Target> All = new List<Target>
        {
            new Target("pdf",   "PDF",      "PDF",                         "PDF",  "#D13438", "pdf"),
            new Target("docx",  "Word",     "Word (DOCX)",                 "DOCX", "#185ABD", "word"),
            new Target("doc",   "DOC",      "Word 97-2003 (DOC)",          "DOC",  "#185ABD", "word"),
            new Target("odt",   "ODT",      "Documento OpenDocument (ODT)","ODT",  "#1E6FB8", "word"),
            new Target("rtf",   "RTF",      "Rich Text (RTF)",             "RTF",  "#4A6FA5", "word"),
            new Target("xlsx",  "Excel",    "Excel (XLSX)",                "XLSX", "#107C41", "excel"),
            new Target("xls",   "XLS",      "Excel 97-2003 (XLS)",         "XLS",  "#107C41", "excel"),
            new Target("ods",   "ODS",      "Planilha OpenDocument (ODS)", "ODS",  "#138A4B", "excel"),
            new Target("csv",   "CSV",      "CSV (separado por ;)",        "CSV",  "#2E7D5B", "table"),
            new Target("pptx",  "PowerPoint","PowerPoint (PPTX)",          "PPTX", "#C43E1C", "slides"),
            new Target("ppt",   "PPT",      "PowerPoint 97-2003 (PPT)",    "PPT",  "#C43E1C", "slides"),
            new Target("odp",   "ODP",      "Apresentação OpenDocument",   "ODP",  "#B5501F", "slides"),
            new Target("png",   "Imagem",   "Imagem PNG",                  "PNG",  "#7A5CD6", "image"),
            new Target("jpg",   "JPG",      "Imagem JPG",                  "JPG",  "#8B5CF6", "image"),
            new Target("bmp",   "BMP",      "Imagem BMP",                  "BMP",  "#6B5BB5", "image"),
            new Target("webp",  "WEBP",     "Imagem WEBP",                 "WEBP", "#6A4FC4", "image"),
            new Target("gif",   "GIF",      "Imagem GIF",                  "GIF",  "#9B59B6", "image"),
            new Target("tiff",  "TIFF",     "Imagem TIFF",                 "TIFF", "#5E4FA2", "image", "tif"),
            new Target("ico",   "Ícone",    "Ícone do Windows (ICO)",      "ICO",  "#3E7CB1", "icon"),
            new Target("txt",   "Texto",    "Texto (TXT)",                 "TXT",  "#4A5568", "text"),
            new Target("html",  "HTML",     "Página web (HTML)",           "HTML", "#E06C2B", "web"),
            new Target("mp4",   "MP4",      "Vídeo MP4",                   "MP4",  "#C239B3", "video"),
            new Target("wmv",   "WMV",      "Vídeo do Windows (WMV)",      "WMV",  "#A23BAA", "video"),
            new Target("avi",   "AVI",      "Vídeo AVI",                   "AVI",  "#8E3A9E", "video"),
            new Target("mp3",   "MP3",      "Só o áudio (MP3)",            "MP3",  "#E3742F", "audio"),
            new Target("m4a",   "M4A",      "Só o áudio (M4A)",            "M4A",  "#D9682A", "audio"),
            new Target("wav",   "WAV",      "Áudio sem compressão (WAV)",  "WAV",  "#C75C24", "audio"),
            new Target("srt",      "Legenda",  "Legenda do vídeo (SRT)",      "SRT",      "#2D7D9A", "subtitle"),
            new Target("enhance",  "Melhorar", "Melhorar o áudio",            "MELHORAR", "#0F8A7E", "enhance"),
            new Target("compress", "Comprimir","Comprimir (diminuir o tamanho)", "COMPRIMIR", "#5B6B7F", "compress"),
            new Target("zip",      "ZIP",      "Compactar em ZIP",            "ZIP",      "#A07A2C", "zip"),
            new Target("clean",    "Limpar",   "Limpar dados da foto",        "LIMPAR",   "#3A7D44", "clean"),
            new Target("merge", "Juntar",   "Juntar tudo em 1 PDF",        "PDF+", "#D13438", "merge", "pdf"),
        }.ToDictionary(t => t.Id);

        static readonly Dictionary<string, string> Descs = new()
        {
            ["compress"] = "Comprime para diminuir o tamanho do arquivo",
            ["clean"] = "Tira os dados da foto, como localização, data e modelo da câmera",
            ["zip"] = "Compacta os arquivos num anexo .zip",
            ["enhance"] = "Tira o chiado e iguala o volume do som",
            ["srt"] = "Cria a legenda do vídeo, com o tempo de cada frase",
            ["merge"] = "Junta todos os arquivos num PDF só",
        };

        /// <summary>Frase curta que explica a opção.</summary>
        public static string Describe(Option o)
        {
            if (Descs.TryGetValue(o.Target.Id, out var d)) return d;
            if (o.Group == Group.Recursos && o.Target.Id == "txt") return "Transcreve a fala para texto";
            var n = string.IsNullOrEmpty(o.Note) ? "" : " · " + o.Note;
            return $"Converte para {o.Target.Name}{n}";
        }

        static readonly Dictionary<string, Category> ExtCat = new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = Category.Pdf,
            [".png"] = Category.Image, [".jpg"] = Category.Image, [".jpeg"] = Category.Image, [".jfif"] = Category.Image,
            [".bmp"] = Category.Image, [".gif"] = Category.Image, [".tif"] = Category.Image, [".tiff"] = Category.Image,
            [".webp"] = Category.Image, [".heic"] = Category.Image, [".heif"] = Category.Image, [".ico"] = Category.Image,
            [".avif"] = Category.Image, [".jxr"] = Category.Image, [".wdp"] = Category.Image, [".dng"] = Category.Image,
            [".docx"] = Category.Word, [".doc"] = Category.Word, [".rtf"] = Category.Word, [".odt"] = Category.Word,
            [".docm"] = Category.Word, [".dotx"] = Category.Word,
            [".xlsx"] = Category.Excel, [".xls"] = Category.Excel, [".xlsm"] = Category.Excel, [".ods"] = Category.Excel,
            [".csv"] = Category.Excel,
            [".pptx"] = Category.Slides, [".ppt"] = Category.Slides, [".odp"] = Category.Slides, [".ppsx"] = Category.Slides,
            [".txt"] = Category.Text, [".md"] = Category.Text, [".log"] = Category.Text, [".json"] = Category.Text,
            [".xml"] = Category.Text, [".ini"] = Category.Text, [".html"] = Category.Text, [".htm"] = Category.Text,
            [".mp4"] = Category.Video, [".mkv"] = Category.Video, [".avi"] = Category.Video, [".mov"] = Category.Video,
            [".wmv"] = Category.Video, [".webm"] = Category.Video, [".m4v"] = Category.Video, [".mpg"] = Category.Video,
            [".mpeg"] = Category.Video, [".3gp"] = Category.Video, [".ts"] = Category.Video, [".mts"] = Category.Video,
            [".m2ts"] = Category.Video,
            [".mp3"] = Category.Audio, [".wav"] = Category.Audio, [".m4a"] = Category.Audio, [".wma"] = Category.Audio,
            [".aac"] = Category.Audio, [".flac"] = Category.Audio, [".ogg"] = Category.Audio, [".opus"] = Category.Audio,
        };

        /// <summary>Filtro da janela "Converter um arquivo".</summary>
        public static string FileFilter => "Arquivos suportados|" + string.Join(";", ExtCat.Keys.Select(k => "*" + k)) + "|Todos os arquivos|*.*";

        public static Category CategoryOf(string path)
        {
            if (string.IsNullOrEmpty(path) || Directory.Exists(path)) return Category.None;
            return ExtCat.TryGetValue(Path.GetExtension(path), out var c) ? c : Category.None;
        }

        public static string NormExt(string path)
        {
            var e = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            return e switch { "jpeg" => "jpg", "jfif" => "jpg", "tif" => "tiff", "htm" => "html", "mpeg" => "mpg", _ => e };
        }

        // Ordem padrão dos favoritos de cada tipo (os 4 primeiros possíveis vão pro círculo)
        public const int FavoriteSlots = 2;

        public static readonly Dictionary<Category, string[]> DefaultFavorites = new()
        {
            [Category.Pdf]    = new[] { "docx", "compress", "png", "xlsx", "txt" },
            [Category.Image]  = new[] { "compress", "pdf", "png", "jpg" },
            [Category.Word]   = new[] { "pdf", "compress", "txt", "docx" },
            [Category.Excel]  = new[] { "pdf", "csv", "xlsx", "compress" },
            [Category.Slides] = new[] { "pdf", "compress", "png" },
            [Category.Text]   = new[] { "pdf", "docx", "zip" },
            [Category.Video]  = new[] { "compress", "srt", "mp4", "txt" },
            [Category.Audio]  = new[] { "txt", "enhance", "mp3" },
        };

        static readonly HashSet<string> Tools = new() { "compress", "clean", "enhance", "srt", "zip", "merge" };

        /// <summary>Todos os destinos com compatibilidade, para os arquivos soltos.</summary>
        public static List<Option> OptionsFor(IReadOnlyList<string> files)
        {
            var list = new List<Option>();
            if (files == null || files.Count == 0) return list;
            var cats = files.Select(CategoryOf).Distinct().ToList();
            bool office = Office.Word, excel = Office.Excel, ppt = Office.PowerPoint;
            var srcExts = files.Select(NormExt).Distinct().ToList();

            foreach (var t in All.Values)
            {
                var o = new Option { Target = t, Compatible = true, Group = Tools.Contains(t.Id) ? Group.Recursos : Group.Converter };
                if (t.Id == "txt" && cats.All(c => c is Category.Video or Category.Audio)) { o.Group = Group.Recursos; o.DisplayName = "Transcrever a fala (TXT)"; }
                if (t.Id == "merge")
                {
                    bool ok = files.Count > 1 && cats.All(c => c == Category.Pdf || c == Category.Image);
                    o.Compatible = ok;
                    o.Note = ok ? "Um PDF só, na ordem dos arquivos" : (files.Count > 1 ? "Só junta PDFs e imagens" : "Solte 2 ou mais arquivos");
                    list.Add(o); continue;
                }
                string reason = null, note = null;
                foreach (var f in files)
                {
                    var (ok, n) = Check(CategoryOf(f), NormExt(f), t.Id, office, excel, ppt);
                    if (!ok) { reason = n; break; }
                    note ??= n;
                }
                o.Compatible = reason == null;
                o.Note = reason ?? note ?? "";
                list.Add(o);
            }
            return list;
        }

        const string NeedWord = "Precisa do Microsoft Word instalado";
        const string NeedExcel = "Precisa do Microsoft Excel instalado";
        const string NeedPpt = "Precisa do PowerPoint instalado";

        static (bool, string) Check(Category c, string ext, string to, bool word, bool excel, bool ppt)
        {
            switch (to)
            {
                case "zip": return (true, "Junta e compacta num arquivo .zip");
                case "clean": return c == Category.Image ? (true, "Tira a localização e os dados do celular") : (false, "Só para fotos e imagens");
                case "enhance": return c is Category.Video or Category.Audio ? (true, "Tira o chiado e iguala o volume") : (false, "Só para áudios e vídeos");
                case "srt": return c is Category.Video or Category.Audio ? (true, "Legenda com o tempo de cada frase") : (false, "Só para vídeos e áudios");
                case "compress":
                    return c switch
                    {
                        Category.Pdf => (true, "Páginas viram imagem leve (o texto deixa de ser selecionável)"),
                        Category.Image => (true, "Imagem mais leve, quase sem diferença"),
                        Category.Video => (true, "Vídeo em até 720p, bem mais leve"),
                        Category.Audio => ext is "ogg" or "opus" ? (false, "Esse áudio já é bem compacto") : (true, "MP3 mais leve"),
                        _ when ext is "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" or "docm" or "xlsm" or "ppsx" or "dotx" => (true, "Diminui as fotos dentro do arquivo"),
                        _ => (true, "Compacta em ZIP"),
                    };
            }
            if (Formats.All[to].Ext == ext || (to == "tiff" && ext == "tiff") || (to == "html" && ext == "html") || (to == "txt" && ext == "txt"))
                return (false, "O arquivo já está nesse formato");
            bool img = to is "png" or "jpg" or "bmp" or "gif" or "tiff";
            if (to == "webp") return c == Category.Image ? (true, "Imagem bem leve, ótima para sites") : (false, "Só para imagens");
            switch (c)
            {
                case Category.Pdf:
                    if (img) return (true, to == "tiff" ? "Todas as páginas num arquivo só" : "Uma imagem por página");
                    return to switch
                    {
                        "docx" => (true, word ? "Usa o Word para manter o layout" : "Texto e parágrafos editáveis"),
                        "xlsx" => (true, "Tabelas viram linhas e colunas"),
                        "txt" => (true, "Só o texto (PDF escaneado usa leitura de imagem)"),
                        "html" => (true, "Texto em página web"),
                        "ico" => (false, "PDF não vira ícone"),
                        _ => (false, "PDF não converte para esse formato"),
                    };
                case Category.Image:
                    if (img || to == "ico") return (true, to == "jpg" ? "Fundo transparente fica branco" : "Mesma imagem, outro formato");
                    return to switch
                    {
                        "pdf" => (true, "Imagem numa página A4"),
                        "txt" => (true, "Lê o texto escrito na imagem"),
                        "docx" => (true, "Lê o texto escrito na imagem"),
                        _ => (false, "Imagem não converte para esse formato"),
                    };
                case Category.Word:
                    if (to is "pdf" or "docx" or "doc" or "odt" or "rtf" or "html")
                        return word ? (true, to == "pdf" ? "Igual ao documento original" : "Convertido pelo Word") : (false, NeedWord);
                    if (to == "txt") return (ext == "docx" || word) ? (true, "Só o texto") : (false, NeedWord);
                    if (img) return word ? (true, "Uma imagem por página") : (false, NeedWord);
                    return (false, "Documento não converte para esse formato");
                case Category.Excel:
                    if (ext == "csv" && to == "xlsx") return (true, "Planilha com colunas separadas");
                    if (ext == "xlsx" && (to == "csv" || to == "txt")) return (true, "Cada aba vira um arquivo");
                    if (to is "pdf" or "xlsx" or "xls" or "ods" or "csv" or "html" or "txt")
                        return excel ? (true, to == "pdf" ? "Igual à planilha original" : "Convertido pelo Excel") : (false, NeedExcel);
                    if (img) return excel ? (true, "Uma imagem por página") : (false, NeedExcel);
                    return (false, "Planilha não converte para esse formato");
                case Category.Slides:
                    if (to is "pdf" or "pptx" or "ppt" or "odp")
                        return ppt ? (true, to == "pdf" ? "Um slide por página" : "Convertido pelo PowerPoint") : (false, NeedPpt);
                    if (to is "png" or "jpg") return ppt ? (true, "Uma imagem por slide") : (false, NeedPpt);
                    if (img) return ppt ? (true, "Uma imagem por slide") : (false, NeedPpt);
                    return (false, "Apresentação não converte para esse formato");
                case Category.Text:
                    if (ext == "html")
                    {
                        if (to is "pdf" or "docx") return word ? (true, "Convertido pelo Word") : (false, NeedWord);
                        if (to == "txt") return (true, "Só o texto da página");
                        if (img) return word ? (true, "Uma imagem por página") : (false, NeedWord);
                        return (false, "Página web não converte para esse formato");
                    }
                    if (to is "pdf" or "docx" or "html" or "txt") return (true, to == "pdf" ? "Texto numa página A4" : "Mesmo texto, outro formato");
                    if (img) return (true, "Uma imagem por página");
                    return (false, "Texto não converte para esse formato");
                case Category.Video:
                    if (to == "txt") return (true, "Transcreve a fala para texto");
                    if (to is "mp4" or "wmv" or "avi") return (true, "Mesmo vídeo, outro formato");
                    if (to is "mp3" or "m4a" or "wav") return (true, "Tira só o áudio do vídeo");
                    return (false, "Vídeo não converte para esse formato");
                case Category.Audio:
                    if (to == "txt") return (true, "Transcreve a fala para texto");
                    if (to is "mp3" or "m4a" or "wav") return (true, "Mesmo áudio, outro formato");
                    return (false, "Áudio não converte para esse formato");
            }
            return (false, "Tipo de arquivo não suportado");
        }

        /// <summary>Os 4 favoritos do círculo para esses arquivos.</summary>
        public static List<Option> Favorites(IReadOnlyList<string> files, List<Option> options)
        {
            var result = new List<Option>();
            if (files.Count == 0) return result;
            var cat = files.Select(CategoryOf).Distinct().Count() == 1 ? CategoryOf(files[0]) : Category.Pdf;
            var order = new List<string>();
            if (files.Count > 1 && options.First(o => o.Target.Id == "merge").Compatible) order.Add("merge");
            var saved = Settings.Current.FavoritesFor(cat);
            if (saved != null) order.AddRange(saved);
            if (DefaultFavorites.TryGetValue(cat, out var def)) order.AddRange(def);
            order.AddRange(new[] { "pdf", "png", "txt", "docx", "jpg", "xlsx" });
            foreach (var id in order.Distinct())
            {
                var o = options.FirstOrDefault(x => x.Target.Id == id);
                if (o != null && o.Compatible) result.Add(o);
                if (result.Count == FavoriteSlots) break;
            }
            return result;
        }

        public static bool AnySupported(IEnumerable<string> files) => files.Any(f => CategoryOf(f) != Category.None);
    }

    /// <summary>Detecta se o Microsoft Office está instalado (para conversões que precisam dele).</summary>
    public static class Office
    {
        static bool? _w, _x, _p;
        static bool Has(string progId) { try { return Type.GetTypeFromProgID(progId) != null; } catch { return false; } }
        public static bool Word => _w ??= Has("Word.Application");
        public static bool Excel => _x ??= Has("Excel.Application");
        public static bool PowerPoint => _p ??= Has("PowerPoint.Application");
    }
}
