using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Iap2Loc.Protocol;

namespace Iap2Loc.Engine;

/// <summary>
/// The single file next to the executable: accessory identity and saved points.
///
/// The serial rotates on every start, because iOS keeps per-accessory location state and drops
/// fixes from an accessory whose last known position is far away. The Bluetooth address is
/// generated once and then reused, so the link still belongs to the same paired device.
/// </summary>
internal sealed class AppConfig
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object _gate = new();

    public bool RandomizeIdentity { get; set; } = true;

    public bool RandomizeAdapter { get; set; } = true;

    public AccessoryProfile Accessory { get; set; } = AccessoryProfile.Default;

    public List<Favorite> Favorites { get; set; } = new();

    // Persist only the local folder path; never copy or serialize identity material.
    public string? MfiIdentityDirectory { get; set; }

    /// <summary>Runtime switch for --fixed-identity; never written to the file.</summary>
    [JsonIgnore]
    public bool RotateIdentityOnStart { get; set; } = true;

    /// <summary>Runtime switch for --fixed-adapter; never written to the file.</summary>
    [JsonIgnore]
    public bool UseAdapterOverride { get; set; } = true;

    [JsonIgnore]
    public AccessoryProfile EffectiveProfile =>
        RandomizeAdapter && UseAdapterOverride ? Accessory : Accessory with { AdapterAddress = null };

    [JsonIgnore]
    public string FilePath { get; private set; } = DefaultPath;

    /// <summary>
    /// iap2loc.json next to the executable; on macOS ~/Library/Application Support/iap2loc-mac-test,
    /// because files written into a signed .app bundle break its signature.
    /// </summary>
    public static string DefaultPath => OperatingSystem.IsMacOS()
        ? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iap2loc-mac-test", "iap2loc.json")
        : Path.Combine(AppContext.BaseDirectory, "iap2loc.json");

    public static AppConfig Load(string? path)
    {
        var config = new AppConfig
        {
            FilePath = string.IsNullOrWhiteSpace(path) ? DefaultPath : Path.GetFullPath(path),
        };

        try
        {
            if (!File.Exists(config.FilePath))
            {
                return config;
            }

            var loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(config.FilePath), Json);
            if (loaded is null)
            {
                return config;
            }

            loaded.FilePath = config.FilePath;
            loaded.Accessory = (loaded.Accessory ?? AccessoryProfile.Default).Sanitize();
            loaded.Favorites ??= new List<Favorite>();
            return loaded;
        }
        catch (Exception ex)
        {
            Log.Warn($"配置文件无法读取，改用默认值：{ex.Message}");
            return config;
        }
    }

    /// <summary>Rotates the identity and fills in the adapter address on first run, then persists both.</summary>
    public void PrepareForRun(byte[]? localAdapter)
    {
        lock (_gate)
        {
            if (RandomizeIdentity && RotateIdentityOnStart)
            {
                Accessory = Accessory.Rotate();
            }

            if (RandomizeAdapter && UseAdapterOverride && Accessory.AdapterOverride() is null)
            {
                Accessory = Accessory with { AdapterAddress = AccessoryProfile.RandomAdapterAddress(localAdapter) };
            }

            Log.Info($"配置 {FilePath}");
            Log.Info($"配件身份 {EffectiveProfile.Serial}，蓝牙地址 {EffectiveProfile.AdapterAddress ?? "本机"}");
            SaveLocked();
        }
    }

    /// <summary>Rotates the identity and the reported adapter address together, then persists both.</summary>
    public AccessoryProfile RotateIdentity(byte[]? localAdapter)
    {
        lock (_gate)
        {
            var next = Accessory.Rotate();
            if (RandomizeAdapter && UseAdapterOverride)
            {
                next = next with { AdapterAddress = AccessoryProfile.RandomAdapterAddress(localAdapter) };
            }

            Accessory = next;
            SaveLocked();
            return EffectiveProfile;
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            SaveLocked();
        }
    }

    public MfiDirectoryState MfiDirectorySnapshot()
    {
        lock (_gate)
        {
            return InspectMfiDirectory(MfiIdentityDirectory);
        }
    }

    public MfiDirectoryState SetMfiIdentityDirectory(string directory)
    {
        string? normalized = null;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var input = directory.Trim();
            if (input == "~" || input.StartsWith("~/", StringComparison.Ordinal))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                input = input == "~" ? home : Path.Combine(home, input[2..]);
            }

            if (!Path.IsPathFullyQualified(input))
                throw new ArgumentException("请输入 Mac 上的绝对目录路径（支持 ~/）。");

            normalized = Path.GetFullPath(input);
        }

        var checkedState = InspectMfiDirectory(normalized);
        if (normalized is not null && !checkedState.Valid)
            throw new ArgumentException(checkedState.ValidationMessage);

        lock (_gate)
        {
            var previous = MfiIdentityDirectory;
            MfiIdentityDirectory = normalized;
            if (!SaveLocked())
            {
                MfiIdentityDirectory = previous;
                throw new InvalidOperationException("无法保存本地配置，请检查配置目录权限。");
            }

            return checkedState;
        }
    }

    private static MfiDirectoryState InspectMfiDirectory(string? directory)
    {
        var result = MfiIdentityValidation.Check(directory);
        return new MfiDirectoryState(directory, result.FilesPresent, result.Valid, result.Message, result.ExpiresOn);
    }

    public sealed record MfiDirectoryState(string? Directory, bool FilesPresent, bool Valid, string ValidationMessage, string? ExpiresOn);

    public IReadOnlyList<Favorite> FavoritesSnapshot()
    {
        lock (_gate)
        {
            return Favorites.ToArray();
        }
    }

    public Favorite AddFavorite(string? name, double latitude, double longitude, double? altitude, double? accuracy)
    {
        var label = string.IsNullOrWhiteSpace(name) ? $"{latitude:F4}, {longitude:F4}" : name.Trim();
        var favorite = new Favorite(
            Guid.NewGuid().ToString("N")[..8], label, latitude, longitude, altitude, accuracy);

        lock (_gate)
        {
            Favorites.Insert(0, favorite);
            if (Favorites.Count > 200)
            {
                Favorites.RemoveRange(200, Favorites.Count - 200);
            }

            SaveLocked();
        }

        return favorite;
    }

    public bool RemoveFavorite(string id)
    {
        lock (_gate)
        {
            var removed = Favorites.RemoveAll(item => item.Id == id) > 0;
            if (removed)
            {
                SaveLocked();
            }

            return removed;
        }
    }

    private bool SaveLocked()
    {
        var temporaryPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, Json));
            File.Move(temporaryPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"配置保存失败（{FilePath}）：{ex.Message}");
            return false;
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { /* Best-effort cleanup. */ }
        }
    }
}
