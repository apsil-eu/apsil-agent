using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;

namespace Apsil.Agent.App.Theme
{
    /// <summary>
    /// Loads bundled SIL OFL fonts (Chakra Petch, IBM Plex Sans, IBM Plex Mono)
    /// by scanning fonts\ up to 3 parent levels above BaseDirectory, with clean
    /// system font fallback (Segoe UI / Consolas) and deterministic Dispose().
    /// </summary>
    public sealed class ApsilFonts : IDisposable
    {
        private PrivateFontCollection _collection;
        private FontFamily _displayBoldFamily;
        private FontFamily _displaySemiBoldFamily;
        private FontFamily _bodyRegularFamily;
        private FontFamily _bodySemiBoldFamily;
        private FontFamily _monoRegularFamily;
        private FontFamily _monoSemiBoldFamily;
        private bool _disposed;

        public bool UsingCustomFonts { get; private set; }
        public string LoadedFontsDirectory { get; private set; }

        public Font DisplayTitle { get; private set; }
        public Font DisplayHero { get; private set; }
        public Font DisplaySection { get; private set; }
        public Font NavLabel { get; private set; }
        public Font Body { get; private set; }
        public Font BodyBold { get; private set; }
        public Font BodySmall { get; private set; }
        public Font Button { get; private set; }
        public Font Mono { get; private set; }
        public Font MonoBold { get; private set; }
        public Font MonoSmall { get; private set; }
        public Font MonoMetric { get; private set; }
        public Font Pill { get; private set; }

        public ApsilFonts()
        {
            LoadFontFamilies();
            BuildCachedFonts();
        }

        public Font CreateDisplay(float sizePt, bool bold = true)
        {
            ThrowIfDisposed();
            FontFamily fam = bold ? _displayBoldFamily : _displaySemiBoldFamily;
            FontStyle style = bold
                ? FontStyle.Bold
                : (_displaySemiBoldFamily == FontFamily.GenericSansSerif || IsSystemFallback(_displaySemiBoldFamily)
                    ? FontStyle.Bold
                    : FontStyle.Regular);
            return SafeCreateFont(fam, "Segoe UI", sizePt, style);
        }

        public Font CreateBody(float sizePt, bool semiBold = false)
        {
            ThrowIfDisposed();
            FontFamily fam = semiBold ? _bodySemiBoldFamily : _bodyRegularFamily;
            FontStyle style = semiBold && IsSystemFallback(fam) ? FontStyle.Bold : FontStyle.Regular;
            return SafeCreateFont(fam, "Segoe UI", sizePt, style);
        }

        public Font CreateMono(float sizePt, bool semiBold = false)
        {
            ThrowIfDisposed();
            FontFamily fam = semiBold ? _monoSemiBoldFamily : _monoRegularFamily;
            FontStyle style = semiBold && IsSystemFallback(fam) ? FontStyle.Bold : FontStyle.Regular;
            return SafeCreateFont(fam, "Consolas", sizePt, style);
        }

        private void LoadFontFamilies()
        {
            string fontsDir = FindFontsDirectory(AppDomain.CurrentDomain.BaseDirectory, 3);
            if (!string.IsNullOrEmpty(fontsDir))
            {
                try
                {
                    PrivateFontCollection pfc = new PrivateFontCollection();
                    string[] files = new[]
                    {
                        "ChakraPetch-Bold.ttf",
                        "ChakraPetch-SemiBold.ttf",
                        "IBMPlexSans-Regular.ttf",
                        "IBMPlexSans-SemiBold.ttf",
                        "IBMPlexMono-Regular.ttf",
                        "IBMPlexMono-SemiBold.ttf"
                    };

                    int loadedCount = 0;
                    for (int i = 0; i < files.Length; i++)
                    {
                        string path = Path.Combine(fontsDir, files[i]);
                        if (File.Exists(path))
                        {
                            pfc.AddFontFile(path);
                            loadedCount++;
                        }
                    }

                    if (loadedCount > 0)
                    {
                        _collection = pfc;
                        LoadedFontsDirectory = fontsDir;
                        _displayBoldFamily = FindFamily(pfc, "Chakra Petch");
                        _displaySemiBoldFamily = FindFamily(pfc, "Chakra Petch SemiBold") ?? _displayBoldFamily;
                        _bodyRegularFamily = FindFamily(pfc, "IBM Plex Sans");
                        _bodySemiBoldFamily = FindFamily(pfc, "IBM Plex Sans SmBld")
                            ?? FindFamily(pfc, "IBM Plex Sans SemiBold")
                            ?? _bodyRegularFamily;
                        _monoRegularFamily = FindFamily(pfc, "IBM Plex Mono");
                        _monoSemiBoldFamily = FindFamily(pfc, "IBM Plex Mono SemiBold") ?? _monoRegularFamily;
                        UsingCustomFonts = (_displayBoldFamily != null || _bodyRegularFamily != null || _monoRegularFamily != null);
                    }
                    else
                    {
                        pfc.Dispose();
                    }
                }
                catch
                {
                    if (_collection != null)
                    {
                        _collection.Dispose();
                        _collection = null;
                    }
                    LoadedFontsDirectory = null;
                    UsingCustomFonts = false;
                }
            }
        }

