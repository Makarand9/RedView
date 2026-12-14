using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace RedViewW10M.Services
{
    public class ThemePalette
    {
        public string Name { get; set; }
        public Color Background { get; set; }
        public Color Surface { get; set; }
        public Color SurfaceAlt { get; set; }
        public Color Accent { get; set; }
        public Color TextPrimary { get; set; }
        public Color TextSecondary { get; set; }
        public Color BorderColor { get; set; }
        public bool IsLight { get; set; }

        public SolidColorBrush BackgroundBrush { get { return new SolidColorBrush(Background); } }
        public SolidColorBrush SurfaceBrush { get { return new SolidColorBrush(Surface); } }
        public SolidColorBrush SurfaceAltBrush { get { return new SolidColorBrush(SurfaceAlt); } }
        public SolidColorBrush AccentBrush { get { return new SolidColorBrush(Accent); } }
        public SolidColorBrush TextPrimaryBrush { get { return new SolidColorBrush(TextPrimary); } }
        public SolidColorBrush TextSecondaryBrush { get { return new SolidColorBrush(TextSecondary); } }
        public SolidColorBrush BorderBrush { get { return new SolidColorBrush(BorderColor); } }
    }

    public static class ThemeService
    {
        public static readonly string[] AllThemes = new string[]
        {
            "AMOLED",
            "Dark",
            "Light",
            "System",
            "Midnight",
            "Sunset",
            "Forest"
        };

        public static ThemePalette GetPalette(string themeName)
        {
            string key = string.IsNullOrEmpty(themeName) ? "AMOLED" : themeName;

            if (key == "System")
            {
                bool sysLight = Application.Current != null && Application.Current.RequestedTheme == ApplicationTheme.Light;
                key = sysLight ? "Light" : "Dark";
            }

            switch (key)
            {
                case "Light":
                    return new ThemePalette
                    {
                        Name = "Light",
                        Background = Hex(0xF5, 0xF5, 0xF7),
                        Surface = Hex(0xFF, 0xFF, 0xFF),
                        SurfaceAlt = Hex(0xE8, 0xE8, 0xED),
                        Accent = Hex(0xD3, 0x2F, 0x2F),
                        TextPrimary = Hex(0x11, 0x11, 0x15),
                        TextSecondary = Hex(0x5A, 0x5A, 0x66),
                        BorderColor = Hex(0xD6, 0xD6, 0xDF),
                        IsLight = true
                    };
                case "Dark":
                    return new ThemePalette
                    {
                        Name = "Dark",
                        Background = Hex(0x12, 0x12, 0x16),
                        Surface = Hex(0x1D, 0x1D, 0x24),
                        SurfaceAlt = Hex(0x28, 0x28, 0x32),
                        Accent = Hex(0xEF, 0x53, 0x50),
                        TextPrimary = Hex(0xF5, 0xF5, 0xF8),
                        TextSecondary = Hex(0xA4, 0xA4, 0xB5),
                        BorderColor = Hex(0x32, 0x32, 0x40),
                        IsLight = false
                    };
                case "Midnight":
                    return new ThemePalette
                    {
                        Name = "Midnight",
                        Background = Hex(0x09, 0x10, 0x20),
                        Surface = Hex(0x11, 0x1C, 0x33),
                        SurfaceAlt = Hex(0x1B, 0x2B, 0x4A),
                        Accent = Hex(0x5C, 0x9E, 0xFF),
                        TextPrimary = Hex(0xEC, 0xF3, 0xFF),
                        TextSecondary = Hex(0x8D, 0xA4, 0xC8),
                        BorderColor = Hex(0x24, 0x38, 0x5C),
                        IsLight = false
                    };
                case "Sunset":
                    return new ThemePalette
                    {
                        Name = "Sunset",
                        Background = Hex(0x1A, 0x0D, 0x12),
                        Surface = Hex(0x29, 0x15, 0x1C),
                        SurfaceAlt = Hex(0x3A, 0x1F, 0x28),
                        Accent = Hex(0xFF, 0x70, 0x43),
                        TextPrimary = Hex(0xFF, 0xF0, 0xEB),
                        TextSecondary = Hex(0xC9, 0x9B, 0xA5),
                        BorderColor = Hex(0x4D, 0x29, 0x34),
                        IsLight = false
                    };
                case "Forest":
                    return new ThemePalette
                    {
                        Name = "Forest",
                        Background = Hex(0x0A, 0x16, 0x0F),
                        Surface = Hex(0x13, 0x26, 0x1B),
                        SurfaceAlt = Hex(0x1D, 0x38, 0x28),
                        Accent = Hex(0x4C, 0xAF, 0x50),
                        TextPrimary = Hex(0xEC, 0xF7, 0xEF),
                        TextSecondary = Hex(0x90, 0xB5, 0x9C),
                        BorderColor = Hex(0x27, 0x47, 0x34),
                        IsLight = false
                    };
                default: // AMOLED
                    return new ThemePalette
                    {
                        Name = "AMOLED",
                        Background = Hex(0x00, 0x00, 0x00),
                        Surface = Hex(0x10, 0x10, 0x13),
                        SurfaceAlt = Hex(0x1C, 0x1C, 0x22),
                        Accent = Hex(0xE5, 0x2D, 0x3F),
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0x9E, 0x9E, 0xAA),
                        BorderColor = Hex(0x26, 0x26, 0x2E),
                        IsLight = false
                    };
            }
        }

        private static Color Hex(byte r, byte g, byte b)
        {
            return Color.FromArgb(255, r, g, b);
        }
    }
}
