using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Giro
{
    public enum AppTheme { Auto, Light, Dark }

    /// <summary>Tema claro/escuro. No Automático segue o modo de aplicativos do Windows.</summary>
    public static class Theme
    {
        static bool _light;
        static long _checked = -1;

        /// <summary>Tema claro agora (lê o Windows no máximo uma vez por segundo).</summary>
        public static bool Light
        {
            get
            {
                long now = Environment.TickCount64;
                if (_checked < 0 || now - _checked > 1000)
                {
                    _checked = now;
                    _light = Settings.Current.Theme switch { AppTheme.Light => true, AppTheme.Dark => false, _ => WindowsLight() };
                }
                return _light;
            }
        }

        /// <summary>Esquece o valor guardado (depois de trocar o tema nas configurações).</summary>
        public static void Refresh() => _checked = -1;

        public static bool WindowsLight()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (k?.GetValue("AppsUseLightTheme") is int v) return v != 0;
            }
            catch { }
            return true;
        }

        /// <summary>Cor escolhida pelo tema: ARGB em hexadecimal (0xAARRGGBB; sem alfa = opaca).</summary>
        public static Color C(uint dark, uint light) => FromHex(Light ? light : dark);
        public static SolidColorBrush B(uint dark, uint light) { var b = new SolidColorBrush(C(dark, light)); b.Freeze(); return b; }
        public static double Shadow(double dark) => Light ? dark * 0.35 : dark;

        public static Color FromHex(uint v)
        {
            byte a = v > 0xFFFFFF ? (byte)(v >> 24) : (byte)0xFF;
            return Color.FromArgb(a, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public static System.Drawing.Color Gdi(uint dark, uint light)
        {
            var c = C(dark, light);
            return System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        // cores comuns (escuro, claro)
        public static SolidColorBrush Surface => B(0x2B2B2B, 0xF9F9F9);
        public static SolidColorBrush SurfaceHover => B(0x373737, 0xEDEDED);
        public static SolidColorBrush SurfaceOff => B(0x262626, 0xF2F2F2);
        public static SolidColorBrush Edge => B(0x3F3F3F, 0xDEDEDE);
        public static SolidColorBrush EdgeHover => B(0x484848, 0xCCCCCC);
        public static SolidColorBrush Text => B(0xF2F2F2, 0x2E2E2E);
        public static SolidColorBrush TextSub => B(0xA8A8A8, 0x6B6B6B);
        public static SolidColorBrush TextFaint => B(0x9C9C9C, 0x7A7A7A);
        public static SolidColorBrush Icon => B(0xD0D0D0, 0x4A4A4A);
        public static SolidColorBrush Accent => B(0x4CC2FF, 0x005FB8);
        public static SolidColorBrush AccentHover => B(0x62CBFF, 0x1A70C2);
        public static SolidColorBrush AccentEdge => B(0x5CCBFF, 0x0A68C0);
        public static SolidColorBrush OnAccent => B(0x000000, 0xFFFFFF);
        public static SolidColorBrush Ok => B(0x6CCB5F, 0x0F7B0F);
        public static SolidColorBrush Warn => B(0xFFB04C, 0x9D5D00);
    }
}
