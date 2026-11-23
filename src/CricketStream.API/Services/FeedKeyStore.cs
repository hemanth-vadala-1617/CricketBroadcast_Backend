using CricketStream.Application.Features.Feed;

namespace CricketStream.API.Services;

/// <summary>
/// The CricketData.org API key. Feed:CricketDataApiKey in configuration (user-secrets / environment variable) wins; otherwise the key
/// pasted in the scorer console is kept in App_Data/cricketdata.key (git-ignored, like the database and the JWT secret).
/// </summary>
public sealed class FeedKeyStore : IFeedKeyStore
{
    private readonly string? _configured;
    private readonly string _file;
    private readonly object _gate = new();

    public FeedKeyStore(IConfiguration config, IWebHostEnvironment env)
    {
        _configured = string.IsNullOrWhiteSpace(config["Feed:CricketDataApiKey"]) ? null : config["Feed:CricketDataApiKey"]!.Trim();
        var dataDir = Path.GetFullPath(config["Data:Path"] ?? "App_Data", env.ContentRootPath);
        _file = Path.Combine(dataDir, "cricketdata.key");
    }

    public bool FromConfiguration => _configured is not null;

    public string? Get()
    {
        if (_configured is not null) return _configured;
        lock (_gate) return File.Exists(_file) ? File.ReadAllText(_file).Trim() is { Length: > 0 } k ? k : null : null;
    }

    public void Save(string? key)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(key)) { if (File.Exists(_file)) File.Delete(_file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, key.Trim());
        }
    }
}
