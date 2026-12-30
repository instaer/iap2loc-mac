using Iap2Loc.Protocol;
using Iap2Loc.Transport;

namespace Iap2Loc.Engine;

/// <summary>Owns every running session. All of them share one target, so the map moves them together.</summary>
internal sealed class SessionManager : IDisposable
{
    private readonly object _gate = new();
    private readonly List<RunSession> _sessions = new();
    private readonly AppConfig _config;
    private int _nextId;
    private int _generation;
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastConnectionError;

    public SessionManager(double latitude, double longitude, AppConfig config)
    {
        Target = new LocationTarget(latitude, longitude);
        _config = config;
    }

    public LocationTarget Target { get; }

    public AppConfig.MfiDirectoryState MfiDirectory => _config.MfiDirectorySnapshot();

    public AppConfig.MfiDirectoryState SetMfiDirectory(string directory) => _config.SetMfiIdentityDirectory(directory);

    /// <summary>Identity handed to new sessions. Existing sessions keep the one they started with.</summary>
    public AccessoryProfile Profile => _config.EffectiveProfile;

    public AccessoryProfile RotateIdentity(byte[]? localAdapter) => _config.RotateIdentity(localAdapter);

    private static string Key(RunRequest request) =>
        request.Transport.Equals("bt", StringComparison.OrdinalIgnoreCase) ||
        request.Transport.Equals("bluetooth", StringComparison.OrdinalIgnoreCase)
            ? "bt:" + BluetoothDeviceClassifier.Normalize(request.Mac ?? "")
            : $"tcp:{request.Host}:{request.Port}";

    // Only live sessions belong in the list. A separate pending set prevents double-clicks
    // and duplicate concurrent attempts while IOBluetooth is establishing the transport.
    private void PruneEnded()
    {
        RunSession[] ended;
        lock (_gate)
        {
            ended = _sessions.Where(session => !session.Running).ToArray();
            foreach (var session in ended)
            {
                _sessions.Remove(session);
                if (session.Error is { } error) _lastConnectionError = $"{session.Label}: {error}";
            }
        }
        foreach (var session in ended) session.Dispose();
    }

    public RunSession Add(RunRequest request)
    {
        PruneEnded();
        var key = Key(request);
        RunSession session;
        int generation;
        lock (_gate)
        {
            if (_pending.Contains(key) || _sessions.Any(existing => Key(existing.Request) == key))
                throw new InvalidOperationException("该设备正在连接或已经连接。");
            _pending.Add(key);
            _lastConnectionError = null;
            generation = _generation;
            session = new RunSession($"s{++_nextId}", request with { Profile = Profile }, Target);
        }

        try
        {
            session.Start();
            lock (_gate)
            {
                if (session.Running && generation == _generation)
                {
                    _sessions.Add(session);
                    return session;
                }
                if (session.Error is { } error) _lastConnectionError = $"{session.Label}: {error}";
            }
            session.Dispose();
            return session;
        }
        finally
        {
            lock (_gate) _pending.Remove(key);
        }
    }

    public bool Remove(string id)
    {
        RunSession? session;
        lock (_gate)
        {
            session = _sessions.FirstOrDefault(candidate => candidate.Id == id);
            if (session is null)
            {
                return false;
            }

            _sessions.Remove(session);
        }

        session.Stop();
        session.Dispose();
        return true;
    }

    public void StopAll()
    {
        RunSession[] sessions;
        lock (_gate)
        {
            _generation++;
            _lastConnectionError = null;
            sessions = _sessions.ToArray();
            _sessions.Clear();
        }

        foreach (var session in sessions)
        {
            session.Stop();
            session.Dispose();
        }
    }

    public void ApplyTarget(TargetUpdate update, int? rate)
    {
        Target.Apply(update);

        if (rate is not { } interval)
        {
            return;
        }

        RunSession[] sessions;
        lock (_gate)
        {
            sessions = _sessions.ToArray();
        }

        foreach (var session in sessions)
        {
            session.SetInterval(interval);
        }
    }

    public object Snapshot()
    {
        PruneEnded();
        RunSession[] sessions;
        string? lastConnectionError;
        lock (_gate)
        {
            lastConnectionError = _lastConnectionError;
            sessions = _sessions.ToArray();
        }

        return new
        {
            lastConnectionError,
            warning = IdentitySource.Warning,
            identity = new
            {
                name = Profile.Name,
                model = Profile.Model,
                serial = Profile.Serial,
                adapter = Profile.AdapterAddress,
                path = _config.FilePath,
            },
            target = Target.Snapshot(),
            sessions = sessions.Select(session => new
            {
                id = session.Id,
                label = session.Label,
                transport = session.Request.Transport,
                address = session.Request.Transport.Equals("bt", StringComparison.OrdinalIgnoreCase)
                    ? session.Request.Mac
                    : $"{session.Request.Host}:{session.Request.Port}",
                running = session.Running,
                link = session.LinkState,
                authenticated = session.Authenticated,
                subscribed = session.Subscribed,
                sent = session.Sent,
                error = session.Error,
            }).ToArray(),
        };
    }

    public void Dispose() => StopAll();
}
