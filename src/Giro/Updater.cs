using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Giro
{
    public sealed class UpdateInfo
    {
        public Version Version;
        public string Notes;       // texto da versão nova (vem do GitHub)
        public string Url;         // instalador
        public string Sha256;      // conferência do arquivo, quando o GitHub informa
        public string Page;        // página da versão no GitHub
        public string LocalFile;   // instalador já baixado
    }

    /// <summary>
    /// Procura versões novas nos Releases do GitHub, baixa o instalador e roda em modo silencioso.
    /// O Windows pede permissão (o Giro fica em Arquivos de Programas), depois o Giro abre sozinho de novo.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "KevinCaldini/giro";
        public static string RepoUrl => "https://github.com/" + Repo;

        public static Version Current
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }
        public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

        public static UpdateInfo Ready { get; private set; }   // versão nova já baixada
        public static event Action<UpdateInfo> UpdateReady;

        // instalador já conferido, aberto só para leitura até o Giro fechar: ninguém troca o arquivo antes de ele rodar
        static FileStream _trava;

        /// <summary>O hash em 64 dígitos hexadecimais, ou null quando falta ou não é um SHA-256.</summary>
        static string Normalizar(string sha256)
        {
            var s = sha256?.Trim();
            return s != null && s.Length == 64 && s.All(Uri.IsHexDigit) ? s.ToUpperInvariant() : null;
        }

        /// <summary>
        /// Abre o arquivo travado (enquanto estiver aberto ninguém grava, apaga ou renomeia) e confere o SHA-256.
        /// Devolve null se não conferir ou se não houver hash para comparar.
        /// </summary>
        static FileStream AbrirConferido(string arquivo, string sha256)
        {
            var esperado = Normalizar(sha256);
            if (esperado == null) return null;
            var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (Convert.ToHexString(SHA256.HashData(fs)) != esperado) { fs.Dispose(); return null; }
                fs.Position = 0;
                return fs;
            }
            catch { fs.Dispose(); throw; }
        }

        static readonly HttpClient Http = MakeClient();
        static HttpClient MakeClient()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Giro-Updater/" + CurrentText);
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        public enum Result { UpToDate, Found, NoReleases, Offline }

        /// <summary>Pergunta ao GitHub qual é a versão mais nova.</summary>
        public static async Task<(Result, UpdateInfo)> CheckAsync()
        {
            try
            {
                using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return (Result.NoReleases, null);
                resp.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                var tag = root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
                if (!Version.TryParse(tag, out var v)) return (Result.UpToDate, null);
                v = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
                var info = new UpdateInfo
                {
                    Version = v,
                    Notes = root.TryGetProperty("body", out var b) ? b.GetString() : "",
                    Page = root.TryGetProperty("html_url", out var h) ? h.GetString() : RepoUrl + "/releases",
                };
                foreach (var a in root.GetProperty("assets").EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    if (!name.StartsWith("Giro-Instalador", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    info.Url = a.GetProperty("browser_download_url").GetString();
                    if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString().StartsWith("sha256:"))
                        info.Sha256 = d.GetString().Substring(7);
                    break;
                }
                if (v <= Current || info.Url == null) return (Result.UpToDate, info);
                return (Result.Found, info);
            }
            catch (Exception ex)
            {
                Log.Write("atualização: não consegui verificar (" + ex.Message + ")");
                return (Result.Offline, null);
            }
        }

        /// <summary>Baixa o instalador para a pasta temporária.</summary>
        public static async Task<bool> DownloadAsync(UpdateInfo info)
        {
            if (Ready != null && Ready.Version == info.Version) return true;
            if (Normalizar(info.Sha256) == null)
            {
                Log.Write($"atualização {info.Version}: o GitHub não informou o SHA-256, não baixei");
                return false;
            }
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "Giro-atualizacao");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"Giro-Instalador-{info.Version}.exe");
                var tmp = file + ".baixando";
                using (var resp = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    using var fs = File.Create(tmp);
                    await resp.Content.CopyToAsync(fs);
                }
                bool confere;
                using (var fs = AbrirConferido(tmp, info.Sha256)) confere = fs != null;
                if (!confere)
                {
                    Log.Write("atualização: arquivo baixado não confere, descartado");
                    File.Delete(tmp);
                    return false;
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
                info.LocalFile = file;
                Ready = info;
                Log.Write($"atualização {info.Version} baixada");
                UpdateReady?.Invoke(info);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("atualização: falha ao baixar (" + ex.Message + ")");
                return false;
            }
        }

        /// <summary>
        /// Roda o instalador em modo silencioso. Ele fecha o Giro, instala e abre de novo.
        /// O arquivo fica na pasta temporária, onde qualquer programa do usuário grava: ele é travado, conferido de novo
        /// com o SHA-256 e só então executado como administrador, ainda travado, para ninguém trocá-lo no meio do caminho.
        /// </summary>
        public static bool Install()
        {
            var info = Ready;
            if (info?.LocalFile == null) return false;
            FileStream trava = null;
            try
            {
                trava = File.Exists(info.LocalFile) ? AbrirConferido(info.LocalFile, info.Sha256) : null;
                if (trava == null)
                {
                    Log.Write($"atualização {info.Version}: o instalador sumiu ou não confere com o SHA-256, não executei");
                    Ready = null;
                    try { File.Delete(info.LocalFile); } catch { }
                    return false;
                }
                Process.Start(new ProcessStartInfo(info.LocalFile, "/S /UPDATE") { UseShellExecute = true, Verb = "runas" });
                Log.Write($"atualização {info.Version}: instalador iniciado");
                // continua travado até o Giro fechar: o instalador ainda vai ler o próprio arquivo
                _trava = trava;
                trava = null;
                return true;
            }
            catch (Exception ex)
            {
                // ex.: a pessoa clicou em "Não" no aviso do Windows
                Log.Write("atualização: instalador não iniciado (" + ex.Message + ")");
                return false;
            }
            finally { trava?.Dispose(); }
        }

        /// <summary>Procura e baixa sozinho, sem incomodar. Avisa só quando a versão nova estiver pronta.</summary>
        public static async Task BackgroundCheckAsync()
        {
            var (r, info) = await CheckAsync();
            if (r == Result.Found) await DownloadAsync(info);
        }
    }
}
