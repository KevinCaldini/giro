using System.Collections.Generic;
using System.Windows.Media;

namespace Giro
{
    /// <summary>Ícones de linha (20x20), no mesmo estilo do Vitals.</summary>
    internal static class Icons
    {
        static readonly Dictionary<string, string> Data = new()
        {
            ["word"]   = "M5,2.5 H12 L15.5,6 V17.5 H5 Z M12,2.5 V6 H15.5 M7.5,9.5 H13 M7.5,12 H13 M7.5,14.5 H11",
            ["pdf"]    = "M5,2.5 H12 L15.5,6 V17.5 H5 Z M12,2.5 V6 H15.5 M7.5,10 H13 M7.5,13 H11",
            ["excel"]  = "M3,4 H17 V16 H3 Z M3,8 H17 M3,12 H17 M8,4 V16 M12.5,4 V16",
            ["table"]  = "M3,4 H17 V16 H3 Z M3,8 H17 M3,12 H17 M8,4 V16",
            ["slides"] = "M2.5,4 H17.5 V14 H2.5 Z M10,14 V17 M7,17 H13 M6,7.5 H11 M6,10.5 H14",
            ["image"]  = "M3,4.5 H17 V15.5 H3 Z M3,13 L7.5,9 L11,12 L13,10.5 L17,13.5 M11.9,7.3 A1.3,1.3 0 1 0 14.5,7.3 A1.3,1.3 0 1 0 11.9,7.3",
            ["icon"]   = "M4,4 H16 V16 H4 Z M7,7 H13 V13 H7 Z",
            ["text"]   = "M4,5 H16 M4,8.5 H16 M4,12 H16 M4,15.5 H11",
            ["web"]    = "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M2.5,10 H17.5 M10,2.5 C6.5,6 6.5,14 10,17.5 M10,2.5 C13.5,6 13.5,14 10,17.5",
            ["merge"]  = "M4,3 H11 V9 H4 Z M9,11 H16 V17 H9 Z M13,5 H16 V8 M7,12 V15 H4",
            ["more"]   = "M8.5,3.5 A5,5 0 1 0 8.5,13.5 A5,5 0 1 0 8.5,3.5 Z M12.2,12.2 L16.5,16.5",
            ["check"]  = "M4.5,10.5 L8.5,14.5 L15.5,6",
            ["warn"]   = "M10,3 L18,17 H2 Z M10,8 V12 M10,14.5 V14.6",
            ["drop"]   = "M10,3 V12 M6,8.5 L10,12.5 L14,8.5 M4,15 V17 H16 V15",
            ["video"]  = "M2.5,5 H13 V15 H2.5 Z M13,8.5 L17.5,6 V14 L13,11.5",
            ["audio"]  = "M8,14.5 V4 L16,2.5 V13 M8,14.5 A2.2,2.2 0 1 1 3.6,14.5 A2.2,2.2 0 1 1 8,14.5 Z M16,13 A2.2,2.2 0 1 1 11.6,13 A2.2,2.2 0 1 1 16,13 Z",
            ["subtitle"] = "M2.5,4.5 H17.5 V15.5 H2.5 Z M5.5,10.5 H9 M10.5,10.5 H14.5 M5.5,13 H12",
            ["enhance"]  = "M2.5,10 H4.5 M6,7 V13 M9,4.5 V15.5 M12,7.5 V12.5 M15,9 V11 M15,3 L15.6,4.4 L17,5 L15.6,5.6 L15,7 L14.4,5.6 L13,5 L14.4,4.4 Z",
            ["compress"] = "M10,2.5 V8 M7.5,5.5 L10,8 L12.5,5.5 M10,17.5 V12 M7.5,14.5 L10,12 L12.5,14.5 M3.5,10 H16.5",
            ["zip"]      = "M5,2.5 H15 V17.5 H5 Z M9,2.5 V4 M11,4 V5.5 M9,5.5 V7 M11,7 V8.5 M8.5,8.5 H11.5 V12 H8.5 Z",
            ["clean"]    = "M10,2.5 C7,2.5 5,4.7 5,7.3 C5,10.8 10,15.5 10,15.5 C10,15.5 15,10.8 15,7.3 C15,4.7 13,2.5 10,2.5 Z M3,17.5 L17,3",
            ["folder"]   = "M2.5,5 H8 L9.5,6.5 H17.5 V15.5 H2.5 Z M2.5,8.5 H17.5",
            ["tools"]    = "M10,2.5 L11.4,5.2 L14.4,5.6 L12.2,7.7 L12.8,10.7 L10,9.3 L7.2,10.7 L7.8,7.7 L5.6,5.6 L8.6,5.2 Z M4,14 H16 M6,17 H14",
            ["back"]     = "M8,5 L3,10 L8,15 M3,10 H17",
            ["star"]   = "M10,2.5 L12.3,7.3 L17.5,7.9 L13.6,11.4 L14.7,16.6 L10,14 L5.3,16.6 L6.4,11.4 L2.5,7.9 L7.7,7.3 Z",
        };
        static readonly Dictionary<string, Geometry> Cache = new();
        public static Geometry Get(string key)
        {
            if (key == null || !Data.ContainsKey(key)) key = "text";
            if (!Cache.TryGetValue(key, out var g)) { g = Geometry.Parse(Data[key]); g.Freeze(); Cache[key] = g; }
            return g;
        }
    }
}