        private void BuildCachedFonts()
        {
            DisplayTitle = CreateDisplay(13.5f, true);
            DisplayHero = CreateDisplay(11.5f, true);
            DisplaySection = CreateDisplay(9.25f, false);
            NavLabel = CreateDisplay(8.25f, false);
            Body = CreateBody(9.0f, false);
            BodyBold = CreateBody(9.0f, true);
            BodySmall = CreateBody(8.25f, false);
            Button = CreateBody(9.0f, true);
            Mono = CreateMono(8.5f, false);
            MonoBold = CreateMono(8.5f, true);
            MonoSmall = CreateMono(7.75f, false);
            MonoMetric = CreateMono(10.0f, true);
            Pill = CreateMono(7.75f, true);
        }

        private static string FindFontsDirectory(string startDir, int maxParentLevels)
        {
            if (string.IsNullOrEmpty(startDir)) return null;
            DirectoryInfo current = new DirectoryInfo(startDir);
            for (int level = 0; level <= maxParentLevels && current != null; level++)
            {
                string candidate = Path.Combine(current.FullName, "fonts");
                if (Directory.Exists(candidate) && Directory.GetFiles(candidate, "*.ttf").Length > 0)
                {
                    return candidate;
                }
                current = current.Parent;
            }
            return null;
        }

        private static FontFamily FindFamily(PrivateFontCollection pfc, string exactName)
        {
            if (pfc == null) return null;
            FontFamily[] families = pfc.Families;
            for (int i = 0; i < families.Length; i++)
            {
                if (string.Equals(families[i].Name, exactName, StringComparison.OrdinalIgnoreCase))
                {
                    return families[i];
                }
            }
            return null;
        }

        private bool IsSystemFallback(FontFamily family)
        {
            return family == null;
        }

        private static Font SafeCreateFont(FontFamily family, string fallbackName, float sizePt, FontStyle style)
        {
            if (family != null)
            {
                try
                {
                    return new Font(family, sizePt, style, GraphicsUnit.Point);
                }
                catch
                {
                    try
                    {
                        return new Font(family, sizePt, FontStyle.Regular, GraphicsUnit.Point);
                    }
                    catch
                    {
                        // Fall through to system font.
                    }
                }
            }
            return new Font(fallbackName, sizePt, style, GraphicsUnit.Point);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ApsilFonts));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            DisposeFont(DisplayTitle); DisplayTitle = null;
            DisposeFont(DisplayHero); DisplayHero = null;
            DisposeFont(DisplaySection); DisplaySection = null;
            DisposeFont(NavLabel); NavLabel = null;
            DisposeFont(Body); Body = null;
            DisposeFont(BodyBold); BodyBold = null;
            DisposeFont(BodySmall); BodySmall = null;
            DisposeFont(Button); Button = null;
            DisposeFont(Mono); Mono = null;
            DisposeFont(MonoBold); MonoBold = null;
            DisposeFont(MonoSmall); MonoSmall = null;
            DisposeFont(MonoMetric); MonoMetric = null;
            DisposeFont(Pill); Pill = null;

            if (_collection != null)
            {
                _collection.Dispose();
                _collection = null;
            }
        }

        private static void DisposeFont(Font font)
        {
            if (font != null) font.Dispose();
        }
    }
}
