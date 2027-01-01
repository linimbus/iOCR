// iOCR - OCR model profile catalog, download package names and install location helpers.
using System.IO;

namespace iOCR.App;

/// <summary>Describes one selectable RapidOCR model profile and the files it needs.</summary>
public sealed record ModelProfile(
    string Id,
    string EngineName,
    string Det,
    string Rec,
    string Dict,
    string Cls,
    bool Bundled,
    string PackageAssetName)
{
    public IReadOnlyList<string> RequiredFiles => [Det, Rec, Dict, Cls];

    public bool IsInstalled(string directory) =>
        RequiredFiles.All(file => File.Exists(Path.Combine(directory, file)));
}

/// <summary>
/// Single source of truth for model file names, availability and install directory.
/// The default program package ships only the mobile profile; small, medium and server are
/// downloaded on demand as standalone zip packages.
/// </summary>
public static class ModelCatalog
{
    public const string ModelMobile = "mobile";
    public const string ModelSmall = "small";
    public const string ModelMedium = "medium";
    public const string ModelServer = "server";

    public const string ClsModelFile = "ch_ppocr_mobile_v2.0_cls_mobile.onnx";
    public const string SmallPackageAssetName = "iOCR-models-small.zip";
    public const string MediumPackageAssetName = "iOCR-models-medium.zip";
    public const string ServerPackageAssetName = "iOCR-models-server.zip";
    public const string ModelReleaseApiUrl = "https://api.github.com/repos/linimbus/iOCR/releases/latest";

    public static readonly ModelProfile Mobile = new(
        ModelMobile,
        "RapidOCR (PP-OCRv5 mobile)",
        "ch_PP-OCRv5_det_mobile.onnx",
        "ch_PP-OCRv5_rec_mobile.onnx",
        "ppocrv5_dict.txt",
        ClsModelFile,
        Bundled: true,
        PackageAssetName: string.Empty);

    public static readonly ModelProfile Small = new(
        ModelSmall,
        "RapidOCR (PP-OCRv6 small)",
        "PP-OCRv6_det_small.onnx",
        "PP-OCRv6_rec_small.onnx",
        "ppocrv6_dict.txt",
        ClsModelFile,
        Bundled: false,
        PackageAssetName: SmallPackageAssetName);

    public static readonly ModelProfile Medium = new(
        ModelMedium,
        "RapidOCR (PP-OCRv6 medium)",
        "PP-OCRv6_det_medium.onnx",
        "PP-OCRv6_rec_medium.onnx",
        "ppocrv6_dict.txt",
        ClsModelFile,
        Bundled: false,
        PackageAssetName: MediumPackageAssetName);

    public static readonly ModelProfile Server = new(
        ModelServer,
        "RapidOCR (PP-OCRv5 server)",
        "ch_PP-OCRv5_det_server.onnx",
        "ch_PP-OCRv5_rec_server.onnx",
        "ppocrv5_dict.txt",
        ClsModelFile,
        Bundled: false,
        PackageAssetName: ServerPackageAssetName);

    public static IReadOnlyList<ModelProfile> Profiles => [Mobile, Small, Medium, Server];

    /// <summary>Canonical target directory for downloaded model files.</summary>
    public static string InstallDirectory
    {
        get
        {
            string? envDir = Environment.GetEnvironmentVariable("IRECORD_OCR_MODEL_DIR");
            if (!string.IsNullOrWhiteSpace(envDir))
                return Path.GetFullPath(envDir.Trim());
            return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "models"));
        }
    }

    /// <summary>Normalizes a profile id; unknown values fall back to the bundled mobile profile.</summary>
    public static string Normalize(string? value)
    {
        string text = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (text == ModelSmall)
            return ModelSmall;
        if (text == ModelMedium)
            return ModelMedium;
        if (text == ModelServer)
            return ModelServer;
        return ModelMobile;
    }

    /// <summary>Returns null for unknown ids so callers can apply their own default.</summary>
    public static ModelProfile? Find(string? value)
    {
        string text = (value ?? string.Empty).Trim().ToLowerInvariant();
        return text switch
        {
            ModelMobile => Mobile,
            ModelSmall => Small,
            ModelMedium => Medium,
            ModelServer => Server,
            _ => null
        };
    }

    public static ModelProfile Get(string? value) => Find(value) ?? Mobile;

    public static bool IsInstalled(string? value) =>
        FindInstalledDirectory(Get(value)) != null;

    /// <summary>
    /// Returns the first directory that contains every required file of the profile,
    /// checking the canonical models directory, legacy models\ocr layout and the
    /// IRECORD_OCR_MODEL_DIR override.
    /// </summary>
    public static string? FindInstalledDirectory(ModelProfile profile)
    {
        foreach (string candidate in CandidateDirectories())
        {
            if (profile.IsInstalled(candidate))
                return Path.GetFullPath(candidate);
        }
        return null;
    }

    /// <summary>Directories searched when loading models, in priority order.</summary>
    public static IEnumerable<string> CandidateDirectories()
    {
        string? envDir = Environment.GetEnvironmentVariable("IRECORD_OCR_MODEL_DIR");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
            yield return Path.GetFullPath(envDir.Trim());

        string baseDir = AppContext.BaseDirectory;
        foreach (string root in EnumerateRoots(baseDir))
        {
            yield return Path.Combine(root, "models");
            yield return Path.Combine(root, "models", "ocr");
        }

        string cwd = Environment.CurrentDirectory;
        if (!string.Equals(Path.GetFullPath(cwd), Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase))
        {
            yield return Path.Combine(cwd, "models");
            yield return Path.Combine(cwd, "models", "ocr");
        }
    }

    private static IEnumerable<string> EnumerateRoots(string baseDir)
    {
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 10 && dir != null; i++)
        {
            yield return dir.FullName;
            dir = dir.Parent;
        }
    }

    /// <summary>Gives an API model name such as rapidocr-server, or a bare profile id.</summary>
    public static ModelProfile? FromApiModelName(string? requestedModel)
    {
        if (string.IsNullOrWhiteSpace(requestedModel))
            return null;
        string value = requestedModel.Trim().ToLowerInvariant();
        // Check "server"/"medium" before the version tags so e.g. "PP-OCRv6 medium" maps to medium.
        if (value.Contains("server", StringComparison.Ordinal))
            return Server;
        if (value.Contains("medium", StringComparison.Ordinal))
            return Medium;
        if (value.Contains("mobile", StringComparison.Ordinal) || value.Contains("v5", StringComparison.Ordinal))
            return Mobile;
        if (value.Contains("small", StringComparison.Ordinal) || value.Contains("v6", StringComparison.Ordinal))
            return Small;
        return Find(value);
    }
}
