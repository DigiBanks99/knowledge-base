using System.Text.Json;

namespace KnowledgeBase.Agent.Agents;

/// <summary>
/// Layers one setting chosen per agent on the settings page over the deployment's configuration as
/// <c>{Agent}:{key}</c>, so everything that reads it sees a choice the moment it is made. The choices are kept in a
/// file in the root directory, so they survive a restart.
/// </summary>
internal abstract class AgentOverrides<TValue>(string path, string key)
    : ConfigurationProvider, IConfigurationSource
    where TValue : struct, Enum
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Lock _lock = new();
    private Dictionary<string, TValue> _overrides = [];

    /// <summary>The agents whose setting was chosen on the settings page, with that choice.</summary>
    public IReadOnlyDictionary<string, TValue> Overrides
    {
        get
        {
            lock (_lock)
            {
                return new Dictionary<string, TValue>(_overrides);
            }
        }
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

    public override void Load()
    {
        lock (_lock)
        {
            _overrides = Read();
            Data = ToData(_overrides);
        }
    }

    /// <summary>Makes <paramref name="value"/> the agent's choice, or goes back to its default when it is null.</summary>
    public void Set(string agent, TValue? value)
    {
        lock (_lock)
        {
            Dictionary<string, TValue> overrides = new(_overrides, StringComparer.OrdinalIgnoreCase);
            if (value is { } chosen)
            {
                overrides[agent] = chosen;
            }
            else
            {
                overrides.Remove(agent);
            }

            Write(overrides);
            _overrides = overrides;
            Data = ToData(overrides);
        }

        OnReload();
    }

    /// <summary>
    /// The choices in the file. An agent that no longer exists, or a value this version does not know, is skipped
    /// rather than failing the start: the agent then runs on its default.
    /// </summary>
    private Dictionary<string, TValue> Read()
    {
        if (!File.Exists(path))
        {
            return [with(StringComparer.OrdinalIgnoreCase)];
        }

        Dictionary<string, string>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"The agent settings in {path} are not valid JSON. Fix or delete the file.", ex);
        }

        Dictionary<string, TValue> overrides = [with(StringComparer.OrdinalIgnoreCase)];
        foreach ((string name, string value) in stored ?? [])
        {
            string? agent = KnownAgents.All.FirstOrDefault(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
            if (agent is not null
                && Enum.TryParse(value, ignoreCase: true, out TValue parsed)
                && Enum.IsDefined(parsed))
            {
                overrides[agent] = parsed;
            }
        }

        return overrides;
    }

    /// <summary>Writes beside the file and moves it into place, so a crash never leaves half a file to start from.</summary>
    private void Write(Dictionary<string, TValue> overrides)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporaryPath = $"{path}.tmp";
        Dictionary<string, string> stored = overrides
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToDictionary(entry => entry.Key, entry => entry.Value.ToString());
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(stored, Json));
        File.Move(temporaryPath, path, overwrite: true);
    }

    private Dictionary<string, string?> ToData(Dictionary<string, TValue> overrides) => overrides.ToDictionary(
        entry => $"{entry.Key}:{key}",
        entry => (string?)entry.Value.ToString(),
        StringComparer.OrdinalIgnoreCase);
}
