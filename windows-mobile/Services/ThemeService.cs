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
        public Color AccentDeep { get; set; }
        public Color AccentCoral { get; set; }
        public Color AccentBlush { get; set; }
        public Color TextPrimary { get; set; }
        public Color TextSecondary { get; set; }
        public Color BorderColor { get; set; }
        public bool IsLight { get; set; }

        public SolidColorBrush BackgroundBrush { get { return new SolidColorBrush(Background); } }
        public SolidColorBrush SurfaceBrush { get { return new SolidColorBrush(Surface); } }
        public SolidColorBrush SurfaceAltBrush { get { return new SolidColorBrush(SurfaceAlt); } }
        public SolidColorBrush AccentBrush { get { return new SolidColorBrush(Accent); } }
        public SolidColorBrush AccentDeepBrush { get { return new SolidColorBrush(AccentDeep); } }
        public SolidColorBrush AccentCoralBrush { get { return new SolidColorBrush(AccentCoral); } }
        public SolidColorBrush AccentBlushBrush { get { return new SolidColorBrush(AccentBlush); } }
        public SolidColorBrush TextPrimaryBrush { get { return new SolidColorBrush(TextPrimary); } }
        public SolidColorBrush TextSecondaryBrush { get { return new SolidColorBrush(TextSecondary); } }
        public SolidColorBrush BorderBrush { get { return new SolidColorBrush(BorderColor); } }
    }

    public static class ThemeService
    {
        // Four signature user-selected Metro red hues:
        // #03 Dark Burgundy (#8C0C1F), #06 Metro Crimson (#D61A33),
        // #09 Velvet Coral (#F8697B),  #10 Blush Petal (#FF8FA0)
        public static readonly Color DarkBurgundy = Hex(0x8C, 0x0C, 0x1F);
        public static readonly Color MetroCrimson = Hex(0xD6, 0x1A, 0x33);
        public static readonly Color VelvetCoral  = Hex(0xF8, 0x69, 0x7B);
        public static readonly Color BlushPetal   = Hex(0xFF, 0x8F, 0xA0);

        public static readonly string[] AllThemes = new string[]
        {
            "AMOLED Crimson",
            "Dark Burgundy",
            "Velvet Coral",
            "Blush Petal",
            "Lumia Slate",
            "Metro Light"
        };

        public static ThemePalette GetPalette(string themeName)
        {
            string key = string.IsNullOrEmpty(themeName) ? "AMOLED Crimson" : themeName.Trim();

            if (key == "System")
            {
                bool sysLight = Application.Current != null && Application.Current.RequestedTheme == ApplicationTheme.Light;
                key = sysLight ? "Metro Light" : "AMOLED Crimson";
            }
            else if (key == "AMOLED") key = "AMOLED Crimson";
            else if (key == "Dark") key = "Lumia Slate";
            else if (key == "Light") key = "Metro Light";

            switch (key)
            {
                case "Metro Light":
                    return new ThemePalette
                    {
                        Name = "Metro Light",
                        Background = Hex(0xFF, 0xFF, 0xFF),
                        Surface = Hex(0xF3, 0xF3, 0xF5),
                        SurfaceAlt = Hex(0xE6, 0xE6, 0xEA),
                        Accent = MetroCrimson,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0x00, 0x00, 0x00),
                        TextSecondary = Hex(0x5A, 0x5A, 0x66),
                        BorderColor = Hex(0xD4, 0xD4, 0xDC),
                        IsLight = true
                    };
                case "Lumia Slate":
                    return new ThemePalette
                    {
                        Name = "Lumia Slate",
                        Background = Hex(0x12, 0x12, 0x16),
                        Surface = Hex(0x1B, 0x1B, 0x22),
                        SurfaceAlt = Hex(0x26, 0x26, 0x30),
                        Accent = MetroCrimson,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0xA2, 0xA2, 0xB2),
                        BorderColor = Hex(0x32, 0x32, 0x40),
                        IsLight = false
                    };
                case "Dark Burgundy":
                    return new ThemePalette
                    {
                        Name = "Dark Burgundy",
                        Background = Hex(0x00, 0x00, 0x00),
                        Surface = Hex(0x0E, 0x06, 0x08),
                        SurfaceAlt = Hex(0x1D, 0x0A, 0x0F),
                        Accent = DarkBurgundy,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0xB8, 0x9A, 0xA0),
                        BorderColor = Hex(0x38, 0x14, 0x1C),
                        IsLight = false
                    };
                case "Velvet Coral":
                    return new ThemePalette
                    {
                        Name = "Velvet Coral",
                        Background = Hex(0x00, 0x00, 0x00),
                        Surface = Hex(0x0D, 0x0B, 0x0D),
                        SurfaceAlt = Hex(0x1C, 0x16, 0x19),
                        Accent = VelvetCoral,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0xB0, 0x9E, 0xA4),
                        BorderColor = Hex(0x36, 0x22, 0x28),
                        IsLight = false
                    };
                case "Blush Petal":
                    return new ThemePalette
                    {
                        Name = "Blush Petal",
                        Background = Hex(0x00, 0x00, 0x00),
                        Surface = Hex(0x0E, 0x0C, 0x0E),
                        SurfaceAlt = Hex(0x1E, 0x18, 0x1C),
                        Accent = BlushPetal,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0xB8, 0xA6, 0xAE),
                        BorderColor = Hex(0x3B, 0x26, 0x2E),
                        IsLight = false
                    };
                default: // AMOLED Crimson
                    return new ThemePalette
                    {
                        Name = "AMOLED Crimson",
                        Background = Hex(0x00, 0x00, 0x00),
                        Surface = Hex(0x0C, 0x0C, 0x10),
                        SurfaceAlt = Hex(0x18, 0x18, 0x20),
                        Accent = MetroCrimson,
                        AccentDeep = DarkBurgundy,
                        AccentCoral = VelvetCoral,
                        AccentBlush = BlushPetal,
                        TextPrimary = Hex(0xFF, 0xFF, 0xFF),
                        TextSecondary = Hex(0x9A, 0x9A, 0xA6),
                        BorderColor = Hex(0x28, 0x28, 0x34),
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
