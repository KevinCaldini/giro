using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Giro
{
    public sealed class Settings
    {
        public Dictionary<string, List<string>> Favorites { get; set; } = new();
        public bool OnlyDesktop { get; set; } = true;    // false = também nas pastas e por cima de outras janelas
        public int Version { get; set; } = 3;
        public bool AutoUpdate { get; set; } = true;     // procura e baixa versões novas sozinho
        public string LastRunVersion { get; set; }       // para avisar "o Giro foi atualizado"
        public bool Enabled { get; set; } = true;
        public AppTheme Theme { get; set; } = AppTheme.Auto; // Automático segue o Windows

        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Giro");
        static readonly string FilePath = Path.Combine(Dir, "settings.json");
        public static Settings Current { get; private set; } = Load();

        static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                    using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
                    if (!doc.RootElement.TryGetProperty("Version", out _)) { s.OnlyDesktop = true; s.Version = 2; s.Save(); }
                    if (s.Version < 3) { s.Favorites.Clear(); s.Version = 3; s.Save(); } // círculo novo: 2 favoritos + pastas
                    return s;
                }
            }
            catch { }
            return new Settings();
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
            catch { }
        }

        public List<string> FavoritesFor(Category c) => Favorites.TryGetValue(c.ToString(), out var l) ? l : null;

        public bool IsPinned(Category c, string id)
        {
            var l = FavoritesFor(c);
            return l != null && l.IndexOf(id) is int i && i >= 0 && i < 4;
        }

        /// <summary>Fixa (ou tira) um formato dos favoritos do círculo.</summary>
        public void TogglePin(Category c, string id, IList<string> currentRing)
        {
            var l = new List<string>(currentRing);
            if (l.Contains(id)) l.Remove(id);
            else { l.Insert(0, id); while (l.Count > Formats.FavoriteSlots) l.RemoveAt(l.Count - 1); }
            Favorites[c.ToString()] = l;
            Save();
        }
    }

    public static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool IsOn()
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Giro") != null;
        }
        public static void Set(bool on)
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("Giro", $"\"{Environment.ProcessPath}\" --startup");
            else k.DeleteValue("Giro", false);
        }
    }
}
