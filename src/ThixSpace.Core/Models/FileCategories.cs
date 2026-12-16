namespace ThixSpace.Core.Models;

/// <summary>The kinds of files the map colours. The order is the order of the colours (<see cref="FileCategories.Palette"/>).</summary>
public enum FileCategory
{
    Video = 0,
    Image = 1,
    Audio = 2,
    Document = 3,
    Archive = 4,
    Program = 5,
    Development = 6,
    System = 7,
    Other = 8,
}

/// <summary>One kind of file: its name (German, English), the colour of its tiles in light and dark mode and its icon of the sprite.</summary>
public sealed record FileCategoryInfo(FileCategory Category, string GermanName, string EnglishName, string LightColor, string DarkColor, string Icon)
{
    /// <summary>The name shown (legend, list, tool tip) in the language in force; never stored or compared.</summary>
    public string Name => T(GermanName, EnglishName);
}

/// <summary>
/// Which kind a file is (by its extension) and the colours of the kinds on the map. The colours are DATA, not chrome: the
/// validated categorical palette of the data-viz method (eight hues in a fixed order, light and dark stepped apart, the
/// adjacent pairs safe for colour blindness); the ninth kind "Sonstige" is the neutral grey, never a ninth hue. Everything
/// else of the window takes its colours from MatDesktop's theme. Identity never rests on colour alone: the legend names
/// every kind, the tool tip and the list say the kind of each file.
/// </summary>
public static class FileCategories
{
    public static readonly IReadOnlyList<FileCategoryInfo> Palette =
    [
        new(FileCategory.Video, "Videos", "Videos", "#2a78d6", "#3987e5", "tv"),
        new(FileCategory.Image, "Bilder", "Images", "#eb6834", "#d95926", "image"),
        new(FileCategory.Audio, "Audio", "Audio", "#1baf7a", "#199e70", "volume"),
        new(FileCategory.Document, "Dokumente", "Documents", "#eda100", "#c98500", "file-text"),
        new(FileCategory.Archive, "Archive", "Archives", "#e87ba4", "#d55181", "archive"),
        new(FileCategory.Program, "Programme", "Programs", "#008300", "#0ca30c", "box"),
        new(FileCategory.Development, "Entwicklung", "Development", "#6250d6", "#9085e9", "code"),
        new(FileCategory.System, "System & Cache", "System & cache", "#e34948", "#e66767", "settings"),
        new(FileCategory.Other, "Sonstige", "Other", "#a3a29c", "#6b6a64", "file"),
    ];

    /// <summary>The diverging colours of "Veränderung": shrunk (blue) ↔ unchanged (grey) ↔ grown (red), per mode.</summary>
    public static readonly (string Shrunk, string Neutral, string Grown) ChangeLight = ("#2a78d6", "#e4e3de", "#e34948");

    public static readonly (string Shrunk, string Neutral, string Grown) ChangeDark = ("#3987e5", "#383835", "#e66767");

    /// <summary>The ink of a label inside a light fill (yellow, the light greys).</summary>
    public const string LabelOnLightFill = "#0b0b0b";

    /// <summary>The ink of a label inside every other fill.</summary>
    public const string LabelOnDarkFill = "#ffffff";

    private static readonly Dictionary<string, FileCategory> ByExtension = Build();

    public static FileCategoryInfo Info(FileCategory category) => Palette[(int)category];

    /// <summary>The kind of a file by its extension (small letters, no dot).</summary>
    public static FileCategory Of(string extension) =>
        ByExtension.TryGetValue(extension, out var category) ? category : FileCategory.Other;

    public static FileCategory Of(ScanNode node) => node.IsFile ? Of(node.Extension) : FileCategory.Other;

    /// <summary>"report.PDF" → "pdf", ".gitignore" → "gitignore", "Makefile" → "".</summary>
    public static string ExtensionOf(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        if (dot < 0 || dot == fileName.Length - 1)
        {
            return "";
        }

        var extension = fileName[(dot + 1)..];
        return extension.Length > 12 ? "" : string.Intern(extension.ToLowerInvariant());
    }

    private static Dictionary<string, FileCategory> Build()
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.Ordinal);
        void Add(FileCategory category, string extensions)
        {
            foreach (var extension in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                map[extension] = category;
            }
        }

        Add(FileCategory.Video, "mp4 m4v mkv mov avi wmv webm mpg mpeg mts m2ts ts vob flv 3gp braw r3d mxf prores");
        Add(FileCategory.Image, "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 cr3 nef arw dng orf rw2 psd psb ai svg ico xcf kra exr hdr");
        Add(FileCategory.Audio, "mp3 wav flac aac m4a ogg opus wma aiff aif alac mid midi amr");
        Add(FileCategory.Document, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt md csv epub mobi pages numbers key one msg eml pst ost vsdx xps");
        Add(FileCategory.Archive, "zip 7z rar tar gz tgz bz2 xz zst lz4 cab iso img dmg vhd vhdx vmdk qcow2 wim esd bak tib");
        Add(FileCategory.Program, "exe dll msi msix appx sys app pkg deb rpm apk ipa jar so dylib bin com bundle framework");
        Add(FileCategory.Development, "cs csproj sln slnx js ts tsx jsx json xml yml yaml py java kt go rs c h cpp hpp swift m mm rb php html css scss sql sh ps1 bat gradle lock pdb obj class wasm node ipynb");
        Add(FileCategory.System, "log tmp temp cache dat db sqlite sqlite3 ldf mdf etl dmp mdmp evtx pf blf regtrans-ms swp vdi hiberfil pagefile cab_ msp");
        return map;
    }
}
