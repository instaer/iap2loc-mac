using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Iap2Loc.Engine;

/// <summary>Updates an installed macOS bundle from this project's public GitHub Releases.</summary>
internal sealed class AppUpdater
{
    private const string Repository = "instaer/iap2loc-mac";
    private const string DmgName = "iap2loc-mac-arm64.dmg";
    private const string ChecksumName = "SHA256SUMS";
    private const long MaxDmgBytes = 256L * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly Version Current = ReadCurrentVersion();

    private readonly object _gate = new();
    private readonly string? _app;
    private readonly string _resultPath;
    private readonly int _port;
    private readonly Action _shutdown;
    private Release? _release;
    private string _phase = "idle";
    private string _message = "点击检查更新。";

    static AppUpdater()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("iap2loc-mac/" + Current);
    }

    public AppUpdater(int port, string configPath, Action shutdown)
    {
        _port = port;
        _shutdown = shutdown;
        _app = InstalledBundle();
        _resultPath = Path.Combine(Path.GetDirectoryName(configPath)!, "update-result.txt");
        try
        {
            if (File.Exists(_resultPath)) _message = File.ReadAllText(_resultPath).Trim();
        }
        catch { /* The updater status is still usable without the result file. */ }
    }

    public UpdateState Snapshot()
    {
        lock (_gate)
        {
            var message = _message;
            if (_phase == "idle")
            {
                try { if (File.Exists(_resultPath)) message = File.ReadAllText(_resultPath).Trim(); } catch { }
            }
            return new(Current.ToString(), _release?.Version.ToString(), _phase, message,
                _app is not null, _phase == "available" && _app is not null);
        }
    }

    private bool Busy => _phase is "checking" or "downloading" or "verifying" or "restarting";

    public UpdateState Check()
    {
        lock (_gate)
        {
            if (Busy) return Snapshot();
            _release = null;
            _phase = "checking";
            _message = "正在检查 GitHub Release…";
            _ = Task.Run(CheckAsync);
            return Snapshot();
        }
    }

    public UpdateState Install()
    {
        lock (_gate)
        {
            if (Busy) return Snapshot();
            if (_release is not { } release || release.Version <= Current)
            {
                _phase = "error";
                _message = "请先检查是否有新版。";
                return Snapshot();
            }

            if (_app is null)
            {
                _phase = "error";
                _message = "请先将 App 安装到可写目录，再使用自动更新。";
                return Snapshot();
            }

            _phase = "downloading";
            _message = "正在下载新版安装包…";
            _ = Task.Run(() => InstallAsync(release, _app));
            return Snapshot();
        }
    }

    private void SetStatus(string phase, string message)
    {
        lock (_gate)
        {
            _phase = phase;
            _message = message;
        }
    }

    private async Task CheckAsync()
    {
        try
        {
            using var response = await Http.GetAsync("https://api.github.com/repos/" + Repository + "/releases/latest");
            if ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)
                throw new InvalidOperationException("GitHub 请求频率受限，请稍后再试。");
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var release = ParseRelease(document.RootElement);
            lock (_gate)
            {
                _release = release;
                _phase = release.Version > Current ? "available" : "current";
                _message = release.Version > Current
                    ? (_app is not null
                        ? "发现 v" + release.Version + "，更新时应用会自动重启并断开当前连接。"
                        : "发现 v" + release.Version + "，请先安装 App 到可写目录。")
                    : "已是最新版本。";
            }
        }
        catch (Exception ex)
        {
            SetStatus("error", ex is InvalidOperationException ? ex.Message : "检查更新失败，请检查 Mac 的网络连接后重试。");
        }
    }

    private static Release ParseRelease(JsonElement element)
    {
        var tag = element.GetProperty("tag_name").GetString() ?? "";
        if (element.GetProperty("draft").GetBoolean() || element.GetProperty("prerelease").GetBoolean() ||
            !Regex.IsMatch(tag, @"^v[0-9]+\.[0-9]+\.[0-9]+$") ||
            !Version.TryParse(tag[1..], out var version))
            throw new InvalidOperationException("GitHub 最新版本不是有效的正式版本。");

        JsonElement? dmg = null;
        JsonElement? sums = null;
        foreach (var asset in element.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name == DmgName) dmg = asset;
            else if (name == ChecksumName) sums = asset;
        }

        if (dmg is not { } package || sums is null)
            throw new InvalidOperationException("新版缺少 macOS 安装包或 SHA256 校验文件。");

        var length = package.GetProperty("size").GetInt64();
        if (length <= 0 || length > MaxDmgBytes)
            throw new InvalidOperationException("新版安装包大小无效。");

        var digest = package.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
        if (digest is not null && !Regex.IsMatch(digest, @"^sha256:[a-fA-F0-9]{64}$"))
            throw new InvalidOperationException("新版安装包的 GitHub 校验值无效。");
        return new Release(version, tag, length, digest?[7..]);
    }

    private async Task InstallAsync(Release release, string app)
    {
        var temp = Path.Combine(Path.GetTempPath(), "iap2loc-download-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(Path.GetDirectoryName(app)!, ".iap2loc-update-" + Guid.NewGuid().ToString("N"));
        var mount = Path.Combine(temp, "mount");
        var handedOff = false;
        var mounted = false;

        try
        {
            if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture !=
                System.Runtime.InteropServices.Architecture.Arm64)
                throw new InvalidOperationException("当前 Release 仅提供 Apple Silicon 安装包。");

            Directory.CreateDirectory(temp);
            try { Directory.CreateDirectory(stage); }
            catch { throw new InvalidOperationException("无法在 App 所在目录创建更新文件，请确认应用已安装到可写目录。"); }

            var root = "https://github.com/" + Repository + "/releases/download/" + release.Tag + "/";
            var dmg = Path.Combine(temp, DmgName);
            using (var response = await Http.GetAsync(root + DmgName, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                await using var output = new FileStream(dmg, FileMode.CreateNew, FileAccess.Write);
                var buffer = new byte[128 * 1024];
                long total = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
                {
                    total += count;
                    if (total > release.Length) throw new InvalidOperationException("安装包大小与 Release 不一致。");
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                }
                if (total != release.Length) throw new InvalidOperationException("安装包下载不完整。");
            }

            SetStatus("verifying", "正在校验安装包、签名和版本…");
            var sums = await Http.GetStringAsync(root + ChecksumName);
            var expected = ReadChecksum(sums, DmgName);
            await using (var file = File.OpenRead(dmg))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(file));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
                    (release.Digest is not null && !actual.Equals(release.Digest, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("安装包 SHA256 校验失败，未更改应用。");
            }

            Directory.CreateDirectory(mount);
            // Detach even if attach starts mounting but exits with an error.
            mounted = true;
            await RunAsync("/usr/bin/hdiutil", "无法挂载新版 DMG。", "attach", "-readonly", "-nobrowse", "-mountpoint", mount, dmg);

            var bundle = Path.Combine(mount, "iap2loc-mac.app");
            var staged = Path.Combine(stage, "new.app");
            if (!Directory.Exists(bundle)) throw new InvalidOperationException("新版 DMG 内未找到应用。");
            await RunAsync("/usr/bin/ditto", "无法复制新版 App。", bundle, staged);
            await VerifyBundleAsync(app, staged, release.Version);
            await RunAsync("/usr/bin/hdiutil", "无法卸载新版 DMG。", "detach", mount);
            mounted = false;
            try { Directory.Delete(temp, true); } catch { }

            // The helper stays outside the running bundle and only runs after the old process exits.
            var script = Path.Combine(stage, "install.sh");
            File.WriteAllText(script, InstallScript);
            Directory.CreateDirectory(Path.GetDirectoryName(_resultPath)!);
            File.WriteAllText(_resultPath, "正在安装新版…");

            var restartArgs = Environment.GetCommandLineArgs().Skip(1).ToList();
            if (restartArgs.Count > 0)
            {
                restartArgs.AddRange(new[] { "--port", _port.ToString(CultureInfo.InvariantCulture) });
            }

            var start = new ProcessStartInfo("/bin/bash") { UseShellExecute = false, WorkingDirectory = stage };
            foreach (var arg in new[] { script, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), app, stage,
                         _resultPath, release.Version.ToString(), _port.ToString(CultureInfo.InvariantCulture) }.Concat(restartArgs))
                start.ArgumentList.Add(arg);

            using var helper = Process.Start(start) ?? throw new InvalidOperationException("无法启动更新程序。");
            handedOff = true;
            SetStatus("restarting", "安装包校验通过，正在重启应用…");
            _shutdown();
        }
        catch (Exception ex)
        {
            SetStatus("error", ex is InvalidOperationException ? ex.Message : "更新失败，当前应用未更改。请检查网络、磁盘空间和目录权限后重试。");
        }
        finally
        {
            if (mounted)
            {
                try { await RunAsync("/usr/bin/hdiutil", "卸载 DMG 失败。", "detach", mount); } catch { }
            }
            try { Directory.Delete(temp, true); } catch { }
            if (!handedOff)
            {
                try { Directory.Delete(stage, true); } catch { }
            }
        }
    }

    internal static string ReadChecksum(string content, string filename)
    {
        foreach (var line in content.Split('\n'))
        {
            var match = Regex.Match(line.Trim(), @"^([a-fA-F0-9]{64})\s+\*?(.+)$");
            if (match.Success && match.Groups[2].Value == filename)
                return match.Groups[1].Value;
        }
        throw new InvalidOperationException("Release 的 SHA256 校验文件中没有对应安装包。");
    }

    private static async Task VerifyBundleAsync(string current, string candidate, Version version)
    {
        async Task<string> ReadPlist(string bundle, string key) =>
            (await RunAsync("/usr/libexec/PlistBuddy", "无法读取应用信息。", "-c", "Print :" + key,
                Path.Combine(bundle, "Contents", "Info.plist"))).Trim();

        var originalId = await ReadPlist(current, "CFBundleIdentifier");
        if (await ReadPlist(candidate, "CFBundleIdentifier") != originalId ||
            await ReadPlist(candidate, "CFBundleShortVersionString") != version.ToString() ||
            await ReadPlist(candidate, "CFBundleExecutable") != "iap2loc" ||
            !File.Exists(Path.Combine(candidate, "Contents", "MacOS", "iap2loc")))
            throw new InvalidOperationException("新版 App 的标识或版本与 Release 不符。");

        await RunAsync("/usr/bin/codesign", "新版 App 签名校验失败。", "--verify", "--deep", "--strict", candidate);
    }

    private static async Task<string> RunAsync(string executable, string failure, params string[] args)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException(failure);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException(failure);
        }
        var output = await stdout;
        await stderr;
        if (process.ExitCode != 0) throw new InvalidOperationException(failure);
        return output;
    }

    private static Version ReadCurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version!;
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    private static string? InstalledBundle()
    {
        if (!OperatingSystem.IsMacOS() || Environment.ProcessPath is not { } executable)
            return null;
        var macos = Path.GetDirectoryName(executable);
        var contents = macos is null ? null : Path.GetDirectoryName(macos);
        var app = contents is null ? null : Path.GetDirectoryName(contents);
        return app is not null && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(macos) == "MacOS" && Path.GetFileName(contents) == "Contents" &&
            File.Exists(Path.Combine(contents!, "Info.plist")) ? app : null;
    }

    private sealed record Release(Version Version, string Tag, long Length, string? Digest);
    public sealed record UpdateState(string CurrentVersion, string? LatestVersion, string Phase, string Message,
        bool Installed, bool CanUpdate);

    private const string InstallScript = """
        #!/bin/bash
        set -u
        pid="$1"; target="$2"; stage="$3"; result="$4"; version="$5"; port="$6"
        shift 6
        backup="$stage/previous.app"
        candidate="$stage/new.app"

        launch() {
          if [[ $# -gt 0 ]]; then /usr/bin/open -n "$target" --args "$@"; else /usr/bin/open -n "$target"; fi
        }

        fail_before_swap() {
          printf '%s\n' "$1" > "$result"
          # No bundle was changed. Leave the current app intact.
          rm -rf "$stage"
          exit 1
        }

        # Never move an actively running application.
        for ((i=0; i<120; i++)); do
          kill -0 "$pid" 2>/dev/null || break
          sleep 1
        done
        kill -0 "$pid" 2>/dev/null && fail_before_swap "旧应用未能退出，未安装新版。请重试。"

        if [[ ! -d "$candidate" || ! -d "$target" ]]; then
          [[ -d "$target" ]] && launch "$@" || true
          fail_before_swap "更新文件不完整，未安装新版。"
        fi
        if ! /bin/mv "$target" "$backup"; then
          printf '%s\n' "无法替换旧应用，未安装新版。" > "$result"
          launch "$@" || true
          exit 1
        fi
        if ! /bin/mv "$candidate" "$target"; then
          /bin/mv "$backup" "$target" || exit 1
          printf '%s\n' "安装失败，已恢复旧版本。" > "$result"
          launch "$@" || true
          exit 1
        fi

        # Replacement succeeded. Do not retain the previous version.
        /bin/rm -rf "$backup"
        if ! launch "$@"; then
          printf '%s\n' "新版已安装，但无法自动启动，请手动打开 App。" > "$result"
          cd /
          rm -rf "$stage"
          exit 1
        fi

        for ((i=0; i<45; i++)); do
          if /usr/bin/curl --noproxy '*' --silent --fail --max-time 2 "http://127.0.0.1:$port/api/update/status" |
             /usr/bin/grep -Fq "\"currentVersion\":\"$version\""; then
            printf '%s\n' "已更新至 v$version。" > "$result"
            cd /
            rm -rf "$stage"
            exit 0
          fi
          sleep 1
        done
        printf '%s\n' "新版已安装，但未确认启动。请手动打开 App。" > "$result"
        cd /
        rm -rf "$stage"
        """;
}
