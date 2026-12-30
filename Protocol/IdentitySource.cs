namespace Iap2Loc.Protocol;

/// <summary>
/// Resolves signing material directly from the configured local directory.
/// No embedded identity provider or machine-specific validation is involved.
/// </summary>
internal static class IdentitySource
{
    public static MfiSigner? Resolve(string? directory, out string description)
    {
        if (!string.IsNullOrWhiteSpace(directory))
        {
            description = $"文件 {Path.GetFullPath(directory)}";
            return MfiSigner.Load(directory);
        }

        description = "无";
        return null;
    }
}
